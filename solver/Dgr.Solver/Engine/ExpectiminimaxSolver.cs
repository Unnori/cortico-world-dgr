using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Dgr.Solver.Catalog;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;

namespace Dgr.Solver.Engine
{
    /// <summary>
    /// Exact Expectiminimax solver with transposition table, cup-symmetry pruning,
    /// non-linear drunkenness-unlock leaf valuation, and strict time/node guardrails.
    /// </summary>
    public sealed class ExpectiminimaxSolver : IShotTrickSolver
    {
        private readonly RulePluginRegistry _registry;

        public ExpectiminimaxSolver(RulePluginRegistry? registry = null)
        {
            _registry = registry ?? RulePluginRegistry.CreateDefault();
        }

        // Resolve at the live root only. Simulated settlement must still outrank an ordinary win.
        private static TacticalObjective ResolveRoundObjective(TableState state, Seat actor, TacticalObjective objective) =>
            objective == TacticalObjective.WinWithPukeyKiss && (actor != Seat.Player || state.PukeyKissUsedThisRound)
                ? TacticalObjective.WinNormal : objective;

        public SolveReport Solve(
            TableState state,
            Seat actingSeat,
            RuleConfig rules,
            SolveBudget budget,
            CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            var assumptions = new HashSet<string>(StringComparer.Ordinal);
            TacticalObjective effectiveObjective = budget.Objective != TacticalObjective.WinNormal
                ? budget.Objective
                : (budget.ActiveEndingPlan?.Objective ?? TacticalObjective.WinNormal);
            effectiveObjective = ResolveRoundObjective(state, actingSeat, effectiveObjective);
            SolveBudget effectiveBudget = effectiveObjective == budget.Objective
                ? budget
                : budget with { Objective = effectiveObjective };
            rules = rules with { Objective = effectiveObjective };
            if (rules.CoinAimSuccess > 0.5)
                assumptions.Add($"coin_aim_success:{rules.CoinAimSuccess.ToString("F4", CultureInfo.InvariantCulture)}");
            if (effectiveObjective != TacticalObjective.WinNormal)
            {
                assumptions.Add($"objective:{effectiveObjective.ToProtocolId()}");
            }
            if (effectiveBudget.ActiveEndingPlan is { IsActive: true } activePlan)
            {
                assumptions.Add($"ending_target:{activePlan.ResolvedEndingKey}");
            }

            int mult = _registry.ResolveProofMultiplier(state);
            PosteriorAnalysis rootPost = PosteriorCalculator.Compute(state, actingSeat, mult, rules);
            foreach (string w in rootPost.Warnings) assumptions.Add(w);

            if (state.Phase == TurnPhase.BottleRackSetup)
            {
                return SolveBottleRackPhase(state, actingSeat, rules, effectiveBudget, rootPost, sw, assumptions, ct);
            }

            if (state.Phase == TurnPhase.FemmeRuleReveal && state.RuleSuggestion != null)
            {
                return SolveFemmeRuleRevealPhase(state, actingSeat, effectiveBudget, rootPost, sw, assumptions);
            }

            if (state.Phase == TurnPhase.BarExploration && state.Exploration?.ActiveSoulChoice != null)
            {
                return SolveSoulChoicePhase(state, actingSeat, effectiveBudget, rootPost, sw, assumptions);
            }

            List<SolverAction> allLegal = GenerateLegalActions(state, actingSeat, rules, assumptions, pruneRedundantForSearch: false, objective: effectiveObjective);
            if (allLegal.Count == 0)
            {
                double leaf = EvaluateLeaf(state, actingSeat, effectiveObjective);
                sw.Stop();
                return new SolveReport(
                    ActingSeat: actingSeat,
                    BaselineWinProb: Math.Round(leaf, 6),
                    RankedCandidates: Array.Empty<ActionEvaluation>(),
                    AllLegalActions: allLegal,
                    CupPosteriors: rootPost.CupPosteriors,
                    NodesVisited: 1,
                    ElapsedMs: (int)sw.ElapsedMilliseconds,
                    Truncated: false,
                    UsedMonteCarloFallback: false,
                    Assumptions: assumptions.ToList()
                );
            }

            var ctx = new SearchContext(state, actingSeat, rules, effectiveBudget, sw, ct, assumptions);
            var evaluations = EvaluateCandidates(state, allLegal, rootPost, ctx);
            int take = Math.Max(1, effectiveBudget.TopK);
            List<ActionEvaluation> topCandidates = SelectDiverseTopK(evaluations, rootPost.CupPosteriors, take);
            double baseline = topCandidates.Count > 0 ? topCandidates[0].WinProb : EvaluateLeaf(state, actingSeat, effectiveObjective);

            if (ctx.Truncated)
            {
                assumptions.Add("search_budget_truncated");
            }

            sw.Stop();
            return new SolveReport(
                ActingSeat: actingSeat,
                BaselineWinProb: baseline,
                RankedCandidates: topCandidates,
                AllLegalActions: allLegal,
                CupPosteriors: rootPost.CupPosteriors,
                NodesVisited: ctx.NodesVisited,
                ElapsedMs: (int)sw.ElapsedMilliseconds,
                Truncated: ctx.Truncated,
                UsedMonteCarloFallback: ctx.UsedMonteCarloFallback,
                Assumptions: assumptions.ToList()
            );
        }

        /// <summary>
        /// Offline standalone AI personality selector: never selects a guaranteed-bust move when a surviving move exists.
        /// </summary>
        public static ActionEvaluation? PickOfflineAction(SolveReport report, double riskAppetite, Random rng)
        {
            if (report.RankedCandidates.Count == 0) return null;
            if (report.RankedCandidates.Count == 1) return report.RankedCandidates[0];

            var surviving = report.RankedCandidates.Where(c => c.ImmediateBustProb < 0.9999).ToList();
            IReadOnlyList<ActionEvaluation> pool = surviving.Count > 0 ? surviving : report.RankedCandidates;

            // Pure optimal when RiskAppetite is near 0
            if (Math.Abs(riskAppetite) < 0.15)
            {
                return pool[0];
            }

            double bestWin = pool[0].WinProb;
            var nearBest = pool.Where(c => !c.SpendsOnly && (bestWin - c.WinProb) <= 0.045).ToList();
            if (nearBest.Count <= 1) return pool[0];

            // Conservative (<0) favors lowest immediate bust; gambler (>0) tolerates variance among near-optimal lines
            double clamped = Math.Clamp(riskAppetite, -1.0, 1.0);
            var weights = new double[nearBest.Count];
            double sum = 0.0;
            for (int i = 0; i < nearBest.Count; i++)
            {
                ActionEvaluation c = nearBest[i];
                double score = c.WinProb - (clamped < 0 ? Math.Abs(clamped) * 0.25 * c.ImmediateBustProb : -clamped * 0.08 * c.ImmediateBustProb);
                double w = Math.Exp(score * 12.0);
                weights[i] = w;
                sum += w;
            }

            double roll = rng.NextDouble() * sum;
            double acc = 0.0;
            for (int i = 0; i < nearBest.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc) return nearBest[i];
            }
            return nearBest[0];
        }

        /// <summary>
        /// Evaluates every legal target cup slot for an already-activated targeted skill ability
        /// (check / demons_blessing / breakthrough / heaven_or_hell) using full Expectiminimax search.
        /// Eliminates blind candidates[0] and hardcoded highest-proof heuristics even when the card
        /// has already been consumed from hand or cast animation exceeded _pendingTrickTarget TTL.
        /// </summary>
        public ActionEvaluation? PickBestTargetCupForActiveSkill(
            TableState state,
            string ruleId,
            IReadOnlyCollection<int> legalSlots,
            RuleConfig rules,
            SolveBudget budget,
            int cardLevel = 1)
        {
            if (string.IsNullOrWhiteSpace(ruleId) || legalSlots == null || legalSlots.Count == 0)
            {
                return null;
            }

            string normalizedRuleId = ruleId.Trim().ToLowerInvariant();
            if (normalizedRuleId is not ("check" or "demons_blessing" or "breakthrough" or "heaven_or_hell"))
            {
                return null;
            }

            ITrickRule rule = _registry.ResolveTrick(normalizedRuleId, out bool isFallback);
            if (isFallback || (rule.TargetKind != TargetKind.UnconsumedCup && rule.TargetKind != TargetKind.UnknownCup))
            {
                return null;
            }

            int clampedLv = Math.Clamp(cardLevel, 1, 4);
            var syntheticCard = new TrickCardInstance(
                InstanceId: $"active_{normalizedRuleId}",
                RuleId: normalizedRuleId,
                DisplayNameZh: GameCatalog.FindTrick(normalizedRuleId)?.NameZh ?? normalizedRuleId,
                Level: clampedLv,
                MinDrunkReq: 0,
                CoinCost: 0,
                UsesLeft: 1,
                RequiresUnopenedGlass: normalizedRuleId == "check") { AlreadyActivated = true };

            SeatState playerSeat = state.Player;
            var handWithCard = new List<TrickCardInstance>(playerSeat.SafeHandTricks.Count + 1) { syntheticCard };
            handWithCard.AddRange(playerSeat.SafeHandTricks);
            TableState evalState = state with
            {
                Phase = TurnPhase.TrickAndDrink,
                CurrentActor = Seat.Player,
                Player = playerSeat with { HandTricks = handWithCard },
                ForcedDrinksRemaining = 0
            };

            TacticalObjective effectiveObjective = budget.ActiveEndingPlan is { IsActive: true } ep
                ? ep.Objective
                : budget.Objective;
            effectiveObjective = ResolveRoundObjective(state, Seat.Player, effectiveObjective);
            SolveBudget effectiveBudget = budget with { Objective = effectiveObjective };

            var sw = Stopwatch.StartNew();
            var assumptions = new HashSet<string>(StringComparer.Ordinal);
            rules = rules with { Objective = effectiveObjective };
            var ctx = new SearchContext(evalState, Seat.Player, rules, effectiveBudget, sw, CancellationToken.None, assumptions);
            var actions = new List<SolverAction>(legalSlots.Count);
            foreach (int slot in legalSlots.Distinct().OrderBy(s => s))
            {
                CupSlot? cup = evalState.Cups.FirstOrDefault(c => c.SlotIndex == slot && !c.Consumed);
                if (cup == null) continue;
                if (!rule.CanExecute(evalState, Seat.Player, syntheticCard, slot, rules)) continue;

                var action = new SolverAction(
                    ActionId: $"trick:{normalizedRuleId}#{syntheticCard.InstanceId}@cup_{slot}",
                    Kind: ActionKind.UseTrick,
                    LabelZh: $"{syntheticCard.DisplayNameZh}→{slot}号杯",
                    TargetCupIndex: slot,
                    TrickInstanceId: syntheticCard.InstanceId,
                    TargetSeat: Seat.Player,
                    Coin: rule is HeavenOrHellTrickRule ? HeavenOrHellTrickRule.Intent(evalState, Seat.Player, rules) : null);
                actions.Add(action);
            }

            if (actions.Count == 0) return null;
            var post = PosteriorCalculator.Compute(evalState, Seat.Player, _registry.ResolveProofMultiplier(evalState), rules);
            var evaluations = EvaluateCandidates(evalState, actions, post, ctx);
            return evaluations.FirstOrDefault(e => !e.SpendsOnly) ?? evaluations[0];
        }

        private SolveReport SolveBottleRackPhase(
            TableState state,
            Seat actingSeat,
            RuleConfig rules,
            SolveBudget budget,
            PosteriorAnalysis rootPost,
            Stopwatch sw,
            HashSet<string> assumptions,
            CancellationToken ct)
        {
            assumptions.Add("bottle_rack_expectiminimax_v2");
            BottleRackPreview? rack = state.RackPreview;
            IReadOnlyList<BottleSpec> bottles = rack != null && rack.Bottles.Count > 0
                ? rack.Bottles
                : state.RemainingPool;

            SeatState self = state.GetSeat(actingSeat);
            SeatState opp = state.GetSeat(actingSeat.Opponent());
            int mult = _registry.ResolveProofMultiplier(state);
            bool invertFemme = state.HasActiveFemmeRule("demons_decree");
            bool lastCall = state.HasActiveFemmeRule("last_call");

            int rerollCost = Math.Max(0, rack?.RerollCoinCost ?? 0);
            int freeLeft = Math.Max(0, rack?.FreeRerollsRemaining ?? 0);
            bool canAffordReroll = rack != null && rack.CanReroll && (self.Coins < 0 || self.Coins >= rerollCost);

            var legal = new List<SolverAction>
            {
                new("rack:confirm", ActionKind.RackConfirm, "就是它了(锁定当前酒组)")
            };
            if (canAffordReroll)
            {
                string rerollLabel = rerollCost == 0
                    ? (freeLeft > 0 ? $"免费更改酒组(剩{freeLeft}次免费)" : "免费更改酒组")
                    : $"花{rerollCost}币更改酒组";
                legal.Add(new("rack:reroll", ActionKind.RackReroll, rerollLabel));
            }

            int selfLethal = 0;
            int oppLethal = 0;
            int waterCount = 0;
            int totalSpecialCount = 0;
            int safeSpecialCount = 0;
            double expSelfDelta = 0.0;
            double expOppDelta = 0.0;
            var effProofs = new List<int>(bottles.Count);

            if (bottles.Count > 0)
            {
                foreach (BottleSpec b in bottles)
                {
                    int eff = TableMath.ComputeEffectiveProof(b.BaseProof, mult, cupMultiplier: 1, cupOffset: 0, rules.AllowNegativeCupDelta);
                    effProofs.Add(eff);
                    if (eff < 0) waterCount++;
                    if (b.IsSpecial) totalSpecialCount++;

                    int selfAfter = TableMath.ApplyDrinkDelta(
                        self, eff, invertForDemonsDecree: invertFemme && self.Seat == Seat.Femme,
                        lastCallActive: lastCall && self.Seat == Seat.Femme, state.OverkillMargin, state.LethalCondition,
                        out bool selfBust, out _);
                    int oppAfter = TableMath.ApplyDrinkDelta(
                        opp, eff, invertForDemonsDecree: invertFemme && opp.Seat == Seat.Femme,
                        lastCallActive: lastCall && opp.Seat == Seat.Femme, state.OverkillMargin, state.LethalCondition,
                        out bool oppBust, out _);

                    if (selfBust) selfLethal++;
                    else if (b.IsSpecial) safeSpecialCount++;
                    if (oppBust) oppLethal++;

                    expSelfDelta += (selfAfter - self.Drunk);
                    expOppDelta += (oppAfter - opp.Drunk);
                }
                expSelfDelta /= bottles.Count;
                expOppDelta /= bottles.Count;
            }

            double confirmBustRate = bottles.Count > 0 ? (double)selfLethal / bottles.Count : 0.0;
            double oppBustRate = bottles.Count > 0 ? (double)oppLethal / bottles.Count : 0.0;
            long totalNodes = 1;

            double confirmWin;
            bool hasAsmoretto = bottles.Any(b => b.DrinkId == 70 || string.Equals(b.BottleId, "asmoretto", StringComparison.OrdinalIgnoreCase));
            bool holdsPukeyKiss = self.SafeHandTricks.Any(PukeyKissTrickRule.IsHeld);
            if (bottles.Count > 0)
            {
                (double simWin, long nVisited) = EvaluateRackLineupWinProb(state, actingSeat, bottles, rules, budget, ct);
                totalNodes += nVisited;
                double specialBonus = budget.Objective == TacticalObjective.LoseHeavyBust
                    ? 0.0
                    : Math.Min(0.028, safeSpecialCount * 0.014);
                if (budget.Objective == TacticalObjective.WinWithPukeyKiss && !holdsPukeyKiss && hasAsmoretto)
                {
                    specialBonus += 0.16;
                }
                confirmWin = Math.Clamp(simWin + specialBonus, 0.02, 0.98);
            }
            else
            {
                confirmWin = EvaluateLeaf(state, actingSeat, budget.Objective);
            }

            string lineupStr = effProofs.Count > 0
                ? $"[{string.Join(",", effProofs.OrderBy(x => x).Select(x => $"{x:+#;-#;0}°"))}]"
                : "[]";
            var confirmNotes = new List<string> { $"候选{lineupStr}", $"己方爆表{selfLethal}/{Math.Max(1, bottles.Count)}", $"梵爆表{oppLethal}/{Math.Max(1, bottles.Count)}" };
            if (waterCount > 0 && self.Drunk >= 5) confirmNotes.Add($"含水×{waterCount}可降醉");
            if (totalSpecialCount > 0) confirmNotes.Add($"含七宗罪特酒×{totalSpecialCount}");
            if (budget.Objective == TacticalObjective.WinWithPukeyKiss && !holdsPukeyKiss && hasAsmoretto)
            {
                confirmNotes.Add("★含阿斯莫德杏仁酒(下抽得呕吐之吻)");
            }
            if (rack != null && rack.ProjectedCoinReward > 0) confirmNotes.Add($"预计奖{rack.ProjectedCoinReward}币");

            var evals = new List<ActionEvaluation>
            {
                new(
                    legal[0],
                    Math.Round(confirmWin, 6),
                    Math.Round(confirmBustRate, 6),
                    Math.Round(expSelfDelta, 2),
                    Math.Round(expOppDelta, 2),
                    false,
                    confirmBustRate >= 0.65 ? RiskTag.LethalRisk : (confirmBustRate <= 0.001 ? RiskTag.Safe : RiskTag.Balanced),
                    $"锁定酒组：{string.Join("，", confirmNotes)}"
                )
            };

            if (canAffordReroll)
            {
                List<IReadOnlyList<BottleSpec>> expectedLineups = BuildExpectedRerollLineups(state);
                double rerollBaseWin = 0.0;
                foreach (IReadOnlyList<BottleSpec> sample in expectedLineups)
                {
                    (double sampleWin, long nVisited) = EvaluateRackLineupWinProb(state, actingSeat, sample, rules, budget, ct);
                    totalNodes += nVisited;
                    rerollBaseWin += sampleWin;
                }
                rerollBaseWin /= Math.Max(1, expectedLineups.Count);

                double coinPenalty;
                if (rerollCost == 0)
                {
                    coinPenalty = 0.006;
                }
                else
                {
                    double coinRatio = self.Coins > 0 ? (double)rerollCost / Math.Max(40, self.Coins) : rerollCost / 200.0;
                    coinPenalty = 0.018 + Math.Min(0.14, rerollCost * 0.00055 + coinRatio * 0.08);
                }

                double rerollWin = Math.Clamp(rerollBaseWin - coinPenalty, 0.02, 0.98);
                bool huntAsmoretto = budget.Objective == TacticalObjective.WinWithPukeyKiss &&
                    !holdsPukeyKiss &&
                    !hasAsmoretto &&
                    (rerollCost == 0 || (self.Coins >= 0 && self.Coins >= rerollCost + 60));
                if (huntAsmoretto)
                {
                    rerollWin = Math.Clamp(rerollWin + 0.06, 0.02, 0.98);
                }
                double gain = rerollWin - confirmWin;
                string rerollReason;
                if (huntAsmoretto && gain > 0)
                {
                    rerollReason = rerollCost == 0
                        ? $"免费更改寻找阿斯莫德杏仁酒(以凑「呕吐之吻」吐碎片)：期望效用{rerollWin:P0}优于当前{confirmWin:P0}"
                        : $"花{rerollCost}币更改寻找阿斯莫德杏仁酒(以凑「呕吐之吻」吐碎片)：期望效用{rerollWin:P0}优于当前{confirmWin:P0}";
                }
                else if (rerollCost == 0)
                {
                    rerollReason = gain > 0
                        ? $"免费更改(剩{Math.Max(1, freeLeft)}次)：当前酒组胜率{confirmWin:P0}低于重摇均值{rerollBaseWin:P0}，建议白嫖换池"
                        : $"免费更改(剩{Math.Max(1, freeLeft)}次)：当前酒组胜率{confirmWin:P0}已优于重摇均值{rerollBaseWin:P0}，可省下免费次数";
                }
                else
                {
                    rerollReason = gain > 0
                        ? $"花{rerollCost}币更改：规避当前{selfLethal}/{Math.Max(1, bottles.Count)}爆表风险，重摇期望{rerollBaseWin:P0}(扣币效用{rerollWin:P0})"
                        : $"花{rerollCost}币更改：重摇期望{rerollBaseWin:P0}扣币后{rerollWin:P0}不如直接锁定({confirmWin:P0})";
                }

                evals.Add(new ActionEvaluation(
                    legal[1],
                    Math.Round(rerollWin, 6),
                    0.0,
                    0.0,
                    0.0,
                    false,
                    gain > 0 ? RiskTag.Balanced : RiskTag.Gamble,
                    rerollReason
                ));
            }
            else if (rack != null && rack.CanReroll && self.Coins >= 0 && self.Coins < rerollCost)
            {
                evals[0] = evals[0] with
                {
                    ShortReasonZh = evals[0].ShortReasonZh + $"（硬币{self.Coins}<更改费{rerollCost}，无法更改）"
                };
            }

            evals.Sort((a, b) => CompareEvaluations(a, b, budget.Objective));
            sw.Stop();
            return new SolveReport(
                ActingSeat: actingSeat,
                BaselineWinProb: evals[0].WinProb,
                RankedCandidates: evals,
                AllLegalActions: legal,
                CupPosteriors: rootPost.CupPosteriors,
                NodesVisited: totalNodes,
                ElapsedMs: (int)sw.ElapsedMilliseconds,
                Truncated: false,
                UsedMonteCarloFallback: false,
                Assumptions: assumptions.ToList()
            );
        }

        private (double WinProb, long NodesVisited) EvaluateRackLineupWinProb(
            TableState rackState,
            Seat actingSeat,
            IReadOnlyList<BottleSpec> lineup,
            RuleConfig rules,
            SolveBudget parentBudget,
            CancellationToken ct)
        {
            var cups = new List<CupSlot>(lineup.Count);
            for (int i = 0; i < lineup.Count; i++)
            {
                cups.Add(new CupSlot(i, Consumed: false));
            }

            TableState baseTray = rackState with
            {
                Phase = TurnPhase.TrickAndDrink,
                RemainingPool = lineup,
                Cups = cups,
                PlayerActedThisTray = false,
                FemmeActedThisTray = false,
                TricksUsedThisTurn = 0,
                ForcedDrinksRemaining = 0,
                PendingGlassSlot = null,
                PendingOpponentForcedDrinks = 0,
                PlayerTrayMaxProof = null,
                FemmeTrayMaxProof = null,
                RackPreview = null,
                RuleSuggestion = null
            };

            var subBudget = new SolveBudget(
                MaxNodes: Math.Clamp(parentBudget.MaxNodes / 5, 1200, 3000),
                MaxDepth: Math.Min(5, parentBudget.MaxDepth),
                MaxTimeMs: 12,
                TopK: 1,
                Opponent: parentBudget.Opponent,
                Objective: parentBudget.Objective,
                ActiveEndingPlan: parentBudget.ActiveEndingPlan);

            var subSw1 = Stopwatch.StartNew();
            var ctx1 = new SearchContext(baseTray, actingSeat, rules, subBudget, subSw1, ct, new HashSet<string>(StringComparer.Ordinal));
            double winIfPlayerFirst = Search(baseTray with { CurrentActor = Seat.Player, PlayerWonCoinFlip = true }, depth: 0, ctx1).Score;

            var subSw2 = Stopwatch.StartNew();
            var ctx2 = new SearchContext(baseTray, actingSeat, rules, subBudget, subSw2, ct, new HashSet<string>(StringComparer.Ordinal));
            double winIfFemmeFirst = Search(baseTray with { CurrentActor = Seat.Femme, PlayerWonCoinFlip = false }, depth: 0, ctx2).Score;

            return (0.5 * (winIfPlayerFirst + winIfFemmeFirst), ctx1.NodesVisited + ctx2.NodesVisited);
        }

        private static List<IReadOnlyList<BottleSpec>> BuildExpectedRerollLineups(TableState state)
        {
            static BottleSpec B(string id, string zh, int proof) => new(id, zh, proof);
            if (state.HasActiveFemmeRule("armageddon"))
            {
                return new List<IReadOnlyList<BottleSpec>>
                {
                    new[] { B("water", "水", -3), B("water", "水", -3), B("hellspirytus", "地狱生命之水", 9) },
                    new[] { B("water", "水", -3), B("hellspirytus", "地狱生命之水", 9), B("hellspirytus", "地狱生命之水", 9) }
                };
            }
            if (state.HasActiveFemmeRule("sudden_death"))
            {
                return new List<IReadOnlyList<BottleSpec>>
                {
                    new[] { B("hellquila", "地狱龙舌兰", 5), B("hellquila", "地狱龙舌兰", 5), B("hellquila", "地狱龙舌兰", 5) }
                };
            }
            if (state.HasActiveFemmeRule("water_chaser"))
            {
                return new List<IReadOnlyList<BottleSpec>>
                {
                    new[] { B("water", "水", -3), B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5) },
                    new[] { B("hellmouth", "地狱味美思", 1), B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5) }
                };
            }
            if (state.HasActiveFemmeRule("hellspirytus"))
            {
                return new List<IReadOnlyList<BottleSpec>>
                {
                    new[] { B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5), B("hellspirytus", "地狱生命之水", 9) },
                    new[] { B("hellmouth", "地狱味美思", 1), B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5) }
                };
            }
            if (state.HasActiveFemmeRule("astaquila"))
            {
                int astAbv = Math.Clamp(Math.Max(1, state.Femme.Drunk / 2), 1, 99);
                return new List<IReadOnlyList<BottleSpec>>
                {
                    new[] { B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5), B("astaquila", "阿斯塔龙舌兰", astAbv) },
                    new[] { B("hellmouth", "地狱味美思", 1), B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5) }
                };
            }

            // Standard DrinkDeckPatterns mix (+1 low / +5 high)
            return new List<IReadOnlyList<BottleSpec>>
            {
                new[] { B("hellmouth", "地狱味美思", 1), B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5) },
                new[] { B("hellmouth", "地狱味美思", 1), B("hellquila", "地狱龙舌兰", 5), B("hellquila", "地狱龙舌兰", 5) }
            };
        }

        private SolveReport SolveFemmeRuleRevealPhase(
            TableState state,
            Seat actingSeat,
            SolveBudget budget,
            PosteriorAnalysis rootPost,
            Stopwatch sw,
            HashSet<string> assumptions)
        {
            assumptions.Add("femme_rule_reveal_advisor_v1");
            FemmeRuleSuggestionPreview suggestion = state.RuleSuggestion!;
            SeatState self = state.GetSeat(actingSeat);
            SeatState opp = state.GetSeat(actingSeat.Opponent());

            var suggestedRules = new List<ActiveFemmeRule> { suggestion.PrimaryRule };
            if (suggestion.ComboRules != null)
            {
                foreach (ActiveFemmeRule cr in suggestion.ComboRules)
                {
                    if (!string.IsNullOrWhiteSpace(cr.RuleId) && !string.Equals(cr.RuleId, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        suggestedRules.Add(cr);
                    }
                }
            }

            string ruleLabel = string.Join("+", suggestedRules.Select(r => r.DisplayNameZh));
            int changeCost = Math.Max(0, suggestion.ChangeCoinCost);
            bool canAffordChange = suggestion.CanAffordChange(self.Coins);

            var legal = new List<SolverAction>
            {
                new("rule:accept", ActionKind.RuleAccept, $"接受梵诡「{ruleLabel}」")
            };
            if (canAffordChange)
            {
                string rerollLabel = changeCost == 0 ? "免费更改梵诡" : $"花{changeCost}币更改梵诡";
                legal.Add(new("rule:reroll", ActionKind.RuleReroll, rerollLabel));
            }

            var baseline = state with { ActiveRule = ActiveFemmeRule.None, ComboRules = null };
            double baseWin = EvaluateLeaf(baseline, actingSeat, budget.Objective);

            int activeHandCount = self.SafeHandTricks.Count(t => !t.IsPassive && t.UsesLeft > 0);
            int distinctActiveTypes = self.SafeHandTricks
                .Where(t => !t.IsPassive && t.UsesLeft > 0)
                .Select(t => t.RuleId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            bool hasHighValueTrick = self.SafeHandTricks.Any(t => !t.IsPassive && t.UsesLeft > 0 &&
                (t.RuleId is "pukey_kiss" or "breakthrough" or "cool_off" or "bell_of_confusion" or "demons_blessing"));
            bool hasControlTrick = self.SafeHandTricks.Any(t => !t.IsPassive && t.UsesLeft > 0 &&
                (t.RuleId is "check" or "breakthrough" or "cool_off" or "pukey_kiss"));

            double totalDelta = 0.0;
            var impactNotes = new List<string>(suggestedRules.Count);
            foreach (ActiveFemmeRule r in suggestedRules)
            {
                (double rDelta, string rNote) = ScoreFemmeRuleImpact(
                    r.RuleId, self, opp, activeHandCount, distinctActiveTypes, hasHighValueTrick, hasControlTrick);
                if (budget.Objective == TacticalObjective.LoseHeavyBust && r.RuleId is "double" or "triple" or "sudden_death" or "hellspirytus" or "armageddon")
                {
                    rDelta = 0.14;
                    rNote = $"目标有利(控大爆输局)：高烈度/倍率梵诡「{r.DisplayNameZh}」更易达成超限爆杯";
                }
                else if (budget.Objective == TacticalObjective.WinWithPukeyKiss && r.RuleId == "brain_fog" &&
                    PukeyKissTrickRule.ReachableGate(baseline) != null &&
                    PukeyKissTrickRule.ReachableGate(baseline with { ActiveRule = r }) == null)
                {
                    rDelta = Math.Min(rDelta, -0.30);
                    rNote = "脑雾将使呕吐之吻的门槛达到爆表线";
                }
                else if (budget.Objective == TacticalObjective.WinOverkill)
                {
                    int selfMargin = self.Cap - self.Drunk;
                    if (r.RuleId is "double" or "triple" && selfMargin >= 14)
                    {
                        rDelta = Math.Max(rDelta, 0.08);
                        rNote = $"目标有利(超量溢杀)：倍率梵诡「{r.DisplayNameZh}」便于在安全血线下拉大溢杀幅度";
                    }
                    else if (r.RuleId == "hellspirytus" && selfMargin >= 12)
                    {
                        rDelta = Math.Max(rDelta, 0.07);
                        rNote = $"目标有利(超量溢杀)：高烈度酒池「{r.DisplayNameZh}」(+9°)便于打出超量溢杀";
                    }
                    else if (r.RuleId == "demons_decree" && selfMargin >= 10)
                    {
                        rDelta = Math.Min(rDelta, -0.06);
                        rNote = "目标不利(超量溢杀)：「恶魔谕令」反转梵醉度，会阻碍高烈度溢杀";
                    }
                }
                totalDelta += rDelta;
                impactNotes.Add(rNote);
            }
            if (suggestedRules.Count >= 2 && totalDelta < -0.05)
            {
                // Double-rule combos with trick_tax + double/triple or dual restrictions compound sharply
                bool hasTax = suggestedRules.Any(r => r.RuleId == "trick_tax");
                bool hasMult = suggestedRules.Any(r => r.RuleId is "double" or "triple");
                if (hasTax && hasMult && activeHandCount > 0)
                {
                    totalDelta -= 0.08;
                    impactNotes.Add("组合倍率拉高诡计税币耗");
                }
                else
                {
                    totalDelta -= 0.03;
                }
            }

            double acceptWin = Math.Clamp(baseWin + totalDelta, 0.04, 0.96);

            // Average replacement Femme rule in the pool is mildly negative for the player (-0.035 to -0.065)
            double avgPoolDelta = activeHandCount == 0 ? -0.035 : (hasHighValueTrick ? -0.062 : -0.050);
            if (suggestedRules.Count >= 2) avgPoolDelta -= 0.03;

            double coinPenalty;
            if (changeCost == 0)
            {
                coinPenalty = 0.008;
            }
            else
            {
                double coinRatio = self.Coins > 0 ? (double)changeCost / Math.Max(40, self.Coins) : changeCost / 200.0;
                coinPenalty = 0.015 + Math.Min(0.14, changeCost * 0.0005 + coinRatio * 0.075);
            }

            double rerollRawWin = Math.Clamp(baseWin + avgPoolDelta, 0.04, 0.96);
            double rerollWin = Math.Clamp(rerollRawWin - coinPenalty, 0.04, 0.96);

            string acceptReason = $"接受「{ruleLabel}」：{string.Join("；", impactNotes)}";
            if (suggestion.CanChange && self.Coins >= 0 && self.Coins < changeCost)
            {
                acceptReason += $"（硬币{self.Coins}<更改费{changeCost}，无法更改）";
            }

            RiskTag acceptRisk = totalDelta <= -0.16 ? RiskTag.LethalRisk : (totalDelta >= 0.02 ? RiskTag.Safe : RiskTag.Balanced);
            var evals = new List<ActionEvaluation>
            {
                new(
                    legal[0],
                    Math.Round(acceptWin, 6),
                    totalDelta <= -0.22 ? 0.35 : 0.0,
                    0.0,
                    0.0,
                    false,
                    acceptRisk,
                    acceptReason
                )
            };

            if (canAffordChange)
            {
                double gain = rerollWin - acceptWin;
                string rerollReason = gain > 0
                    ? (changeCost == 0
                        ? $"免费更改梵诡：当前「{ruleLabel}」局势不利({acceptWin:P0})，换一条期望升至{rerollRawWin:P0}"
                        : $"花{changeCost}币更改梵诡：当前「{ruleLabel}」过伤({acceptWin:P0})，花币换池期望{rerollRawWin:P0}(扣币效用{rerollWin:P0})")
                    : (changeCost == 0
                        ? $"免费更改梵诡：「{ruleLabel}」当前收益/可承受度({acceptWin:P0})高于随机换池({rerollRawWin:P0})"
                        : $"花{changeCost}币更改梵诡：「{ruleLabel}」尚可接受({acceptWin:P0})，不建议花{changeCost}币赌换池({rerollWin:P0})");

                evals.Add(new ActionEvaluation(
                    legal[1],
                    Math.Round(rerollWin, 6),
                    0.0,
                    0.0,
                    0.0,
                    false,
                    gain > 0 ? RiskTag.Balanced : RiskTag.Gamble,
                    rerollReason
                ));
            }

            evals.Sort((a, b) => CompareEvaluations(a, b, budget.Objective));
            sw.Stop();
            return new SolveReport(
                ActingSeat: actingSeat,
                BaselineWinProb: evals[0].WinProb,
                RankedCandidates: evals,
                AllLegalActions: legal,
                CupPosteriors: rootPost.CupPosteriors,
                NodesVisited: 1,
                ElapsedMs: (int)sw.ElapsedMilliseconds,
                Truncated: false,
                UsedMonteCarloFallback: false,
                Assumptions: assumptions.ToList()
            );
        }

        private static (double Delta, string NoteZh) ScoreFemmeRuleImpact(
            string ruleId,
            SeatState self,
            SeatState opp,
            int activeHandCount,
            int distinctActiveTypes,
            bool hasHighValueTrick,
            bool hasControlTrick)
        {
            int selfMargin = Math.Max(1, self.Cap - self.Drunk);
            int oppMargin = Math.Max(1, opp.Cap - opp.Drunk);
            double selfRatio = Math.Clamp((double)self.Drunk / Math.Max(1, self.Cap), 0.0, 1.0);
            double oppRatio = Math.Clamp((double)opp.Drunk / Math.Max(1, opp.Cap), 0.0, 1.0);

            switch (ruleId)
            {
                case "demons_decree":
                {
                    double d = -(0.18 + 0.16 * oppRatio);
                    return (d, opp.Drunk > 0 ? $"极危险：梵喝酒反减醉酒度(当前梵{opp.Drunk}/{opp.Cap})，拖慢收割" : "危险：本回合梵喝酒不增醉");
                }
                case "last_call":
                {
                    double d = -(0.10 + 0.24 * oppRatio + (oppMargin <= 10 ? 0.08 : 0.0));
                    return (d, oppMargin <= 12
                        ? $"极危险：梵仅剩{oppMargin}余量却须超醉+10才能赢，否则回弹至上限-6"
                        : "不利：梵免疫普通爆表，须超醉+10斩杀");
                }
                case "femmes_blessing":
                {
                    double d = -(0.14 + (selfMargin <= 12 ? 0.16 : 0.08 * selfRatio));
                    return (d, selfMargin <= 12
                        ? $"极危险：未喝比梵高则上限-10，当前仅剩{selfMargin}余量极易猝死"
                        : "高风险：必须喝得比梵更烈否则上限-10");
                }
                case "astaquila":
                {
                    if (opp.Drunk <= 2)
                    {
                        return (-0.02, $"基本无害：梵当前仅{opp.Drunk}醉，减半收益极小，可省币直接接");
                    }
                    double d = -(0.08 + 0.24 * oppRatio);
                    return (d, $"高风险：梵醉酒度直接减半({opp.Drunk}->{opp.Drunk / 2})并混入{Math.Max(1, opp.Drunk / 2)}°高危酒");
                }
                case "brain_fog":
                {
                    if (activeHandCount == 0)
                    {
                        return (-0.01, "无害：当前无主动酒诡手牌，+20门槛几乎零影响");
                    }
                    double scale = self.Drunk >= 24 ? 0.35 : 1.0;
                    double d = -(0.07 + 0.045 * Math.Min(4, activeHandCount) + (hasHighValueTrick ? 0.05 : 0.0)) * scale;
                    return (d, scale < 0.5
                        ? $"影响较小：你醉酒度已达{self.Drunk}，门槛+20后仍有牌可用"
                        : $"极伤手牌：酒诡门槛+20将锁死当前{activeHandCount}张主动卡");
                }
                case "prohibition":
                {
                    if (activeHandCount == 0) return (0.0, "无害：无主动手牌可被封印");
                    double d = -(0.045 + 0.03 * Math.Min(4, activeHandCount) + (hasHighValueTrick ? 0.03 : 0.0));
                    return (d, $"不利：本回合随机封印手牌(当前{activeHandCount}张主动卡)");
                }
                case "blind_shuffle":
                {
                    if (activeHandCount <= 1) return (-0.01, "影响极微：手牌不足2张，盖牌乱序影响小");
                    double d = -(0.05 + 0.035 * Math.Min(4, activeHandCount) + (hasHighValueTrick ? 0.04 : 0.0));
                    return (d, $"较伤手牌：{activeHandCount}张卡全部盖牌洗乱，难以精准出牌");
                }
                case "hangover":
                {
                    double d = -(0.08 + 0.035 * Math.Min(3, activeHandCount) + 0.08 * selfRatio);
                    return (d, "较危险：随机手牌变为「烂醉」负面状态(持续2回合增醉)");
                }
                case "limit":
                {
                    if (distinctActiveTypes <= 1) return (-0.01, "几乎无害：手牌仅1种酒诡类型，限用1类无影响");
                    double d = -(0.04 + 0.025 * Math.Min(4, distinctActiveTypes));
                    return (d, $"受限：手牌有{distinctActiveTypes}类卡但本回合只能用随机1类");
                }
                case "chaos_trick":
                {
                    if (activeHandCount == 0) return (0.0, "无害：无主动手牌会被洗掉");
                    double d = hasHighValueTrick ? -0.085 : -0.02;
                    return (d, hasHighValueTrick ? "较伤：会洗掉手上的关键保命/控场卡" : "中性：手牌随机重洗，可接受");
                }
                case "trick_tax":
                {
                    if (activeHandCount == 0) return (0.0, "无害：当前无主动手牌需要花币发动");
                    double d = -(0.04 + 0.025 * Math.Min(3, activeHandCount) + (self.Coins >= 0 && self.Coins < 150 ? 0.07 : 0.0));
                    return (d, self.Coins >= 0 && self.Coins < 150
                        ? $"偏伤：硬币仅{self.Coins}，诡计税会卡死用牌"
                        : $"耗币：本回合用酒诡卡需额外缴税(有{activeHandCount}张卡)");
                }
                case "double":
                {
                    double swing = (selfMargin - oppMargin) / (double)Math.Max(10, Math.Max(self.Cap, opp.Cap));
                    double d = Math.Clamp(swing * 0.22 + (hasControlTrick && selfMargin > 10 ? 0.04 : -0.025) - (selfMargin <= 10 ? 0.14 : 0.0), -0.22, 0.10);
                    return (d, selfMargin <= 10
                        ? $"高危：双倍后+5°变+10°，你余量仅{selfMargin}易被一击喝爆"
                        : (d >= 0 ? $"有利：你余量{selfMargin}优于梵{oppMargin}，双倍加速压爆且奖币×2" : $"中性偏险：双倍放大波动(你余{selfMargin} vs 梵余{oppMargin})"));
                }
                case "triple":
                {
                    double swing = (selfMargin - oppMargin) / (double)Math.Max(12, Math.Max(self.Cap, opp.Cap));
                    double d = Math.Clamp(swing * 0.24 + (hasControlTrick && selfMargin > 15 ? 0.04 : -0.04) - (selfMargin <= 15 ? 0.18 : 0.04), -0.28, 0.08);
                    return (d, selfMargin <= 15
                        ? $"极危：三倍后+5°变+15°且下回合必再触发梵诡(你余量仅{selfMargin})"
                        : $"高波动：三倍度数且下回合必续梵诡(你余{selfMargin} vs 梵余{oppMargin})");
                }
                case "sudden_death":
                {
                    if (selfMargin <= 5 && !hasControlTrick)
                    {
                        return (-0.24, $"极危：全池仅剩≥5°烈酒，你余量仅{selfMargin}且缺控场卡");
                    }
                    if (oppMargin <= 5 && selfMargin >= 10)
                    {
                        return (0.08, $"大优：全池≥5°可直接逼爆余量仅{oppMargin}的梵");
                    }
                    double d = Math.Clamp((selfMargin - oppMargin) * 0.015 - (selfMargin <= 6 ? 0.12 : 0.02), -0.20, 0.08);
                    return (d, d >= 0 ? "有利：纯烈酒局更利于余量更高的你" : $"偏险：酒池移除+1°低度酒(你余{selfMargin} vs 梵余{oppMargin})");
                }
                case "hellspirytus":
                {
                    if (selfMargin <= 9 && !hasControlTrick)
                    {
                        return (-0.16, $"高危：混入+9°生命之水，你余量仅{selfMargin}易中招");
                    }
                    if (oppMargin <= 9 && selfMargin > 9)
                    {
                        return (0.06, $"有利：+9°生命之水可秒杀余量{oppMargin}的梵，而你可扛住");
                    }
                    return (-0.04, "中等波动：酒池混入+9°生命之水");
                }
                case "armageddon":
                {
                    if (selfMargin <= 9 && !hasControlTrick)
                    {
                        return (-0.20, $"极危：仅剩水(-3°)与+9°对赌，你余量仅{selfMargin}且无控场卡");
                    }
                    if (selfRatio >= 0.55 && hasControlTrick)
                    {
                        return (0.04, "可接：有控场卡可挑水(-3°)降醉并把+9°留给梵");
                    }
                    return (-0.08, "高波动：酒池仅剩水(-3°)与+9°极端对赌");
                }
                case "water_chaser":
                {
                    if (selfRatio >= 0.35)
                    {
                        return (0.08, $"有利：混入水(-3°)，适合当前醉酒度{self.Drunk}/{self.Cap}解酒保命");
                    }
                    if (oppMargin <= 5)
                    {
                        return (-0.04, "略不利：梵快爆表时混入水(-3°)可能帮她回血");
                    }
                    return (0.03, "友好规则：酒池混入水(-3°)，直接接受即可");
                }
                case "inferno_seven":
                {
                    return (0.05, "友好规则：七宗罪特殊酒概率×2，白拿强力酒诡与额外硬币");
                }
                default:
                    return (-0.03, "常规梵诡影响有限");
            }
        }

        private SolveReport SolveSoulChoicePhase(
            TableState state,
            Seat actingSeat,
            SolveBudget budget,
            PosteriorAnalysis rootPost,
            Stopwatch sw,
            HashSet<string> assumptions)
        {
            assumptions.Add("bar_exploration_soul_advisor_v1");
            BarExplorationSnapshot exp = state.Exploration!;
            SoulChoicePreview choice = exp.ActiveSoulChoice!;
            SeatState self = state.GetSeat(actingSeat);
            SoulDefinition? cat = GameCatalog.FindSoul(choice.SoulKey);
            EndingRoutePlan? plan = budget.ActiveEndingPlan;

            int cost = Math.Max(0, choice.EffectiveCoinCost);
            int coins = self.Coins;
            bool affordable = coins < 0 || coins >= cost;
            bool canDrink = choice.CanAcquire && !choice.AlreadyOwned && affordable;
            int reserveTarget = Math.Clamp(exp.GameLevel, 1, 5) switch
            {
                1 => 30,
                2 => 60,
                3 => 90,
                _ => 120
            };

            string acceptLabel = cost <= 0
                ? $"喝下「{choice.NameZh}」(免费)"
                : $"喝下「{choice.NameZh}」(花{cost}币)";
            string rejectLabel = $"不喝「{choice.NameZh}」(保留硬币/次数)";

            var legal = new List<SolverAction>();
            if (canDrink)
            {
                legal.Add(new("soul:accept", ActionKind.SoulAccept, acceptLabel));
            }
            legal.Add(new("soul:reject", ActionKind.SoulReject, rejectLabel));

            (double acceptScore, double rejectScore, RiskTag acceptRisk, string acceptReason, string rejectReason) =
                EvaluateSoulDecision(choice, cat, exp, coins, reserveTarget, canDrink, plan);

            var evals = new List<ActionEvaluation>();
            if (canDrink)
            {
                bool locksCocytus = choice.IsCursed && exp.OwnedCursedSoulCount >= 2 && plan?.CursedDirective != CursedSoulDirective.CollectAllThree;
                evals.Add(new ActionEvaluation(
                    legal[0],
                    Math.Round(acceptScore, 6),
                    locksCocytus ? 0.50 : 0.0,
                    0.0,
                    0.0,
                    false,
                    acceptRisk,
                    acceptReason
                ));
                evals.Add(new ActionEvaluation(
                    legal[1],
                    Math.Round(rejectScore, 6),
                    0.0,
                    0.0,
                    0.0,
                    false,
                    RiskTag.Safe,
                    rejectReason
                ));
            }
            else
            {
                string blockedWhy = choice.AlreadyOwned
                    ? $"已拥有唯一灵魂「{choice.NameZh}」，无需重复获取"
                    : (!affordable ? $"硬币{coins}<所需{cost}币，无法喝下「{choice.NameZh}」" : $"当前不可获取「{choice.NameZh}」");
                evals.Add(new ActionEvaluation(
                    legal[0],
                    0.50,
                    0.0,
                    0.0,
                    0.0,
                    false,
                    RiskTag.Safe,
                    blockedWhy
                ));
            }

            evals.Sort((a, b) => CompareEvaluations(a, b, TacticalObjective.WinNormal));
            sw.Stop();
            return new SolveReport(
                ActingSeat: actingSeat,
                BaselineWinProb: evals[0].WinProb,
                RankedCandidates: evals,
                AllLegalActions: legal,
                CupPosteriors: rootPost.CupPosteriors,
                NodesVisited: 1,
                ElapsedMs: (int)sw.ElapsedMilliseconds,
                Truncated: false,
                UsedMonteCarloFallback: false,
                Assumptions: assumptions.ToList()
            );
        }

        private static (double AcceptScore, double RejectScore, RiskTag AcceptRisk, string AcceptReason, string RejectReason) EvaluateSoulDecision(
            SoulChoicePreview choice,
            SoulDefinition? cat,
            BarExplorationSnapshot exp,
            int coins,
            int reserveTarget,
            bool canDrink,
            EndingRoutePlan? plan = null)
        {
            int cost = Math.Max(0, choice.EffectiveCoinCost);
            int coinsAfter = coins >= 0 ? coins - cost : reserveTarget + 50;
            int baseVal = cat?.StrategicValue ?? (choice.IsKeySoul ? 96 : (choice.IsSingleRound ? 58 : 80));
            bool hasKeys = exp.OwnedKeyItems.Count > 0;

            // Ending route priority soul override (e.g. Lust Soul I / V for END_080 / END_090)
            if (plan is { IsActive: true } &&
                !string.IsNullOrWhiteSpace(plan.PrioritySoulKey) &&
                string.Equals(choice.SoulKey, plan.PrioritySoulKey, StringComparison.OrdinalIgnoreCase))
            {
                return (
                    0.99,
                    0.10,
                    RiskTag.Safe,
                    $"★目标「{plan.ResolvedEndingNameZh}」核心前置魂：{choice.EffectDescZh}（必须拿下）",
                    $"跳过目标「{plan.ResolvedEndingNameZh}」必经核心魂将拖慢结局进度"
                );
            }

            if (choice.IsKeySoul)
            {
                return (
                    0.96,
                    0.18,
                    RiskTag.Safe,
                    $"必拿免费特殊魂：{choice.EffectDescZh}（0币永久+1手牌上限并推进逃离/真结局）",
                    "跳过白拿的永久+1手牌上限与钥匙魂，血亏"
                );
            }

            if (choice.IsCursed)
            {
                int ownedCursed = Math.Max(0, exp.OwnedCursedSoulCount);
                if (plan is { IsActive: true, CursedDirective: CursedSoulDirective.CollectAllThree })
                {
                    return (
                        0.98,
                        0.12,
                        RiskTag.Safe,
                        $"★目标「{plan.ResolvedEndingNameZh}」必需：当前{ownedCursed}/3受诅咒之魂，必须集齐全部3个触发极寒冰狱！",
                        "拒绝目标「极寒冰狱」必需的受诅咒之魂"
                    );
                }
                if (ownedCursed >= 2)
                {
                    if (plan is { IsActive: true, CursedDirective: CursedSoulDirective.AvoidThird })
                    {
                        return (
                            0.08,
                            0.96,
                            RiskTag.LethalRisk,
                            $"🚫目标路线红线拦截：当前目标「{plan.ResolvedEndingNameZh}」严禁集齐第3个受诅咒之魂（否则会被劫持进极寒冰狱 END_030）",
                            $"遵守「{plan.ResolvedEndingNameZh}」路线红线，拒绝第3个受诅咒之魂"
                        );
                    }
                    if (hasKeys)
                    {
                        return (
                            0.42,
                            0.78,
                            RiskTag.LethalRisk,
                            $"⚠️红牌预警：已持{ownedCursed}/3受诅咒之魂，喝下这第3个将集齐全部诅咒魂，把双钥匙「重见繁星」强行劫持为BAD END「极寒冰狱」！走逃离/真结局请选「不喝」",
                            "拒绝第3个受诅咒之魂，保住双钥匙「重见繁星」/真结局路线"
                        );
                    }
                    return (
                        0.54,
                        0.66,
                        RiskTag.Gamble,
                        $"⚠️第3个受诅咒之魂({choice.EffectDescZh})：集齐全部3个会劫持双钥匙逃脱为BAD END「极寒冰狱」；非刻意收冰狱结局请选「不喝」",
                        "拒绝集齐第3个受诅咒之魂，保留逃脱结局路线"
                    );
                }

                double safeCursedScore = ownedCursed == 0 ? 0.86 : 0.81;
                return (
                    safeCursedScore,
                    0.42,
                    RiskTag.Safe,
                    $"0币高性价比永久强化({choice.EffectDescZh})：当前已有{ownedCursed}/3个受诅咒之魂，实证需集齐全部3个才会锁死「极寒冰狱」结局，前2个可放心白拿",
                    $"放弃0币永久强化（注：仅持{ownedCursed + 1}/3诅咒魂并不会锁死双钥匙逃脱结局）"
                );
            }

            if (plan is { IsActive: true, Objective: TacticalObjective.LoseHeavyBust } && cost > 0)
            {
                return (
                    0.22,
                    0.82,
                    RiskTag.Gamble,
                    $"当前目标「{plan.ResolvedEndingNameZh}」需主动大爆输局，花{cost}币买增幅/加血上限灵魂反而拖慢爆杯",
                    $"省下{cost}币并保持低上限，更快达成「{plan.ResolvedEndingNameZh}」"
                );
            }

            if (!choice.IsSingleRound)
            {
                // Permanent Unique soul (Lost Soul / 7 Sins I~IV / 7 Virtues)
                double score = Math.Clamp(0.45 + (baseVal - 50) * 0.010, 0.55, 0.94);
                double reservePenalty = 0.0;
                if (coinsAfter < reserveTarget)
                {
                    reservePenalty = baseVal >= 82 ? 0.04 : (coinsAfter < 20 && exp.RemainingSearchCount > 1 ? 0.14 : 0.08);
                }
                double acceptScore = Math.Clamp(score - reservePenalty, 0.45, 0.94);
                double rejectScore = Math.Clamp(0.46 + (coinsAfter < reserveTarget ? 0.10 : 0.0) + (exp.RemainingSearchCount >= 3 && baseVal < 75 ? 0.08 : 0.0), 0.25, 0.68);
                string tierTag = baseVal >= 90 ? "S级核心永久成长" : (baseVal >= 80 ? "A级高值永久成长" : "永久成长");
                string coinNote = coins >= 0
                    ? (coinsAfter >= reserveTarget ? $"买后余{coinsAfter}币充足" : $"买后余{coinsAfter}币偏紧(建议安全垫{reserveTarget}币)")
                    : "永久收益整局生效";
                string acceptNote = $"{tierTag}：{choice.EffectDescZh}（{coinNote}）";
                string rejectNote = acceptScore >= rejectScore
                    ? $"省下{cost}币，但错过整局生效的「{choice.NameZh}」较可惜"
                    : $"当前剩{exp.RemainingSearchCount}次探索且硬币偏紧，可先省{cost}币留给无名之魂/核心永久魂";
                return (acceptScore, rejectScore, acceptScore >= 0.75 ? RiskTag.Safe : RiskTag.Balanced, acceptNote, rejectNote);
            }

            // Single-round Common soul (Blessed / Rejection / Drunkard / Miser / 7 Sins V)
            double singleVal = baseVal;
            if (choice.SoulKey.Equals("common_miser01", StringComparison.OrdinalIgnoreCase))
            {
                // Miser (2x coins next round) shines when coin bankroll is low-to-mid, weak when already wealthy
                if (coins >= 0 && coins < 150) singleVal += 10;
                else if (coins >= 350) singleVal -= 14;
            }
            double baseAccept = Math.Clamp(0.32 + (singleVal - 35) * 0.011, 0.35, 0.76);
            double coinStarvePenalty = 0.0;
            if (coins >= 0 && coinsAfter < reserveTarget)
            {
                coinStarvePenalty = 0.18 + (exp.RemainingSearchCount >= 2 ? 0.08 : 0.0);
            }
            else if (coins >= 0 && coinsAfter < reserveTarget + 50 && singleVal < 58)
            {
                coinStarvePenalty = 0.10;
            }

            double finalAccept = Math.Clamp(baseAccept - coinStarvePenalty, 0.22, 0.78);
            double finalReject = Math.Clamp(0.52 + (coins >= 0 && coinsAfter < reserveTarget ? 0.10 : 0.0), 0.42, 0.72);
            string sAcceptReason = finalAccept >= finalReject
                ? $"下轮强增益：{choice.EffectDescZh}（买后仍余{coinsAfter}币，不影响下轮更改/缴税）"
                : $"仅生效1轮：{choice.EffectDescZh}，花费{cost}币后余{coinsAfter}币偏紧(低于安全垫{reserveTarget}币)";
            string sRejectReason = finalReject > finalAccept
                ? $"建议省下{cost}币：仅限下轮的单轮魂性价比不足，把硬币留给永久魂或下轮选酒架/梵诡更改"
                : $"保留{cost}币以防下轮重随消耗，放弃单轮增益";
            return (finalAccept, finalReject, finalAccept >= finalReject ? RiskTag.Balanced : RiskTag.Gamble, sAcceptReason, sRejectReason);
        }

        /// <summary>
        /// Ranks unvisited bar exploration soul spots when the user explicitly enables the optional Search Radar.
        /// </summary>
        public static SearchRadarTarget ScoreRadarTarget(
            int spotId,
            string soulKey,
            int effectiveCoinCost,
            int playerCoins,
            int gameLevel,
            bool hasOwnedKeys,
            int ownedCursedSoulCount = 0,
            EndingRoutePlan? plan = null)
        {
            SoulDefinition? cat = GameCatalog.FindSoul(soulKey);
            string spotLabel = GameCatalog.FormatInteractSpotNameZh(spotId);
            string soulName = cat?.NameZh ?? soulKey;
            string category = cat?.Category.ToString().ToLowerInvariant() ?? "common";
            string effect = cat?.EffectDescZh ?? soulKey;
            bool isCursed = cat?.IsCursed ?? false;
            bool isKeySoul = cat?.IsKeySoul ?? false;
            int score = cat?.StrategicValue ?? 50;
            string normalizedKey = cat?.Key ?? soulKey;

            bool affordable = playerCoins < 0 || playerCoins >= effectiveCoinCost;
            bool isRoutePrioritySoul = plan is { IsActive: true } &&
                !string.IsNullOrWhiteSpace(plan.PrioritySoulKey) &&
                string.Equals(normalizedKey, plan.PrioritySoulKey, StringComparison.OrdinalIgnoreCase);

            if (isKeySoul) score = Math.Max(score, 100);
            if (isRoutePrioritySoul && affordable) score = 100;
            if (!affordable) score = Math.Min(20, Math.Max(1, score - 65));
            if (isCursed)
            {
                if (plan is { IsActive: true, CursedDirective: CursedSoulDirective.CollectAllThree })
                {
                    score = 100;
                }
                else if (ownedCursedSoulCount >= 2)
                {
                    score = plan is { IsActive: true, CursedDirective: CursedSoulDirective.AvoidThird }
                        ? 5
                        : score - (hasOwnedKeys ? 42 : 28);
                }
                else
                {
                    score = Math.Max(score, ownedCursedSoulCount == 0 ? 86 : 81);
                }
            }
            if (affordable && cat != null && cat.IsSingleRound && playerCoins >= 0 && playerCoins - effectiveCoinCost < Math.Clamp(gameLevel, 1, 5) * 30)
            {
                score -= 15;
            }

            string reason;
            if (!affordable) reason = $"硬币不足(需{effectiveCoinCost}币)";
            else if (isRoutePrioritySoul) reason = $"★目标「{plan!.ResolvedEndingNameZh}」必拿前置魂({effectiveCoinCost}币)";
            else if (isKeySoul) reason = "0币必拿(永久+1手牌上限+钥匙)";
            else if (isCursed)
            {
                if (plan is { IsActive: true, CursedDirective: CursedSoulDirective.CollectAllThree })
                {
                    reason = $"★目标「{plan.ResolvedEndingNameZh}」必拿诅咒魂(0币,当前{ownedCursedSoulCount}/3)";
                }
                else if (ownedCursedSoulCount >= 2)
                {
                    reason = plan is { IsActive: true, CursedDirective: CursedSoulDirective.AvoidThird }
                        ? $"🚫目标「{plan.ResolvedEndingNameZh}」红线拦截：严禁拿第3个诅咒魂"
                        : (hasOwnedKeys ? "⚠️第3个诅咒魂！集齐3个将劫持逃脱为极寒冰狱，冲通关请避开" : "⚠️第3个诅咒魂(集齐3个锁冰狱结局)");
                }
                else
                {
                    reason = $"0币白嫖永久强化(已有{ownedCursedSoulCount}/3诅咒魂，未满3个不锁冰狱)";
                }
            }
            else if (cat != null && !cat.IsSingleRound) reason = $"永久成长({effectiveCoinCost}币)";
            else reason = $"下轮单轮增益({effectiveCoinCost}币)";

            return new SearchRadarTarget(
                SpotId: spotId,
                SpotLabelZh: spotLabel,
                SoulKey: normalizedKey,
                SoulNameZh: soulName,
                Category: category,
                EffectiveCoinCost: effectiveCoinCost,
                EffectDescZh: effect,
                PriorityScore: Math.Clamp(score, 0, 100),
                IsCursed: isCursed,
                IsKeySoul: isKeySoul,
                RecommendReasonZh: reason,
                TargetKind: "soul",
                HasMemo: false
            );
        }

        /// <summary>
        /// Scores an unfound Black Rabbit (+50 free coins, zero search-count cost, optional clue memo)
        /// for the opt-in Search Radar. Ranks directly below free Key Souls (96) and above 50-coin souls.
        /// </summary>
        public static SearchRadarTarget ScoreRabbitRadarTarget(int spotId, bool hasMemo, bool isChallengeMode)
        {
            bool effectiveMemo = hasMemo && !isChallengeMode;
            string spotLabel = GameCatalog.FormatInteractSpotNameZh(spotId);
            return new SearchRadarTarget(
                SpotId: spotId,
                SpotLabelZh: spotLabel,
                SoulKey: effectiveMemo ? "rabbit_memo" : "rabbit_coin",
                SoulNameZh: effectiveMemo ? "黑兔(+50币+笔记)" : "黑兔(+50免费硬币)",
                Category: "rabbit",
                EffectiveCoinCost: 0,
                EffectDescZh: effectiveMemo
                    ? "零成本白捡+50硬币与线索笔记(不消耗灵魂探索次数)"
                    : "零成本白捡+50硬币(不消耗灵魂探索次数)",
                PriorityScore: effectiveMemo ? 98 : 97,
                IsCursed: false,
                IsKeySoul: false,
                RecommendReasonZh: effectiveMemo
                    ? "0耗白捡+50币+笔记(不占探索次数)"
                    : "0耗白捡+50免费硬币(不占探索次数)",
                TargetKind: "rabbit",
                HasMemo: effectiveMemo
            );
        }

        /// <summary>
        /// Builds compact, zero-spoiler exploration &amp; ending-guardrail advisories directly from verified
        /// SearchModeSubsystem + SaveGame runtime flags (never reveals unvisited soul or rabbit coordinates).
        /// </summary>
        public static IReadOnlyList<string> BuildExplorationAdvisoriesZh(
            BarExplorationSnapshot exp,
            int playerCoins,
            EndingRoutePlan? plan = null)
        {
            var notes = new List<string>(6);

            if (plan is { IsActive: true })
            {
                string prefix = plan.RouteBlocked ? "⚠️" : "★";
                notes.Add($"{prefix}结局路线[{plan.ResolvedEndingKey} {plan.ResolvedEndingNameZh}]：{plan.NextActionZh}");
            }

            // 1. Femme retreated to private back room (Spot 2 BackRoomDoor unlocked)
            if (exp.FamInRoom)
            {
                if (!exp.IsChallengeMode && exp.OneNightCount >= 2 && !exp.OneNightEndingAchieved)
                {
                    notes.Add($"⚠️高危预警：里屋门已开但已过夜{exp.OneNightCount}次，再进门将触发第3次过夜BAD END「为你沉醉」(收结局可进，冲通关请避开)");
                }
                else if (!exp.IsChallengeMode && !exp.LustSoulUnlocked)
                {
                    notes.Add("★关键主线：梵已退回员工里屋(后屋门已解锁)！首次进屋过夜可永久解锁「色欲之魂」(真结局必经前置)");
                }
                else if (!exp.IsChallengeMode)
                {
                    notes.Add($"里屋后屋门已解锁(已过夜{exp.OneNightCount}次)，可进屋查看资料/挂画");
                }
            }

            // 2. Triptych Painting instant-death chain (32 FamRoom -> 19 Toilet -> 31 Bar = END_060 Pandora's Box)
            if (!exp.IsChallengeMode && !exp.PandoraEndingAchieved && exp.SeenFamRoomPainting && exp.SeenToiletPainting && !exp.SeenBarPainting)
            {
                notes.Add("⚠️即死预警：已看过里屋+厕所2幅画，点开酒吧第3幅挂画会立刻触发BAD END「潘多拉魔盒」(冲通关请勿点，收结局再点)");
            }

            // 3. Key Items & True/Happy/Bad Ending door guidance (CS_EVENT_120_00 / 200 / 220 / 230)
            if (!exp.IsChallengeMode && exp.OwnedKeyItems.Count > 0)
            {
                bool hasSilver = exp.OwnedKeyItems.Any(k => k.Contains("SILVER", StringComparison.OrdinalIgnoreCase));
                bool hasGold = exp.OwnedKeyItems.Any(k => k.Contains("GOLD", StringComparison.OrdinalIgnoreCase));
                bool hasFragment = exp.OwnedKeyItems.Any(k => k.Contains("FRAGMENT", StringComparison.OrdinalIgnoreCase));

                if (hasSilver && hasGold && hasFragment)
                {
                    notes.Add("★三钥齐备(白银+黄金+女神碎片)：去吧台选「想封闭地狱」→「吞下现实的痛苦」可进Lv.4真结局/好结局终战");
                }
                else if (hasSilver && hasGold)
                {
                    if (exp.OwnedCursedSoulCount >= 3)
                    {
                        notes.Add("⚠️双钥匙+3诅咒魂：吧台选「想开门」将触发BAD END「极寒冰狱」；选「想封闭地狱」因缺女神碎片会进BAD END「心生地狱」");
                    }
                    else
                    {
                        notes.Add("双钥匙齐备(白银+黄金)：吧台选「想开门」进「重见繁星」；注意缺女神碎片时切勿选「想封闭地狱」(会进BAD END「心生地狱」)");
                    }
                }
            }

            // 4. Free Bar Drink ("陪我喝一杯": +1 alcohol to both sides next match, unlocks Lv.1 Check turn 1!)
            if (exp.IsWinSearch && !exp.BarDrinkUsed && !exp.FamInRoom)
            {
                notes.Add("免费增益未领：回桌前可在吧台选「陪我喝一杯」(0币不耗次数，下局开局双方+1°，首回合即可解锁查验Lv.1)");
            }

            // 5. Lose-search restroom stairs trip death warning (CS_Search_DoorToBar: 50% first time, 5% after achieved)
            if (!exp.IsWinSearch && !exp.IsChallengeMode && exp.TripDeathArmed)
            {
                int pct = exp.TripDeathEndingAchieved ? 5 : 50;
                notes.Add($"提醒：上局被灌超限，走厕所楼梯回酒吧有{pct}%概率踩空触发BAD END「甜心已死」");
            }

            // 6. 99-round Challenge mode coin skip tip
            if (exp.IsChallengeMode && exp.IsWinSearch && playerCoins >= 400)
            {
                notes.Add(playerCoins >= 800
                    ? "99轮挑战：硬币充足，吧台可选花400币跳+5轮或800币跳+10轮"
                    : "99轮挑战：硬币充足，吧台可选花400币跳+5轮");
            }

            return notes;
        }

        private List<ActionEvaluation> EvaluateCandidates(
            TableState state, List<SolverAction> actions, PosteriorAnalysis post, SearchContext ctx)
        {
            Seat actor = ctx.RootSeat;
            TacticalObjective objective = ctx.Budget.Objective;
            var options = actions.Select(action => (
                Action: action,
                Key: BuildRootSymmetryKey(action, state, post.CupPosteriors) ?? action.ActionId,
                Spent: IsActionSpendsOnly(state, actor, action, ctx.Rules, objective),
                Outcomes: ExpandAction(state, actor, action, ctx.Rules, actor))).ToArray();

            // On wide hands bank a complete short plan first. Horizon limits discretionary
            // actions; a committed pick sequence always continues to the end of this tray.
            int depth = ctx.Budget.MaxDepth;
            int activeCount = state.ForcedDrinksRemaining == 0 ? state.GetSeat(actor).SafeHandTricks.Count(t => !t.IsPassive) : 0;
            int[] horizons = depth > 3 && activeCount >= 5 ? new[] { 1, 2, 3, depth }
                : depth > 2 && activeCount >= 3 ? new[] { 1, 2, depth } : new[] { depth };
            List<ActionEvaluation>? complete = null;
            foreach (int horizon in horizons)
            {
                ctx.Horizon = horizon;
                var pass = new List<ActionEvaluation>(actions.Count);
                var cache = new Dictionary<string, (LineValue Line, double Bust, double Self, double Opp)>();
                foreach (var opt in options)
                {
                    if (!cache.TryGetValue(opt.Key, out var result))
                    {
                        result = EvaluateRootBranches(state, actor, opt.Outcomes, ctx);
                        cache.Add(opt.Key, result);
                    }
                    if (ctx.Truncated && complete != null) break;
                    pass.Add(Describe(opt.Action, result.Line, result.Bust, result.Self, result.Opp, opt.Spent));
                }
                if (!ctx.Truncated)
                {
                    complete = pass;
                    ctx.CompletedHorizon = horizon;
                    continue;
                }
                if (complete != null)
                {
                    ctx.Assumptions.Add("last_complete_depth_used");
                    ctx.Assumptions.Add($"completed_skill_depth:{ctx.CompletedHorizon}");
                    break;
                }
                // Discard the partial iteration. All candidates start at the same one-step
                // horizon even if the time budget cannot fit one balanced rollout.
                pass.Clear();
                foreach (var opt in options)
                {
                    var (line, bust, self, opp) = EvaluateRootBranches(state, actor, opt.Outcomes, ctx);
                    pass.Add(Describe(opt.Action, line, bust, self, opp, opt.Spent));
                }
                if (!ctx.Ct.IsCancellationRequested)
                {
                    var totals = new LineValue[pass.Count];
                    var batch = new LineValue[pass.Count];
                    int rounds = 0;
                    for (; rounds < 48; rounds++)
                    {
                        // Common random numbers: same stream for each candidate in a round.
                        int i = 0;
                        for (; i < options.Length; i++)
                        {
                            if (ctx.Ct.IsCancellationRequested || ctx.Sw.ElapsedMilliseconds >= ctx.Budget.MaxTimeMs) break;
                            var opt = options[i];
                            if (opt.Spent || opt.Outcomes.Count == 0 || pass[i].ImmediateBustProb >= 1)
                            {
                                batch[i] = pass[i].Line;
                                continue;
                            }
                            var rng = new Random(1337 + rounds);
                            var picked = SampleBranch(opt.Outcomes, rng);
                            batch[i] = SimulateHeuristicPlayout(picked.NextState, ctx, rng, maxPlies: 12);
                        }
                        if (i != options.Length) break;
                        for (int j = 0; j < totals.Length; j++) totals[j] = totals[j].Add(batch[j], 1);
                    }
                    if (rounds > 0)
                    {
                        ctx.Assumptions.Add("monte_carlo_fallback_used");
                        for (int i = 0; i < pass.Count; i++)
                        {
                            var ev = pass[i];
                            pass[i] = Describe(ev.Action, new LineValue().Add(totals[i], 1.0 / rounds),
                                ev.ImmediateBustProb, ev.ExpectedSelfDrunkDelta, ev.ExpectedOppDrunkDelta, ev.SpendsOnly);
                        }
                    }
                }
                complete = pass;
                break;
            }
            complete!.Sort((a, b) => CompareEvaluations(a, b, objective));
            return complete;

            ActionEvaluation Describe(SolverAction action, LineValue line, double bust, double self, double opp, bool spent)
            {
                var risk = ClassifyRisk(action, bust, line.Score, objective);
                string reason = BuildShortReasonZh(action, line.Score, bust, self, spent, state.IsReverseGlassSelect, objective);
                if (action.ActionId.StartsWith("trick:cool_off#", StringComparison.Ordinal) && line.CapLoss > 0)
                    reason += $"，预计永久上限损失{line.CapLoss:0.##}";
                return new ActionEvaluation(action, Math.Round(line.Score, 6), Math.Round(bust, 6),
                    Math.Round(self, 3), Math.Round(opp, 3), spent, risk, reason) { Line = line };
            }
        }

        private (LineValue Line, double ImmBustProb, double ExpSelfDelta, double ExpOppDelta) EvaluateRootBranches(
            TableState state,
            Seat actingSeat,
            IReadOnlyList<OutcomeBranch> branches,
            SearchContext ctx)
        {
            if (branches.Count == 0)
            {
                return (ctx.Value(state), 0.0, 0.0, 0.0);
            }

            SeatState beforeSelf = state.GetSeat(actingSeat);
            SeatState beforeOpp = state.GetSeat(actingSeat.Opponent());

            LineValue totalWin = default;
            double totalBust = 0.0;
            double totalSelfDelta = 0.0;
            double totalOppDelta = 0.0;

            foreach (OutcomeBranch br in branches)
            {
                SeatState afterSelf = br.NextState.GetSeat(actingSeat);
                SeatState afterOpp = br.NextState.GetSeat(actingSeat.Opponent());

                totalSelfDelta += br.Probability * (afterSelf.Drunk - beforeSelf.Drunk);
                totalOppDelta += br.Probability * (afterOpp.Drunk - beforeOpp.Drunk);

                bool selfBusted = br.NextState.IsBust(actingSeat);
                if (selfBusted)
                {
                    totalBust += br.Probability;
                }

                totalWin = totalWin.Add(Search(br.NextState, depth: 1, ctx), br.Probability);
            }

            return (totalWin, totalBust, totalSelfDelta, totalOppDelta);
        }

        private LineValue Search(TableState state, int depth, SearchContext ctx)
        {
            TacticalObjective objective = ctx.Budget.Objective;
            if (ctx.Truncated) return ctx.Value(state);
            // Check the clock in bounded batches, including on a cold CLR where JIT can
            // consume the entire first slice before a single search node is evaluated.
            if (ctx.Ct.IsCancellationRequested || ctx.NodesVisited >= ctx.Budget.MaxNodes || ctx.Budget.MaxTimeMs <= 0 ||
                (ctx.NodesVisited > 0 && (ctx.NodesVisited & 31) == 0 && ctx.Sw.ElapsedMilliseconds >= ctx.Budget.MaxTimeMs))
            {
                ctx.Truncated = true;
                return ctx.Value(state);
            }
            ctx.NodesVisited++;
            if (state.IsBust(Seat.Player) || state.IsBust(Seat.Femme) ||
                state.UnconsumedCupCount == 0 ||
                state.RemainingPool.Count == 0 ||
                (ctx.Rules.DiscardUnpickedCupsAfterBothAct && state.IsTrayComplete))
            {
                return ctx.Value(state);
            }

            Seat mover = state.CurrentActor;
            // A committed tray tail is independent of the skill horizon. Reuse its exact
            // expectation across iterations; discretionary positions include remaining depth.
            bool committed = ctx.Rules.DiscardUnpickedCupsAfterBothAct &&
                (state.ForcedDrinksRemaining > 0 || state.GetSeat(mover).SafeHandTricks.Count == 0) &&
                (state.HasActedThisTray(mover.Opponent()) || state.GetSeat(mover.Opponent()).SafeHandTricks.Count == 0);
            string key = BuildTranspositionKey(state, committed ? 0 : Math.Max(0, ctx.Horizon - depth));
            if (ctx.Memo.TryGetValue(key, out LineValue memoVal))
            {
                return memoVal;
            }

            bool isMax = mover == ctx.RootSeat;
            bool oppRandomized = !isMax && (ctx.Budget.Opponent == OpponentModel.UniformRandom || ctx.Budget.Opponent == OpponentModel.CanonicalScripted);
            List<SolverAction> actions = GenerateLegalActions(state, mover, ctx.Rules, ctx.Assumptions,
                pruneRedundantForSearch: isMax, objective: objective, allowTricks: depth < ctx.Horizon);
            if (actions.Count == 0)
            {
                LineValue leaf = ctx.Value(state);
                ctx.Memo[key] = leaf;
                return leaf;
            }

            if (oppRandomized)
            {
                ApplyScriptedCupFilter(state, actions, ctx);
            }
            else if (!isMax && actions.Count > 1 && state.Cups.Any(c =>
                (!c.Consumed || c.SlotIndex == state.PendingGlassSlot) &&
                c.GetKnownBaseProofFor(ctx.RootSeat, state.CupOrderEpoch).HasValue &&
                !c.GetKnownBaseProofFor(mover, state.CupOrderEpoch).HasValue))
            {
                // An optimizing opponent must choose from its own observations, too.
                // Rank on the visible board, then settle the chosen policy on the real board.
                var visible = state with
                {
                    Cups = state.Cups.Select(c => c with
                    {
                        PrivateKnowledge = c.SafePrivateKnowledge.Where(k => k.Observer == mover).ToArray(),
                        DrinkId = c.GetKnownBaseProofFor(mover, state.CupOrderEpoch).HasValue ? c.DrinkId : null
                    }).ToArray()
                };
                var chosen = new List<SolverAction>();
                double minimum = double.PositiveInfinity;
                foreach (var action in actions)
                {
                    double score = 0;
                    foreach (var br in ExpandAction(visible, mover, action, ctx.Rules, mover))
                    {
                        score += br.Probability * Search(br.NextState, depth + 1, ctx).Score;
                        if (ctx.Truncated) return ctx.Value(state);
                    }
                    if (score < minimum - 1e-6)
                    {
                        minimum = score;
                        chosen.Clear();
                    }
                    if (score <= minimum + 1e-6) chosen.Add(action);
                }
                actions = chosen;
                oppRandomized = true;
            }

            LineValue best = new(isMax ? double.NegativeInfinity : double.PositiveInfinity, 0, 0, 0, 0, 0);
            LineValue sumForRandom = default;
            foreach (SolverAction action in actions)
            {
                IReadOnlyList<OutcomeBranch> branches = ExpandAction(state, mover, action, ctx.Rules, ctx.RootSeat);
                LineValue expected = default;
                foreach (OutcomeBranch br in branches)
                {
                    expected = expected.Add(Search(br.NextState, depth + 1, ctx), br.Probability);
                    // Never average a prefix over the full set or cache an incomplete result.
                    if (ctx.Truncated) return ctx.Value(state);
                }

                if (oppRandomized)
                {
                    sumForRandom = sumForRandom.Add(expected, 1.0 / actions.Count);
                }
                else if (isMax)
                {
                    if (expected.Score > best.Score + 1e-6 ||
                        (Math.Abs(expected.Score - best.Score) <= 1e-6 && expected.CompareCost(best) < 0))
                        best = expected;
                }
                else
                {
                    if (expected.Score < best.Score) best = expected;
                    if (best.Score <= 0.000001) break;
                }
            }

            LineValue result = oppRandomized ? sumForRandom : best;
            ctx.Memo[key] = result;
            return result;
        }

        private void ApplyScriptedCupFilter(TableState state, List<SolverAction> actions, SearchContext ctx)
        {
            // CanonicalScripted matches Ghidra BCS_SelectGlass_144d9a9e0 + AvoidCenterBust_144d9b120:
            // Femme never reads EffectToDrink (+0x2E8) and picks uniformly among remaining cups, except when
            // all 3 cups are present and a publicly opened center glass (slot 1) would bust her on base rule ABV.
            if (ctx.Budget.Opponent == OpponentModel.CanonicalScripted && state.CurrentActor == Seat.Femme && actions.Count == 3)
            {
                CupSlot? centerCup = state.Cups.FirstOrDefault(c => !c.Consumed && c.SlotIndex == 1);
                int? centerKnownBase = centerCup?.GetKnownBaseProofFor(Seat.Femme, state.CupOrderEpoch);
                if (centerCup != null && centerKnownBase.HasValue)
                {
                    int ruleMult = _registry.ResolveProofMultiplier(state);
                    int centerBaseEff = TableMath.ComputeEffectiveProof(centerKnownBase.Value, ruleMult, cupMultiplier: 1, centerCup.CupProofOffset, ctx.Rules.AllowNegativeCupDelta);
                    TableMath.ApplyDrinkDelta(state.Femme, centerBaseEff, state.HasActiveFemmeRule("demons_decree"), state.HasActiveFemmeRule("last_call"), state.OverkillMargin, state.LethalCondition, out bool centerBusts, out _);
                    if (centerBusts)
                    {
                        if (actions.Any(a => a.TargetCupIndex != 1)) actions.RemoveAll(a => a.TargetCupIndex == 1);
                    }
                }
            }
        }

        private LineValue SimulateHeuristicPlayout(TableState state, SearchContext ctx, Random rng, int maxPlies)
        {
            Seat rootSeat = ctx.RootSeat;
            RuleConfig rules = ctx.Rules;
            TacticalObjective objective = ctx.Budget.Objective;
            TableState cur = state;
            var scratchAssumptions = new HashSet<string>(StringComparer.Ordinal);
            for (int ply = 0; ply < maxPlies; ply++)
            {
                if (cur.IsBust(Seat.Player) || cur.IsBust(Seat.Femme) || cur.UnconsumedCupCount == 0 ||
                    cur.RemainingPool.Count == 0 ||
                    (rules.DiscardUnpickedCupsAfterBothAct && cur.IsTrayComplete))
                {
                    return ctx.Value(cur);
                }

                bool randomized = cur.CurrentActor != rootSeat && ctx.Budget.Opponent is OpponentModel.CanonicalScripted or OpponentModel.UniformRandom;
                List<SolverAction> actions = GenerateLegalActions(cur, cur.CurrentActor, rules, scratchAssumptions,
                    pruneRedundantForSearch: !randomized, objective: objective, allowTricks: ply + 1 < ctx.Horizon);
                if (actions.Count == 0) return ctx.Value(cur);
                if (randomized)
                {
                    ApplyScriptedCupFilter(cur, actions, ctx);
                    var options = ExpandAction(cur, cur.CurrentActor, actions[rng.Next(actions.Count)], rules, rootSeat);
                    if (options.Count == 0) return ctx.Value(cur);
                    cur = SampleBranch(options, rng).NextState;
                    continue;
                }

                // Fast greedy-with-jitter rollout policy
                actions.Sort((a, b) => string.CompareOrdinal(a.ActionId, b.ActionId));
                SolverAction chosen = actions[0];
                double bestScore = double.NegativeInfinity;
                int mult = _registry.ResolveProofMultiplier(cur);
                PosteriorAnalysis post = PosteriorCalculator.Compute(cur, cur.CurrentActor, mult, rules);

                foreach (SolverAction act in actions)
                {
                    double score = rng.NextDouble() * 0.05;
                    if (act.Kind == ActionKind.UseTrick)
                    {
                        if (objective == TacticalObjective.SelfDestructCoolOff && act.ActionId.StartsWith("trick:cool_off#", StringComparison.Ordinal))
                        {
                            score += 1.5;
                        }
                        else if (objective == TacticalObjective.WinWithPukeyKiss && act.ActionId.StartsWith("trick:pukey_kiss#", StringComparison.Ordinal))
                        {
                            score += 1.3;
                        }
                        else if (objective == TacticalObjective.WinOverkill && cur.CurrentActor == rootSeat)
                        {
                            SeatState rs = cur.GetSeat(rootSeat);
                            bool safeForBurst = rs.Cap <= 0 || (rs.Cap - rs.Drunk) >= 10;
                            if (safeForBurst && act.ActionId.StartsWith("trick:demons_blessing#", StringComparison.Ordinal)) score += 0.90;
                            else if (safeForBurst && act.ActionId.StartsWith("trick:pukey_kiss#", StringComparison.Ordinal)) score += 0.85;
                            else if (safeForBurst && act.ActionId.StartsWith("trick:bell_of_confusion#", StringComparison.Ordinal)) score += 0.80;
                            else if (safeForBurst && act.ActionId.StartsWith("trick:double_fist#", StringComparison.Ordinal)) score += 0.70;
                            else if (safeForBurst && act.ActionId.StartsWith("trick:heaven_or_hell#", StringComparison.Ordinal)) score += 0.60;
                            else score += (act.ActionId.StartsWith("trick:inspect", StringComparison.Ordinal) || act.ActionId.StartsWith("trick:check", StringComparison.Ordinal)) ? 0.5 : 0.35;
                        }
                        else
                        {
                            score += (act.ActionId.StartsWith("trick:inspect", StringComparison.Ordinal) || act.ActionId.StartsWith("trick:check", StringComparison.Ordinal)) ? 0.5 : 0.35;
                        }
                    }
                    else if (act.Kind == ActionKind.DrinkCup && act.TargetCupIndex.HasValue)
                    {
                        if (objective == TacticalObjective.WinWithPukeyKiss && cur.CurrentActor == Seat.Player)
                        {
                            // Score the actual joint drink (including redirects) rather than choosing
                            // randomly between safe water and a safe glass that reaches the gate.
                            score = 0;
                            foreach (var br in ExpandAction(cur, Seat.Player, act, rules, rootSeat))
                                score += br.Probability * ctx.Value(br.NextState).Score;
                        }
                        else
                        {
                            CupPosterior? cp = post.CupPosteriors.FirstOrDefault(p => p.SlotIndex == act.TargetCupIndex.Value);
                            double bust = cp != null ? (act.TargetSeat == cur.CurrentActor ? cp.BustProbIfSelfDrinks : (1.0 - cp.BustProbIfOppDrinks)) : 0.5;
                            score += (objective == TacticalObjective.LoseHeavyBust && cur.CurrentActor == rootSeat)
                                ? bust + (cp?.ExpectedEffectiveProof ?? 0.0) * 0.04
                                : 1.0 - bust;
                        }
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        chosen = act;
                    }
                }

                IReadOnlyList<OutcomeBranch> branches = ExpandAction(cur, cur.CurrentActor, chosen, rules, rootSeat);
                if (branches.Count == 0) return ctx.Value(cur);
                cur = SampleBranch(branches, rng).NextState;
            }
            return ctx.Value(cur);
        }

        private static OutcomeBranch SampleBranch(IReadOnlyList<OutcomeBranch> branches, Random rng)
        {
            if (branches.Count == 1) return branches[0];
            double roll = rng.NextDouble();
            double acc = 0.0;
            for (int i = 0; i < branches.Count; i++)
            {
                acc += branches[i].Probability;
                if (roll <= acc) return branches[i];
            }
            return branches[branches.Count - 1];
        }

        private List<SolverAction> GenerateLegalActions(
            TableState state,
            Seat actor,
            RuleConfig rules,
            HashSet<string> assumptions,
            bool pruneRedundantForSearch = false,
            TacticalObjective objective = TacticalObjective.WinNormal,
            bool allowTricks = true)
        {
            var actions = new List<SolverAction>();
            if (state.Phase != TurnPhase.TrickAndDrink) return actions;

            // 1. Trick actions
            SeatState seat = state.GetSeat(actor);
            var hand = allowTricks && state.ForcedDrinksRemaining == 0 ? seat.SafeHandTricks : Array.Empty<TrickCardInstance>();
            HashSet<TrickCardInstance>? seenCards = pruneRedundantForSearch && hand.Count > 1 ? new() : null;
            foreach (TrickCardInstance card in hand)
            {
                if (card.IsPassive || card.UsesLeft <= 0 || card.IsSealed) continue;
                if (seenCards != null && !seenCards.Add(card with { InstanceId = "", DataAssetPtr = 0 })) continue;
                if (string.Equals(card.RuleId, "random_rerolled", StringComparison.OrdinalIgnoreCase)) continue;
                ITrickRule rule = _registry.ResolveTrick(card.RuleId, out bool isFallback);
                if (isFallback)
                {
                    assumptions.Add($"unmodeled_trick:{card.RuleId}");
                }

                if (rule.TargetKind == TargetKind.None || rule.TargetKind == TargetKind.SelfSeat || rule.TargetKind == TargetKind.OpponentSeat)
                {
                    if (rule.CanExecute(state, actor, card, null, rules))
                    {
                        bool allowCoolOffUnderSelfDestruct = objective == TacticalObjective.SelfDestructCoolOff &&
                            string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase);
                        if (pruneRedundantForSearch && !allowCoolOffUnderSelfDestruct && rule.IsSpendsOnly(state, actor, card, null, rules)) continue;
                        actions.Add(new SolverAction(
                            ActionId: $"trick:{card.RuleId}#{card.InstanceId}",
                            Kind: ActionKind.UseTrick,
                            LabelZh: $"发动{card.DisplayNameZh}",
                            TrickInstanceId: card.InstanceId
                        ));
                    }
                }
                else
                {
                    var seenTargets = new HashSet<CupKey>();
                    foreach (CupSlot cup in state.Cups)
                    {
                        if (cup.Consumed) continue;
                        if (!rule.CanExecute(state, actor, card, cup.SlotIndex, rules)) continue;
                        if ((pruneRedundantForSearch || rule is HeavenOrHellTrickRule) &&
                            rule.IsSpendsOnly(state, actor, card, cup.SlotIndex, rules)) continue;
                        if (pruneRedundantForSearch && !seenTargets.Add(CupKey.For(cup, state))) continue;

                        actions.Add(new SolverAction(
                            ActionId: $"trick:{card.RuleId}#{card.InstanceId}@cup_{cup.SlotIndex}",
                            Kind: ActionKind.UseTrick,
                            LabelZh: $"发动{card.DisplayNameZh}→{cup.SlotIndex}号杯",
                            TargetCupIndex: cup.SlotIndex,
                            TrickInstanceId: card.InstanceId,
                            Coin: rule is HeavenOrHellTrickRule ? HeavenOrHellTrickRule.Intent(state, actor, rules) : null
                        ));
                    }
                }
            }

            // 2. Drink cup actions
            HashSet<CupKey>? seenCups = pruneRedundantForSearch ? new() : null;
            foreach (CupSlot cup in state.Cups)
            {
                if (cup.Consumed) continue;
                if (seenCups != null && !seenCups.Add(CupKey.For(cup, state))) continue;

                if (rules.AllowSelfTargetChoice)
                {
                    actions.Add(new SolverAction(
                        ActionId: $"drink_self:cup_{cup.SlotIndex}",
                        Kind: ActionKind.DrinkCup,
                        LabelZh: $"自己喝{cup.SlotIndex}号杯",
                        TargetCupIndex: cup.SlotIndex,
                        TargetSeat: actor
                    ));
                    actions.Add(new SolverAction(
                        ActionId: $"drink_opp:cup_{cup.SlotIndex}",
                        Kind: ActionKind.DrinkCup,
                        LabelZh: $"让对方喝{cup.SlotIndex}号杯",
                        TargetCupIndex: cup.SlotIndex,
                        TargetSeat: actor.Opponent()
                    ));
                }
                else
                {
                    actions.Add(new SolverAction(
                        ActionId: $"drink:cup_{cup.SlotIndex}",
                        Kind: ActionKind.DrinkCup,
                        LabelZh: $"喝{cup.SlotIndex}号杯",
                        TargetCupIndex: cup.SlotIndex,
                        TargetSeat: actor
                    ));
                }
            }

            return actions;
        }

        private IReadOnlyList<OutcomeBranch> ExpandAction(TableState state, Seat actor, SolverAction action, RuleConfig rules, Seat observer)
        {
            if (action.Kind == ActionKind.UseTrick)
            {
                TrickCardInstance? card = state.GetSeat(actor).SafeHandTricks
                    .FirstOrDefault(t => string.Equals(t.InstanceId, action.TrickInstanceId, StringComparison.Ordinal));
                if (card == null) return Array.Empty<OutcomeBranch>();

                ITrickRule rule = _registry.ResolveTrick(card.RuleId, out _);
                return rule.ExpandOutcomes(state, actor, card, action.TargetCupIndex, rules);
            }

            if (action.Kind == ActionKind.DrinkCup && action.TargetCupIndex.HasValue)
            {
                return ExpandDrinkCup(state, actor, action.TargetCupIndex.Value, action.TargetSeat ?? actor, rules, observer);
            }

            return Array.Empty<OutcomeBranch>();
        }

        private IReadOnlyList<OutcomeBranch> ExpandDrinkCup(
            TableState state,
            Seat actor,
            int cupIndex,
            Seat drinker,
            RuleConfig rules,
            Seat observer)
        {
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == cupIndex);
            if (cup == null || cup.Consumed) return Array.Empty<OutcomeBranch>();

            if (state.ForcedDrinksRemaining > 1 && state.UnconsumedCupCount > 1)
            {
                // Picking the first glass neither reveals a hidden value nor checks bust.
                var pending = state with
                {
                    PendingGlassSlot = cupIndex,
                    ForcedDrinksRemaining = 1,
                    Cups = state.Cups.Select(c => c.SlotIndex == cupIndex ? c with { Consumed = true } : c).ToArray()
                };
                return new[] { new OutcomeBranch(1, pending, $"已选{cupIndex}号杯，待合并结算") };
            }

            // The mover chooses from its own knowledge; settlement is conditioned on the
            // observer's evidence, which must not disappear when control changes seats.
            int mult = _registry.ResolveProofMultiplier(state);
            var branches = new List<OutcomeBranch>();
            foreach (var draw in PosteriorCalculator.SettlementDraws(state, observer, cup, mult, rules))
            {
                int baseProof = draw.BaseProof;
                int eff = draw.Proof;
                int count = draw.FirstBase.HasValue ? 2 : 1;
                int strongest = count == 2 ? Math.Max(draw.FirstProof, eff) : eff;

                Seat actualDrinker = state.IsReverseGlassSelect ? drinker.Opponent() : drinker;
                SeatState targetSeat = state.GetSeat(actualDrinker);
                bool demonsDecree = state.HasActiveFemmeRule("demons_decree");
                bool lastCall = state.HasActiveFemmeRule("last_call");
                bool invert = demonsDecree && actualDrinker == Seat.Femme;
                int pendingDelta = TableMath.PerGlassDelta(targetSeat, draw.FirstProof, invert);
                int combined = pendingDelta + TableMath.PerGlassDelta(targetSeat, eff, invert);

                TableState nextState;
                string note;
                if (targetSeat.RedirectGainToOpponentThisTurn)
                {
                    // GiveDeltaAlcohol consumes the drinker's delta, including water. The recipient
                    // receives a result, not another glass subject to Demon's Decree or liver.
                    int transferredGain = Math.Max(0, combined);
                    SeatState opp = state.GetSeat(actualDrinker.Opponent());
                    int oppNextDrunk = transferredGain > 0
                        ? TableMath.ApplyDrinkDelta(
                            opp,
                            effectiveProof: 0,
                            invertForDemonsDecree: false,
                            lastCallActive: lastCall,
                            overkillMargin: state.OverkillMargin,
                            lethal: state.LethalCondition,
                            out _,
                            out _,
                            pendingDelta: transferredGain)
                        : opp.Drunk;
                    nextState = state
                        .WithSeat(targetSeat with { RedirectGainToOpponentThisTurn = false, HalvePositiveGainThisTurn = false, GlassesDrunkThisMatch = targetSeat.GlassesDrunkThisMatch + count })
                        .WithSeat(opp with { Drunk = oppNextDrunk }) with
                        {
                            PukeyKissUsedThisRound = state.PukeyKissUsedThisRound || actualDrinker == Seat.Player
                        };
                    note = $"喝{cupIndex}号杯(呕吐之吻转嫁+{transferredGain}度给对手)";
                }
                else
                {
                    int nextDrunk = TableMath.ApplyDrinkDelta(
                        targetSeat,
                        eff,
                        invertForDemonsDecree: invert,
                        lastCallActive: lastCall,
                        overkillMargin: state.OverkillMargin,
                        lethal: state.LethalCondition,
                        out _,
                        out bool lastCallReset,
                        pendingDelta);

                    SeatState updatedTarget = targetSeat with
                    {
                        Drunk = nextDrunk,
                        RedirectGainToOpponentThisTurn = false,
                        HalvePositiveGainThisTurn = false,
                        GlassesDrunkThisMatch = targetSeat.GlassesDrunkThisMatch + count
                    };
                    nextState = state.WithSeat(updatedTarget);
                    note = state.IsReverseGlassSelect
                        ? $"选{cupIndex}号杯(互换给{(actualDrinker == Seat.Femme ? "梵" : "玩家")}喝,{eff:+#;-#;0}度)"
                        : lastCallReset
                            ? $"喝{cupIndex}号杯({eff:+#;-#;0}度,终杯宣告未超醉回弹至{nextDrunk})"
                            : $"喝{cupIndex}号杯({eff:+#;-#;0}度)";
                }

                if (rules.Objective == TacticalObjective.WinWithPukeyKiss && actualDrinker == Seat.Player &&
                    !nextState.PukeyKissUsedThisRound &&
                    state.Cups.Any(c => (c.SlotIndex == cupIndex || c.SlotIndex == state.PendingGlassSlot) &&
                        c.DrinkId == 70 && c.GetKnownBaseProofFor(Seat.Player, state.CupOrderEpoch).HasValue))
                {
                    nextState = nextState with { AsmorettoDrawPending = true };
                }

                List<BottleSpec> nextPool = PosteriorCalculator.RemoveOneBottleByBaseProof(state.RemainingPool, baseProof);
                if (draw.FirstBase is int first) nextPool = PosteriorCalculator.RemoveOneBottleByBaseProof(nextPool, first);
                List<CupSlot> nextCups = state.Cups
                    .Select(c => c.SlotIndex == cupIndex
                        ? c with { Consumed = true, PublicKnownBaseProof = baseProof }
                        : c.SlotIndex == state.PendingGlassSlot ? c with { PublicKnownBaseProof = draw.FirstBase }
                        : c)
                    .ToList();

                int handoffForced = (state.PendingOpponentForcedDrinks > 0 && nextCups.Any(c => !c.Consumed) && nextPool.Count > 0)
                    ? state.PendingOpponentForcedDrinks
                    : 0;
                int nextGauge = actualDrinker == Seat.Femme
                    ? (state.HasActiveFemmeRule("triple")
                        ? state.FamRuleGaugeMax
                        : state.FamRuleGauge + count * (state.HasActiveFemmeRule("double") ? 2 : 1))
                    : state.FamRuleGauge;

                int? nextPlayerMaxProof = actualDrinker == Seat.Player
                    ? (state.PlayerTrayMaxProof.HasValue ? Math.Max(state.PlayerTrayMaxProof.Value, strongest) : strongest)
                    : state.PlayerTrayMaxProof;
                int? nextFemmeMaxProof = actualDrinker == Seat.Femme
                    ? (state.FemmeTrayMaxProof.HasValue ? Math.Max(state.FemmeTrayMaxProof.Value, strongest) : strongest)
                    : state.FemmeTrayMaxProof;

                nextState = nextState.WithSeatActedThisTray(actor) with
                {
                    RemainingPool = nextPool,
                    Cups = nextCups,
                    CurrentActor = actor.Opponent(),
                    TurnIndex = state.TurnIndex + 1,
                    TricksUsedThisTurn = 0,
                    ForcedDrinksRemaining = handoffForced,
                    PendingOpponentForcedDrinks = 0,
                    PendingGlassSlot = null,
                    FamRuleGauge = nextGauge,
                    PlayerTrayMaxProof = nextPlayerMaxProof,
                    FemmeTrayMaxProof = nextFemmeMaxProof
                };

                // Femme's Blessing (DA_FamSkillItem_0017 / SYS_01RUL_17_01):
                // Unless Player drank alcohol strictly stronger than Femme's on this tray, Player's Max Intoxication drops by 10!
                if (nextState.IsTrayComplete &&
                    state.HasActiveFemmeRule("femmes_blessing") &&
                    !nextState.IsBust(Seat.Femme) &&
                    !nextState.IsBust(Seat.Player))
                {
                    bool playerDrankStronger = nextPlayerMaxProof.HasValue &&
                        (!nextFemmeMaxProof.HasValue || nextPlayerMaxProof.Value > nextFemmeMaxProof.Value);
                    if (!playerDrankStronger)
                    {
                        int penalizedCap = Math.Max(1, nextState.Player.Cap - 10);
                        var cap = nextState.Player.Capacity ?? new AlcoholCapacity(nextState.Player.Cap);
                        nextState = nextState.WithSeat(nextState.Player with
                        {
                            Cap = penalizedCap, Capacity = cap with { MatchPenalty = cap.MatchPenalty + 10 }
                        });
                        note += $"(触发梵的祝福,上限-10至{penalizedCap})";
                    }
                }

                branches.Add(new OutcomeBranch(draw.Probability, nextState, note));
            }

            return branches;
        }

        private bool IsActionSpendsOnly(TableState state, Seat actor, SolverAction action, RuleConfig rules, TacticalObjective objective = TacticalObjective.WinNormal)
        {
            if (action.Kind != ActionKind.UseTrick) return false;
            TrickCardInstance? card = state.GetSeat(actor).SafeHandTricks
                .FirstOrDefault(t => string.Equals(t.InstanceId, action.TrickInstanceId, StringComparison.Ordinal));
            if (card == null) return true;
            if (objective == TacticalObjective.SelfDestructCoolOff &&
                string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            ITrickRule rule = _registry.ResolveTrick(card.RuleId, out _);
            return rule.IsSpendsOnly(state, actor, card, action.TargetCupIndex, rules);
        }

        private static bool TryEvaluateTerminal(TableState state, Seat rootSeat, TacticalObjective objective, out double value)
        {
            bool selfBust = state.IsBust(rootSeat);
            bool oppBust = state.IsBust(rootSeat.Opponent());
            if (!selfBust && !oppBust)
            {
                value = 0.0;
                return false;
            }

            SeatState self = state.GetSeat(rootSeat);
            switch (objective)
            {
                case TacticalObjective.WinOverkill:
                    if (selfBust) { value = 0.0; return true; }
                    // Win-First Safety + Overkill-Preferred hierarchy:
                    //   Overkill win (1.00) > Safe Overkill Setup (up to 0.935) > Guaranteed Ordinary Win (0.88) > Risky/Waiting (<= 0.84) > Bust (0.00).
                    // Keeping ordinary win at 0.88 ensures a guaranteed win strictly beats any Overkill gamble with >12% bust risk!
                    bool isOverkill = rootSeat == Seat.Player
                        ? state.IsFemmeOverkill()
                        : state.Player.Drunk >= state.Player.Cap + Math.Max(1, state.OverkillMargin);
                    value = isOverkill ? 1.0 : 0.88;
                    return true;

                case TacticalObjective.WinWithPukeyKiss:
                    if (selfBust) { value = 0.0; return true; }
                    value = state.PukeyKissUsedThisRound ? 1.0 : 0.76;
                    return true;

                case TacticalObjective.LoseHeavyBust:
                    if (selfBust)
                    {
                        if (self.Cap <= 0) { value = 0.15; return true; }
                        int margin = Math.Max(1, state.OverkillMargin);
                        // Heavy bust (+0x66B TripDeath armed) = 1.0; regular bust = 0.82
                        value = self.Drunk >= self.Cap + margin ? 1.0 : 0.82;
                        return true;
                    }
                    value = 0.0;
                    return true;

                case TacticalObjective.SelfDestructCoolOff:
                    if (self.Cap <= 0) { value = 1.0; return true; }
                    value = 0.0;
                    return true;

                default:
                    if (selfBust) { value = 0.0; return true; }
                    value = 1.0;
                    return true;
            }
        }

        /// <summary>
        /// Non-linear leaf heuristic incorporating both safety margin (Cap - Drunk),
        /// the game's core "drunker unlocks stronger tricks" mechanic, and the active TacticalObjective.
        /// </summary>
        private static double EvaluateLeaf(TableState state, Seat rootSeat, TacticalObjective objective = TacticalObjective.WinNormal,
            SeatState? initial = null)
        {
            if (TryEvaluateTerminal(state, rootSeat, objective, out double termVal))
            {
                return termVal;
            }

            SeatState self = state.GetSeat(rootSeat);
            SeatState opp = state.GetSeat(rootSeat.Opponent());

            int selfEffCap = (self.Seat == Seat.Femme && state.HasActiveFemmeRule("last_call"))
                ? self.Cap + Math.Max(1, state.OverkillMargin)
                : self.Cap;
            int oppEffCap = (opp.Seat == Seat.Femme && state.HasActiveFemmeRule("last_call"))
                ? opp.Cap + Math.Max(1, state.OverkillMargin)
                : opp.Cap;
            int selfEffMargin = selfEffCap - self.Drunk;
            int oppEffMargin = oppEffCap - opp.Drunk;

            double selfMarginRatio = selfEffCap > 0 ? (double)selfEffMargin / selfEffCap : 0.0;
            double oppMarginRatio = oppEffCap > 0 ? (double)oppEffMargin / oppEffCap : 0.0;

            // Concave safety curve: losing 1-2° at 1/20 is mild, whereas losing 1-2° near Cap is critical!
            double selfSafety = 0.55 * selfMarginRatio + 0.45 * Math.Sqrt(Math.Max(0.0, selfMarginRatio));
            double oppSafety = 0.55 * oppMarginRatio + 0.45 * Math.Sqrt(Math.Max(0.0, oppMarginRatio));

            if (objective == TacticalObjective.LoseHeavyBust)
            {
                double selfDrunkRatio = selfEffCap > 0 ? Math.Clamp((double)self.Drunk / selfEffCap, 0.0, 1.0) : 1.0;
                double rawLose =
                    3.0 * selfDrunkRatio -
                    1.6 * selfSafety +
                    1.4 * oppSafety -
                    0.35 * self.EffectiveLiverReduction +
                    0.30 * self.EffectiveBadBuzzAddition;
                double sigLose = 1.0 / (1.0 + Math.Exp(-(rawLose - 0.6)));
                return Math.Clamp(0.04 + sigLose * 0.74, 0.04, 0.78);
            }

            if (objective == TacticalObjective.SelfDestructCoolOff)
            {
                double capProgress = Math.Clamp((24.0 - self.Cap) / 24.0, 0.0, 1.0);
                bool hasCoolOff = self.SafeHandTricks.Any(t => string.Equals(t.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase) && t.UsesLeft > 0 && !t.IsSealed);
                bool coolOffReady = hasCoolOff && self.Drunk >= 2;
                double rawCool =
                    4.2 * capProgress +
                    1.2 * selfSafety +
                    0.9 * oppSafety +
                    (coolOffReady ? 0.55 : (hasCoolOff ? 0.20 : 0.0));
                double sigCool = 1.0 / (1.0 + Math.Exp(-(rawCool - 1.8)));
                return Math.Clamp(0.03 + sigCool * 0.89, 0.03, 0.92);
            }

            int reqAdd = state.EffectiveRequiredAlcoholAddition;
            double selfUnlock = ComputeTrickUnlockScore(state, self, selfMarginRatio, reqAdd);
            double oppUnlock = ComputeTrickUnlockScore(state, opp, oppMarginRatio, reqAdd);

            // Bellman pocket-state evaluation for unspent Cool Off cards in hand:
            // Eliminates the Margin/Cap shrinking-denominator paradox (e.g. 7/27 -> 0/24 inflating Margin/Cap to 1.00)
            // without disturbing calibrated baseline win probabilities on non-Cool-Off states.
            (double selfEffSafety, double selfBankedMargin, double selfCoolOffOpt) =
                EvaluateEffectiveSafetyWithBankedCoolOff(state, self, selfEffCap, selfEffMargin, selfSafety, reqAdd);
            (double oppEffSafety, double oppBankedMargin, double oppCoolOffOpt) =
                EvaluateEffectiveSafetyWithBankedCoolOff(state, opp, oppEffCap, oppEffMargin, oppSafety, reqAdd);

            double coinDiff = (self.Coins >= 0 && opp.Coins >= 0)
                ? Math.Clamp((self.Coins - opp.Coins) / 400.0, -0.35, 0.35)
                : 0.0;

            // 2-turn passive carryover (Demon's Liver reduces positive drink delta on upcoming tray; Bad Buzz worsens it)
            double selfPassive = Math.Clamp(self.EffectiveLiverReduction * 0.14 - self.EffectiveBadBuzzAddition * 0.14, -0.75, 0.75);
            double oppPassive = Math.Clamp(opp.EffectiveLiverReduction * 0.14 - opp.EffectiveBadBuzzAddition * 0.14, -0.75, 0.75);

            double rawAdvantage =
                2.8 * (selfEffSafety - oppEffSafety) +
                0.20 * (selfBankedMargin - oppBankedMargin) / Math.Max(4.0, (selfEffCap + oppEffCap) * 0.15) +
                (selfCoolOffOpt - oppCoolOffOpt) +
                0.85 * (selfUnlock - oppUnlock) +
                (selfPassive - oppPassive) +
                0.25 * coinDiff;

            if (objective == TacticalObjective.WinOverkill)
            {
                double oppDrunkRatio = oppEffCap > 0 ? Math.Clamp((double)opp.Drunk / oppEffCap, 0.0, 1.0) : 0.0;
                double burstWeight = 0.0;
                foreach (TrickCardInstance t in self.SafeHandTricks)
                {
                    if (t.IsPassive || t.IsSealed || t.UsesLeft <= 0) continue;
                    burstWeight += t.RuleId.ToLowerInvariant() switch
                    {
                        "demons_blessing" => 0.85,
                        "pukey_kiss" => 0.80,
                        "bell_of_confusion" => 0.75,
                        "double_fist" => 0.65,
                        "heaven_or_hell" => 0.55,
                        "breakthrough" => 0.30,
                        _ => 0.0
                    };
                }
                int activeMult = RulePluginRegistry.ResolveEffectiveMultiplier(state);
                if (activeMult >= 2)
                {
                    burstWeight += 0.55;
                }

                bool hasBurstTools = burstWeight >= 0.45;
                rawAdvantage += 0.40 * oppDrunkRatio + (hasBurstTools ? 0.28 : 0.0);
                double sigOk = 1.0 / (1.0 + Math.Exp(-rawAdvantage));
                double baseLeaf = Math.Clamp(0.02 + sigOk * 0.82, 0.02, 0.84);

                // Win-First Safety Window for Safe Multi-Turn Overkill Setup:
                // - When Player is near-bust (e.g. 29/30, selfEffMargin <= 9 or selfEffSafety < 0.48), safetyGate == 0 ->
                //   leaf stays strictly <= 0.84 (< 0.88 ordinary win), so solver NEVER delays or gambles a guaranteed win!
                // - Under Demon's Decree (inverts Femme alcohol), Overkill (+10 overflow) is blocked -> disable setup delay!
                // - ONLY when Player has a commanding safety cushion (margin >= 10, safety >= 0.48) AND Femme is primed near Cap
                //   (oppEffMargin <= 14) AND Player holds burst tools (or huge 16+ safety cushion with Femme <= 3 from Cap),
                //   allow leaf to reach up to 0.935 (> 0.88 bare-bust, < 1.00 true Overkill) so solver sets up Overkill safely!
                if (!state.HasActiveFemmeRule("demons_decree") && oppEffMargin > 0 && oppEffMargin <= 14)
                {
                    double safetyGate =
                        Math.Clamp((selfEffMargin - 9.0) / 8.0, 0.0, 1.0) *
                        Math.Clamp((selfEffSafety - 0.45) / 0.25, 0.0, 1.0);
                    if (safetyGate > 0.05)
                    {
                        double primeScore = Math.Clamp((14.0 - oppEffMargin) / 12.0, 0.0, 1.0);
                        double effectiveBurst = Math.Clamp(burstWeight, 0.0, 1.0);
                        if (effectiveBurst < 0.50 && selfEffMargin >= 16 && oppEffMargin <= 3)
                        {
                            // Overwhelming safety cushion right before Femme's threshold: worth 1 safe tray to draw a heavy/burst finisher
                            effectiveBurst = 0.55;
                        }
                        double setupGate = safetyGate * primeScore * effectiveBurst;
                        if (setupGate > 0.05)
                        {
                            // Smoothly rises from 0.860 up to 0.935 (> 0.88 ordinary win, strictly < 1.00 true Overkill).
                            // Monotonically increases as Femme gets closer to Cap (primeScore -> 1.0) and vanishes as Player safety drops!
                            double setupTarget = 0.860 + 0.075 * setupGate;
                            return Math.Max(baseLeaf, setupTarget);
                        }
                    }
                }
                return baseLeaf;
            }

            if (objective == TacticalObjective.WinWithPukeyKiss)
            {
                // The search stops at the tray boundary. Reward progress in distinct bands:
                // post-apply > pending at cutoff > activation range > safe progress > ordinary win.
                // Each chance branch pays for its own bust before entering any band.
                double position = 1.0 / (1.0 + Math.Exp(-rawAdvantage));
                if (state.PukeyKissUsedThisRound) return 0.91 + 0.08 * position;
                if (self.RedirectGainToOpponentThisTurn && !state.IsTrayComplete) return 0.88 + 0.02 * position;
                if (PukeyKissTrickRule.ReachableGate(state) is int gate)
                {
                    // Do not earn the precision bonus by permanently lowering the gate with Cool Off.
                    bool spentCap = initial != null && (self.Capacity?.PersistentDelta ?? 0) < (initial.Capacity?.PersistentDelta ?? 0);
                    if (self.Drunk >= gate)
                    {
                        // Keep a card if spending it only nudges the positional estimate within the same band.
                        int spentCards = initial == null ? 0 : Math.Max(0, self.PlannedTricks - initial.PlannedTricks);
                        return 0.81 + (spentCap ? 0 : 0.03 / (1 + self.Drunk - gate)) + 0.03 * position - 0.001 * spentCards;
                    }
                    if (initial != null && !spentCap && self.Drunk > initial.Drunk)
                        return 0.76 + 0.04 * self.Drunk / gate + 0.005 * position;
                    return 0.56 + 0.16 * self.Drunk / gate + 0.03 * position;
                }
                if (state.AsmorettoDrawPending && !self.SafeHandTricks.Any(PukeyKissTrickRule.IsHeld))
                    return 0.68 + 0.06 * position;
                return 0.02 + 0.62 * position;
            }

            // Logistic squash into (0.02, 0.98) so exact terminal wins (1.0) always strictly dominate heuristics
            double sig = 1.0 / (1.0 + Math.Exp(-rawAdvantage));
            return Math.Clamp(sig, 0.02, 0.98);
        }

        /// <summary>
        /// Computes Bellman pocket-state survival safety when a seat holds unspent Cool Off card(s) in hand.
        /// If holding Cool Off leaves the seat safe right now, its true survival safety includes the pocket
        /// post-Cool-Off state plus a cap-preservation / flexibility option premium; if rawMargin is critically
        /// exposed (&lt; 6), reliability drops and option premium vanishes so the solver still fires Cool Off in time.
        /// When no usable Cool Off card is held, returns the raw baseline untouched.
        /// </summary>
        private static (double EffectiveSafety, double EffectiveMargin, double OptionBonus) EvaluateEffectiveSafetyWithBankedCoolOff(
            TableState state,
            SeatState seat,
            int effCap,
            int rawMargin,
            double rawSafety,
            int requiredAlcoholAddition)
        {
            int pocketDrunk = seat.Drunk;
            int pocketCap = effCap;
            int rawCapRemaining = seat.Cap;
            double optionBonus = 0.0;
            int appliedCount = 0;

            foreach (TrickCardInstance card in seat.SafeHandTricks)
            {
                if (card.IsPassive || card.UsesLeft <= 0 || card.IsSealed) continue;
                if (!string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase)) continue;

                int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, seat.Seat, card);
                int unlockedLv = Math.Clamp(card.EffectiveUnlockedLevel, liveLv, 4);
                int sober = state.CoolOffAlcoholOverride > 0 ? state.CoolOffAlcoholOverride : (liveLv >= 4 ? 10 : 8);
                int capPenalty = liveLv switch { 1 => 3, 2 => 2, _ => 1 };
                if (rawCapRemaining <= capPenalty) continue; // Would self-destruct Cap <= 0

                int req = card.GetEffectiveMinDrunkReq(seat.Cap, requiredAlcoholAddition, state.RequiredAlcoholMultiplier, state.SoulRequiredAlcoholOffset);
                if (req >= seat.Cap) continue; // Permanently unreachable under current cap

                int cost = TrickStateHelpers.GetEffectiveCoinCost(state, card);
                int availCoins = seat.Coins - Math.Max(0, state.ReservedTrickTaxCoins);
                double taxFactor = (cost > 0 && (seat.Coins < 0 || availCoins < cost)) ? 0.65 : 1.0;

                // Only project pocket activation when it genuinely improves survival margin (net > 0 and drunk > 0)
                if (pocketDrunk > 0 && sober > capPenalty)
                {
                    int nextDrunk = Math.Max(0, pocketDrunk - sober);
                    int nextPocketCap = Math.Max(1, pocketCap - capPenalty);
                    int nextMargin = nextPocketCap - nextDrunk;
                    if (nextMargin > (pocketCap - pocketDrunk))
                    {
                        pocketDrunk = nextDrunk;
                        pocketCap = nextPocketCap;
                        rawCapRemaining -= capPenalty;
                    }
                }

                // Cap-preservation & upgrade flexibility option value when current margin is still comfortable (>= 6)
                double safeScale = Math.Clamp((rawMargin - 5.0) / 8.0, 0.0, 1.0);
                double diminish = appliedCount switch { 0 => 1.0, 1 => 0.55, _ => 0.30 };
                double upgradeOpt = unlockedLv > liveLv ? 0.10 * (unlockedLv - liveLv) : 0.0;
                optionBonus += (0.095 * capPenalty + upgradeOpt) * safeScale * taxFactor * diminish;
                appliedCount++;
                if (appliedCount >= 3) break;
            }

            if (appliedCount == 0)
            {
                return (rawSafety, rawMargin, 0.0);
            }

            double pocketMargin = pocketCap - pocketDrunk;
            double pocketRatio = pocketCap > 0 ? Math.Clamp(pocketMargin / pocketCap, 0.0, 1.0) : 0.0;
            double pocketSafety = 0.55 * pocketRatio + 0.45 * Math.Sqrt(pocketRatio);

            // Reliability of waiting until next turn to activate Cool Off:
            // High (0.95) when rawMargin >= 10 (no imminent bust); drops to 0.55..0.67 when exposed near Cap!
            double reliability = 0.55 + 0.40 * Math.Clamp(rawMargin / 10.0, 0.0, 1.0);
            double effSafety = pocketSafety > rawSafety
                ? rawSafety * (1.0 - reliability) + pocketSafety * reliability
                : rawSafety;
            double effMargin = pocketMargin > rawMargin
                ? rawMargin * (1.0 - reliability) + pocketMargin * reliability
                : rawMargin;

            return (effSafety, effMargin, optionBonus);
        }

        private static double ComputeTrickUnlockScore(TableState state, SeatState seat, double marginRatio, int requiredAlcoholAddition)
        {
            double nearCapScale = marginRatio <= 0.12 ? 0.65 : 1.0;
            var activeWeights = new List<(string RuleId, double Weight)>(seat.SafeHandTricks.Count);
            int passiveSlotCount = 0;

            foreach (TrickCardInstance card in seat.SafeHandTricks)
            {
                if (card.UsesLeft <= 0) continue;
                if (card.IsPassive)
                {
                    passiveSlotCount++;
                    continue;
                }
                if (card.IsSealed) continue;

                double w;
                if (string.Equals(card.RuleId, "random_rerolled", StringComparison.OrdinalIgnoreCase))
                {
                    // Neutral expected value of a randomly rerolled active trick (Resetting Shot)
                    w = 0.36 * nearCapScale;
                }
                else
                {
                    bool isCoolOff = string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase);
                    int req = card.GetEffectiveMinDrunkReq(seat.Cap, requiredAlcoholAddition, state.RequiredAlcoholMultiplier, state.SoulRequiredAlcoholOffset);
                    int cost = TrickStateHelpers.GetEffectiveCoinCost(state, card);
                    int availCoins = seat.Coins - Math.Max(0, state.ReservedTrickTaxCoins);
                    if (seat.Drunk >= req && (cost <= 0 || (seat.Coins >= 0 && availCoins >= cost)))
                    {
                        int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, seat.Seat, card);
                        int unlockedLv = Math.Clamp(card.EffectiveUnlockedLevel, liveLv, 4);
                        // Value both current active rank AND future upgrade potential (e.g. Lv.3 Check saved from low-drunk Lv.1)
                        double futureBonus = (unlockedLv - liveLv) * 0.08;
                        // Cool Off's primary survival value lives in ComputeBankedCoolOffHeadroom; keep a light generic card weight here
                        double baseCardWeight = isCoolOff ? (0.14 + 0.04 * Math.Min(liveLv, 4)) : (0.40 + 0.10 * Math.Min(liveLv, 4) + futureBonus);
                        w = baseCardWeight * nearCapScale;
                    }
                    else
                    {
                        // Locked cards still carry retained option value for later higher-drunk turns
                        w = (isCoolOff ? 0.08 : 0.16) * nearCapScale;
                    }
                }
                activeWeights.Add((card.RuleId, w));
            }

            if (activeWeights.Count == 0)
            {
                return 0.0;
            }

            // Apply duplicate diminishing utility & dynamic HandLimit slot-congestion discount for Player
            // (mirrors BCS_Progress_GetHandLimit 0x144E07E00 & AddCurrentSkillItem 0x144E02690:
            //  cards occupying the last slot block/overflow next draw, while hands with room keep full retention to upgrade cards).
            int handLimit = seat.Seat == Seat.Player ? state.EffectivePlayerHandLimit : 0;
            double score = 0.0;
            if (handLimit > 0)
            {
                // Sort descending so highest-value copy of each RuleId gets rank 0
                activeWeights.Sort((a, b) => b.Weight.CompareTo(a.Weight));
                var seenRuleCopies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var adjusted = new List<double>(activeWeights.Count);
                foreach (var (ruleId, w) in activeWeights)
                {
                    double dupMult = 1.0;
                    if (!string.Equals(ruleId, "random_rerolled", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(ruleId, "facedown_hidden", StringComparison.OrdinalIgnoreCase))
                    {
                        int copyIdx = seenRuleCopies.TryGetValue(ruleId, out int c) ? c : 0;
                        seenRuleCopies[ruleId] = copyIdx + 1;
                        dupMult = copyIdx switch
                        {
                            0 => 1.00,
                            1 => 0.80,
                            2 => 0.52,
                            _ => 0.28
                        };
                    }
                    adjusted.Add(w * dupMult);
                }

                adjusted.Sort((a, b) => b.CompareTo(a));
                // Passive cards occupy real slots out of HandLimit (CurrentSkillItems.Num() +0x308 includes passives!)
                int activeSlotBudget = Math.Max(1, handLimit - passiveSlotCount);
                for (int k = 0; k < adjusted.Count; k++)
                {
                    double slotMult;
                    if (k < activeSlotBudget - 1)
                    {
                        // Comfortable headroom: keep full retention so holding upgraded cards for higher Drunk stays optimal.
                        slotMult = 1.00;
                    }
                    else if (k == activeSlotBudget - 1)
                    {
                        // Last hand slot (RemainingHandCapacity == 0): next card draw will drop or force Discard Mode.
                        slotMult = 0.48;
                    }
                    else
                    {
                        // Strictly over HandLimit: guaranteed overflow discard; only minor coin/choice residual remains.
                        slotMult = 0.08;
                    }
                    score += adjusted[k] * slotMult;
                }
            }
            else
            {
                foreach (var (_, w) in activeWeights)
                {
                    score += w;
                }
            }

            // Smooth diminishing returns (no hard 1.8 cliff that drops 4th+ card marginal retention cost to 0!)
            return 2.6 * (1.0 - Math.Exp(-score / 2.6));
        }

        /// <summary>
        /// Deterministic, perspective-safe optimal Discard-Phase planner aligned with:
        /// - BCS_Progress_GetHandLimit (0x144E07E00) &amp; BCS_Progress_GetHandOverflowCount (0x144E07E30)
        /// - BCS_Progress_DiscardCurrentSkillItems (0x144E06600, including discard coin reward +0xC8)
        /// - BCS_HandCards_GetDiscardCandidates (0x144E6A6B0, ALL CurrentSkillItems including passives are candidates).
        /// Ranks all hand cards ascending by KeepValue so the lowest-value / harmful-passive / redundant-duplicate
        /// cards are selected for discard first while protecting S-tier survival/win cards and active ending routes.
        /// </summary>
        public static DiscardPlan EvaluateDiscardPlan(
            TableState state,
            int requiredDiscardCount = 0,
            EndingRoutePlan? endingPlan = null)
        {
            SeatState seat = state.Player;
            IReadOnlyList<TrickCardInstance> hand = seat.SafeHandTricks;
            int handLimit = state.EffectivePlayerHandLimit;
            int effectiveRequired = requiredDiscardCount > 0
                ? Math.Min(requiredDiscardCount, hand.Count)
                : Math.Min(state.PlayerHandOverflowCount, hand.Count);

            if (hand.Count == 0 || effectiveRequired <= 0)
            {
                return new DiscardPlan(
                    RequiredDiscardCount: 0,
                    CurrentHandCount: hand.Count,
                    HandLimit: handLimit,
                    ProjectedCoinReward: 0,
                    RankedDiscardFirst: Array.Empty<DiscardCardCandidate>(),
                    SummaryZh: $"手牌未超上限({hand.Count}/{handLimit})，无需弃牌");
            }

            TacticalObjective objective = ResolveRoundObjective(state, Seat.Player, endingPlan?.Objective ?? TacticalObjective.WinNormal);
            double drunkRatio = seat.Cap > 0 ? Math.Clamp((double)seat.Drunk / seat.Cap, 0.0, 1.0) : 0.0;
            double femmeDrunkRatio = state.Femme.Cap > 0 ? Math.Clamp((double)state.Femme.Drunk / state.Femme.Cap, 0.0, 1.0) : 0.0;
            int reqAdd = state.EffectiveRequiredAlcoholAddition;

            // Pass 1: score each card's intrinsic standalone keep value (strictly respecting Blind Shuffle fog-of-war)
            var rawScores = new List<(int Index, TrickCardInstance Card, double RawKeep, string BaseReason)>(hand.Count);
            for (int i = 0; i < hand.Count; i++)
            {
                TrickCardInstance card = hand[i];
                double val;
                string reason;

                if (card.IsPassive)
                {
                    if (string.Equals(card.RuleId, "bad_buzz", StringComparison.OrdinalIgnoreCase))
                    {
                        val = -100.0 - 15.0 * Math.Max(1, card.Level) - 8.0 * Math.Max(0, card.AutoRemoveRemainTurn);
                        if (objective == TacticalObjective.LoseHeavyBust)
                        {
                            val = 75.0 + 10.0 * Math.Max(1, card.Level);
                            reason = "重醉败局路线保留「烂醉」加速爆醉";
                        }
                        else
                        {
                            reason = "负增益状态「烂醉」，优先弃置清除增醉惩罚";
                        }
                    }
                    else if (string.Equals(card.RuleId, "demons_liver", StringComparison.OrdinalIgnoreCase))
                    {
                        val = 96.0 + 18.0 * Math.Max(1, card.Level);
                        if (card.AutoRemoveRemainTurn == 1) val -= 14.0;
                        if (objective == TacticalObjective.LoseHeavyBust)
                        {
                            val = -40.0;
                            reason = "重醉败局路线优先弃置「恶魔之肝」";
                        }
                        else
                        {
                            reason = card.AutoRemoveRemainTurn == 1
                                ? "正增益「恶魔之肝」仅剩1回合，仍优于普通冗余牌"
                                : "强力常驻减醉被动「恶魔之肝」，高优保留";
                        }
                    }
                    else
                    {
                        val = 55.0;
                        reason = "常驻被动状态卡";
                    }
                }
                else if (card.IsFaceDown)
                {
                    val = card.IsSealed ? 38.0 : 44.0;
                    reason = "背面未知卡(障眼洗牌)，按中性价值评估";
                }
                else
                {
                    int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, Seat.Player, card);
                    int unlockedLv = Math.Clamp(card.EffectiveUnlockedLevel, liveLv, 4);
                    int liveMinReq = card.GetEffectiveMinDrunkReq(seat.Cap, reqAdd, state.RequiredAlcoholMultiplier, state.SoulRequiredAlcoholOffset);
                    int baseMinReq = card.GetEffectiveMinDrunkReq(seat.Cap, 0, 1.0f, state.SoulRequiredAlcoholOffset);

                    val = card.RuleId.ToLowerInvariant() switch
                    {
                        "cool_off" => 92.0 + (drunkRatio >= 0.45 ? 12.0 : 0.0) - (seat.Cap <= 3 && objective != TacticalObjective.SelfDestructCoolOff ? 45.0 : 0.0),
                        "breakthrough" => 84.0,
                        "pukey_kiss" => 82.0 + (femmeDrunkRatio >= 0.50 ? 10.0 : 0.0),
                        "demons_blessing" => 78.0,
                        "bell_of_confusion" => 76.0,
                        "heaven_or_hell" => 74.0,
                        "double_fist" => 70.0,
                        "check" => 54.0,
                        "doping" => 50.0 + Math.Min(24.0, Math.Max(0, seat.GlassesDrunkThisMatch) * 6.0),
                        "resetting_shot" => 36.0,
                        _ => 52.0
                    };

                    val += (unlockedLv - 1) * 14.0 + (liveLv - 1) * 6.0;

                    if (seat.Cap > 0 && !card.UsesOffsetFromCap && baseMinReq >= seat.Cap)
                    {
                        val -= 35.0;
                        reason = $"基础门槛({baseMinReq})≥酒量上限({seat.Cap})无法发动";
                    }
                    else if (seat.Cap > 0 && !card.UsesOffsetFromCap && liveMinReq >= seat.Cap)
                    {
                        // Temporary Femme rule (e.g. Brain Fog +20): mild penalty only so core tricks aren't trashed over a temporary rule
                        val -= 10.0;
                        reason = $"受临时规则影响门槛({liveMinReq})暂≥上限({seat.Cap})";
                    }
                    else
                    {
                        reason = unlockedLv > 1
                            ? $"已强化至{GameCatalog.FormatLevelLabel(unlockedLv)}，保留价值较高"
                            : "常规主动酒诡卡";
                    }

                    if (card.IsSealed)
                    {
                        val -= 14.0;
                        reason = "当前被封印，临时不可用";
                    }
                    if (card.AutoRemoveRemainTurn == 1)
                    {
                        val -= 18.0;
                    }

                    // Active ending-route hard protection / inversion
                    if (objective == TacticalObjective.WinWithPukeyKiss &&
                        string.Equals(card.RuleId, "pukey_kiss", StringComparison.OrdinalIgnoreCase))
                    {
                        val += 500.0;
                        reason = "当前结局路线核心致胜卡「呕吐之吻」，严禁弃置";
                    }
                    else if (objective == TacticalObjective.SelfDestructCoolOff &&
                             string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase))
                    {
                        val += 500.0;
                        reason = "当前结局路线核心自毁卡「冷静」，严禁弃置";
                    }
                    else if (objective == TacticalObjective.WinOverkill)
                    {
                        double okBonus = card.RuleId.ToLowerInvariant() switch
                        {
                            "demons_blessing" => 135.0,
                            "pukey_kiss" => 130.0,
                            "bell_of_confusion" => 120.0,
                            "double_fist" => 115.0,
                            "heaven_or_hell" => 85.0,
                            _ => 0.0
                        };
                        if (okBonus > 0.0)
                        {
                            val += okBonus;
                            reason = "超量溢杀路线核心爆发卡，优先保留";
                        }
                    }
                    else if (objective == TacticalObjective.LoseHeavyBust &&
                             string.Equals(card.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase))
                    {
                        val -= 70.0;
                        reason = "重醉败局路线无需解酒，可优先弃置";
                    }
                }

                rawScores.Add((i, card, val, reason));
            }

            // Pass 2: apply duplicate-copy diminishing keep value for active cards of the same RuleId
            // (e.g. holding 4 Checks: 1st stays high, 2nd/3rd/4th drop sharply so redundant duplicates are discarded first;
            //  for identical copies, discard left-to-right cleanly instead of always selecting the rightmost/last card!)
            var finalCandidates = new List<(int Index, TrickCardInstance Card, double KeepVal, string Reason)>(rawScores.Count);
            var activeGroups = new Dictionary<string, List<(int Index, TrickCardInstance Card, double RawKeep, string BaseReason)>>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in rawScores)
            {
                if (item.Card.IsPassive || item.Card.IsFaceDown)
                {
                    finalCandidates.Add((item.Index, item.Card, item.RawKeep, item.BaseReason));
                    continue;
                }
                if (!activeGroups.TryGetValue(item.Card.RuleId, out var list))
                {
                    list = new List<(int, TrickCardInstance, double, string)>();
                    activeGroups[item.Card.RuleId] = list;
                }
                list.Add(item);
            }

            foreach (var kv in activeGroups)
            {
                List<(int Index, TrickCardInstance Card, double RawKeep, string BaseReason)> grp = kv.Value;
                bool isHighSurvivalCard = string.Equals(kv.Key, "cool_off", StringComparison.OrdinalIgnoreCase);
                bool isUtilityInfoCard = string.Equals(kv.Key, "check", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(kv.Key, "resetting_shot", StringComparison.OrdinalIgnoreCase);
                grp.Sort((a, b) =>
                {
                    int cmp = b.RawKeep.CompareTo(a.RawKeep);
                    // Prefer keeping higher-index (freshly drawn / right-side) copy on exact ties so redundant copies discard cleanly left-to-right
                    return cmp != 0 ? cmp : b.Index.CompareTo(a.Index);
                });

                for (int copyIdx = 0; copyIdx < grp.Count; copyIdx++)
                {
                    var item = grp[copyIdx];
                    double dupMult = copyIdx switch
                    {
                        0 => 1.00,
                        1 => isHighSurvivalCard ? 0.82 : (isUtilityInfoCard ? 0.62 : 0.74),
                        2 => isUtilityInfoCard ? 0.38 : 0.46,
                        _ => 0.22
                    };
                    double adjusted = item.RawKeep > 0 ? item.RawKeep * dupMult : item.RawKeep;
                    string reason = copyIdx >= 2
                        ? $"手牌已有{grp.Count}张同名「{item.Card.DisplayNameZh}」，属冗余副本优先弃置"
                        : (copyIdx == 1 && grp.Count >= 2 ? $"第2张同名副本（保留1张主力即可）" : item.BaseReason);
                    finalCandidates.Add((item.Index, item.Card, adjusted, reason));
                }
            }

            // Sort ascending by KeepVal (lowest keep value -> discard FIRST); deterministic left-to-right tie-break (lowest HandIndex)
            finalCandidates.Sort((a, b) =>
            {
                int cmp = a.KeepVal.CompareTo(b.KeepVal);
                return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
            });

            var ranked = new List<DiscardCardCandidate>(finalCandidates.Count);
            for (int r = 0; r < finalCandidates.Count; r++)
            {
                var c = finalCandidates[r];
                ranked.Add(new DiscardCardCandidate(
                    HandIndex: c.Index,
                    InstanceId: c.Card.InstanceId,
                    RuleId: c.Card.RuleId,
                    DisplayNameZh: c.Card.DisplayNameZh,
                    KeepValue: Math.Round(c.KeepVal, 2),
                    RecommendDiscard: r < effectiveRequired,
                    ReasonZh: c.Reason));
            }

            int projectedCoins = effectiveRequired * Math.Max(0, state.DiscardRewardCoinsPerCard);
            string discardNames = string.Join("、", ranked.Take(effectiveRequired).Select(x => x.DisplayNameZh));
            string coinPart = projectedCoins > 0 ? $"，弃牌返还{projectedCoins}币" : "";
            string summaryZh = $"手牌超限({hand.Count}/{handLimit}，需弃{effectiveRequired}张)：建议弃置「{discardNames}」{coinPart}";

            return new DiscardPlan(
                RequiredDiscardCount: effectiveRequired,
                CurrentHandCount: hand.Count,
                HandLimit: handLimit,
                ProjectedCoinReward: projectedCoins,
                RankedDiscardFirst: ranked,
                SummaryZh: summaryZh);
        }

        /// <summary>
        /// Diverse-First Top-K selection: deduplicates symmetric unknown-cup copies and duplicate copies of the
        /// same trick card in Pass 1 so Top-3 displays genuinely distinct strategies (e.g. Check vs HeavenOrHell vs Drink),
        /// then backfills remaining slots in Pass 2 if fewer than TopK distinct strategies exist.
        /// </summary>
        private static List<ActionEvaluation> SelectDiverseTopK(
            List<ActionEvaluation> sortedEvaluations,
            IReadOnlyList<CupPosterior> posteriors,
            int take)
        {
            if (sortedEvaluations.Count <= 1 || take <= 1)
            {
                return sortedEvaluations.Take(take).ToList();
            }

            var selected = new List<ActionEvaluation>(Math.Min(take, sortedEvaluations.Count));
            var selectedIndices = new HashSet<int>();
            var seenStrategyKeys = new HashSet<string>(StringComparer.Ordinal);
            var groupCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < sortedEvaluations.Count; i++)
            {
                string gKey = BuildStrategyDedupeKey(sortedEvaluations[i].Action, posteriors);
                groupCounts[gKey] = groupCounts.TryGetValue(gKey, out int c) ? c + 1 : 1;
            }

            // Pass 1: best representative of each distinct NON-SpendsOnly strategy class
            for (int i = 0; i < sortedEvaluations.Count && selected.Count < take; i++)
            {
                ActionEvaluation ev = sortedEvaluations[i];
                if (ev.SpendsOnly) continue;
                string gKey = BuildStrategyDedupeKey(ev.Action, posteriors);
                if (!seenStrategyKeys.Add(gKey)) continue;

                ActionEvaluation decorated = groupCounts.TryGetValue(gKey, out int cnt) && cnt > 1 && ev.Action.TargetCupIndex.HasValue
                    ? ev with { ShortReasonZh = ev.ShortReasonZh.Contains("等价") ? ev.ShortReasonZh : $"{ev.ShortReasonZh}(同分布未明杯等价)" }
                    : ev;
                selected.Add(decorated);
                selectedIndices.Add(i);
            }

            // Pass 2: backfill with remaining NON-SpendsOnly actions before ever surfacing zero-value SpendsOnly actions
            for (int i = 0; i < sortedEvaluations.Count && selected.Count < take; i++)
            {
                if (sortedEvaluations[i].SpendsOnly) continue;
                if (selectedIndices.Add(i))
                {
                    selected.Add(sortedEvaluations[i]);
                }
            }

            // Pass 3: last-resort backfill with SpendsOnly actions only when fewer than take productive actions exist
            for (int i = 0; i < sortedEvaluations.Count && selected.Count < take; i++)
            {
                if (selectedIndices.Add(i))
                {
                    selected.Add(sortedEvaluations[i]);
                }
            }

            return selected;
        }

        private static string BuildStrategyDedupeKey(SolverAction action, IReadOnlyList<CupPosterior> posteriors)
        {
            string trickFamily = string.Empty;
            if (action.Kind == ActionKind.UseTrick)
            {
                int hashIdx = action.ActionId.IndexOf('#');
                trickFamily = hashIdx > 6 ? action.ActionId.Substring(6, hashIdx - 6) : action.ActionId;
            }

            if (!action.TargetCupIndex.HasValue)
            {
                return $"{action.Kind}|{trickFamily}|{action.TargetSeat}";
            }

            CupPosterior? cp = posteriors.FirstOrDefault(p => p.SlotIndex == action.TargetCupIndex.Value);
            if (cp == null || cp.KnownBaseProof.HasValue)
            {
                return $"{action.Kind}|{trickFamily}|{action.TargetSeat}|known_cup_{action.TargetCupIndex.Value}";
            }

            string distSig = string.Join(",", cp.ProofDistribution.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value:F4}"));
            return $"{action.Kind}|{trickFamily}|{action.TargetSeat}|unknown:{distSig}";
        }

        private readonly record struct CupKey(int? Player, int? Femme, int Mult, int Offset, int? DrinkId)
        {
            public static CupKey For(CupSlot cup, TableState state) => new(
                cup.GetKnownBaseProofFor(Seat.Player, state.CupOrderEpoch),
                cup.GetKnownBaseProofFor(Seat.Femme, state.CupOrderEpoch),
                cup.SafeMultiplier, cup.CupProofOffset, cup.DrinkId);
        }

        private static string? BuildRootSymmetryKey(SolverAction action, TableState state, IReadOnlyList<CupPosterior> posteriors)
        {
            if (!action.TargetCupIndex.HasValue) return null;
            CupPosterior? cp = posteriors.FirstOrDefault(p => p.SlotIndex == action.TargetCupIndex.Value);
            if (cp == null || cp.KnownBaseProof.HasValue) return null;

            var slot = state.Cups.First(c => c.SlotIndex == action.TargetCupIndex);
            return $"{action.Kind}|{action.TrickInstanceId}|{action.TargetSeat}|{CupKey.For(slot, state)}";
        }

        private static string BuildTranspositionKey(TableState state, int depth)
        {
            var sb = new StringBuilder(128);
            sb.Append((byte)state.CurrentActor).Append('|')
              .Append(depth).Append('|')
              .Append(state.TricksUsedThisTurn).Append('|')
              .Append(state.ForcedDrinksRemaining).Append('/')
              .Append(state.PendingOpponentForcedDrinks).Append('|')
              .Append(state.PlayerActedThisTray ? 'p' : '_')
              .Append(state.FemmeActedThisTray ? 'f' : '_').Append('|')
              .Append(state.Player.Drunk).Append('/').Append(state.Player.Cap).Append(':').Append(state.Player.Coins)
              .Append('D').Append(state.Player.Capacity?.PersistentDelta ?? 0)
              .Append('N').Append(state.Player.PlannedTricks)
              .Append('G').Append(state.Player.GlassesDrunkThisMatch)
              .Append('L').Append(state.Player.EffectiveLiverReduction)
              .Append('B').Append(state.Player.EffectiveBadBuzzAddition)
              .Append(state.Player.RedirectGainToOpponentThisTurn ? 'R' : '_')
              .Append(state.Player.HalvePositiveGainThisTurn ? 'H' : '_')
              .Append(state.PukeyKissUsedThisRound ? '1' : '0')
              .Append(state.AsmorettoDrawPending ? 'A' : '_').Append('|')
              .Append(state.Femme.Drunk).Append('/').Append(state.Femme.Cap).Append(':').Append(state.Femme.Coins)
              .Append('D').Append(state.Femme.Capacity?.PersistentDelta ?? 0)
              .Append('N').Append(state.Femme.PlannedTricks)
              .Append('G').Append(state.Femme.GlassesDrunkThisMatch)
              .Append('L').Append(state.Femme.EffectiveLiverReduction)
              .Append('B').Append(state.Femme.EffectiveBadBuzzAddition).Append('|')
              .Append(RulePluginRegistry.ResolveEffectiveMultiplier(state)).Append('|')
              .Append(state.HasActiveFemmeRule("demons_decree") ? 'D' : '_')
              .Append(state.HasActiveFemmeRule("last_call") ? 'L' : '_')
              .Append(state.HasActiveFemmeRule("femmes_blessing") ? 'B' : '_')
              .Append(state.IsReverseGlassSelect ? 'R' : '_')
              .Append(state.RequirePlayerAlcoholAtLeastFemme ? 'F' : '_')
              .Append('P').Append(state.PlayerTrayMaxProof?.ToString(CultureInfo.InvariantCulture) ?? "_")
              .Append('Q').Append(state.FemmeTrayMaxProof?.ToString(CultureInfo.InvariantCulture) ?? "_")
              .Append('A').Append(state.EffectiveRequiredAlcoholAddition)
              .Append('S').Append(state.SoulRequiredAlcoholOffset)
              .Append('T').Append(state.TrickTaxCoinCost)
              .Append('K').Append(state.LockedTrickRuleId ?? "").Append('|');

            foreach (int p in state.RemainingPool.Select(b => b.BaseProof).OrderBy(x => x))
            {
                sb.Append(p).Append(',');
            }
            sb.Append('|');
            // Memoize equivalent permutations without moving the actual target slots.
            // Preserve positions for the scripted center rule and order-sensitive extra checks.
            bool positional = state.Cups.Count != 3 ||
                state.Cups.Any(c => c.GetKnownBaseProofFor(Seat.Femme, state.CupOrderEpoch).HasValue) ||
                state.Player.SafeHandTricks.Any(t => t.RuleId is "check" or "inspect");
            var glasses = new (bool Pending, int? Player, int? Femme, int Mult, int Offset, int? Id)[state.Cups.Count];
            int n = 0;
            foreach (CupSlot c in state.Cups)
            {
                bool pending = c.SlotIndex == state.PendingGlassSlot;
                if (c.Consumed && !pending)
                {
                    if (positional) sb.Append('X').Append(c.SlotIndex);
                    continue;
                }
                var k = CupKey.For(c, state);
                glasses[n++] = (pending, k.Player, k.Femme, k.Mult, k.Offset, k.DrinkId);
            }
            if (!positional) Array.Sort(glasses, 0, n);
            foreach (var g in glasses.AsSpan(0, n))
            {
                sb.Append(g.Pending ? 'P' : 'C').Append(g.Id ?? -1).Append('@').Append(g.Offset).Append('x').Append(g.Mult).Append(':')
                  .Append(g.Player?.ToString(CultureInfo.InvariantCulture) ?? "?").Append('/')
                  .Append(g.Femme?.ToString(CultureInfo.InvariantCulture) ?? "?").Append(';');
            }
            sb.Append('|');
            foreach (TrickCardInstance t in state.Player.SafeHandTricks)
            {
                AppendTrick('P', t);
            }
            foreach (TrickCardInstance t in state.Femme.SafeHandTricks)
            {
                AppendTrick('F', t);
            }
            return sb.ToString();

            void AppendTrick(char owner, TrickCardInstance t)
            {
                sb.Append(owner).Append(t.RuleId).Append(':').Append(t.Level).Append('/').Append(t.UnlockedLevel)
                  .Append(':').Append(t.UsesLeft).Append(':').Append(t.CoinCost).Append(':').Append(t.MinDrunkReq)
                  .Append(t.UsesOffsetFromCap ? 'O' : '_').Append(t.IsSealed ? 'S' : '_')
                  .Append(t.IsPassive ? 'P' : '_').Append(t.IsFaceDown ? 'F' : '_')
                  .Append(t.RequiresUnopenedGlass ? 'U' : '_').Append(',');
            }
        }

        private static int CompareEvaluations(ActionEvaluation a, ActionEvaluation b, TacticalObjective objective = TacticalObjective.WinNormal)
        {
            const double TieTol = 1e-6;
            // Win-First Safety Gate under WinOverkill:
            // NEVER prefer an immediate-death gamble (>= 4% bust risk) over a 0%-bust guaranteed win (>= 0.875)!
            if (objective == TacticalObjective.WinOverkill)
            {
                bool aSafeWin = a.ImmediateBustProb <= 0.001 && a.WinProb >= 0.875;
                bool bSafeWin = b.ImmediateBustProb <= 0.001 && b.WinProb >= 0.875;
                if (aSafeWin && b.ImmediateBustProb >= 0.04) return -1;
                if (bSafeWin && a.ImmediateBustProb >= 0.04) return 1;
            }
            if (Math.Abs(a.WinProb - b.WinProb) > TieTol)
            {
                return b.WinProb.CompareTo(a.WinProb);
            }
            if (a.SpendsOnly != b.SpendsOnly)
            {
                return a.SpendsOnly ? 1 : -1;
            }
            if (objective is not (TacticalObjective.SelfDestructCoolOff or TacticalObjective.LoseHeavyBust))
            {
                int cost = a.Line.CompareCost(b.Line);
                if (cost != 0) return cost;
            }
            if (Math.Abs(a.ImmediateBustProb - b.ImmediateBustProb) > TieTol)
            {
                return objective == TacticalObjective.LoseHeavyBust
                    ? b.ImmediateBustProb.CompareTo(a.ImmediateBustProb)
                    : a.ImmediateBustProb.CompareTo(b.ImmediateBustProb);
            }
            return string.Compare(a.Action.ActionId, b.Action.ActionId, StringComparison.Ordinal);
        }

        private static RiskTag ClassifyRisk(SolverAction action, double immBustProb, double winProb, TacticalObjective objective = TacticalObjective.WinNormal)
        {
            if (objective == TacticalObjective.LoseHeavyBust)
            {
                return immBustProb >= 0.50 || winProb >= 0.78 ? RiskTag.Safe : RiskTag.Balanced;
            }
            if (objective == TacticalObjective.SelfDestructCoolOff &&
                action.ActionId.StartsWith("trick:cool_off#", StringComparison.OrdinalIgnoreCase))
            {
                return RiskTag.Safe;
            }
            if (action.Kind == ActionKind.UseTrick &&
                (action.ActionId.StartsWith("trick:inspect", StringComparison.OrdinalIgnoreCase) ||
                 action.ActionId.StartsWith("trick:check", StringComparison.OrdinalIgnoreCase)))
            {
                return RiskTag.InfoGain;
            }
            if (immBustProb >= 0.45) return RiskTag.LethalRisk;
            if (immBustProb <= 0.0001) return RiskTag.Safe;
            if (immBustProb >= 0.25 && winProb >= 0.55) return RiskTag.Gamble;
            return RiskTag.Balanced;
        }

        private static string BuildShortReasonZh(
            SolverAction action,
            double winProb,
            double immBustProb,
            double expSelfDelta,
            bool spendsOnly,
            bool isReverseGlassSelect = false,
            TacticalObjective objective = TacticalObjective.WinNormal)
        {
            string metricTag = objective == TacticalObjective.WinNormal
                ? $"求胜评分{winProb:P0}"
                : $"[{objective.ToLabelZh()}]目标分{winProb:P0}";

            if (spendsOnly)
            {
                return $"纯消耗无增益，{metricTag}";
            }
            if (action.Kind == ActionKind.UseTrick)
            {
                if (action.ActionId.StartsWith("trick:heaven_or_hell#", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Coin is { } intent)
                        return $"瞄准{(intent.WantFront ? "正面·水(-3°)" : "反面·地狱(+9°)")}，换酒后倍率归一，{metricTag}";
                    return $"改目标杯为水(-3°)或+9°(不强制喝该杯,变水可自饮/变+9°可改喝别杯)，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:demons_blessing#", StringComparison.OrdinalIgnoreCase))
                {
                    return $"乘大目标杯度数(不强制喝该杯,可乘大水自饮或乘大烈酒坑梵)，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:bell_of_confusion#", StringComparison.OrdinalIgnoreCase))
                {
                    return $"自己选1杯后逼梵连喝余下2杯，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:double_fist#", StringComparison.OrdinalIgnoreCase))
                {
                    return $"自己连喝2杯(可双饮水或逼梵必喝余杯)，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:doping#", StringComparison.OrdinalIgnoreCase))
                {
                    return $"按本轮已喝杯数叠恶魔之肝(持续2回合降增醉)，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:resetting_shot#", StringComparison.OrdinalIgnoreCase))
                {
                    return $"重洗其余主动手牌(会覆盖旧主动卡)，{metricTag}";
                }
                if (action.ActionId.StartsWith("trick:cool_off#", StringComparison.OrdinalIgnoreCase) && immBustProb >= 0.99)
                {
                    return objective == TacticalObjective.SelfDestructCoolOff
                        ? "🎯目标「自我亵渎」达成：使用「冷静」令酒量上限归零直接触发自爆结局！"
                        : "⚠️警告：使用「冷静」将使酒量上限归零触发『自我亵渎』自爆结局，严禁使用";
                }
                if (action.ActionId.StartsWith("trick:pukey_kiss#", StringComparison.OrdinalIgnoreCase))
                {
                    return objective == TacticalObjective.WinWithPukeyKiss
                        ? $"★目标碎片关键招：发动呕吐之吻转嫁增醉并推进女神碎片，{metricTag}"
                        : $"本回合增醉全转嫁给梵并立进选杯，{metricTag}";
                }
                return expSelfDelta < 0
                    ? $"预计降醉{Math.Abs(expSelfDelta):0.#}点，{metricTag}"
                    : $"战术/验杯收益，{metricTag}";
            }
            if (isReverseGlassSelect)
            {
                return $"选杯互换生效：挑此杯给对方喝，{metricTag}";
            }
            string deltaStr = expSelfDelta < -0.05 ? $"降醉{Math.Abs(expSelfDelta):0.#}" : $"增醉+{expSelfDelta:0.#}";
            return $"{metricTag}，即时爆表{immBustProb:P0}，预计{deltaStr}";
        }

        private sealed class SearchContext
        {
            public Seat RootSeat { get; }
            public RuleConfig Rules { get; }
            public SolveBudget Budget { get; }
            public Stopwatch Sw { get; }
            public CancellationToken Ct { get; }
            public HashSet<string> Assumptions { get; }
            private readonly SeatState _initial;
            public int Horizon { get; set; }
            public int CompletedHorizon { get; set; }
            public Dictionary<string, LineValue> Memo { get; } = new(StringComparer.Ordinal);
            public long NodesVisited { get; set; }
            public bool Truncated { get; set; }
            public bool UsedMonteCarloFallback => Truncated && Assumptions.Contains("monte_carlo_fallback_used");

            public LineValue Value(TableState state)
            {
                SeatState self = state.GetSeat(RootSeat);
                int loss = Math.Max(0, (_initial.Capacity?.PersistentDelta ?? 0) - (self.Capacity?.PersistentDelta ?? 0));
                double score = EvaluateLeaf(state, RootSeat, Budget.Objective, _initial);
                int cards = self.PlannedTricks - _initial.PlannedTricks;
                // Extra setup before a legal Kiss has to improve the outcome, not just the
                // estimated value of passive cards that will be cleared on the next draw.
                if (Budget.Objective == TacticalObjective.WinWithPukeyKiss && state.PukeyKissUsedThisRound &&
                    cards > 1 && !state.IsBust(Seat.Player) && !state.IsBust(Seat.Femme))
                    score -= 0.025;
                // Proven outcomes keep their route reward; the full cost vector breaks ties.
                // On unresolved trays price the share of future capacity lost, independently
                // of temporary buffs. This is a utility weight, not a probability estimate.
                if (loss > 0 && Budget.Objective is not (TacticalObjective.SelfDestructCoolOff or TacticalObjective.LoseHeavyBust)
                    && !state.IsBust(Seat.Player) && !state.IsBust(Seat.Femme))
                {
                    int carry = _initial.Capacity?.CarryOver ?? _initial.Cap;
                    score = Math.Max(0.001, score - 0.12 * loss / Math.Max(1, carry));
                }
                return new LineValue(score, loss, state.IsBust(RootSeat) ? 1 : 0,
                    cards, _initial.Coins - self.Coins, self.Drunk);
            }

            public SearchContext(TableState initial, Seat rootSeat, RuleConfig rules, SolveBudget budget, Stopwatch sw, CancellationToken ct, HashSet<string> assumptions)
            {
                _initial = initial.GetSeat(rootSeat);
                Horizon = budget.MaxDepth;
                RootSeat = rootSeat;
                Rules = rules;
                Budget = budget;
                Sw = sw;
                Ct = ct;
                Assumptions = assumptions;
            }
        }
    }
}

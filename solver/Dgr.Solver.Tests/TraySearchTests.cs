using System;
using System.Linq;
using System.Threading;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;
using Dgr.Ue5Probe;

namespace Dgr.Solver.Tests
{
    internal static partial class Program
    {
        private static readonly SolveBudget TrayBudget = new(MaxNodes: 15_000, MaxDepth: 8, MaxTimeMs: 1200,
            TopK: 32, Opponent: OpponentModel.CanonicalScripted);
        private static readonly TrickCardInstance Cool = new("cool", "cool_off", "冷静", MinDrunkReq: 2);
        private static readonly TrickCardInstance Boost = new("boost", "demons_blessing", "恶魔的祝福", MinDrunkReq: 10);
        private static readonly TrickCardInstance Pair = new("pair", "double_fist", "双杯双饮", MinDrunkReq: 2, UnlockedLevel: 2);
        private static readonly TrickCardInstance Coin = new("coin", "heaven_or_hell", "天堂地狱", MinDrunkReq: 2);

        private static TableState Tray(int[] proofs, params TrickCardInstance[] hand) => new(
            6, 14, 1, TurnPhase.TrickAndDrink, Seat.Player,
            new SeatState(Seat.Player, 14, 28, HandTricks: hand), new SeatState(Seat.Femme, 28, 36),
            ActiveFemmeRule.None, proofs.Select(B).ToArray(),
            proofs.Select((p, i) => new CupSlot(i, false).WithPrivateKnowledge(Seat.Player, p, 1)).ToArray());

        private static SolveReport Rank(TableState table, SolveBudget? budget = null, RuleConfig? rules = null) =>
            new ExpectiminimaxSolver().Solve(table, Seat.Player, rules ?? RuleConfig.NativeAutopilot, budget ?? TrayBudget);

        private static ActionEvaluation At(SolveReport report, int slot) =>
            report.RankedCandidates.Single(c => c.Action.ActionId == $"drink:cup_{slot}");

        private static void Test_CapacityLedger()
        {
            var capacity = new AlcoholCapacity(30, -12, 5, 5);
            Assert(capacity.CarryOver == 23 && capacity.Effective == 28, "Temporary soul must expire independently");
            var table = Tray(new[] { 1, 1, 1 }, Cool);
            var rule = new CoolOffTrickRule();
            foreach (var (rank, drunk, cost, relief) in new[] { (1, 12, 3, 8), (2, 14, 2, 8), (3, 26, 1, 8), (4, 38, 1, 10) })
            {
                var card = Cool with { UnlockedLevel = 4 };
                var cap = capacity with { LevelBase = 55 };
                var player = table.Player with { Drunk = drunk, Cap = cap.Effective, Capacity = cap, HandTricks = new[] { card } };
                var next = rule.ExpandOutcomes(table with { Player = player }, Seat.Player, card, null, RuleConfig.Default).Single().NextState.Player;
                Assert(next.Capacity == (cap with { PersistentDelta = -12 - cost }) &&
                    next.Drunk == drunk - relief && next.Cap == cap.Effective - cost, $"Incorrect Lv.{rank} cost");
            }
            var clamped = capacity with { Ceiling = 24, MatchPenalty = 2 };
            var capped = table with { Player = table.Player with { Capacity = clamped, Cap = clamped.Effective } };
            var after = rule.ExpandOutcomes(capped, Seat.Player, Cool, null, RuleConfig.Default).Single().NextState.Player;
            Assert(after.Cap == 22 && after.Capacity?.PersistentDelta == -15, "Clamped effective cap must not erase the permanent cost");
        }

        private static void Test_CoolOffCost()
        {
            var table = Tray(new[] { 1, 1, 1 }, Cool);
            var safe = table with { Player = table.Player with { Drunk = 24, Cap = 30 }, Femme = new SeatState(Seat.Femme, 18, 30) };
            Assert(Rank(safe).BestCandidate!.Action.Kind == ActionKind.DrinkCup, "Small heuristic gain does not pay for 3 permanent points");
            var rescue = safe with { Player = safe.Player with { Drunk = 29 } };
            Assert(Rank(rescue).BestCandidate!.Action.TrickInstanceId == Cool.InstanceId, "Immediate survival still justifies Cool Off");
            var ending = safe with { Player = safe.Player with { Drunk = 2, Cap = 3 } };
            var target = Rank(ending, TrayBudget with { Objective = TacticalObjective.SelfDestructCoolOff }).BestCandidate!;
            Assert(target.Action.TrickInstanceId == Cool.InstanceId && target.WinProb == 1, "END_050 must still reach zero cap");
        }

        private static void Test_CoinIntent()
        {
            var table = Tray(new[] { -3, 1, 5 }, Coin) with { Femme = new SeatState(Seat.Femme, 36, 48) };
            var rule = new HeavenOrHellTrickRule();
            bool Offered(TableState t) => Rank(t).AllLegalActions.Any(a => a.TrickInstanceId == Coin.InstanceId && a.TargetCupIndex == 0);
            Assert(!Offered(table), "Do not re-aim for an already achieved water result");
            var attack = table with { Femme = new SeatState(Seat.Femme, 40, 48) };
            Assert(Offered(attack) && Rank(attack).AllLegalActions.Any(a => a.Coin is { WantFront: false }),
                "Aiming for hell must allow changing existing water");
            var boosted = table with { Cups = new[] { new CupSlot(0, false, -3, CupProofMultiplier: 4, DrinkId: 30), table.Cups[1], table.Cups[2] } };
            Assert(Offered(boosted), "A multiplier reset is not a no-op");
            var outcomes = rule.ExpandOutcomes(boosted, Seat.Player, Coin, 0, new RuleConfig(CoinAimSuccess: 0.9));
            AssertNear(outcomes.Single(b => b.NextState.Cups[0].DrinkId == 30).Probability, 0.9, 1e-9, "Target-weighted water probability");
            Assert(outcomes.All(b => b.NextState.Cups[0].SafeMultiplier == 1 &&
                b.NextState.Cups[0].GetKnownBaseProofFor(Seat.Femme, 1) == null &&
                b.NextState.Cups[0].GetKnownBaseProofFor(Seat.Player, 1) is -3 or 9), "Replacement must clear old evidence and reveal to caster");
            Assert(rule.ExpandOutcomes(attack, Seat.Player, Coin, 0, RuleConfig.Default).All(b => b.Probability == 0.5),
                "Uncontrolled coin tosses must remain random");
            Assert(rule.ExpandOutcomes(attack, Seat.Player, Coin, 0, new RuleConfig(CoinAimSuccess: 1)).Single()
                .NextState.Cups[0].DrinkId == 40, "Perfect back aim must deterministically yield +9");
        }

        private static void Test_BlessingReveal()
        {
            var table = Tray(new[] { 1, 1, 5 }, Boost) with { Cups = new[] { new CupSlot(0, false, CupProofMultiplier: 3), new(1, false), new(2, false) } };
            var branches = new DemonsBlessingTrickRule().ExpandOutcomes(table, Seat.Player, Boost, 0, RuleConfig.Default);
            Assert(branches.Count == 2 && branches.All(b => b.NextState.Cups[0].SafeMultiplier == 6 &&
                b.NextState.Cups[0].GetKnownBaseProofFor(Seat.Femme, 1) == null), "Compound multiplier and private reveal");
            AssertNear(branches.Single(b => b.NextState.Cups[0].GetKnownBaseProofFor(Seat.Player, 1) == 1).Probability,
                2.0 / 3, 1e-9, "Reveal must preserve bottle multiplicity");
        }

        private static void Test_PrivateSettlement()
        {
            double Score(int boosted, bool shared)
            {
                var table = Tray(new[] { 1, 5, 1 });
                var cups = table.Cups.Select(c => c with
                {
                    CupProofMultiplier = c.SlotIndex == boosted ? 2 : 1,
                    PublicKnownBaseProof = shared ? c.GetKnownBaseProofFor(Seat.Player, 1) : null
                }).ToArray();
                table = table with { Cups = cups, ForcedDrinksRemaining = 1 };
                if (!shared) Assert(PosteriorCalculator.Compute(table, Seat.Femme, 1, RuleConfig.Default)
                    .CupPosteriors.All(c => c.KnownBaseProof == null), "No disclosure to opponent");
                return At(Rank(table), 0).WinProb;
            }
            double high = Score(1, false), low = Score(2, false);
            AssertNear(high, Score(1, true), 1e-6, "Uniform selection must resolve fixed 10/1");
            AssertNear(low, Score(2, true), 1e-6, "Uniform selection must resolve fixed 5/2");
            Assert(high > low + 0.09, "A 50% lethal trap must beat the nonlethal one");
        }

        private static void Test_TrayEnd()
        {
            foreach (int five in new[] { 0, 1, 2 })
            {
                var table = Tray(Enumerable.Range(0, 3).Select(i => i == five ? 5 : 1).ToArray(), Boost, Pair);
                var tied = table with { Femme = table.Femme with { Drunk = 32 } };
                var withCool = tied with { Player = tied.Player with { Drunk = 22, Cap = 30, HandTricks = new[] { Cool with { UnlockedLevel = 2 }, Boost, Pair } } };
                foreach (var t in new[] { tied, withCool })
                {
                    var best = Rank(t).BestCandidate!;
                    Assert(best.Action.TrickInstanceId == Pair.InstanceId && best.WinProb == 1, "Guaranteed pair must save permanent cap and extra cards");
                }
                foreach (int depth in new[] { 4, 5 })
                {
                    var best = Rank(table, TrayBudget with { MaxDepth = depth }).BestCandidate!;
                    Assert(best.Action.TrickInstanceId == Boost.InstanceId && best.Action.TargetCupIndex == five &&
                        best.WinProb == 1, $"Depth {depth} must force the opponent onto 10 at {five}");
                }
                var active = new ExpectiminimaxSolver().PickBestTargetCupForActiveSkill(
                    table with { Player = table.Player with { HandTricks = new[] { Pair } } }, Boost.RuleId,
                    new[] { 0, 1, 2 }, RuleConfig.NativeAutopilot, TrayBudget with { MaxDepth = 4, MaxNodes = 8000, MaxTimeMs = 120 });
                Assert(active?.Action.TargetCupIndex == five && active.WinProb == 1, "Active skill recovery must see the final drink");
            }
        }

        private static void Test_PendingGlass()
        {
            var table = Tray(new[] { 5, -3, 1 });
            table = table with { Player = table.Player with { Drunk = 27, Cap = 30 }, ForcedDrinksRemaining = 2 };
            var initial = Rank(table);
            Assert(At(initial, 0).ImmediateBustProb == 0 && At(initial, 0).ExpectedSelfDrunkDelta == 0, "First glass is not settled");
            var first = Ue5MemoryReader.PendingPlayerGlass(new CupSlot(0, true, 5), B(5), true, 1);
            var pending = table with { ForcedDrinksRemaining = 1, PendingGlassSlot = 0, Cups = new[] { first, table.Cups[1], table.Cups[2] } };
            var second = Rank(pending);
            Assert(second.BestCandidate!.Action.TargetCupIndex == 1 && At(second, 1).ExpectedSelfDrunkDelta == 2 &&
                At(second, 1).ImmediateBustProb == 0 && At(second, 2).ImmediateBustProb == 1, "27 + 5 - 3 must be 29; 27 + 5 + 1 must bust");
            AssertNear(At(initial, 0).WinProb, At(second, 1).WinProb, 1e-6, "Second snapshot must preserve first choice");
            var reverse = pending with { PendingGlassSlot = 1,
                Cups = new[] { table.Cups[0], table.Cups[1] with { Consumed = true }, table.Cups[2] } };
            AssertNear(At(second, 1).WinProb, At(Rank(reverse), 0).WinProb, 1e-6, "Pair result independent of selection order");
            var modified = pending with { Player = pending.Player with { Drunk = 0, DemonsLiverReduction = 2, BadBuzzAddition = 1, HalvePositiveGainThisTurn = true } };
            Assert(At(Rank(modified), 1).ExpectedSelfDrunkDelta == 1, "Apply modifiers to each glass, then (4 - 2) / 2 once");
            var waterFirst = reverse with { Player = pending.Player with { Drunk = 0 } };
            Assert(At(Rank(waterFirst), 0).ExpectedSelfDrunkDelta == 2, "Do not floor the water separately");
        }

        private static void Test_BlindPair()
        {
            var hidden = Ue5MemoryReader.PendingPlayerGlass(new CupSlot(0, true, 5, DrinkId: 90), B(5), false, 1);
            Assert(hidden.DrinkId == null && hidden.GetKnownBaseProofFor(Seat.Player, 1) == null, "SelectedBy must not expose an unopened glass");
            var table = Tray(new[] { 5, 1, -3 }) with
            {
                Player = new SeatState(Seat.Player, 27, 30), PendingGlassSlot = 0, ForcedDrinksRemaining = 1,
                Cups = new[] { hidden, new CupSlot(1, false), new CupSlot(2, false) }
            };
            var result = Rank(table);
            foreach (var c in result.RankedCandidates)
            {
                AssertNear(c.ImmediateBustProb, 1.0 / 3, 1e-6, "Only 5+1 busts among three equally likely pairs");
                AssertNear(c.ExpectedSelfDrunkDelta, 2, 1e-6, "Expected joint delta");
                AssertNear(result.CupPosteriors.Single(p => p.SlotIndex == c.Action.TargetCupIndex).BustProbIfSelfDrinks,
                    c.ImmediateBustProb, 1e-6, "Posterior risk must agree with joint settlement");
            }
            var blind = table with { ForcedDrinksRemaining = 2, PendingGlassSlot = null, Cups = MakeCups(3) };
            AssertNear(At(Rank(blind), 0).WinProb, result.BaselineWinProb, 1e-6, "No conditioning on the hidden first pick");
            var partial = table with
            {
                Femme = new SeatState(Seat.Femme, 32, 36),
                Cups = new[] { hidden, new CupSlot(1, false, 1), new CupSlot(2, false) }
            };
            var committed = Rank(partial);
            AssertNear(At(committed, 1).ImmediateBustProb, 0.5, 1e-6, "Known +1 may follow either 5 or water");
            AssertNear(At(committed, 2).ImmediateBustProb, 0, 1e-6, "Taking both unknown cups guarantees 5 - 3");
            var before = partial with { ForcedDrinksRemaining = 2, PendingGlassSlot = null,
                Cups = new[] { new CupSlot(0, false), partial.Cups[1], partial.Cups[2] } };
            AssertNear(At(Rank(before), 0).WinProb, committed.BaselineWinProb, 1e-6,
                "Maximize after averaging: the player cannot condition the second pick on unobserved water");
        }

        private static void Test_SixCards()
        {
            var hand = Enumerable.Range(1, 5).Select(i => Boost with { InstanceId = $"b{i}" }).Append(Pair).ToArray();
            var table = Tray(new[] { 1, 1, 1 }, hand) with { Femme = new SeatState(Seat.Femme, 0, 32) };
            var full = Rank(table);
            Assert(!full.Truncated && full.BaselineWinProb == 1 && full.BestCandidate!.Action.TrickInstanceId != Pair.InstanceId,
                "Five successive multipliers and Double-Fist must force the last glass to 32");
            var limited = Rank(table, rules: new RuleConfig(MaxTricksPerTurn: 3));
            Assert(limited.BaselineWinProb < 1, "An explicit three-card rule is still honored");
            Assert(Rank(table with { TricksUsedThisTurn = 5 }).AllLegalActions.Any(a => a.TrickInstanceId == Pair.InstanceId),
                "A fresh solve must allow a sixth skill after five live activations");
        }

        private static void Test_BudgetFairness()
        {
            var table = Tray(new[] { 1, 5, 1 }, Boost, Pair, Cool);
            var shallow = Rank(table, TrayBudget with { MaxDepth = 1 });
            var cut = Rank(table, TrayBudget with { MaxNodes = (int)shallow.NodesVisited + 2 });
            Assert(cut.Truncated && !cut.UsedMonteCarloFallback && cut.Assumptions.Contains("last_complete_depth_used"),
                "Partial random nodes must be discarded");
            Assert(cut.RankedCandidates.Select(c => (c.Action.ActionId, c.WinProb))
                .SequenceEqual(shallow.RankedCandidates.Select(c => (c.Action.ActionId, c.WinProb))), "Return only the complete pass");
            var tiny = TrayBudget with { MaxNodes = 4 };
            var normal = Rank(table, tiny);
            var reordered = Rank(table with { Player = table.Player with { HandTricks = table.Player.SafeHandTricks.Reverse().ToArray() } }, tiny);
            Assert(normal.UsedMonteCarloFallback && reordered.UsedMonteCarloFallback &&
                normal.RankedCandidates.All(c => reordered.RankedCandidates.Single(d => d.Action.ActionId == c.Action.ActionId).WinProb == c.WinProb),
                "A rollout round must score all root actions consistently under reordered candidates");
            var cancelled = new ExpectiminimaxSolver().Solve(table, Seat.Player, RuleConfig.Default, TrayBudget, new CancellationToken(true));
            Assert(cancelled.Truncated && !cancelled.UsedMonteCarloFallback && cancelled.NodesVisited == 0, "Cancelled search must not roll out");
        }
    }
}

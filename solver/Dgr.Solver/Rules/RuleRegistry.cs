using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;

namespace Dgr.Solver.Rules
{
    public sealed class RulePluginRegistry
    {
        private readonly Dictionary<string, ITrickRule> _tricks = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IFemmeRule> _femmeRules = new(StringComparer.OrdinalIgnoreCase);
        private readonly ITrickRule _unknownTrickFallback = new UnknownFallbackTrickRule();
        private readonly IFemmeRule _defaultFemmeRule = new StandardFemmeRule();

        public static RulePluginRegistry CreateDefault()
        {
            var reg = new RulePluginRegistry();

            // Register all 18 verified launch-day Femme Rules (+ standard "none")
            reg.RegisterFemmeRule(new StandardFemmeRule());
            foreach (FemmeRuleDefinition def in GameCatalog.FemmeRules)
            {
                reg.RegisterFemmeRule(new CatalogFemmeRule(def));
            }

            // Register all 10 verified launch-day active Player Tricks (+ backwards-compatible aliases)
            reg.RegisterTrick(new CheckTrickRule("check"));
            reg.RegisterTrick(new CheckTrickRule("inspect")); // Legacy alias
            reg.RegisterTrick(new DoubleFistTrickRule());
            reg.RegisterTrick(new CoolOffTrickRule());
            reg.RegisterTrick(new StabHandTrickRule());       // Legacy alias (-3 sober)
            reg.RegisterTrick(new DemonsBlessingTrickRule());
            reg.RegisterTrick(new BellOfConfusionTrickRule());
            reg.RegisterTrick(new BreakthroughTrickRule());
            reg.RegisterTrick(new DopingTrickRule());
            reg.RegisterTrick(new HeavenOrHellTrickRule());
            reg.RegisterTrick(new PukeyKissTrickRule());
            reg.RegisterTrick(new ResettingShotTrickRule());

            return reg;
        }

        public void RegisterTrick(ITrickRule rule) => _tricks[rule.RuleId] = rule;
        public void RegisterFemmeRule(IFemmeRule rule) => _femmeRules[rule.RuleId] = rule;

        public IReadOnlyCollection<string> RegisteredTrickIds => _tricks.Keys;
        public IReadOnlyCollection<string> RegisteredFemmeRuleIds => _femmeRules.Keys;

        public ITrickRule ResolveTrick(string ruleId, out bool isFallback)
        {
            if (!string.IsNullOrWhiteSpace(ruleId) && _tricks.TryGetValue(ruleId.Trim(), out ITrickRule? found))
            {
                isFallback = false;
                return found;
            }
            isFallback = true;
            return _unknownTrickFallback;
        }

        public IFemmeRule ResolveFemmeRule(string ruleId)
        {
            if (!string.IsNullOrWhiteSpace(ruleId) && _femmeRules.TryGetValue(ruleId.Trim(), out IFemmeRule? found))
            {
                return found;
            }
            return _defaultFemmeRule;
        }

        public static int ResolveEffectiveMultiplier(TableState state)
        {
            int mult = Math.Max(1, state.ActiveRule.ProofMultiplier);
            if (state.HasActiveFemmeRule("triple")) mult = Math.Max(mult, 3);
            else if (state.HasActiveFemmeRule("double")) mult = Math.Max(mult, 2);

            if (state.ComboRules != null)
            {
                foreach (ActiveFemmeRule r in state.ComboRules)
                {
                    if (r.ProofMultiplier > mult) mult = r.ProofMultiplier;
                }
            }
            return mult;
        }

        public int ResolveProofMultiplier(TableState state)
        {
            int mult = ResolveEffectiveMultiplier(state);
            foreach (ActiveFemmeRule r in state.AllActiveRules)
            {
                int rm = ResolveFemmeRule(r.RuleId).GetProofMultiplier(state);
                if (rm > mult) mult = rm;
            }
            return Math.Max(1, mult);
        }

        public int ResolveRequiredAlcoholAddition(TableState state)
        {
            return state.EffectiveRequiredAlcoholAddition;
        }
    }

    public static class TrickStateHelpers
    {
        public static int GetEffectiveCoinCost(TableState state, TrickCardInstance card)
        {
            if (card.AlreadyActivated) return 0;
            // Never double-charge TrickTax when live probe populates both card.CoinCost and state.TrickTaxCoinCost
            int cardCost = Math.Max(0, card.CoinCost);
            int taxCost = Math.Max(0, state.TrickTaxCoinCost);
            return Math.Max(cardCost, taxCost);
        }

        public static int ResolveLiveCardLevel(TableState state, Seat actor, TrickCardInstance card)
        {
            if (card.IsPassive) return Math.Clamp(card.Level, 1, 4);
            if (card.UnlockedLevel <= 0) return Math.Clamp(card.Level, 1, 4);

            TrickDefinition? def = GameCatalog.FindTrick(card.RuleId);
            if (def == null) return Math.Clamp(card.Level, 1, 4);

            SeatState seat = state.GetSeat(actor);
            return def.ResolveEffectiveLevel(
                unlockedRankZeroBased: Math.Clamp(card.UnlockedLevel - 1, 0, 3),
                playerAlcohol: seat.Drunk,
                seatCap: seat.Cap,
                reqMult: state.RequiredAlcoholMultiplier,
                reqAddition: state.EffectiveRequiredAlcoholAddition,
                soulOffset: state.SoulRequiredAlcoholOffset);
        }

        /// <summary>
        /// Exact C# mirror of BCS_CanUseTrick (0x144DEA6F0) returning EBCS_TrickUseDenyReason (0..8).
        /// </summary>
        public static TrickUseDenyReason EvaluateDenyReason(TableState state, Seat actor, TrickCardInstance card)
        {
            if (card == null) return TrickUseDenyReason.InvalidItem;
            if (card.IsPassive ||
                card.UsesLeft <= 0 ||
                string.Equals(card.RuleId, "demons_liver", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(card.RuleId, "bad_buzz", StringComparison.OrdinalIgnoreCase))
            {
                return TrickUseDenyReason.NotSelectable;
            }
            if (card.IsSealed) return TrickUseDenyReason.Sealed;

            bool requiresUnopened = card.RequiresUnopenedGlass ||
                string.Equals(card.RuleId, "check", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(card.RuleId, "inspect", StringComparison.OrdinalIgnoreCase);
            if (requiresUnopened)
            {
                int totalUnconsumed = 0;
                int unopenedCount = 0;
                foreach (CupSlot c in state.Cups)
                {
                    if (c.Consumed) continue;
                    totalUnconsumed++;
                    if (!c.GetKnownBaseProofFor(actor, state.CupOrderEpoch).HasValue)
                    {
                        unopenedCount++;
                    }
                }
                if (totalUnconsumed > 0 && unopenedCount == 0)
                {
                    return TrickUseDenyReason.NoTargetGlass;
                }
            }

            SeatState seat = state.GetSeat(actor);
            int req = card.GetEffectiveMinDrunkReq(
                seat.Cap,
                state.EffectiveRequiredAlcoholAddition,
                state.RequiredAlcoholMultiplier,
                state.SoulRequiredAlcoholOffset);
            if (seat.Drunk < req)
            {
                return TrickUseDenyReason.RequiredAlcohol;
            }

            if (state.RequirePlayerAlcoholAtLeastFemme && actor == Seat.Player && state.Player.Drunk < state.Femme.Drunk)
            {
                return TrickUseDenyReason.FamRestriction;
            }

            if (!string.IsNullOrWhiteSpace(state.LockedTrickRuleId) &&
                !string.Equals(state.LockedTrickRuleId, card.RuleId, StringComparison.OrdinalIgnoreCase))
            {
                return TrickUseDenyReason.TrickTypeLocked;
            }

            int effectiveCoinCost = GetEffectiveCoinCost(state, card);
            if (effectiveCoinCost > 0)
            {
                int availableCoins = seat.Coins - Math.Max(0, state.ReservedTrickTaxCoins);
                if (seat.Coins < 0 || availableCoins < effectiveCoinCost)
                {
                    return TrickUseDenyReason.CoinShortage;
                }
            }

            return TrickUseDenyReason.None;
        }

        public static string FormatDenyReasonZh(TrickUseDenyReason reason, int reqAlcohol = 0, int coinCost = 0) => reason switch
        {
            TrickUseDenyReason.None => string.Empty,
            TrickUseDenyReason.NotSelectable => "被动状态卡",
            TrickUseDenyReason.Sealed => "已被「禁止」封印",
            TrickUseDenyReason.NoTargetGlass => "场上已无未翻开酒杯",
            TrickUseDenyReason.RequiredAlcohol => $"醉酒度不足(需≥{reqAlcohol})",
            TrickUseDenyReason.FamRestriction => "需玩家醉酒度≥梵",
            TrickUseDenyReason.TrickTypeLocked => "已被「限制」锁定同种卡",
            TrickUseDenyReason.CoinShortage => $"硬币不足(诡计税需{coinCost}币)",
            _ => "当前不可用"
        };

        public static bool MeetsBasicGate(TableState state, Seat actor, TrickCardInstance card, RuleConfig config)
        {
            if (state.Phase != TurnPhase.TrickAndDrink) return false;
            if (card.AlreadyActivated) return true;
            if (state.ForcedDrinksRemaining > 0) return false; // Already in glass-selection sub-phase
            if (state.TricksUsedThisTurn >= config.MaxTricksPerTurn) return false;
            if (card.IsFaceDown && string.Equals(card.RuleId, "facedown_hidden", StringComparison.OrdinalIgnoreCase)) return false;

            return EvaluateDenyReason(state, actor, card) == TrickUseDenyReason.None;
        }

        public static TableState ConsumeTrickCard(TableState state, Seat actor, TrickCardInstance card, bool consumesTurn)
        {
            SeatState seat = state.GetSeat(actor);
            var nextHand = new List<TrickCardInstance>(seat.SafeHandTricks.Count);
            bool consumed = false;
            foreach (TrickCardInstance item in seat.SafeHandTricks)
            {
                if (!consumed && string.Equals(item.InstanceId, card.InstanceId, StringComparison.Ordinal))
                {
                    consumed = true;
                    if (item.UsesLeft > 1)
                    {
                        nextHand.Add(item with { UsesLeft = item.UsesLeft - 1 });
                    }
                    continue;
                }
                nextHand.Add(item);
            }

            int effectiveCoinCost = GetEffectiveCoinCost(state, card);
            int nextCoins = effectiveCoinCost > 0 && seat.Coins >= 0
                ? Math.Max(0, seat.Coins - effectiveCoinCost)
                : seat.Coins;

            string? nextLocked = state.LockedTrickRuleId;
            if (string.IsNullOrWhiteSpace(nextLocked) && state.HasActiveFemmeRule("limit"))
            {
                nextLocked = card.RuleId;
            }

            SeatState updatedSeat = seat with { Coins = nextCoins, HandTricks = nextHand, PlannedTricks = seat.PlannedTricks + 1 };
            TableState nextState = state.WithSeat(updatedSeat) with { LockedTrickRuleId = nextLocked };

            return consumesTurn
                ? nextState.WithSeatActedThisTray(actor) with
                {
                    CurrentActor = actor.Opponent(),
                    TurnIndex = state.TurnIndex + 1,
                    TricksUsedThisTurn = 0
                }
                : nextState with
                {
                    TricksUsedThisTurn = state.TricksUsedThisTurn + (card.AlreadyActivated ? 0 : 1)
                };
        }
    }

    // ── Femme Rules (18 verified rules + Standard) ───────────────────────────────

    public sealed class StandardFemmeRule : IFemmeRule
    {
        public string RuleId => "none";
        public int GetProofMultiplier(TableState state) => Math.Max(1, state.ActiveRule.ProofMultiplier);
        public int GetCoinMultiplier(TableState state) => Math.Max(1, state.ActiveRule.CoinMultiplier);
    }

    public sealed class CatalogFemmeRule : IFemmeRule
    {
        private readonly FemmeRuleDefinition _def;
        public CatalogFemmeRule(FemmeRuleDefinition def) => _def = def;

        public string RuleId => _def.RuleId;
        public int GetProofMultiplier(TableState state) => Math.Max(_def.ProofMultiplier, state.ActiveRule.ProofMultiplier);
        public int GetCoinMultiplier(TableState state) => Math.Max(_def.CoinMultiplier, state.ActiveRule.CoinMultiplier);
        public int GetRequiredAlcoholAddition(TableState state) => _def.RequiredAlcoholAddition;
        public bool InvertsFemmeAlcohol => _def.InvertsFemmeAlcohol;
        public bool RequiresOverkillToFinishFemme => _def.RequiresOverkillToFinishFemme;
        public bool AppliesFemmesBlessingPenalty => _def.AppliesFemmesBlessingPenalty;
    }

    // ── 1. Check / Inspect (DA_SkillItemV2_0001) ─────────────────────────────────

    /// <summary>
    /// 「查验」（Check / legacy alias: inspect）：查看 1 只未知酒杯度数；
    /// Lv.2/3/4 另有 30%/60%/90% 概率额外随机辨认 1 杯。
    /// </summary>
    public sealed class CheckTrickRule : ITrickRule
    {
        public CheckTrickRule(string ruleId = "check") => RuleId = ruleId;

        public string RuleId { get; }
        public TargetKind TargetKind => TargetKind.UnknownCup;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!TrickStateHelpers.MeetsBasicGate(state, actor, card, config)) return false;
            if (!targetCup.HasValue) return false;
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
            if (cup == null || cup.Consumed) return false;
            // In-game rule: Check only targets unopened glasses (never an already-revealed glass)
            return !cup.GetKnownBaseProofFor(actor, state.CupOrderEpoch).HasValue;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!targetCup.HasValue) return true;
            int mult = RulePluginRegistry.ResolveEffectiveMultiplier(state);
            PosteriorAnalysis post = PosteriorCalculator.Compute(state, actor, mult, config);
            CupPosterior? target = post.CupPosteriors.FirstOrDefault(p => p.SlotIndex == targetCup.Value);
            return target == null || target.Consumed || target.KnownBaseProof.HasValue;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!targetCup.HasValue) return Array.Empty<OutcomeBranch>();

            int mult = RulePluginRegistry.ResolveEffectiveMultiplier(state);
            PosteriorAnalysis post = PosteriorCalculator.Compute(state, actor, mult, config);
            CupPosterior? targetPost = post.CupPosteriors.FirstOrDefault(p => p.SlotIndex == targetCup.Value);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, ConsumesTurn);

            if (targetPost == null || targetPost.Consumed || targetPost.KnownBaseProof.HasValue)
            {
                return new[] { new OutcomeBranch(1.0, afterConsume, $"验{targetCup.Value}号杯(已知无新信息)") };
            }

            Dictionary<int, double> baseDist = PosteriorCalculator.BuildDistribution(post.UnobservedBaseProofs);
            if (baseDist.Count == 0)
            {
                return new[] { new OutcomeBranch(1.0, afterConsume, $"验{targetCup.Value}号杯(酒池为空)") };
            }

            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            double extraRevealProb = Math.Clamp(liveLv, 1, 4) switch
            {
                2 => 0.30,
                3 => 0.60,
                4 => 0.90,
                _ => 0.0
            };

            var branches = new List<OutcomeBranch>(baseDist.Count * 2);
            foreach (KeyValuePair<int, double> kv in baseDist.OrderBy(k => k.Key))
            {
                CupSlot? slotObj = afterConsume.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
                var updatedCups = afterConsume.Cups
                    .Select(c => c.SlotIndex == targetCup.Value
                        ? c.WithPrivateKnowledge(actor, kv.Key, afterConsume.CupOrderEpoch)
                        : c)
                    .ToList();

                TableState revealedOne = afterConsume with { Cups = updatedCups };
                int eff = TableMath.ComputeEffectiveProof(kv.Key, mult, slotObj?.SafeMultiplier ?? 1, slotObj?.CupProofOffset ?? 0, config.AllowNegativeCupDelta);

                if (extraRevealProb <= 0.0)
                {
                    branches.Add(new OutcomeBranch(kv.Value, revealedOne, $"查出{targetCup.Value}号杯为{eff}度"));
                    continue;
                }

                // Lv.2+ bonus reveal on another unknown cup (if one exists and has remaining ambiguity)
                PosteriorAnalysis postAfterOne = PosteriorCalculator.Compute(revealedOne, actor, mult, config);
                CupPosterior? otherUnknown = postAfterOne.CupPosteriors.FirstOrDefault(p => !p.Consumed && !p.KnownBaseProof.HasValue);
                if (otherUnknown == null || postAfterOne.UnobservedBaseProofs.Count == 0)
                {
                    branches.Add(new OutcomeBranch(kv.Value, revealedOne, $"查出{targetCup.Value}号杯为{eff}度"));
                    continue;
                }

                if (extraRevealProb < 0.999)
                {
                    branches.Add(new OutcomeBranch(kv.Value * (1.0 - extraRevealProb), revealedOne, $"查出{targetCup.Value}号杯为{eff}度"));
                }

                Dictionary<int, double> secondDist = PosteriorCalculator.BuildDistribution(postAfterOne.UnobservedBaseProofs);
                foreach (KeyValuePair<int, double> kv2 in secondDist.OrderBy(k => k.Key))
                {
                    var cups2 = revealedOne.Cups
                        .Select(c => c.SlotIndex == otherUnknown.SlotIndex
                            ? c.WithPrivateKnowledge(actor, kv2.Key, revealedOne.CupOrderEpoch)
                            : c)
                        .ToList();
                    branches.Add(new OutcomeBranch(
                        kv.Value * extraRevealProb * kv2.Value,
                        revealedOne with { Cups = cups2 },
                        $"查出{targetCup.Value}号杯({eff}度)+额外查出{otherUnknown.SlotIndex}号杯"
                    ));
                }
            }
            return branches;
        }
    }

    // Backwards-compatible alias class name for existing unit tests
    public sealed class InspectTrickRule : ITrickRule
    {
        private readonly CheckTrickRule _inner = new("inspect");
        public string RuleId => _inner.RuleId;
        public TargetKind TargetKind => _inner.TargetKind;
        public bool ConsumesTurn => _inner.ConsumesTurn;
        public bool CanExecute(TableState s, Seat a, TrickCardInstance c, int? t, RuleConfig cfg) => _inner.CanExecute(s, a, c, t, cfg);
        public bool IsSpendsOnly(TableState s, Seat a, TrickCardInstance c, int? t, RuleConfig cfg) => _inner.IsSpendsOnly(s, a, c, t, cfg);
        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState s, Seat a, TrickCardInstance c, int? t, RuleConfig cfg) => _inner.ExpandOutcomes(s, a, c, t, cfg);
    }

    // ── 2. Double-Fist (DA_SkillItemV2_0002) ─────────────────────────────────────

    /// <summary>
    /// 「双杯双饮」（Double-Fist）：选定 2 杯饮用，立即进入选杯环节；
    /// Lv.2/3/MAX 有 10%/25%/50% 概率使醉酒度上升量减半。
    /// </summary>
    public sealed class DoubleFistTrickRule : ITrickRule
    {
        public string RuleId => "double_fist";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config) && state.UnconsumedCupCount >= 2;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config) => false;

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            double halveProb = Math.Clamp(liveLv, 1, 4) switch
            {
                2 => 0.10,
                3 => 0.25,
                4 => 0.50,
                _ => 0.0
            };

            TableState normalNext = afterConsume with { ForcedDrinksRemaining = 2 };
            if (halveProb <= 0.0)
            {
                return new[] { new OutcomeBranch(1.0, normalNext, "双杯双饮：本回合须连喝2杯") };
            }

            SeatState halvedSeat = afterConsume.GetSeat(actor) with { HalvePositiveGainThisTurn = true };
            TableState halvedNext = afterConsume.WithSeat(halvedSeat) with { ForcedDrinksRemaining = 2 };
            return new[]
            {
                new OutcomeBranch(1.0 - halveProb, normalNext, "双杯双饮：连喝2杯(未触发减半)"),
                new OutcomeBranch(halveProb, halvedNext, "双杯双饮：连喝2杯(醉酒增量减半)")
            };
        }
    }

    // ── 3. Cool Off (DA_SkillItemV2_0003) & Legacy StabHand ──────────────────────

    /// <summary>
    /// 「冷静」（Cool Off）：实证冰锥醒酒——自身醉酒度 -8/-8/-8/-10，同时永久醉酒度上限 -3/-2/-1/-1。
    /// </summary>
    public sealed class CoolOffTrickRule : ITrickRule
    {
        public string RuleId => "cool_off";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config) && state.GetSeat(actor).Cap > 0;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            SeatState seat = state.GetSeat(actor);
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            int capPenalty = Math.Clamp(liveLv, 1, 4) switch { 1 => 3, 2 => 2, _ => 1 };
            return seat.Drunk <= 0 && seat.Cap > capPenalty;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            SeatState seat = afterConsume.GetSeat(actor);
            int lv = Math.Clamp(liveLv, 1, 4);
            int sober = state.CoolOffAlcoholOverride > 0 ? state.CoolOffAlcoholOverride : (lv >= 4 ? 10 : 8);
            int capPenalty = lv switch { 1 => 3, 2 => 2, _ => 1 };

            int nextDrunk = Math.Max(0, seat.Drunk - sober);
            AlcoholCapacity before = seat.Capacity ?? new AlcoholCapacity(seat.Cap);
            AlcoholCapacity after = before with { PersistentDelta = (int)Math.Max(int.MinValue, (long)before.PersistentDelta - capPenalty) };
            int rawNextCap = Math.Max(0, seat.Cap + (after.Effective - before.Effective));
            seat = seat with { Capacity = after };
            if (rawNextCap <= 0)
            {
                // Verified BCS_IsTrickOveruseSelfDestructPending (0x144DEF890): dropping AlcoholMax < 1 triggers END_050 self-destruct!
                TableState selfDestruct = afterConsume.WithSeat(seat with { Drunk = nextDrunk, Cap = 0 });
                return new[] { new OutcomeBranch(1.0, selfDestruct, "⚠️冷静将使酒量上限归零，触发「自我亵渎」自爆结局！") };
            }

            TableState nextState = afterConsume.WithSeat(seat with { Drunk = nextDrunk, Cap = rawNextCap });
            return new[] { new OutcomeBranch(1.0, nextState, $"冷静：醉酒度-{seat.Drunk - nextDrunk}，永久上限-{capPenalty}") };
        }
    }

    /// <summary>遗留别名（PV 演示版 -3 无上限惩罚，保留兼容现有测试）。</summary>
    public sealed class StabHandTrickRule : ITrickRule
    {
        public const int DefaultSoberAmount = 3;
        public string RuleId => "stab_hand";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config);
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return state.GetSeat(actor).Drunk <= 0;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            SeatState seat = afterConsume.GetSeat(actor);
            int sober = DefaultSoberAmount * Math.Max(1, card.Level);
            int nextDrunk = Math.Max(0, seat.Drunk - sober);
            TableState nextState = afterConsume.WithSeat(seat with { Drunk = nextDrunk });
            return new[] { new OutcomeBranch(1.0, nextState, $"扎手醒酒-{seat.Drunk - nextDrunk}点") };
        }
    }

    // ── 4. Demon's Blessing (DA_SkillItemV2_0004) ────────────────────────────────

    /// <summary>
    /// 「恶魔的祝福」（Demon's Blessing）：使所选 1 杯酒度数变为 2x / 3x / 4x / 5x。
    /// </summary>
    public sealed class DemonsBlessingTrickRule : ITrickRule
    {
        public string RuleId => "demons_blessing";
        public TargetKind TargetKind => TargetKind.UnconsumedCup;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!TrickStateHelpers.MeetsBasicGate(state, actor, card, config) || !targetCup.HasValue) return false;
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
            return cup != null && !cup.Consumed;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config) => false;

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!targetCup.HasValue) return Array.Empty<OutcomeBranch>();
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            int factor = Math.Clamp(liveLv, 1, 4) + 1; // Lv1=2x, Lv2=3x, Lv3=4x, Lv4=5x

            // MultiplyAlcohol opens the glass to the caster. Branch only on information actually revealed.
            var branches = new List<OutcomeBranch>();
            foreach (var (proof, probability) in PosteriorCalculator.DrawDistribution(state, actor, targetCup.Value))
            {
                var nextCups = afterConsume.Cups.Select(c => c.SlotIndex == targetCup.Value
                    ? c.WithPrivateKnowledge(actor, proof, state.CupOrderEpoch) with
                        { CupProofMultiplier = (int)Math.Min(int.MaxValue, (long)c.SafeMultiplier * factor) }
                    : c).ToArray();
                branches.Add(new OutcomeBranch(probability, afterConsume with { Cups = nextCups },
                    $"恶魔的祝福：{targetCup.Value}号杯度数×{factor}，揭杯{proof}°"));
            }
            return branches;
        }
    }

    // ── 5. Bell of Confusion (DA_SkillItemV2_0005) ───────────────────────────────

    /// <summary>
    /// 「错乱之钟」（Bell of Confusion）：使用后立即进入玩家选杯环节（玩家仍须先选 1 杯自己喝，不可继续用卡）；
    /// 若成功（50% / 70% / 90% / 100%），换手后令梵连喝余下 2 杯酒（不弃置第 3 杯）。
    /// </summary>
    public sealed class BellOfConfusionTrickRule : ITrickRule
    {
        public string RuleId => "bell_of_confusion";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config) && state.UnconsumedCupCount >= 2;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            // If opponent already acted this tray or fewer than 3 cups remain before player picks, opponent cannot drink 2 extra cups
            return state.HasActedThisTray(actor.Opponent()) || state.UnconsumedCupCount < 3;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            double failProb = Math.Clamp(liveLv, 1, 4) switch
            {
                1 => 0.50,
                2 => 0.30,
                3 => 0.10,
                _ => 0.0
            };

            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            bool oppCanTakeTwo = !state.HasActedThisTray(actor.Opponent()) && state.UnconsumedCupCount >= 3;

            // Player still picks 1 glass immediately (ForcedDrinksRemaining=1); on success, opponent must drink 2 glasses!
            TableState successState = afterConsume with
            {
                ForcedDrinksRemaining = 1,
                PendingOpponentForcedDrinks = oppCanTakeTwo ? 2 : 0
            };

            if (!oppCanTakeTwo || failProb <= 0.0)
            {
                return new[]
                {
                    new OutcomeBranch(1.0, successState, oppCanTakeTwo
                        ? "错乱之钟生效：自己选1杯后梵须连喝2杯"
                        : "错乱之钟：余杯不足3杯或梵本盘已选杯")
                };
            }

            // On failure: player still proceeds directly to pick their own 1 cup; opponent takes normal 1 cup
            TableState failState = afterConsume with
            {
                ForcedDrinksRemaining = 1,
                PendingOpponentForcedDrinks = 0
            };
            return new[]
            {
                new OutcomeBranch(1.0 - failProb, successState, "错乱之钟生效：自己选1杯后梵须连喝2杯"),
                new OutcomeBranch(failProb, failState, "错乱之钟失效：仍各自选1杯")
            };
        }
    }

    // ── 6. Breakthrough (DA_SkillItemV2_0006) ────────────────────────────────────

    /// <summary>
    /// 「碎杯破局」（Breakthrough）：砸碎所选 1 杯并跳过己方本回合选杯（立即轮到对手）。
    /// </summary>
    public sealed class BreakthroughTrickRule : ITrickRule
    {
        public string RuleId => "breakthrough";
        public TargetKind TargetKind => TargetKind.UnconsumedCup;
        public bool ConsumesTurn => true;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!TrickStateHelpers.MeetsBasicGate(state, actor, card, config) || !targetCup.HasValue) return false;
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
            return cup != null && !cup.Consumed;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config) => false;

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!targetCup.HasValue) return Array.Empty<OutcomeBranch>();

            if (!state.Cups.Any(c => c.SlotIndex == targetCup && !c.Consumed)) return Array.Empty<OutcomeBranch>();
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: true);
            Dictionary<int, double> baseDist = PosteriorCalculator.DrawDistribution(state, actor, targetCup.Value);

            if (baseDist.Count == 0)
            {
                var nextCups = afterConsume.Cups
                    .Select(c => c.SlotIndex == targetCup.Value ? c with { Consumed = true } : c)
                    .ToList();
                return new[] { new OutcomeBranch(1.0, afterConsume with { Cups = nextCups }, $"碎杯破局：砸碎{targetCup.Value}号杯并跳过选杯") };
            }

            var branches = new List<OutcomeBranch>(baseDist.Count);
            foreach (KeyValuePair<int, double> kv in baseDist.OrderBy(k => k.Key))
            {
                List<BottleSpec> nextPool = PosteriorCalculator.RemoveOneBottleByBaseProof(afterConsume.RemainingPool, kv.Key);
                var nextCups = afterConsume.Cups
                    .Select(c => c.SlotIndex == targetCup.Value
                        ? c with { Consumed = true, PublicKnownBaseProof = kv.Key }
                        : c)
                    .ToList();

                branches.Add(new OutcomeBranch(
                    kv.Value,
                    afterConsume with { RemainingPool = nextPool, Cups = nextCups },
                    $"碎杯破局：砸碎{targetCup.Value}号杯(原{kv.Key}度)并跳过选杯"
                ));
            }
            return branches;
        }
    }

    // ── 7. Doping (DA_SkillItemV2_0007) ──────────────────────────────────────────

    /// <summary>
    /// 「兴奋剂」（Doping）：按本轮已喝杯数抽取等量「恶魔之肝 Lv.1~MAX」，每张使正度数酒醉酒度上升量 -1/-2/-3/-4（持续2回合）。
    /// </summary>
    public sealed class DopingTrickRule : ITrickRule
    {
        public string RuleId => "doping";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config);
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return state.GetSeat(actor).GlassesDrunkThisMatch <= 0;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            SeatState seat = afterConsume.GetSeat(actor);
            int lv = Math.Clamp(liveLv, 1, 4);
            int stacks = Math.Clamp(seat.GlassesDrunkThisMatch, 0, 6);
            if (stacks <= 0)
            {
                return new[] { new OutcomeBranch(1.0, afterConsume, "兴奋剂：本轮尚未饮酒，抽取0张恶魔之肝") };
            }
            int reduction = lv * stacks;
            SeatState boosted = seat with
            {
                DemonsLiverReduction = seat.EffectiveLiverReduction + reduction,
                BadBuzzAddition = seat.EffectiveBadBuzzAddition,
                DrinkDeltaModifier = seat.NetPositiveDrinkModifier - reduction
            };
            return new[] { new OutcomeBranch(1.0, afterConsume.WithSeat(boosted), $"兴奋剂：按已喝{stacks}杯获{stacks}张恶魔之肝(正度数酒增醉-{reduction})") };
        }
    }

    // ── 8. Heaven or Hell (DA_SkillItemV2_0008) ──────────────────────────────────

    /// <summary>
    /// 「天堂地狱」（Heaven or Hell）：抛硬币将所选 1 杯变为「水(-3)」或「地狱生命之水(+9)」。
    /// 关键规则：不消耗本回合选杯机会、不强制饮用该杯——变水可自饮醒酒，变 +9° 可改喝其他安全杯并留作陷阱。
    /// 同步按真实先验分布扣除被替换的原杯酒瓶，并以己方视角知情（匹配反编译 BCS_SelectGlass 对非中杯随机选杯行为）。
    /// </summary>
    public sealed class HeavenOrHellTrickRule : ITrickRule
    {
        public static bool AimForWater(int drunk, int cap, int femmeDrunk, int femmeCap,
            bool demonsDecree, TacticalObjective objective, int overkillMargin)
        {
            if (objective == TacticalObjective.LoseHeavyBust) return false;
            if (demonsDecree || (cap > 0 && cap - drunk < 8) || femmeCap <= 0) return true;
            int gap = femmeCap - femmeDrunk;
            return gap > 9 && !(objective == TacticalObjective.WinOverkill && gap + Math.Max(1, overkillMargin) <= 28);
        }

        private static bool WantsWater(TableState state, RuleConfig config) =>
            AimForWater(state.Player.Drunk, state.Player.Cap, state.Femme.Drunk, state.Femme.Cap,
                state.HasActiveFemmeRule("demons_decree"), config.Objective, state.OverkillMargin);

        internal static CoinIntent? Intent(TableState state, Seat actor, RuleConfig config) =>
            actor == Seat.Player && config.CoinAimSuccess > 0.5
                ? new(WantsWater(state, config), Math.Min(1, config.CoinAimSuccess)) : null;

        public string RuleId => "heaven_or_hell";
        public TargetKind TargetKind => TargetKind.UnconsumedCup;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!TrickStateHelpers.MeetsBasicGate(state, actor, card, config) || !targetCup.HasValue) return false;
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
            return cup != null && !cup.Consumed;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (actor != Seat.Player || config.CoinAimSuccess <= 0.5 || !targetCup.HasValue) return false;
            CupSlot? cup = state.Cups.FirstOrDefault(c => c.SlotIndex == targetCup.Value);
            if (cup == null || cup.SafeMultiplier != 1) return false;
            bool water = WantsWater(state, config);
            int? known = cup.GetKnownBaseProofFor(actor, state.CupOrderEpoch);
            if (known == null)
            {
                var dist = PosteriorCalculator.DrawDistribution(state, actor, targetCup.Value);
                if (dist.Count == 1) known = dist.Keys.First();
            }
            return known == (water ? -3 : 9)
                && (!cup.DrinkId.HasValue || cup.DrinkId == (water ? 30 : 40));
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            if (!targetCup.HasValue) return Array.Empty<OutcomeBranch>();

            if (!state.Cups.Any(c => c.SlotIndex == targetCup && !c.Consumed)) return Array.Empty<OutcomeBranch>();

            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);

            // Branch over exact prior distribution of the replaced cup (known bottle or unobserved multiset)
            Dictionary<int, double> priorDist = PosteriorCalculator.DrawDistribution(state, actor, targetCup.Value);

            if (priorDist.Count == 0)
            {
                priorDist[1] = 1.0;
            }

            BottleSpec water = GameCatalog.FindDrink(30)!.ToBottleSpec();
            BottleSpec hell = GameCatalog.FindDrink(40)!.ToBottleSpec();
            CoinIntent? intent = Intent(state, actor, config);
            double waterChance = intent == null ? 0.5 : intent.WantFront ? intent.AimSuccess : 1 - intent.AimSuccess;
            var branches = new List<OutcomeBranch>(priorDist.Count * 2);

            foreach (KeyValuePair<int, double> kv in priorDist.OrderBy(k => k.Key))
            {
                List<BottleSpec> poolWithoutPrior = PosteriorCalculator.RemoveOneBottleByBaseProof(afterConsume.RemainingPool, kv.Key);

                var poolWater = new List<BottleSpec>(poolWithoutPrior) { water };
                var cupsWater = afterConsume.Cups
                    .Select(c => c.SlotIndex == targetCup.Value
                        ? (c with { PublicKnownBaseProof = null, PrivateKnowledge = null, CupProofMultiplier = 1, DrinkId = 30 })
                            .WithPrivateKnowledge(actor, -3, afterConsume.CupOrderEpoch)
                        : c)
                    .ToList();

                var poolHell = new List<BottleSpec>(poolWithoutPrior) { hell };
                var cupsHell = afterConsume.Cups
                    .Select(c => c.SlotIndex == targetCup.Value
                        ? (c with { PublicKnownBaseProof = null, PrivateKnowledge = null, CupProofMultiplier = 1, DrinkId = 40 })
                            .WithPrivateKnowledge(actor, 9, afterConsume.CupOrderEpoch)
                        : c)
                    .ToList();

                if (waterChance > 0) branches.Add(new OutcomeBranch(
                    kv.Value * waterChance,
                    afterConsume with { RemainingPool = poolWater, Cups = cupsWater },
                    $"天堂地狱→{targetCup.Value}号杯(原{kv.Key}°)变为水(-3°)"
                ));
                if (waterChance < 1) branches.Add(new OutcomeBranch(
                    kv.Value * (1 - waterChance),
                    afterConsume with { RemainingPool = poolHell, Cups = cupsHell },
                    $"天堂地狱→{targetCup.Value}号杯(原{kv.Key}°)变为地狱生命之水(+9°)"
                ));
            }

            return branches;
        }
    }

    // ── 9. Pukey Kiss (DA_SkillItemV2_0009) ──────────────────────────────────────

    /// <summary>
    /// 「呕吐之吻」（Pukey Kiss）：必要醉酒度为相对上限 [-4, -3, -2, -1]；
    /// 将本回合己方上升的全部醉酒度转嫁给梵·醺儿，并立即进入选杯阶段；
    /// 下次抽牌后手牌仅剩 (Lv - 1) 张查验（Lv.1=0, Lv.2=1, Lv.3=2, Lv.MAX=3）。
    /// </summary>
    public sealed class PukeyKissTrickRule : ITrickRule
    {
        public string RuleId => "pukey_kiss";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public static bool IsHeld(TrickCardInstance card) =>
            !card.IsPassive && !card.IsFaceDown && card.UsesLeft > 0 &&
            string.Equals(card.RuleId, "pukey_kiss", StringComparison.OrdinalIgnoreCase);

        // Project only intoxication. A higher reading cannot lift a seal, pay tax or undo a type lock.
        public static int? ReachableGate(TableState state)
        {
            var player = state.Player;
            int? best = null;
            foreach (var card in player.SafeHandTricks)
            {
                if (!IsHeld(card) || card.IsSealed) continue;
                int gate = card.GetEffectiveMinDrunkReq(player.Cap, state.EffectiveRequiredAlcoholAddition,
                    state.RequiredAlcoholMultiplier, state.SoulRequiredAlcoholOffset);
                if (state.RequirePlayerAlcoholAtLeastFemme) gate = Math.Max(gate, state.Femme.Drunk);
                if (TableMath.IsBust(gate, player.Cap, state.LethalCondition) || gate >= best) continue;
                var atGate = player.Drunk >= gate ? state : state.WithSeat(player with { Drunk = gate });
                if (TrickStateHelpers.EvaluateDenyReason(atGate, Seat.Player, card) == TrickUseDenyReason.None)
                    best = gate;
            }
            return best;
        }

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return !card.IsFaceDown && TrickStateHelpers.MeetsBasicGate(state, actor, card, config) && state.UnconsumedCupCount >= 1;
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config) => false;

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = Math.Clamp(TrickStateHelpers.ResolveLiveCardLevel(state, actor, card), 1, 4);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            int keptChecks = Math.Max(0, liveLv - 1);
            var nextDrawHand = new List<TrickCardInstance>(keptChecks);
            for (int i = 0; i < keptChecks; i++)
            {
                nextDrawHand.Add(new TrickCardInstance($"pk_chk_{state.TurnIndex}_{i}", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1));
            }
            SeatState seat = afterConsume.GetSeat(actor) with
            {
                RedirectGainToOpponentThisTurn = true,
                // ForcedDrinksRemaining=1 blocks playing these on current turn; leaf valuation credits Lv.2..MAX's 1..3 retained Checks!
                HandTricks = nextDrawHand
            };
            TableState next = afterConsume.WithSeat(seat) with { ForcedDrinksRemaining = 1 };
            string handNote = keptChecks == 0 ? "下抽手牌清空" : $"下抽保留{keptChecks}张查验";
            return new[] { new OutcomeBranch(1.0, next, $"呕吐之吻：本回合增醉全转嫁给梵({handNote})") };
        }
    }

    // ── 10. Resetting Shot (DA_SkillItemV2_0010) ─────────────────────────────────

    /// <summary>
    /// 「重置一饮」（Resetting Shot）：其余主动酒诡手牌全部变为随机卡（被动恶魔之肝/烂醉不变）；
    /// Lv.2/3/MAX 有 25%/50%/100% 额外得 1 张查验。
    /// 建模时如实将原有其他主动手牌替换为中性随机占位卡，避免误判“保留原好牌+白嫖查验”。
    /// </summary>
    public sealed class ResettingShotTrickRule : ITrickRule
    {
        public string RuleId => "resetting_shot";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config);
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            int otherActive = state.GetSeat(actor).SafeHandTricks
                .Count(t => !t.IsPassive && !string.Equals(t.InstanceId, card.InstanceId, StringComparison.Ordinal));
            return liveLv <= 1 && otherActive == 0;
        }

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            int liveLv = TrickStateHelpers.ResolveLiveCardLevel(state, actor, card);
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, consumesTurn: false);
            double bonusCheckProb = Math.Clamp(liveLv, 1, 4) switch
            {
                2 => 0.25,
                3 => 0.50,
                4 => 1.00,
                _ => 0.0
            };

            SeatState seat = afterConsume.GetSeat(actor);
            // Replace all remaining active tricks with neutral random-card placeholders (preserving passives per 0x144E05170)
            var rerolledHand = new List<TrickCardInstance>(seat.SafeHandTricks.Count + 1);
            int idx = 0;
            foreach (TrickCardInstance item in seat.SafeHandTricks)
            {
                if (item.IsPassive)
                {
                    rerolledHand.Add(item);
                }
                else
                {
                    rerolledHand.Add(new TrickCardInstance(
                        $"rst_rand_{state.TurnIndex}_{idx++}",
                        "random_rerolled",
                        "随机酒诡卡",
                        Level: 1,
                        MinDrunkReq: 2,
                        CoinCost: 0,
                        UsesLeft: 1,
                        IsSealed: false,
                        IsFaceDown: false));
                }
            }

            TableState rerolledState = afterConsume.WithSeat(seat with { HandTricks = rerolledHand });
            if (bonusCheckProb <= 0.0)
            {
                return new[] { new OutcomeBranch(1.0, rerolledState, "重置一饮：其余主动手牌重洗为随机卡") };
            }

            var withCheckHand = new List<TrickCardInstance>(rerolledHand)
            {
                new TrickCardInstance($"rst_chk_{state.TurnIndex}", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1)
            };
            TableState bonusState = afterConsume.WithSeat(seat with { HandTricks = withCheckHand });

            if (bonusCheckProb >= 0.999)
            {
                return new[] { new OutcomeBranch(1.0, bonusState, "重置一饮：其余主动手牌重洗并必得1张查验") };
            }

            return new[]
            {
                new OutcomeBranch(bonusCheckProb, bonusState, "重置一饮：其余主动手牌重洗并额外得1张查验"),
                new OutcomeBranch(1.0 - bonusCheckProb, rerolledState, "重置一饮：其余主动手牌重洗(未额外获查验)")
            };
        }
    }

    // ── Unknown Fallback ─────────────────────────────────────────────────────────

    public sealed class UnknownFallbackTrickRule : ITrickRule
    {
        public string RuleId => "unknown_fallback";
        public TargetKind TargetKind => TargetKind.None;
        public bool ConsumesTurn => false;

        public bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            return TrickStateHelpers.MeetsBasicGate(state, actor, card, config);
        }

        public bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config) => false;

        public IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config)
        {
            TableState afterConsume = TrickStateHelpers.ConsumeTrickCard(state, actor, card, ConsumesTurn);
            return new[] { new OutcomeBranch(1.0, afterConsume, $"未建模酒诡({card.RuleId})保守占位") };
        }
    }
}

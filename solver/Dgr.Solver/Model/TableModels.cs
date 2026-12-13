using System;
using System.Collections.Generic;
using System.Linq;

namespace Dgr.Solver.Model
{
    public enum Seat : byte
    {
        Player = 0,
        Femme = 1
    }

    public static class SeatExtensions
    {
        public static Seat Opponent(this Seat seat) => seat == Seat.Player ? Seat.Femme : Seat.Player;
        public static string ToProtocolId(this Seat seat) => seat == Seat.Player ? "player" : "femme";
    }

    public enum TurnPhase : byte
    {
        Unknown = 0,
        BottleRackSetup,
        TrickAndDrink,
        FemmeRuleReveal,
        RoundSettling,
        BarExploration
    }

    public enum LethalCondition : byte
    {
        /// <summary>Verified from UBCS_DrinkerStatusComponent::WouldBustOnDrink (0x144DA8FD0): max(0, cur + delta) >= AlcoholMax.</summary>
        GreaterOrEqualCap = 0,
        StrictlyGreaterThanCap = 1
    }

    /// <summary>Exact 1-to-1 mirror of EBCS_TrickUseDenyReason from BCS_CanUseTrick (0x144DEA6F0).</summary>
    public enum TrickUseDenyReason : byte
    {
        None = 0,
        InvalidItem = 1,
        NotSelectable = 2,
        RequiredAlcohol = 3,
        FamRestriction = 4,
        TrickTypeLocked = 5,
        CoinShortage = 6,
        Sealed = 7,
        NoTargetGlass = 8
    }

    public sealed record BottleSpec(
        string BottleId,
        string LabelZh,
        int BaseProof,
        bool IsSpecial = false,
        IReadOnlyList<string>? Tags = null,
        int? DrinkId = null,
        int RewardCoins = 1
    )
    {
        public IReadOnlyList<string> SafeTags => Tags ?? Array.Empty<string>();
    }

    public sealed record CupKnowledge(
        Seat Observer,
        int ObservedBaseProof,
        int ObservedAtEpoch
    );

    public sealed record CupSlot(
        int SlotIndex,
        bool Consumed,
        int? PublicKnownBaseProof = null,
        int CupProofOffset = 0,
        IReadOnlyList<CupKnowledge>? PrivateKnowledge = null,
        int CupProofMultiplier = 1,
        int? DrinkId = null
    )
    {
        public IReadOnlyList<CupKnowledge> SafePrivateKnowledge => PrivateKnowledge ?? Array.Empty<CupKnowledge>();
        public int SafeMultiplier => CupProofMultiplier <= 0 ? 1 : CupProofMultiplier;

        public int? GetKnownBaseProofFor(Seat observer, int currentCupOrderEpoch)
        {
            if (PublicKnownBaseProof.HasValue)
            {
                return PublicKnownBaseProof.Value;
            }

            IReadOnlyList<CupKnowledge> list = SafePrivateKnowledge;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                CupKnowledge k = list[i];
                if (k.Observer == observer && k.ObservedAtEpoch == currentCupOrderEpoch)
                {
                    return k.ObservedBaseProof;
                }
            }
            return null;
        }

        public CupSlot WithPrivateKnowledge(Seat observer, int baseProof, int epoch)
        {
            var next = new List<CupKnowledge>(SafePrivateKnowledge.Count + 1);
            foreach (CupKnowledge k in SafePrivateKnowledge)
            {
                if (k.ObservedAtEpoch == epoch && k.Observer != observer)
                {
                    next.Add(k);
                }
            }
            next.Add(new CupKnowledge(observer, baseProof, epoch));
            return this with { PrivateKnowledge = next };
        }
    }

    public sealed record TrickCardInstance(
        string InstanceId,
        string RuleId,
        string DisplayNameZh,
        int Level = 1,
        int MinDrunkReq = 0,
        int CoinCost = 0,
        int UsesLeft = 1,
        string? RawDescZh = null,
        bool UsesOffsetFromCap = false,
        bool IsSealed = false,
        bool IsFaceDown = false,
        int UnlockedLevel = 0,
        bool IsPassive = false,
        bool RequiresUnopenedGlass = false,
        int AutoRemoveRemainTurn = 0,
        TrickUseDenyReason DenyReason = TrickUseDenyReason.None,
        ulong DataAssetPtr = 0
    )
    {
        public int EffectiveUnlockedLevel => UnlockedLevel > 0 ? Math.Clamp(UnlockedLevel, 1, 4) : Math.Clamp(Level, 1, 4);
        internal bool AlreadyActivated { get; init; }

        /// <summary>
        /// Computes Lv.1 minimum alcohol requirement matching BCS_CanUseTrick (0x144DEA6F0) +
        /// BCS_GetRankRequiredAlcoholTable (0x144DCCF20).
        /// </summary>
        public int GetEffectiveMinDrunkReq(int seatCap, int requiredAlcoholAddition = 0, float requiredAlcoholMultiplier = 1.0f, int soulOffset = 0)
        {
            int baseReq = UsesOffsetFromCap
                ? (seatCap > 0 ? Math.Max(0, seatCap + MinDrunkReq) : 0)
                : Math.Max(0, MinDrunkReq);
            float safeMult = float.IsFinite(requiredAlcoholMultiplier) && requiredAlcoholMultiplier >= 0f ? requiredAlcoholMultiplier : 1.0f;
            int scaled = (int)Math.Round(baseReq * safeMult, MidpointRounding.AwayFromZero);
            int total = requiredAlcoholAddition + scaled;
            if (soulOffset != 0)
            {
                total = Math.Max(0, total + soulOffset);
            }
            return Math.Max(0, total);
        }
    }

    // The progression delta survives a tray/round. The director penalty applies after the rule ceiling.
    public sealed record AlcoholCapacity(
        int LevelBase, int PersistentDelta = 0, int PersistentSoul = 0,
        int RoundSoul = 0, int MatchPenalty = 0, int Ceiling = int.MaxValue)
    {
        public int CarryOver => (int)Math.Clamp((long)LevelBase + PersistentDelta + PersistentSoul, 0, int.MaxValue);
        public int Effective => (int)Math.Clamp(Math.Clamp(
            (long)LevelBase + PersistentDelta + PersistentSoul + RoundSoul, 0, Math.Max(0, Ceiling)) - MatchPenalty, 0, int.MaxValue);
    }

    public sealed record SeatState(
        Seat Seat,
        int Drunk,
        int Cap,
        int Coins = -1,
        IReadOnlyList<TrickCardInstance>? HandTricks = null,
        IReadOnlyList<string>? ActiveStatuses = null,
        int DrinkDeltaModifier = 0,
        bool RedirectGainToOpponentThisTurn = false,
        bool HalvePositiveGainThisTurn = false,
        int GlassesDrunkThisMatch = 0,
        int DemonsLiverReduction = 0,
        int BadBuzzAddition = 0,
        AlcoholCapacity? Capacity = null
    )
    {
        public IReadOnlyList<TrickCardInstance> SafeHandTricks => HandTricks ?? Array.Empty<TrickCardInstance>();
        public IReadOnlyList<string> SafeActiveStatuses => ActiveStatuses ?? Array.Empty<string>();
        public int Margin => Cap - Drunk;
        internal int PlannedTricks { get; init; }

        /// <summary>Effective non-negative Demon's Liver reduction (compatible with both explicit & legacy DrinkDeltaModifier).</summary>
        public int EffectiveLiverReduction =>
            (DemonsLiverReduction > 0 || BadBuzzAddition > 0)
                ? Math.Max(0, DemonsLiverReduction)
                : Math.Max(0, -DrinkDeltaModifier);

        /// <summary>Effective non-negative Bad Buzz addition (compatible with both explicit & legacy DrinkDeltaModifier).</summary>
        public int EffectiveBadBuzzAddition =>
            (DemonsLiverReduction > 0 || BadBuzzAddition > 0)
                ? Math.Max(0, BadBuzzAddition)
                : Math.Max(0, DrinkDeltaModifier);

        /// <summary>Net modifier for positive-ABV drinks (= BadBuzz - Demon's Liver).</summary>
        public int NetPositiveDrinkModifier => EffectiveBadBuzzAddition - EffectiveLiverReduction;
    }

    public sealed record ActiveFemmeRule(
        string RuleId,
        string DisplayNameZh,
        int ProofMultiplier = 1,
        int CoinMultiplier = 1,
        string? RawDescZh = null
    )
    {
        public static readonly ActiveFemmeRule None = new("none", "常规规则", 1, 1);
    }

    public sealed record BottleRackPreview(
        IReadOnlyList<BottleSpec> Bottles,
        int RerollCoinCost,
        int ProjectedCoinReward,
        bool CanReroll,
        int FreeRerollsRemaining = 0,
        int RerollsUsedThisTurn = 0
    );

    public sealed record FemmeRuleSuggestionPreview(
        ActiveFemmeRule PrimaryRule,
        IReadOnlyList<ActiveFemmeRule>? ComboRules,
        int ChangeCoinCost,
        bool CanChange,
        int ChangesUsedThisTurn = 0
    )
    {
        public bool CanAffordChange(int coins) => CanChange && (ChangeCoinCost == 0 || (ChangeCoinCost > 0 && coins >= ChangeCoinCost));
    }

    public sealed record SoulChoicePreview(
        string SoulKey,
        string NameZh,
        string Category,
        int EffectiveCoinCost,
        string EffectDescZh,
        bool CanAcquire,
        bool IsCursed = false,
        bool IsKeySoul = false,
        bool IsSingleRound = false,
        bool AlreadyOwned = false,
        int SpotId = 0,
        string? SpotLabelZh = null
    );

    public sealed record SearchRadarTarget(
        int SpotId,
        string SpotLabelZh,
        string SoulKey,
        string SoulNameZh,
        string Category,
        int EffectiveCoinCost,
        string EffectDescZh,
        int PriorityScore,
        bool IsCursed = false,
        bool IsKeySoul = false,
        string? RecommendReasonZh = null,
        string TargetKind = "soul",
        bool HasMemo = false
    );

    public sealed record BarExplorationSnapshot(
        bool IsWinSearch,
        int RemainingSearchCount,
        int MaxSearchCount,
        int GameLevel,
        IReadOnlyList<string> OwnedKeyItems,
        int OwnedUniqueSoulCount = 0,
        int PendingNextRoundSoulCount = 0,
        SoulChoicePreview? ActiveSoulChoice = null,
        bool RadarEnabled = false,
        IReadOnlyList<SearchRadarTarget>? RadarTargets = null,
        int OwnedCursedSoulCount = 0,
        bool BarDrinkUsed = false,
        bool FamInRoom = false,
        int OneNightCount = 0,
        bool LustSoulUnlocked = false,
        int SeenPaintingCount = 0,
        bool SeenFamRoomPainting = false,
        bool SeenToiletPainting = false,
        bool SeenBarPainting = false,
        bool PandoraEndingAchieved = false,
        bool OneNightEndingAchieved = false,
        bool TripDeathEndingAchieved = false,
        bool TripDeathArmed = false,
        bool IsChallengeMode = false,
        int ActiveUnfoundRabbitCount = 0,
        IReadOnlyList<string>? AdvisoriesZh = null,
        IReadOnlyList<int>? AchievedEndingIds = null,
        bool OwnsLustSoul1 = false,
        int RemainLp = -1
    );

    public sealed record DiscardCardCandidate(
        int HandIndex,
        string InstanceId,
        string RuleId,
        string DisplayNameZh,
        double KeepValue,
        bool RecommendDiscard,
        string ReasonZh
    );

    public sealed record DiscardPlan(
        int RequiredDiscardCount,
        int CurrentHandCount,
        int HandLimit,
        int ProjectedCoinReward,
        IReadOnlyList<DiscardCardCandidate> RankedDiscardFirst,
        string SummaryZh
    );

    public sealed record TableState(
        int RoundIndex,
        int TurnIndex,
        int CupOrderEpoch,
        TurnPhase Phase,
        Seat CurrentActor,
        SeatState Player,
        SeatState Femme,
        ActiveFemmeRule ActiveRule,
        IReadOnlyList<BottleSpec> RemainingPool,
        IReadOnlyList<CupSlot> Cups,
        LethalCondition LethalCondition = LethalCondition.GreaterOrEqualCap,
        BottleRackPreview? RackPreview = null,
        int SkullsRemainingPlayer = -1,
        int SkullsRemainingFemme = -1,
        int TricksUsedThisTurn = 0,
        IReadOnlyList<ActiveFemmeRule>? ComboRules = null,
        int FamRuleGauge = 0,
        int FamRuleGaugeMax = 3,
        int OverkillMargin = 10,
        int TrickTaxCoinCost = 0,
        int RequiredAlcoholAddition = 0,
        bool PlayerWonCoinFlip = true,
        int ForcedDrinksRemaining = 0,
        string? LockedTrickRuleId = null,
        bool PlayerActedThisTray = false,
        bool FemmeActedThisTray = false,
        bool RequirePlayerAlcoholAtLeastFemme = false,
        float RequiredAlcoholMultiplier = 1.0f,
        int SoulRequiredAlcoholOffset = 0,
        int ReservedTrickTaxCoins = 0,
        bool IsReverseGlassSelect = false,
        int CoolOffAlcoholOverride = 0,
        int PendingOpponentForcedDrinks = 0,
        int? PlayerTrayMaxProof = null,
        int? FemmeTrayMaxProof = null,
        FemmeRuleSuggestionPreview? RuleSuggestion = null,
        BarExplorationSnapshot? Exploration = null,
        // MainGameSubsystem.WasTrickUsedThisRound(9), set at PostApply even when the transfer is zero.
        bool PukeyKissUsedThisRound = false,
        int PlayerHandLimit = 5,
        int PlayerBaseHandLimit = 5,
        int PlayerSoulHandLimitBonus = 0,
        int DiscardRewardCoinsPerCard = 0,
        // Already selected, unavailable to pick again, but still in RemainingPool until joint settlement.
        int? PendingGlassSlot = null
    )
    {
        // Search-only draw credit. A revealed drink is not a playable card before the next draw.
        internal bool AsmorettoDrawPending { get; init; }

        /// <summary>
        /// Dynamic effective player hand limit matching BCS_Progress_GetHandLimit (0x144E07E00):
        /// max(0, ProgressSubsystem->BaseHandLimit (+0x234) + SoulSubsystem->PersistentHandLimitBonus (+0x250)).
        /// </summary>
        public int EffectivePlayerHandLimit =>
            PlayerHandLimit > 0 ? PlayerHandLimit : Math.Max(0, PlayerBaseHandLimit + PlayerSoulHandLimitBonus);

        /// <summary>Total cards occupying hand slots (CurrentSkillItems.Num(), counting both active and passive cards).</summary>
        public int PlayerTotalHandCount => Player.SafeHandTricks.Count(t => t.UsesLeft > 0);

        /// <summary>Exact mirror of BCS_Progress_GetHandOverflowCount (0x144E07E30): max(0, TotalHandCount - HandLimit).</summary>
        public int PlayerHandOverflowCount =>
            EffectivePlayerHandLimit > 0 ? Math.Max(0, PlayerTotalHandCount - EffectivePlayerHandLimit) : 0;

        /// <summary>Exact mirror of BCS_Progress_GetRemainingHandCapacity (0x144E085A0): max(0, HandLimit - TotalHandCount).</summary>
        public int PlayerRemainingHandCapacity =>
            EffectivePlayerHandLimit > 0 ? Math.Max(0, EffectivePlayerHandLimit - PlayerTotalHandCount) : 0;

        public IEnumerable<ActiveFemmeRule> AllActiveRules
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(ActiveRule.RuleId) && !string.Equals(ActiveRule.RuleId, "none", StringComparison.OrdinalIgnoreCase))
                {
                    yield return ActiveRule;
                }
                if (ComboRules != null)
                {
                    foreach (ActiveFemmeRule r in ComboRules)
                    {
                        if (!string.IsNullOrWhiteSpace(r.RuleId) && !string.Equals(r.RuleId, "none", StringComparison.OrdinalIgnoreCase))
                        {
                            yield return r;
                        }
                    }
                }
            }
        }

        public bool HasActiveFemmeRule(string ruleId)
        {
            foreach (ActiveFemmeRule r in AllActiveRules)
            {
                if (string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Effective required alcohol addition without double-counting Brain Fog (+20) when live probe already read +0x488.
        /// </summary>
        public int EffectiveRequiredAlcoholAddition =>
            HasActiveFemmeRule("brain_fog")
                ? Math.Max(RequiredAlcoholAddition, 20)
                : RequiredAlcoholAddition;

        public SeatState GetSeat(Seat seat) => seat == Seat.Player ? Player : Femme;

        public TableState WithSeat(SeatState updated)
        {
            return updated.Seat == Seat.Player
                ? this with { Player = updated }
                : this with { Femme = updated };
        }

        public bool IsBust(Seat seat)
        {
            SeatState s = GetSeat(seat);
            if (s.Cap <= 0) return true; // Verified BCS_IsTrickOveruseSelfDestructPending (0x144DEF890): Cap < 1 triggers END_050 self-destruct
            if (seat == Seat.Femme && HasActiveFemmeRule("last_call"))
            {
                int margin = Math.Max(1, OverkillMargin);
                return s.Drunk >= s.Cap + margin;
            }
            return TableMath.IsBust(s.Drunk, s.Cap, LethalCondition);
        }

        public bool IsFemmeOverkill()
        {
            if (IsBust(Seat.Player)) return false;
            int margin = Math.Max(1, OverkillMargin);
            return Femme.Drunk >= Femme.Cap + margin;
        }

        public int UnconsumedCupCount => Cups.Count(c => !c.Consumed);

        public bool HasActedThisTray(Seat seat) => seat == Seat.Player ? PlayerActedThisTray : FemmeActedThisTray;

        public TableState WithSeatActedThisTray(Seat seat) => seat == Seat.Player
            ? this with { PlayerActedThisTray = true }
            : this with { FemmeActedThisTray = true };

        /// <summary>True once both seats have completed their glass pick(s)/skip on the current tray.</summary>
        public bool IsTrayComplete => PlayerActedThisTray && FemmeActedThisTray && ForcedDrinksRemaining <= 0 && PendingOpponentForcedDrinks <= 0;

        /// <summary>Increments CupOrderEpoch and clears all stale private knowledge (shuffle/swap invariant).</summary>
        public TableState WithShuffledCups()
        {
            var cleared = Cups.Select(c => c with { PrivateKnowledge = Array.Empty<CupKnowledge>() }).ToList();
            return this with
            {
                CupOrderEpoch = CupOrderEpoch + 1,
                Cups = cleared
            };
        }
    }

    public static class TableMath
    {
        public static bool IsBust(int drunk, int cap, LethalCondition condition)
        {
            if (cap <= 0) return true;
            return condition == LethalCondition.GreaterOrEqualCap
                ? drunk >= cap
                : drunk > cap;
        }

        public static int ComputeEffectiveProof(int baseProof, int proofMultiplier, int cupOffset, bool allowNegativeDelta)
        {
            return ComputeEffectiveProof(baseProof, proofMultiplier, cupMultiplier: 1, cupOffset, allowNegativeDelta);
        }

        /// <summary>
        /// Exact port of per-glass alcohol clamp [-99, 99] in BCS_Drink_sub (0x144DA7670).
        /// </summary>
        public static int ComputeEffectiveProof(int baseProof, int ruleMultiplier, int cupMultiplier, int cupOffset, bool allowNegativeDelta)
        {
            int rm = ruleMultiplier <= 0 ? 1 : ruleMultiplier;
            int cm = cupMultiplier <= 0 ? 1 : cupMultiplier;
            int raw = (int)Math.Clamp((long)baseProof * rm * cm + cupOffset, -99, 99);
            return allowNegativeDelta ? raw : Math.Max(0, raw);
        }

        public static int PerGlassDelta(SeatState drinker, int proof, bool invert)
        {
            if (invert) return -proof;
            if (proof > 0) return Math.Clamp(proof + drinker.NetPositiveDrinkModifier, 0, 99);
            // Water ignores Demon's Liver, but not Bad Buzz.
            return proof < 0 ? Math.Clamp(proof + drinker.EffectiveBadBuzzAddition, -99, 99) : 0;
        }

        // BCS_Drink_sub applies per-glass modifiers first, then result effects and the floor once.
        public static int ApplyDrinkDelta(
            SeatState drinker,
            int effectiveProof,
            bool invertForDemonsDecree,
            bool lastCallActive,
            int overkillMargin,
            LethalCondition lethal,
            out bool busted,
            out bool triggeredLastCallReset,
            int pendingDelta = 0)
        {
            triggeredLastCallReset = false;
            int delta = pendingDelta + PerGlassDelta(drinker, effectiveProof, invertForDemonsDecree);
            if (delta > 0 && drinker.HalvePositiveGainThisTurn) delta /= 2;
            if (drinker.RedirectGainToOpponentThisTurn) delta = 0;

            // Verified UBCS_DrinkerStatusComponent::WouldBustOnDrink floor clamp at 0
            int nextDrunk = Math.Max(0, drinker.Drunk + delta);

            if (lastCallActive && drinker.Seat == Seat.Femme)
            {
                int margin = Math.Max(1, overkillMargin);
                if (nextDrunk >= drinker.Cap + margin)
                {
                    busted = true;
                    return nextDrunk;
                }
                if (IsBust(nextDrunk, drinker.Cap, lethal))
                {
                    nextDrunk = Math.Max(0, drinker.Cap - 6);
                    busted = false;
                    triggeredLastCallReset = true;
                    return nextDrunk;
                }
                busted = false;
                return nextDrunk;
            }

            busted = IsBust(nextDrunk, drinker.Cap, lethal);
            return nextDrunk;
        }
    }
}

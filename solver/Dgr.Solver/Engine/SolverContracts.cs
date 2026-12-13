using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Rules;

namespace Dgr.Solver.Engine
{
    public enum OpponentModel : byte
    {
        Optimal = 0,
        Heuristic = 1,
        CanonicalScripted = 2,
        UniformRandom = 3
    }

    public enum RiskTag : byte
    {
        Safe = 0,
        InfoGain = 1,
        Balanced = 2,
        Gamble = 3,
        LethalRisk = 4
    }

    public sealed record SolveBudget(
        int MaxNodes = 200_000,
        int MaxDepth = 8,
        int MaxTimeMs = 25,
        int TopK = 5,
        OpponentModel Opponent = OpponentModel.Optimal,
        double RiskAppetite = 0.0,
        TacticalObjective Objective = TacticalObjective.WinNormal,
        EndingRoutePlan? ActiveEndingPlan = null
    )
    {
        public static readonly SolveBudget Default = new();
    }

    public enum CupKnowledgeSource : byte
    {
        Unknown = 0,
        Revealed = 1,
        Deduced = 2
    }

    public static class CupKnowledgeSourceExtensions
    {
        public static string ToProtocolId(this CupKnowledgeSource source) => source switch
        {
            CupKnowledgeSource.Revealed => "revealed",
            CupKnowledgeSource.Deduced => "deduced",
            _ => "unknown"
        };
    }

    public sealed record CupPosterior(
        int SlotIndex,
        bool Consumed,
        int? KnownBaseProof,
        int? KnownEffectiveProof,
        double ExpectedEffectiveProof,
        double BustProbIfSelfDrinks,
        double BustProbIfOppDrinks,
        IReadOnlyDictionary<int, double> ProofDistribution,
        CupKnowledgeSource KnowledgeSource = CupKnowledgeSource.Unknown
    );

    public sealed record ActionEvaluation(
        SolverAction Action,
        double WinProb,
        double ImmediateBustProb,
        double ExpectedSelfDrunkDelta,
        double ExpectedOppDrunkDelta,
        bool SpendsOnly,
        RiskTag RiskTag,
        string ShortReasonZh
    )
    {
        internal LineValue Line { get; init; }
    }

    // Secondary costs follow the entire continuation, including chance branches.
    internal readonly record struct LineValue(
        double Score, double CapLoss, double Bust, double Cards, double Coins, double Drunk)
    {
        public LineValue Add(LineValue other, double weight) => new(
            Score + other.Score * weight, CapLoss + other.CapLoss * weight, Bust + other.Bust * weight,
            Cards + other.Cards * weight, Coins + other.Coins * weight, Drunk + other.Drunk * weight);

        public int CompareCost(LineValue other)
        {
            int diff = Math.Round(CapLoss, 6).CompareTo(Math.Round(other.CapLoss, 6));
            if (diff == 0) diff = Math.Round(Bust, 6).CompareTo(Math.Round(other.Bust, 6));
            if (diff == 0) diff = Math.Round(Cards, 6).CompareTo(Math.Round(other.Cards, 6));
            if (diff == 0) diff = Math.Round(Coins, 6).CompareTo(Math.Round(other.Coins, 6));
            if (diff == 0) diff = Math.Round(Drunk, 6).CompareTo(Math.Round(other.Drunk, 6));
            return diff;
        }
    }

    public sealed record SolveReport(
        Seat ActingSeat,
        double BaselineWinProb,
        IReadOnlyList<ActionEvaluation> RankedCandidates,
        IReadOnlyList<SolverAction> AllLegalActions,
        IReadOnlyList<CupPosterior> CupPosteriors,
        long NodesVisited,
        int ElapsedMs,
        bool Truncated,
        bool UsedMonteCarloFallback,
        IReadOnlyList<string> Assumptions
    )
    {
        public ActionEvaluation? BestCandidate => RankedCandidates.Count > 0 ? RankedCandidates[0] : null;
    }

    public interface IShotTrickSolver
    {
        SolveReport Solve(
            TableState state,
            Seat actingSeat,
            RuleConfig rules,
            SolveBudget budget,
            CancellationToken ct = default);
    }

    /// <summary>12-tag abstract emotion vocabulary shared with PROTOCOL.md (zero raw game asset leakage).</summary>
    public enum EmotionTag : byte
    {
        Neutral = 0,
        Thinking = 1,
        Smug = 2,
        Teasing = 3,
        Excited = 4,
        DrunkTipsy = 5,
        DrunkWasted = 6,
        Shocked = 7,
        Flustered = 8,
        Annoyed = 9,
        Nauseous = 10,
        Defeated = 11
    }

    public enum FallbackReason : byte
    {
        None = 0,
        StaleTurnToken = 1,
        IllegalAction = 2,
        Timeout = 3,
        Disconnected = 4
    }

    public sealed record ValidatedDecision(
        string ExecutedActionId,
        EmotionTag Emotion,
        string SanitizedLine,
        bool FallbackUsed,
        FallbackReason FallbackReason,
        bool RejectedStaleTurn
    );

    /// <summary>
    /// 5-layer anti-hallucination guardrail matching PROTOCOL.md §5.
    /// </summary>
    public static class DecisionValidator
    {
        public const int MaxLineLength = 80;

        private static readonly Dictionary<string, EmotionTag> EmotionLookup = new(StringComparer.OrdinalIgnoreCase)
        {
            ["neutral"] = EmotionTag.Neutral,
            ["thinking"] = EmotionTag.Thinking,
            ["smug"] = EmotionTag.Smug,
            ["teasing"] = EmotionTag.Teasing,
            ["excited"] = EmotionTag.Excited,
            ["drunk_tipsy"] = EmotionTag.DrunkTipsy,
            ["drunk_wasted"] = EmotionTag.DrunkWasted,
            ["shocked"] = EmotionTag.Shocked,
            ["flustered"] = EmotionTag.Flustered,
            ["annoyed"] = EmotionTag.Annoyed,
            ["nauseous"] = EmotionTag.Nauseous,
            ["defeated"] = EmotionTag.Defeated
        };

        public static EmotionTag ParseEmotionTag(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return EmotionTag.Neutral;
            return EmotionLookup.TryGetValue(raw.Trim(), out EmotionTag tag) ? tag : EmotionTag.Neutral;
        }

        public static string ToProtocolString(EmotionTag tag) => tag switch
        {
            EmotionTag.Thinking => "thinking",
            EmotionTag.Smug => "smug",
            EmotionTag.Teasing => "teasing",
            EmotionTag.Excited => "excited",
            EmotionTag.DrunkTipsy => "drunk_tipsy",
            EmotionTag.DrunkWasted => "drunk_wasted",
            EmotionTag.Shocked => "shocked",
            EmotionTag.Flustered => "flustered",
            EmotionTag.Annoyed => "annoyed",
            EmotionTag.Nauseous => "nauseous",
            EmotionTag.Defeated => "defeated",
            _ => "neutral"
        };

        public static string SanitizeLine(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(Math.Min(raw.Length, MaxLineLength));
            foreach (char ch in raw)
            {
                if (char.IsControl(ch))
                {
                    if (ch == '\n' || ch == '\r' || ch == '\t')
                    {
                        if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    }
                    continue;
                }
                sb.Append(ch);
                if (sb.Length >= MaxLineLength) break;
            }
            return sb.ToString().Trim();
        }

        public static ValidatedDecision ValidateAndResolve(
            string? incomingTurnToken,
            string expectedTurnToken,
            string? incomingActionId,
            IReadOnlyCollection<string> legalActionIds,
            string? incomingEmotionTag,
            string? incomingLine,
            string fallbackActionId)
        {
            if (!string.Equals(incomingTurnToken, expectedTurnToken, StringComparison.Ordinal))
            {
                return new ValidatedDecision(
                    ExecutedActionId: string.Empty,
                    Emotion: EmotionTag.Neutral,
                    SanitizedLine: string.Empty,
                    FallbackUsed: false,
                    FallbackReason: FallbackReason.StaleTurnToken,
                    RejectedStaleTurn: true
                );
            }

            EmotionTag emotion = ParseEmotionTag(incomingEmotionTag);
            string line = SanitizeLine(incomingLine);

            if (!string.IsNullOrWhiteSpace(incomingActionId))
            {
                foreach (string legal in legalActionIds)
                {
                    if (string.Equals(legal, incomingActionId, StringComparison.Ordinal))
                    {
                        return new ValidatedDecision(
                            ExecutedActionId: legal,
                            Emotion: emotion,
                            SanitizedLine: line,
                            FallbackUsed: false,
                            FallbackReason: FallbackReason.None,
                            RejectedStaleTurn: false
                        );
                    }
                }
            }

            return new ValidatedDecision(
                ExecutedActionId: fallbackActionId,
                Emotion: emotion,
                SanitizedLine: string.Empty, // Drop potentially hallucinated banter that referenced an illegal action
                FallbackUsed: true,
                FallbackReason: FallbackReason.IllegalAction,
                RejectedStaleTurn: false
            );
        }
    }
}

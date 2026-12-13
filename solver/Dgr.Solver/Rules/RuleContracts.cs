using System.Collections.Generic;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;

namespace Dgr.Solver.Rules
{
    public enum ActionKind : byte
    {
        DrinkCup = 0,
        UseTrick = 1,
        RackReroll = 2,
        RackConfirm = 3,
        RuleAccept = 4,
        RuleReroll = 5,
        SoulAccept = 6,
        SoulReject = 7
    }

    public enum TargetKind : byte
    {
        None = 0,
        UnconsumedCup = 1,
        UnknownCup = 2,
        AnyCup = 3,
        SelfSeat = 4,
        OpponentSeat = 5
    }

    public sealed record RuleConfig(
        bool AllowNegativeCupDelta = true,
        bool AllowSelfTargetChoice = false,
        int MaxTricksPerTurn = int.MaxValue,
        /// <summary>
        /// Verified v1.0.0 rule: each 3-glass tray ends once both seats complete their pick(s)
        /// (or skip via Breakthrough / Bell of Confusion), discarding the unpicked 3rd glass
        /// rather than forcing a third drink on the same tray.
        /// </summary>
        bool DiscardUnpickedCupsAfterBothAct = true,
        double CoinAimSuccess = 0.5
    )
    {
        public static readonly RuleConfig Default = new();
        // 28/28 observed native inputs inside the target frame window, with one pseudocount per face.
        // Estimate of input timing, not a guarantee that the game accepted the input.
        public static readonly RuleConfig NativeAutopilot = new(CoinAimSuccess: 29.0 / 30);
        internal TacticalObjective Objective { get; init; }
    }

    public sealed record CoinIntent(bool WantFront, double AimSuccess);

    public sealed record SolverAction(
        string ActionId,
        ActionKind Kind,
        string LabelZh,
        int? TargetCupIndex = null,
        string? TrickInstanceId = null,
        Seat? TargetSeat = null,
        CoinIntent? Coin = null
    );

    public sealed record OutcomeBranch(
        double Probability,
        TableState NextState,
        string BranchNoteZh
    );

    public interface ITrickRule
    {
        string RuleId { get; }
        TargetKind TargetKind { get; }
        bool ConsumesTurn { get; }

        bool CanExecute(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config);
        bool IsSpendsOnly(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config);
        IReadOnlyList<OutcomeBranch> ExpandOutcomes(TableState state, Seat actor, TrickCardInstance card, int? targetCup, RuleConfig config);
    }

    public interface IFemmeRule
    {
        string RuleId { get; }
        int GetProofMultiplier(TableState state);
        int GetCoinMultiplier(TableState state);
        int GetRequiredAlcoholAddition(TableState state) => 0;
        bool InvertsFemmeAlcohol => false;
        bool RequiresOverkillToFinishFemme => false;
        bool AppliesFemmesBlessingPenalty => false;
    }
}

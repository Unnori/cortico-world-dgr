using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;

namespace Dgr.Ue5Probe
{
    public sealed record SolverAdviceItem(
        int Rank,
        string ActionId,
        string LabelZh,
        double WinProb,
        double ImmediateBustProb,
        double ExpectedSelfDrunkDelta,
        string RiskTag,
        string ReasonZh
    )
    {
        internal CoinIntent? Coin { get; init; }
    }

    public sealed record UiFocusTelemetry(
        bool ActorSelectionEnabled,
        int ActorInputMode,
        int? SelectedCupSlot,
        string? SelectedActorClass,
        string? SelectedActorName,
        string? ActiveWidgetClass,
        string? ActiveSubWidgetClass,
        string? ActiveInputContext,
        bool AllowDirectionalInput,
        bool AllowSelectInput,
        bool AllowReturnInput,
        bool WaitingInputCooldown,
        string? FocusedButtonText,
        int? FocusedChoiceIndex,
        int ChoiceCount,
        IReadOnlyList<string>? ChoiceTexts,
        string? HandChoiceSide,
        bool DialogueVisible,
        bool DialogueWaitingForNext,
        int DialogueRequestId,
        string? DialogueText,
        bool IsSettingConfirmModalOpen,
        bool IsGameMenuOpen,
        bool IsDangerSaveResetModal,
        bool IsDifficultySelectOpen
    );

    internal sealed record FemmeCup(int Slot, bool Consumed, int Multiplier, int? KnownProof);

    public sealed record LiveSnapshot(
        bool ProcessFound,
        bool InMatch,
        string SceneLabel,
        int GameLevel,
        int Round,
        int Turn,
        int CupOrderEpoch,
        string Phase,
        string CurrentActor,
        int PlayerDrunk,
        int PlayerCap,
        int PlayerCoins,
        bool PlayerBusted,
        int FemmeDrunk,
        int FemmeCap,
        bool FemmeBusted,
        int FamRuleGauge,
        ActiveFemmeRule ActiveRule,
        IReadOnlyList<ActiveFemmeRule> ComboRules,
        IReadOnlyList<TrickCardInstance> PlayerTricks,
        IReadOnlyList<BottleSpec> RemainingPool,
        IReadOnlyList<CupPosterior> CupPosteriors,
        int RawPhase = 0,
        bool WonCoinFlip = false,
        bool PlayerActedThisTray = false,
        bool FemmeActedThisTray = false,
        string? SolverSeat = null,
        double? SolverBaselineWinProb = null,
        IReadOnlyList<SolverAdviceItem>? SolverTopK = null,
        IReadOnlyDictionary<int, string>? SlotLabels = null,
        bool WaitingRevealAnimation = false,
        int TrickTaxCoinCost = 0,
        int RequiredAlcoholAddition = 0,
        float RequiredAlcoholMultiplier = 1.0f,
        int SoulRequiredAlcoholOffset = 0,
        int ReservedTrickTaxCoins = 0,
        bool RequirePlayerAlcoholAtLeastFemme = false,
        string? LockedTrickRuleId = null,
        float CoinUsedMultiplier = 1.0f,
        int PlayerLiverReduction = 0,
        int PlayerBadBuzzAddition = 0,
        bool IsReverseGlassSelect = false,
        IReadOnlyDictionary<int, int>? CupMultipliers = null,
        IReadOnlyList<string>? ActiveRestrictions = null,
        BottleRackPreview? RackPreview = null,
        FemmeRuleSuggestionPreview? RuleSuggestion = null,
        BarExplorationSnapshot? Exploration = null,
        EndingRoutePlan? EndingPlan = null,
        IReadOnlyList<string>? TurnUsedTricks = null,
        UiFocusTelemetry? UiFocus = null,
        NativeActionHandles? NativeHandles = null,
        int PlayerHandLimit = 5,
        int PlayerBaseHandLimit = 5,
        int PlayerSoulHandLimitBonus = 0,
        int PlayerHandOverflowCount = 0,
        int DiscardRewardCoinsPerCard = 0,
        bool IsDiscardMode = false,
        int DiscardRequiredCount = 0,
        int DiscardSelectedCount = 0,
        int ForcedDrinksRemaining = 0,
        int PendingOpponentForcedDrinks = 0,
        bool PlayerRedirectGainToOpponent = false,
        bool PlayerHalvePositiveGain = false,
        int OverkillMargin = 10,
        int PlayerGlassesDrunkThisMatch = 0
    )
    {
        // Keep the complete, perspective-filtered state for in-process target selection.
        internal TableState? SolverTable { get; init; }
        internal IReadOnlyList<FemmeCup> FemmeCups { get; init; } = Array.Empty<FemmeCup>();
        internal IReadOnlyList<int> PublicProofs { get; init; } = Array.Empty<int>();
    }

    public sealed record SkillCardActorHandle(
        ulong ActorPtr,
        ulong DataAssetPtr,
        int SkillItemId,
        string? RuleId,
        bool IsFaceDown
    );

    /// <summary>
    /// Live WB_MainGame_SkillCard_C widget handle inside WB_MainGame_BeforeStart_V2_C (SelectTrickCard / Discard phase).
    /// Respects Blind Shuffle (bIsFaceDown) so hidden card identities are never leaked.
    /// </summary>
    public sealed record HandCardWidgetHandle(
        ulong WidgetPtr,
        ulong ClickTargetPtr,
        ulong DataAssetPtr,
        int SkillItemId,
        string? RuleId,
        bool CanSelect,
        bool IsFaceDown,
        bool IsSelectedForDiscard = false
    );

    /// <summary>
    /// Live CoinFlip / Heaven-or-Hell QTE widget handles dynamically resolved via active GameplayAbility / UStruct::ChildProperties.
    /// </summary>
    public sealed record CoinFlipQteHandle(
        ulong CoinFlipWidgetPtr,
        ulong PaperFlipbookWidgetPtr,
        int CounterOffset,
        int CurrentCounter,
        bool IsHeavenOrHellQte,
        ulong OwnerAscPtr = 0
    );

    /// <summary>
    /// Live UE 5.8 UObject handles captured strictly for the in-process native executor (never serialized to WS/LLM).
    /// </summary>
    public sealed record NativeActionHandles(
        ulong MainGameSubsystemPtr = 0,
        ulong PlayerActorPtr = 0,
        ulong SearchModeSubsystemPtr = 0,
        ulong ActorSelectionSubsystemPtr = 0,
        ulong UINavPcPtr = 0,
        ulong TopUINavWidgetPtr = 0,
        ulong HandChoiceLeftCompPtr = 0,
        ulong HandChoiceRightCompPtr = 0,
        IReadOnlyList<ulong>? ChoiceButtonCompPtrs = null,
        ulong DialogueSubsystemPtr = 0,
        ulong ComicSkipSubsystemPtr = 0,
        IReadOnlyDictionary<int, ulong>? CupSlotActorPtrs = null,
        IReadOnlyList<SkillCardActorHandle>? SkillCardActors = null,
        IReadOnlyList<int>? ActiveSearchSpotIds = null,
        bool IsSearchEventScene = false,
        ulong CurrentInteractingObjectPtr = 0,
        CoinFlipQteHandle? CoinFlipQte = null,
        ulong DirectorAscPtr = 0,
        string? ActiveMainGameStateClass = null,
        byte ActiveMainGameStatePhase = 0,
        string? ActiveSkillSelectGlassClass = null,
        ulong HandCardsWidgetPtr = 0,
        bool HandCardsDiscardMode = false,
        ulong DuelButtonCompPtr = 0,
        IReadOnlyList<HandCardWidgetHandle>? HandCardWidgets = null,
        IReadOnlyList<int>? RegisteredCupSlots = null,
        ulong DiscardSelectorPtr = 0,
        int DiscardRequiredCount = 0,
        int DiscardSelectedCount = 0,
        bool DiscardCanConfirm = false,
        IReadOnlyList<ulong>? DiscardSelectedItemPtrs = null
    );

    /// <summary>
    /// Strictly read-only UE 5.8 telemetry reader for PUKEY_GODDESS_SHOT_TRICK.
    /// Supports both external Win32 ReadProcessMemory (Dgr.Ue5Probe.exe) and SEH-guarded in-process reads (Dgr.InProcessHost.dll).
    /// Enforces strict anti-cheat fog-of-war on unrevealed glasses &amp; face-down cards.
    /// Every offset &amp; formula mirrors Ghidra 12.1.4 C pseudocode of /Script/Bacchus (docs/DGR_INTERNALS.md).
    /// </summary>
    public sealed class Ue5MemoryReader : IDisposable
    {
        private readonly IMemoryAccessor _accessor;
        private Ue5Offsets _off;
        private readonly bool _detectBuild;
        private bool _profileReady;
        public string? OffsetsPath { get; init; }
        private readonly RulePluginRegistry _registry;
        private readonly ExpectiminimaxSolver _solver;
        private readonly Dictionary<uint, string> _fnameCache = new();
        private static readonly SolveBudget ProbeSolveBudget = new(MaxNodes: 15_000, MaxDepth: 8, MaxTimeMs: 35, TopK: 3, Opponent: OpponentModel.CanonicalScripted);

        private ulong _moduleBase => _accessor.ModuleBase;
        private ulong _cachedDirector;
        private ulong _cachedProgress;
        private ulong _cachedSoul;
        private ulong _cachedSearch;
        private ulong _cachedActorSelection;
        private ulong _cachedUINavPc;
        private ulong _cachedDialogue;
        private ulong _cachedComicSkip;
        private ulong _cachedCoinFlipWidget;
        private ulong _cachedPaperFlipbookWidget;
        private DateTime _lastOptionalScanUtc = DateTime.MinValue;
        private DateTime _lastCoinFlipScanUtc = DateTime.MinValue;
        private readonly Dictionary<(ulong StructPtr, string PropName), int> _propertyOffsetCache = new();
        private readonly Dictionary<(ulong StructPtr, string PropName), (int Offset, byte ByteOffset, byte FieldMask)> _boolPropCache = new();
        private readonly Dictionary<ulong, HashSet<string>> _classChainCache = new();
        public bool EnableSearchRadar { get; set; }
        internal bool NativeCoinAim { get; set; }
        private bool _femmeView;
        internal bool FemmeView
        {
            get => _femmeView;
            set
            {
                if (value == _femmeView) return;
                _femmeView = value;
                _trayRound = _traySeenGlassesRound = -1;
                _lastBoardSig = string.Empty;
                _publicPour = Array.Empty<int>();
            }
        }
        private int[] _publicPour = Array.Empty<int>();
        private ulong _pourDirector;
        public string TargetEnding { get; set; } = EndingRoutePlanner.TargetNone;
        private int _cupOrderEpoch = 1;
        private string _lastBoardSig = string.Empty;
        private int _trayRound = -1;
        private int _trayTurn = -1;
        private int _traySeenGlassesRound = -1;
        private int _traySeenGlassesTurn = -1;
        private int _trayMaxGlasses;
        private bool _trayCoveredAfterPour;
        private bool _trayPlayerUsedBreakthrough;
        private bool _trayPlayerUsedAnyTrick;
        private int _trayTricksUsed;
        private int _trayLastBreakthroughCount;
        private int _trayLastCheckCount;
        private int _trayExpectedOpenedAfterCheck;
        private DateTime _trayWaitingCheckUntilUtc = DateTime.MinValue;
        private int _trayLastHeavenCount;
        private string _trayDrinkPtrSigAtHeaven = string.Empty;
        private DateTime _trayWaitingHeavenUntilUtc = DateTime.MinValue;
        private int _trayLastCoolOffCount;
        private int _trayDrunkAtCoolOff;
        private int _trayCapAtCoolOff;
        private DateTime _trayWaitingCoolOffUntilUtc = DateTime.MinValue;
        private readonly List<string> _trayUsedTricks = new();
        private Dictionary<string, (string RuleId, string DisplayNameZh, int Count)> _trayPrevActiveHandCounts = new(StringComparer.Ordinal);
        private bool _trayHandBaselineInitialized;
        private string? _pendingTrickRuleId;
        private string? _pendingTrickNameZh;
        private HashSet<int> _pendingPreRevealedSlots = new();
        private int _pendingPreDrunk;
        private int _pendingPreCap;
        private Dictionary<int, int> _pendingPreCupMults = new();
        private Dictionary<int, int> _pendingPreCupProofs = new();
        private int _rackRound = -1;
        private int _rackTurn = -1;
        private string _rackLastDeckSig = string.Empty;
        private int _rackRerollsObservedThisTurn;
        private string _lastSolveKey = string.Empty;
        private string? _cachedSolverSeat;
        private double? _cachedSolverBaseline;
        private IReadOnlyList<SolverAdviceItem> _cachedSolverTopK = Array.Empty<SolverAdviceItem>();

        public Ue5MemoryReader(string processName, Ue5Offsets? offsets = null)
            : this(new ExternalProcessMemoryAccessor(processName), offsets)
        {
        }

        public Ue5MemoryReader(IMemoryAccessor accessor, Ue5Offsets? offsets = null)
        {
            _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
            _detectBuild = offsets == null;
            _profileReady = !_detectBuild;
            _off = offsets ?? Ue5Offsets.Default;
            _registry = RulePluginRegistry.CreateDefault();
            _solver = new ExpectiminimaxSolver(_registry);
        }

        public bool IsAttached => _profileReady && _accessor.IsAttached;
        public string? GameVersion => IsAttached ? _off.GameVersion : null;
        public int AttachedPid => _accessor.AttachedPid;

        public bool TryAttach(out string statusMsg)
        {
            bool wasAttached = IsAttached;
            if (!_accessor.TryAttach(out statusMsg))
            {
                return false;
            }
            if (!wasAttached)
            {
                if (_detectBuild)
                {
                    _profileReady = false;
                    Ue5Offsets? profile;
                    try
                    {
                        profile = Ue5Offsets.Resolve(_accessor, OffsetsPath);
                    }
                    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException
                        or System.Text.Json.JsonException or InvalidOperationException)
                    {
                        _accessor.Detach();
                        statusMsg = $"Unable to load DGR offsets ({ex.GetType().Name}).";
                        return false;
                    }
                    if (profile == null)
                    {
                        _accessor.Detach();
                        statusMsg = "Unsupported or unreadable DGR Shipping build; update the bridge or supply complete --offsets.";
                        return false;
                    }
                    _off = profile;
                    _profileReady = true;
                }
                ResetCachedPointers();
            }
            statusMsg += $" profile={_off.ProfileVersion}";
            return true;
        }

        private void ResetCachedPointers()
        {
            _fnameCache.Clear();
            _cachedDirector = 0;
            _cachedProgress = 0;
            _cachedSoul = 0;
            _cachedSearch = 0;
            _cachedActorSelection = 0;
            _cachedUINavPc = 0;
            _cachedDialogue = 0;
            _cachedComicSkip = 0;
            _cachedCoinFlipWidget = 0;
            _cachedPaperFlipbookWidget = 0;
            _lastOptionalScanUtc = DateTime.MinValue;
            _lastCoinFlipScanUtc = DateTime.MinValue;
            _propertyOffsetCache.Clear();
            _boolPropCache.Clear();
            _classChainCache.Clear();
        }

        public string RunDiagnostics()
        {
            var sb = new StringBuilder();
            if (!TryAttach(out string status))
            {
                return $"Attach failed: {status}";
            }
            sb.AppendLine($"Attached: {status}");
            int numElements = ReadInt32(_moduleBase + _off.GUObjectArrayNumElementsRva);
            ulong chunksPtr = ReadUInt64(_moduleBase + _off.GUObjectArrayObjectsRva);
            sb.AppendLine($"GUObjectArray: NumElements={numElements}, ObjectsPtr=0x{chunksPtr:X}");
            sb.AppendLine($"FName[0]='{ResolveFName(0)}', FName[1]='{ResolveFName(1)}', FName[2]='{ResolveFName(2)}'");

            ScanKeySingletons();
            sb.AppendLine($"Singletons: MainGame=0x{_cachedDirector:X}, Progress=0x{_cachedProgress:X}, Soul=0x{_cachedSoul:X}, SearchMode=0x{_cachedSearch:X}, ActorSel=0x{_cachedActorSelection:X}, UINavPC=0x{_cachedUINavPc:X}, Dialogue=0x{_cachedDialogue:X}");

            if (_cachedProgress != 0)
            {
                var rankSamples = new List<string>();
                for (int id = 1; id <= 10; id++)
                {
                    int rk = LookupInt32Map(_cachedProgress + (ulong)_off.ProgressSkillItemRanksOffset, id);
                    if (rk > 0) rankSamples.Add($"ID{id}=Lv.{Math.Clamp(rk + 1, 1, 4)}");
                }
                sb.AppendLine($"SkillItemRanks (>Lv.1): {(rankSamples.Count > 0 ? string.Join(", ", rankSamples) : "all Lv.1")}");
            }
            return sb.ToString();
        }

        public LiveSnapshot? TryReadSnapshot()
        {
            if (!IsAttached && !TryAttach(out _))
            {
                return null;
            }

            bool coreInvalid =
                !ValidateCachedObject(_cachedDirector, "BCS_MainGameSubsystem") ||
                !ValidateCachedObject(_cachedProgress, "BCS_PlayerProgressSubsystem") ||
                (_cachedSoul != 0 && !ValidateCachedObject(_cachedSoul, "BCS_SoulSubsystem")) ||
                (_cachedSearch != 0 && !ValidateCachedObject(_cachedSearch, "BCS_SearchModeSubsystem")) ||
                (_cachedActorSelection != 0 && !ValidateCachedObject(_cachedActorSelection, "BCS_ActorSelectionSubsystem")) ||
                (_cachedUINavPc != 0 && !ValidateCachedObject(_cachedUINavPc, "UINavPCComponent")) ||
                (_cachedDialogue != 0 && !ValidateCachedObject(_cachedDialogue, "BCS_DialogueSubsystem")) ||
                (_cachedComicSkip != 0 && !ValidateCachedObject(_cachedComicSkip, "BCS_ChobiComicSkipSubsystem"));

            bool optionalMissingDue =
                (_cachedActorSelection == 0 || _cachedUINavPc == 0 || _cachedDialogue == 0 || _cachedComicSkip == 0) &&
                (DateTime.UtcNow - _lastOptionalScanUtc).TotalMilliseconds >= 2500;

            if (coreInvalid || optionalMissingDue)
            {
                ScanKeySingletons();
                _lastOptionalScanUtc = DateTime.UtcNow;
            }

            // 1. Progress & Soul subsystem scalars (including dynamic HandLimit verified via 0x144E07E00 / 0x144E07E30 / 0x144E06600)
            int gameLevel = 1;
            int round = 1;
            int coins = -1;
            int progressCap = 15;
            int persistentCapDelta = 0;
            int capCeiling = int.MaxValue;
            int baseHandLimit = 5;
            int discardCoinPerCard = 0;
            int overkillMargin = 10;
            ulong[] skillPtrs = Array.Empty<ulong>();
            if (_cachedProgress != 0)
            {
                gameLevel = Math.Max(1, ReadInt32(_cachedProgress + (ulong)_off.ProgressGameLevelOffset));
                round = Math.Max(1, ReadInt32(_cachedProgress + (ulong)_off.ProgressRoundOffset));
            }
            if (!FemmeView && _cachedProgress != 0)
            {
                coins = ReadInt32(_cachedProgress + (ulong)_off.ProgressCoinsOffset);
                progressCap = Math.Max(1, ReadInt32(_cachedProgress + (ulong)_off.ProgressAlcoholMaxOffset));
                persistentCapDelta = ReadInt32(_cachedProgress + (ulong)_off.ProgressPersistentAlcoholMaxBonusOffset);
                int rawBaseLimit = ReadInt32(_cachedProgress + (ulong)_off.ProgressBaseHandLimitOffset);
                baseHandLimit = (rawBaseLimit >= 0 && rawBaseLimit <= 32) ? rawBaseLimit : 5;
                ulong progressRulePtr = ReadUInt64(_cachedProgress + (ulong)_off.ProgressMainGameRuleOffset);
                if (IsLikelyUserPtr(progressRulePtr) && IsLiveNonGarbageUObject(progressRulePtr))
                {
                    int rawDiscardCoins = ReadInt32(progressRulePtr + (ulong)_off.MainGameRuleDiscardCoinRewardOffset);
                    capCeiling = ReadInt32(progressRulePtr + (ulong)_off.MainGameRuleAlcoholMaxCeilingOffset);
                    if (rawDiscardCoins >= 0 && rawDiscardCoins <= 100) discardCoinPerCard = rawDiscardCoins;
                    int rawOverkillMargin = ReadInt32(progressRulePtr + (ulong)_off.MainGameRuleOverkillMarginOffset);
                    if (rawOverkillMargin >= 1 && rawOverkillMargin <= 99) overkillMargin = rawOverkillMargin;
                }
                skillPtrs = ReadPointerTArray(_cachedProgress + (ulong)_off.ProgressCurrentSkillItemsOffset, maxCount: 16);
            }

            int soulReqOffset = 0;
            int soulFreeChangesPerTurn = 0;
            int soulHandLimitBonus = 0;
            if (!FemmeView && _cachedSoul != 0)
            {
                int persistentOff = ReadInt32(_cachedSoul + (ulong)_off.SoulPersistentReqAlcoholOffset);
                int roundOff = ReadInt32(_cachedSoul + (ulong)_off.SoulRoundReqAlcoholOffset);
                if (Math.Abs(persistentOff) <= 20) soulReqOffset += persistentOff;
                if (Math.Abs(roundOff) <= 20) soulReqOffset += roundOff;

                int persistentFree = ReadInt32(_cachedSoul + (ulong)_off.SoulPersistentFreeChangeBonusOffset);
                int roundFree = ReadInt32(_cachedSoul + (ulong)_off.SoulRoundFreeChangeBonusOffset);
                if (persistentFree >= 0 && persistentFree <= 20) soulFreeChangesPerTurn += persistentFree;
                if (roundFree >= 0 && roundFree <= 20) soulFreeChangesPerTurn += roundFree;

                int rawHandBonus = ReadInt32(_cachedSoul + (ulong)_off.SoulPersistentHandLimitBonusOffset);
                if (Math.Abs(rawHandBonus) <= 20) soulHandLimitBonus = rawHandBonus;
            }
            int effectiveHandLimit = Math.Max(0, baseHandLimit + soulHandLimitBonus);
            AlcoholCapacity? capacity = FemmeView || _cachedProgress == 0 ? null : new AlcoholCapacity(
                progressCap, persistentCapDelta,
                _cachedSoul == 0 ? 0 : ReadInt32(_cachedSoul + (ulong)_off.SoulPersistentAlcoholMaxBonusOffset),
                _cachedSoul == 0 ? 0 : ReadInt32(_cachedSoul + (ulong)_off.SoulRoundAlcoholMaxBonusOffset),
                _cachedDirector == 0 ? 0 : ReadInt32(_cachedDirector + (ulong)_off.DirectorAlcoholMaxPenaltyOffset),
                capCeiling);
            int handOverflowCount = Math.Max(0, skillPtrs.Length - effectiveHandLimit);

            // Check active Bar Exploration (SearchMode) before table fallback:
            // Active when UBCS_SearchModeSubsystem has an active SearchModePlayer (+0x60) or CurrentInteractingObject (+0xC0).
            bool searchModeActive = !FemmeView && IsSearchModeActiveNow();

            if (_cachedDirector == 0)
            {
                if (searchModeActive)
                {
                    return BuildBarExplorationSnapshot(gameLevel, round, coins, progressCap, skillPtrs);
                }
                return BuildOutOfMatchSnapshot("标题界面/探索中", "bar_exploration", gameLevel, round, coins);
            }

            ulong playerPtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorPlayerOffset);
            ulong femmePtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorBartenderOffset);
            ulong playerStatus = playerPtr != 0 ? ReadUInt64(playerPtr + (ulong)_off.DrinkerStatusComponentOffset) : 0;
            ulong femmeStatus = femmePtr != 0 ? ReadUInt64(femmePtr + (ulong)_off.DrinkerStatusComponentOffset) : 0;

            if (playerStatus == 0 || femmeStatus == 0)
            {
                if (searchModeActive)
                {
                    return BuildBarExplorationSnapshot(gameLevel, round, coins, progressCap, skillPtrs);
                }
                return BuildOutOfMatchSnapshot("加载/过场中", "unknown", gameLevel, round, coins);
            }

            // 2. Drinker statuses & MainGameSubsystem state
            bool playerBusted = ReadByte(playerStatus + (ulong)_off.StatusBustedOffset) != 0;
            int playerDrunk = ReadInt32(playerStatus + (ulong)_off.StatusAlcoholCurrentOffset);
            int playerCap = Math.Max(1, ReadInt32(playerStatus + (ulong)_off.StatusAlcoholMaxOffset));
            int playerGlassesDrunk = FemmeView ? 0 : CountDrinksInStatusHistoryMap(playerStatus + (ulong)_off.StatusDrinkHistoryMapOffset);
            bool playerRedirectGainToOpponent = false, playerHalvePositiveGain = false;
            if (!FemmeView) ReadPlayerActiveDrinkResultEffects(playerStatus, out playerRedirectGainToOpponent, out playerHalvePositiveGain);

            bool femmeBusted = ReadByte(femmeStatus + (ulong)_off.StatusBustedOffset) != 0;
            int femmeDrunk = ReadInt32(femmeStatus + (ulong)_off.StatusAlcoholCurrentOffset);
            int femmeCap = Math.Max(1, ReadInt32(femmeStatus + (ulong)_off.StatusAlcoholMaxOffset));

            int currentTurn = Math.Max(0, ReadInt32(_cachedDirector + (ulong)_off.DirectorCurrentTurnOffset));
            int rawPhase = ReadInt32(_cachedDirector + (ulong)_off.DirectorCurrentPhaseOffset);
            bool wonFlip = ReadByte(_cachedDirector + (ulong)_off.DirectorWonCoinFlipOffset) != 0;
            bool isEventScene = ReadByte(_cachedDirector + (ulong)_off.DirectorIsEventSceneOffset) != 0;
            if (FemmeView && isEventScene) return BuildOutOfMatchSnapshot("演出中", "unknown", gameLevel, round, coins);
            if (isEventScene && searchModeActive)
            {
                return BuildBarExplorationSnapshot(gameLevel, round, coins, playerCap, skillPtrs);
            }
            int famGauge = Math.Clamp(ReadInt32(_cachedDirector + (ulong)_off.DirectorFamRuleGaugeOffset), 0, 10);
            bool isReverseGlassSelect = ReadByte(_cachedDirector + (ulong)_off.DirectorIsReverseGlassSelectOffset) != 0;
            int coolOffOverride = Math.Clamp(ReadInt32(_cachedDirector + (ulong)_off.DirectorCoolOffOverrideOffset), 0, 99);
            ulong directorRulePtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorMainGameRuleOffset);
            if (IsLikelyUserPtr(directorRulePtr) && IsLiveNonGarbageUObject(directorRulePtr))
            {
                int dirOverkill = ReadInt32(directorRulePtr + (ulong)_off.MainGameRuleOverkillMarginOffset);
                if (dirOverkill >= 1 && dirOverkill <= 99) overkillMargin = dirOverkill;
            }

            // 3. Exact TrickUseRestriction (+0x478..+0x48C) & CoinUsedMultiplier (+0x39C) & ReservedTrickTaxCoins (+0x568)
            bool reqPlayerGeFemme = ReadByte(_cachedDirector + (ulong)_off.DirectorRestrictionRequireAtLeastFemmeOffset) != 0;
            float reqAlcMult = SanitizeMultiplier(ReadFloat(_cachedDirector + (ulong)_off.DirectorRestrictionReqAlcoholMultOffset), 1.0f);
            bool lockFirstTrick = ReadByte(_cachedDirector + (ulong)_off.DirectorRestrictionLockFirstTrickOffset) != 0;
            int baseTrickCoinCost = Math.Max(0, ReadInt32(_cachedDirector + (ulong)_off.DirectorRestrictionTrickCoinCostOffset));
            int reqAlcAdd = Math.Clamp(ReadInt32(_cachedDirector + (ulong)_off.DirectorRestrictionReqAlcoholAddOffset), -50, 200);
            int firstUsedTrickId = ReadInt32(_cachedDirector + (ulong)_off.DirectorFirstUsedTrickSkillItemIdOffset);
            int reservedTaxCoins = Math.Max(0, ReadInt32(_cachedDirector + (ulong)_off.DirectorReservedTrickTaxCoinsOffset));
            float coinGainedMult = SanitizeMultiplier(ReadFloat(_cachedDirector + (ulong)_off.DirectorCoinGainedMultiplierOffset), 1.0f);
            float rawCoinUsedMult = ReadBytes(_cachedDirector + (ulong)_off.DirectorCoinUsedMultiplierOffset, 4) is { } rawMult
                ? BitConverter.ToSingle(rawMult) : float.NaN;
            float coinUsedMult = SanitizeMultiplier(rawCoinUsedMult, 1.0f);

            string? lockedTrickRuleId = null;
            if (lockFirstTrick && firstUsedTrickId > 0)
            {
                lockedTrickRuleId = GameCatalog.FindTrick(firstUsedTrickId)?.RuleId;
            }

            // 4. Active Femme Rules (primary + combo array)
            var activeRules = new List<ActiveFemmeRule>();
            ulong currentFamPrimaryPtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorCurrentFamSkillOffset);
            ulong[] famSkillPtrs = ReadPointerTArray(_cachedDirector + (ulong)_off.DirectorCurrentFamSkillsOffset, maxCount: 6);
            if (famSkillPtrs.Length == 0 && currentFamPrimaryPtr != 0)
            {
                famSkillPtrs = new[] { currentFamPrimaryPtr };
            }
            foreach (ulong fptr in famSkillPtrs)
            {
                ActiveFemmeRule? parsed = ResolveFemmeRuleFromPtr(fptr);
                if (parsed != null) activeRules.Add(parsed);
            }
            ActiveFemmeRule primaryRule = activeRules.Count > 0 ? activeRules[0] : ActiveFemmeRule.None;
            List<ActiveFemmeRule> comboRules = activeRules.Count > 1 ? activeRules.Skip(1).ToList() : new List<ActiveFemmeRule>();

            int activeRuleProofMult = Math.Max(1, primaryRule.ProofMultiplier);
            int activeRuleCoinMult = Math.Max(1, primaryRule.CoinMultiplier);
            foreach (ActiveFemmeRule cr in comboRules)
            {
                if (cr.ProofMultiplier > activeRuleProofMult) activeRuleProofMult = cr.ProofMultiplier;
                if (cr.CoinMultiplier > activeRuleCoinMult) activeRuleCoinMult = cr.CoinMultiplier;
            }

            // Exact mirror of BCS_GetTrickUseCoinCost (0x144DEEBE0): floor(baseCost * CoinUsedMultiplier)
            int actualTrickTaxCost = baseTrickCoinCost > 0
                ? Math.Clamp((int)Math.Floor((double)baseTrickCoinCost * coinUsedMult), 0, 1_000_000)
                : 0;

            // 5. Read hand cards with exact SkillItemRanks (+0x338), GetEffectiveTrickRank, IsSealed (+0x130), IsFaceDown (+0x131), Passive modifiers
            var rawHandTricks = new List<TrickCardInstance>(skillPtrs.Length);
            int playerLiverReduction = 0;
            int playerBadBuzzAddition = 0;

            for (int i = 0; i < skillPtrs.Length; i++)
            {
                ulong sp = skillPtrs[i];
                if (sp == 0) continue;

                int skillId = ReadInt32(sp + (ulong)_off.SkillItemIdOffset);
                TrickDefinition? def = GameCatalog.FindTrick(skillId);
                if (def == null)
                {
                    string assetName = ReadObjectName(sp);
                    def = GameCatalog.FindTrickByAssetName(assetName);
                }
                if (def == null) continue;

                bool canSelect = ReadByte(sp + (ulong)_off.SkillItemCanSelectOffset) != 0;
                bool requiresUnopened = ReadByte(sp + (ulong)_off.SkillItemRequiresUnopenedGlassOffset) != 0 || def.RequiresUnopenedGlass;
                bool autoRemove = ReadByte(sp + (ulong)_off.SkillItemAutoRemoveOffset) != 0;
                int remainTurns = autoRemove ? Math.Clamp(ReadInt32(sp + (ulong)_off.SkillItemAutoRemoveRemainTurnOffset), 0, 20) : 0;
                bool isSealed = ReadByte(sp + (ulong)_off.SkillItemIsSealedOffset) != 0;
                bool isFaceDown = ReadByte(sp + (ulong)_off.SkillItemIsFaceDownOffset) != 0;
                bool isPassive = def.IsPassiveStatus || !canSelect;

                if (isPassive)
                {
                    int fixedLv = def.PassiveFixedLevel > 0 ? def.PassiveFixedLevel : 1;
                    int delta = def.PassiveDrinkDelta;
                    if (delta < 0) playerLiverReduction += -delta;
                    else if (delta > 0) playerBadBuzzAddition += delta;

                    rawHandTricks.Add(new TrickCardInstance(
                        InstanceId: $"sk_{i}_{def.SkillItemId}",
                        RuleId: def.RuleId,
                        DisplayNameZh: $"{def.NameZh} {GameCatalog.FormatLevelLabel(fixedLv)}",
                        Level: fixedLv,
                        MinDrunkReq: 0,
                        CoinCost: 0,
                        UsesLeft: 1,
                        RawDescZh: GameCatalog.FormatEffectDescZh(def.RuleId, fixedLv, 0, remainTurns > 0 ? remainTurns : null),
                        UsesOffsetFromCap: false,
                        IsSealed: false,
                        IsFaceDown: false,
                        UnlockedLevel: fixedLv,
                        IsPassive: true,
                        RequiresUnopenedGlass: false,
                        AutoRemoveRemainTurn: remainTurns,
                        DenyReason: TrickUseDenyReason.NotSelectable,
                        DataAssetPtr: sp
                    ));
                    continue;
                }

                // Read unlocked rank (0..3 -> Lv.1..Lv.MAX) from UBCS_PlayerProgressSubsystem::SkillItemRanks (+0x338)
                int unlockedRankZeroBased = _cachedProgress != 0
                    ? Math.Clamp(LookupInt32Map(_cachedProgress + (ulong)_off.ProgressSkillItemRanksOffset, def.SkillItemId), 0, 3)
                    : 0;
                int unlockedLv = unlockedRankZeroBased + 1;

                // Read live RankRequiredAlcohol array & mode if present, fallback to verified GameCatalog
                int[] liveReqs = ReadInt32TArray(sp + (ulong)_off.SkillItemRankReqAlcoholArrayOffset, maxCount: 4);
                bool usesOffsetFromCap = liveReqs.Length > 0
                    ? ReadByte(sp + (ulong)_off.SkillItemRankReqAlcoholModeOffset) == 1
                    : def.UsesOffsetFromCap;
                TrickDefinition effectiveDef = liveReqs.Length > 0
                    ? def with { RankRequiredAlcohol = liveReqs, UsesOffsetFromCap = usesOffsetFromCap }
                    : def;

                int effectiveReqAdd = activeRules.Any(r => r.RuleId == "brain_fog") ? Math.Max(reqAlcAdd, 20) : reqAlcAdd;
                int liveLevel = effectiveDef.ResolveEffectiveLevel(
                    unlockedRankZeroBased,
                    playerDrunk,
                    playerCap,
                    reqAlcMult,
                    effectiveReqAdd,
                    soulReqOffset);
                int lv1RawReq = effectiveDef.RankRequiredAlcohol.Length > 0 ? effectiveDef.RankRequiredAlcohol[0] : 0;

                // Anti-cheat Blind Shuffle mask: never leak identity of face-down cards to advisor/LLM!
                if (isFaceDown)
                {
                    rawHandTricks.Add(new TrickCardInstance(
                        InstanceId: $"sk_{i}_facedown",
                        RuleId: "facedown_hidden",
                        DisplayNameZh: "背面酒诡卡(障眼洗牌)",
                        Level: 1,
                        MinDrunkReq: 0,
                        CoinCost: actualTrickTaxCost,
                        UsesLeft: 1,
                        RawDescZh: "受「障眼洗牌」影响背面朝上，翻开前不透露卡面",
                        UsesOffsetFromCap: false,
                        IsSealed: isSealed,
                        IsFaceDown: true,
                        UnlockedLevel: 1,
                        IsPassive: false,
                        RequiresUnopenedGlass: false,
                        AutoRemoveRemainTurn: 0,
                        DenyReason: isSealed ? TrickUseDenyReason.Sealed : TrickUseDenyReason.None,
                        DataAssetPtr: sp
                    ));
                    continue;
                }

                string lvLabel = GameCatalog.FormatLevelLabel(liveLevel);
                string descZh = GameCatalog.FormatEffectDescZh(effectiveDef.RuleId, liveLevel, actualTrickTaxCost);

                rawHandTricks.Add(new TrickCardInstance(
                    InstanceId: $"sk_{i}_{effectiveDef.SkillItemId}",
                    RuleId: effectiveDef.RuleId,
                    DisplayNameZh: $"{effectiveDef.NameZh} {lvLabel}",
                    Level: liveLevel,
                    MinDrunkReq: lv1RawReq,
                    CoinCost: actualTrickTaxCost,
                    UsesLeft: 1,
                    RawDescZh: descZh,
                    UsesOffsetFromCap: effectiveDef.UsesOffsetFromCap,
                    IsSealed: isSealed,
                    IsFaceDown: false,
                    UnlockedLevel: unlockedLv,
                    IsPassive: false,
                    RequiresUnopenedGlass: requiresUnopened,
                    AutoRemoveRemainTurn: 0,
                    DataAssetPtr: sp
                ));
            }

            // 6. Read GlassesOnBoard with STRICT ANTI-CHEAT FOG OF WAR & per-glass float EffectToDrink (+0x2E8)
            // Verified via Ghidra C pseudocode:
            //   - OpenGlass  (0x144DC1DA0) sets BOTH +0x2ED and +0x2EE.
            //   - CoverGlass (0x144DC1B20) clears ONLY +0x2ED (NEVER +0x2EE!).
            //   - Shuffle    (0x144DC3F10) copies +0x2EE verbatim across slots!
            // For Femme, +0x2ED is only a visibility check during the public pour.
            ulong femmeDirector = FemmeView ? ReadUInt64(_cachedDirector + (ulong)_off.DirectorActorOffset) : 0;
            var femmeAbilities = FemmeView ? ReadActiveMainGameAbilities(femmeDirector, 0) : default;
            bool pouring = femmeAbilities.ActiveMainGameStateClass?.Contains("PlayDrinkToBoard", StringComparison.Ordinal) == true;
            ulong glassHandler = ReadUInt64(_cachedDirector + (ulong)_off.DirectorGlassPlacementHandlerOffset);
            ulong[] glassPtrs = glassHandler != 0
                ? ReadPointerTArray(glassHandler + (ulong)_off.GlassHandlerBoardArrayOffset, maxCount: 8)
                : Array.Empty<ulong>();

            if (glassPtrs.Length > 0)
            {
                _traySeenGlassesRound = round;
                _traySeenGlassesTurn = currentTurn;
            }

            if (!FemmeView || _pourDirector != _cachedDirector || round != _trayRound || currentTurn != _trayTurn || glassPtrs.Length == 0)
            {
                _publicPour = Array.Empty<int>();
                _pourDirector = _cachedDirector;
            }
            if (round != _trayRound || currentTurn != _trayTurn || glassPtrs.Length == 0)
            {
                _trayRound = round;
                _trayTurn = currentTurn;
                _trayMaxGlasses = 0;
                _trayCoveredAfterPour = false;
                _trayPlayerUsedBreakthrough = false;
                _trayPlayerUsedAnyTrick = false;
                _trayTricksUsed = 0;
                _trayLastBreakthroughCount = rawHandTricks.Count(t => t.RuleId == "breakthrough");
                _trayLastCheckCount = rawHandTricks.Count(t => t.RuleId == "check");
                _trayExpectedOpenedAfterCheck = 0;
                _trayWaitingCheckUntilUtc = DateTime.MinValue;
                _trayLastHeavenCount = rawHandTricks.Count(t => t.RuleId == "heaven_or_hell");
                _trayDrinkPtrSigAtHeaven = string.Empty;
                _trayWaitingHeavenUntilUtc = DateTime.MinValue;
                _trayLastCoolOffCount = rawHandTricks.Count(t => t.RuleId == "cool_off");
                _trayDrunkAtCoolOff = playerDrunk;
                _trayCapAtCoolOff = playerCap;
                _trayWaitingCoolOffUntilUtc = DateTime.MinValue;
                _trayUsedTricks.Clear();
                _trayPrevActiveHandCounts.Clear();
                _trayHandBaselineInitialized = false;
                _pendingTrickRuleId = null;
                _pendingTrickNameZh = null;
                _pendingPreRevealedSlots.Clear();
                _pendingPreCupMults.Clear();
                _pendingPreCupProofs.Clear();
            }
            else
            {
                int curBt = rawHandTricks.Count(t => t.RuleId == "breakthrough");
                if (curBt < _trayLastBreakthroughCount)
                {
                    _trayPlayerUsedBreakthrough = true;
                    _trayPlayerUsedAnyTrick = true;
                }
                _trayLastBreakthroughCount = curBt;
            }
            if (glassPtrs.Length > _trayMaxGlasses)
            {
                _trayMaxGlasses = glassPtrs.Length;
            }

            var rawGlassEntries = new List<(int RawIdx, ulong Ptr, ulong DrinkPtr, bool Opened, ulong SelectedBy, int CupMult, double WorldX, bool HasWorldX)>(glassPtrs.Length);
            int unconsumedRawCount = 0;
            int openedUnconsumedCount = 0;

            for (int i = 0; i < glassPtrs.Length; i++)
            {
                ulong gp = glassPtrs[i];
                if (gp == 0) continue;
                ulong drinkPtr = ReadUInt64(gp + (ulong)_off.GlassDrinkDataOffset);
                bool openedToPlayer = (!FemmeView || pouring) && ReadByte(gp + (ulong)_off.GlassOpenedToPlayerOffset) != 0;
                ulong selectedBy = ReadUInt64(gp + (ulong)_off.GlassSelectedByOffset);

                // Exact per-glass Demon's Blessing multiplier (float at ABCS_Glass + 0x2E8)
                float rawEffectMult = ReadFloat(gp + (ulong)_off.GlassEffectToDrinkOffset);
                int cupMult = (float.IsFinite(rawEffectMult) && rawEffectMult >= 1.5f && rawEffectMult <= 16.0f)
                    ? (int)Math.Round(rawEffectMult)
                    : 1;

                ulong rootComp = ReadUInt64(gp + (ulong)_off.ActorRootComponentOffset);
                double worldX = i;
                bool hasWorldX = false;
                if (rootComp != 0)
                {
                    byte[]? locBytes = ReadBytes(rootComp + (ulong)_off.SceneComponentRelativeLocationOffset, 8);
                    if (locBytes != null)
                    {
                        double x = BitConverter.ToDouble(locBytes, 0);
                        if (!double.IsNaN(x) && !double.IsInfinity(x) && Math.Abs(x) < 5000.0)
                        {
                            worldX = x;
                            hasWorldX = true;
                        }
                    }
                }

                rawGlassEntries.Add((i, gp, drinkPtr, openedToPlayer, selectedBy, cupMult, worldX, hasWorldX));
                if (selectedBy == 0)
                {
                    unconsumedRawCount++;
                    if (openedToPlayer) openedUnconsumedCount++;
                }
            }

            // Sort strictly Left -> Middle -> Right by 3D X ascending (matches GetGlassLeft/Center/Right 0x144DC3390..6F0)
            if (rawGlassEntries.Count > 1 && rawGlassEntries.All(e => e.HasWorldX))
            {
                rawGlassEntries.Sort((a, b) => a.WorldX.CompareTo(b.WorldX));
            }

            // Wait out Check reveal animation (card disappears 2-3s before bIsOpenedToPlayer flips)
            int curCheckCount = rawHandTricks.Count(t => t.RuleId == "check");
            if (curCheckCount < _trayLastCheckCount && unconsumedRawCount >= 2)
            {
                _trayExpectedOpenedAfterCheck = openedUnconsumedCount + 1;
                _trayWaitingCheckUntilUtc = DateTime.UtcNow.AddSeconds(4.5);
                _trayPlayerUsedAnyTrick = true;
            }
            _trayLastCheckCount = curCheckCount;
            if (openedUnconsumedCount >= _trayExpectedOpenedAfterCheck)
            {
                _trayWaitingCheckUntilUtc = DateTime.MinValue;
            }

            // Wait out Heaven or Hell coin-flip animation until target glass DrinkPtr changes (max 6.0s)
            string drinkPtrSig = string.Join(",", rawGlassEntries.Select(e => e.DrinkPtr.ToString("X")));
            int curHeavenCount = rawHandTricks.Count(t => t.RuleId == "heaven_or_hell");
            if (curHeavenCount < _trayLastHeavenCount && unconsumedRawCount >= 1)
            {
                _trayDrinkPtrSigAtHeaven = drinkPtrSig;
                _trayWaitingHeavenUntilUtc = DateTime.UtcNow.AddSeconds(6.0);
                _trayPlayerUsedAnyTrick = true;
            }
            _trayLastHeavenCount = curHeavenCount;
            if (!string.IsNullOrEmpty(_trayDrinkPtrSigAtHeaven) && drinkPtrSig != _trayDrinkPtrSigAtHeaven)
            {
                _trayWaitingHeavenUntilUtc = DateTime.MinValue;
            }

            // Wait out Cool Off icepick video animation until playerDrunk or playerCap actually drops (max 5.5s)
            int curCoolOffCount = rawHandTricks.Count(t => t.RuleId == "cool_off");
            if (curCoolOffCount < _trayLastCoolOffCount && unconsumedRawCount >= 1)
            {
                _trayDrunkAtCoolOff = playerDrunk;
                _trayCapAtCoolOff = playerCap;
                _trayWaitingCoolOffUntilUtc = DateTime.UtcNow.AddSeconds(5.5);
                _trayPlayerUsedAnyTrick = true;
            }
            _trayLastCoolOffCount = curCoolOffCount;
            if (DateTime.UtcNow < _trayWaitingCoolOffUntilUtc && (playerDrunk < _trayDrunkAtCoolOff || playerCap < _trayCapAtCoolOff))
            {
                _trayWaitingCoolOffUntilUtc = DateTime.MinValue;
            }

            bool waitingRevealAnim =
                (DateTime.UtcNow < _trayWaitingCheckUntilUtc && openedUnconsumedCount < _trayExpectedOpenedAfterCheck) ||
                (DateTime.UtcNow < _trayWaitingHeavenUntilUtc && drinkPtrSig == _trayDrinkPtrSigAtHeaven) ||
                (DateTime.UtcNow < _trayWaitingCoolOffUntilUtc && playerDrunk == _trayDrunkAtCoolOff && playerCap == _trayCapAtCoolOff);

            var sigBuilder = new StringBuilder();
            foreach (var entry in rawGlassEntries)
            {
                if (FemmeView && entry.SelectedBy != 0) continue;
                sigBuilder.Append(entry.Ptr.ToString("X")).Append('@')
                    .Append(FemmeView ? GlassSlot(entry.WorldX) : Math.Round(entry.WorldX)).Append(',');
                if (FemmeView) sigBuilder.Append(entry.DrinkPtr.ToString("X")).Append(',');
            }
            string boardSig = $"{round}:{currentTurn}:{sigBuilder}";
            if (rawGlassEntries.Count > 0 && boardSig != _lastBoardSig)
            {
                _lastBoardSig = boardSig;
                _cupOrderEpoch++;
            }

            if (unconsumedRawCount >= 2 && openedUnconsumedCount == 0)
            {
                _trayCoveredAfterPour = true;
            }
            bool isPourPreviewBeforeCover = !_trayCoveredAfterPour && unconsumedRawCount >= 2 && openedUnconsumedCount >= 2;

            // Opponent seat exits before the player's posterior, private observations, planning and solver.
            // Only a witnessed public pour contributes to the multiset; never subtract a hidden picked cup.
            if (FemmeView)
            {
                string state = femmeAbilities.ActiveMainGameStateClass ?? "";
                bool selecting = state == "GA_MainGameState_SelectGlassBartender_C";
                bool playing = !isEventScene && (state.Length > 0 || currentTurn > 0 || glassPtrs.Length > 0);
                string phase = !playing ? "unknown" :
                    playerBusted || femmeBusted || state.Contains("SelectedGlassBoth") || state.Contains("Cheer") ||
                    state.Contains("Bust") || state.Contains("Ending") || state.Contains("GameOver") ? "round_settling" :
                    pouring ? "bottle_rack_setup" :
                    state.Contains("SuggestChangeRules") ? "femme_rule_reveal" :
                    state.Contains("SelectGlass") || state.Contains("SelectTrickCard") ? "trick_and_drink" : "unknown";
                if (phase == "bottle_rack_setup" && isPourPreviewBeforeCover &&
                    glassPtrs.Length == openedUnconsumedCount && rawGlassEntries.All(e => e.DrinkPtr != 0))
                    _publicPour = rawGlassEntries.Select(e =>
                        ReadBottleSpecFromDrinkPtr(e.DrinkPtr, activeRuleProofMult, femmeDrunk).BaseProof * activeRuleProofMult)
                        .Order().ToArray();

                var map = new Dictionary<ulong, int>();
                var visible = new List<FemmeCup>();
                // Picked actors may already be moving off the table. Only stationary legal slots are required.
                foreach (var entry in rawGlassEntries.OrderBy(e => e.SelectedBy != 0))
                {
                    int slot = GlassSlot(entry.WorldX);
                    if (!entry.HasWorldX || map.ContainsValue(slot) || map.ContainsKey(entry.Ptr))
                    {
                        if (entry.SelectedBy != 0) continue;
                        map.Clear();
                        visible.Clear();
                        break;
                    }
                    bool known = entry.DrinkPtr != 0 && ReadByte(entry.Ptr + (ulong)_off.GlassKnownToBartenderOffset) == 1;
                    int? proof = known ? ReadBottleSpecFromDrinkPtr(entry.DrinkPtr, activeRuleProofMult, femmeDrunk)
                        .BaseProof * activeRuleProofMult * entry.CupMult : null;
                    map[entry.Ptr] = slot;
                    visible.Add(new(slot, entry.SelectedBy != 0, entry.CupMult, proof));
                }
                if (rawGlassEntries.Count != glassPtrs.Length)
                {
                    map.Clear();
                    visible.Clear();
                }
                var focus = ReadUiFocusTelemetry(map, 0, out var handles, null, femmeDirector, femmeAbilities);
                return new LiveSnapshot(true, playing, "女主席", gameLevel, round, currentTurn, _cupOrderEpoch,
                    phase, selecting ? "femme" : "player", playerDrunk, playerCap, -1, playerBusted, femmeDrunk,
                    femmeCap, femmeBusted, famGauge, primaryRule, comboRules, Array.Empty<TrickCardInstance>(),
                    Array.Empty<BottleSpec>(), Array.Empty<CupPosterior>(), IsReverseGlassSelect: isReverseGlassSelect,
                    UiFocus: focus, NativeHandles: handles)
                {
                    FemmeCups = visible.OrderBy(c => c.Slot).ToArray(),
                    PublicProofs = _publicPour
                };
            }

            var boardPool = new List<BottleSpec>();
            var cups = new List<CupSlot>();
            var slotLabels = new Dictionary<int, string>();
            var cupMultipliers = new Dictionary<int, int>();
            var glassPtrToSlot = new Dictionary<ulong, int>();
            int playerSelectedCount = 0;
            int playerSelectedIndex = -1;
            int femmeSelectedCount = 0;
            bool anyPlayerRevealed = false;

            for (int sortedIdx = 0; sortedIdx < rawGlassEntries.Count; sortedIdx++)
            {
                var entry = rawGlassEntries[sortedIdx];
                if (entry.SelectedBy != 0)
                {
                    if (entry.SelectedBy == playerPtr)
                    {
                        playerSelectedCount++;
                        playerSelectedIndex = sortedIdx;
                    }
                    else if (entry.SelectedBy == femmePtr) femmeSelectedCount++;
                }

                int screenSlot;
                string posLabel;
                if (entry.HasWorldX && rawGlassEntries.Count <= 3)
                {
                    screenSlot = GlassSlot(entry.WorldX);
                    posLabel = screenSlot switch { 0 => "左杯", 1 => "中杯", _ => "右杯" };
                    if (slotLabels.ContainsKey(screenSlot))
                    {
                        screenSlot = sortedIdx;
                        posLabel = sortedIdx switch { 0 => "左杯", 1 => "中杯", 2 => "右杯", _ => $"第{sortedIdx + 1}杯" };
                    }
                }
                else
                {
                    screenSlot = sortedIdx;
                    posLabel = rawGlassEntries.Count == 3
                        ? (sortedIdx switch { 0 => "左杯", 1 => "中杯", 2 => "右杯", _ => $"第{sortedIdx + 1}杯" })
                        : $"左起第{sortedIdx + 1}杯";
                }
                slotLabels[screenSlot] = posLabel;
                cupMultipliers[screenSlot] = entry.CupMult;
                glassPtrToSlot[entry.Ptr] = screenSlot;

                int drinkId = entry.DrinkPtr != 0 ? ReadInt32(entry.DrinkPtr + (ulong)_off.DrinkDataIdOffset) : 0;
                BottleSpec spec = ReadBottleSpecFromDrinkPtr(entry.DrinkPtr, activeRuleProofMult, femmeDrunk);

                boardPool.Add(spec);

                bool playerCanLegallyKnow = !isPourPreviewBeforeCover && entry.Opened;
                if (playerCanLegallyKnow) anyPlayerRevealed = true;

                bool consumed = entry.SelectedBy != 0;
                int? publicKnown = consumed ? spec.BaseProof : (int?)null;
                CupSlot slot = new(
                    SlotIndex: screenSlot,
                    Consumed: consumed,
                    PublicKnownBaseProof: publicKnown,
                    CupProofOffset: 0,
                    PrivateKnowledge: null,
                    CupProofMultiplier: entry.CupMult,
                    DrinkId: playerCanLegallyKnow || consumed ? drinkId : (int?)null
                );
                if (!consumed && playerCanLegallyKnow)
                {
                    slot = slot.WithPrivateKnowledge(Seat.Player, spec.BaseProof, _cupOrderEpoch);
                }
                cups.Add(slot);
            }

            List<BottleSpec> unconsumedPool = boardPool
                .Where((_, idx) => idx < cups.Count && !cups[idx].Consumed)
                .OrderBy(b => b.BaseProof)
                .ToList();

            int unconsumedCups = cups.Count(c => !c.Consumed);
            bool playerActedThisTray = playerSelectedCount > 0 || _trayPlayerUsedBreakthrough;
            bool femmeActedThisTray = femmeSelectedCount > 0;

            if (unconsumedCups == 2 && _trayMaxGlasses >= 3 && !playerActedThisTray && !femmeActedThisTray)
            {
                if (wonFlip) playerActedThisTray = true;
                else femmeActedThisTray = true;
            }
            bool isDiscardedThirdGlass = unconsumedCups == 1 && (_trayMaxGlasses >= 2 || rawGlassEntries.Count == 1);

            // Build preliminary TableState to evaluate exact CanUseTrick (0x144DEA6F0) deny reasons per card
            var prelimSeat = new SeatState(
                Seat.Player,
                playerDrunk,
                playerCap,
                coins,
                rawHandTricks,
                DrinkDeltaModifier: playerBadBuzzAddition - playerLiverReduction,
                RedirectGainToOpponentThisTurn: playerRedirectGainToOpponent,
                HalvePositiveGainThisTurn: playerHalvePositiveGain,
                GlassesDrunkThisMatch: playerGlassesDrunk,
                DemonsLiverReduction: playerLiverReduction,
                BadBuzzAddition: playerBadBuzzAddition,
                Capacity: capacity
            );
            var prelimTable = new TableState(
                RoundIndex: round,
                TurnIndex: currentTurn,
                CupOrderEpoch: _cupOrderEpoch,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Player,
                Player: prelimSeat,
                Femme: new SeatState(Seat.Femme, femmeDrunk, femmeCap, -1),
                ActiveRule: primaryRule,
                RemainingPool: unconsumedPool,
                Cups: cups,
                LethalCondition: LethalCondition.GreaterOrEqualCap,
                ComboRules: comboRules.Count > 0 ? comboRules : null,
                FamRuleGauge: famGauge,
                OverkillMargin: overkillMargin,
                TrickTaxCoinCost: actualTrickTaxCost,
                RequiredAlcoholAddition: reqAlcAdd,
                PlayerWonCoinFlip: wonFlip,
                LockedTrickRuleId: lockedTrickRuleId,
                PlayerActedThisTray: playerActedThisTray,
                FemmeActedThisTray: femmeActedThisTray,
                RequirePlayerAlcoholAtLeastFemme: reqPlayerGeFemme,
                RequiredAlcoholMultiplier: reqAlcMult,
                SoulRequiredAlcoholOffset: soulReqOffset,
                ReservedTrickTaxCoins: reservedTaxCoins,
                IsReverseGlassSelect: isReverseGlassSelect,
                CoolOffAlcoholOverride: coolOffOverride,
                PlayerHandLimit: effectiveHandLimit,
                PlayerBaseHandLimit: baseHandLimit,
                PlayerSoulHandLimitBonus: soulHandLimitBonus,
                DiscardRewardCoinsPerCard: discardCoinPerCard
            );

            var handTricks = new List<TrickCardInstance>(rawHandTricks.Count);
            bool hasUsablePlayerTrick = false;
            foreach (TrickCardInstance card in rawHandTricks)
            {
                TrickUseDenyReason deny;
                if (card.IsFaceDown)
                {
                    // Never reveal hidden card identity under Blind Shuffle, but still enforce global Sealed/FamRestriction/TrickTax gates!
                    if (card.IsSealed) deny = TrickUseDenyReason.Sealed;
                    else if (reqPlayerGeFemme && playerDrunk < femmeDrunk) deny = TrickUseDenyReason.FamRestriction;
                    else if (actualTrickTaxCost > 0 && (coins < 0 || coins - Math.Max(0, reservedTaxCoins) < actualTrickTaxCost)) deny = TrickUseDenyReason.CoinShortage;
                    else deny = TrickUseDenyReason.None;
                }
                else
                {
                    deny = TrickStateHelpers.EvaluateDenyReason(prelimTable, Seat.Player, card);
                }
                handTricks.Add(card with { DenyReason = deny });
                if (!card.IsPassive && deny == TrickUseDenyReason.None)
                {
                    hasUsablePlayerTrick = true;
                }
            }

            // 7. Bottle Rack (DrinkDeck +0xC8) & Femme Rule Suggestion (SuggestChangeRules +0x674..+0x6B4)
            // Verified via BCS_SetupDrinkDeck_callee (0x144DF46F0), BCS_GetRerollCost (0x144DEDCA0),
            // BCS_GetFamRuleChangeCost (0x144DEE470), BCS_PayFamRuleChangeCost (0x144DF0370), BCS_ApplyFamSkill (0x144DE8A30).
            // Once glasses have already appeared on (round, currentTurn), any lingering DrinkDeck after glasses clear
            // is a post-drink transition frame before CurrentTurn increments (never a real BottleRackSetup!).
            bool trayAlreadyFinishedThisTurn = _traySeenGlassesRound == round && _traySeenGlassesTurn == currentTurn;
            ulong[] drinkDeckPtrs = (!isEventScene && !playerBusted && !femmeBusted && cups.Count == 0 && !trayAlreadyFinishedThisTurn)
                ? ReadPointerTArray(_cachedDirector + (ulong)_off.DirectorDrinkDeckOffset, maxCount: 8)
                : Array.Empty<ulong>();

            int lastFamChangeTurn = ReadInt32(_cachedDirector + (ulong)_off.DirectorLastFamRuleChangeTurnOffset);
            int famChangeCountRaw = ReadOptionalInt32(_cachedDirector + (ulong)_off.DirectorFamRuleChangeCountOffset) ?? -1;
            int famChangeCountThisTurn = lastFamChangeTurn == currentTurn ? Math.Max(0, famChangeCountRaw) : 0;
            ulong suggestedPrimaryPtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorLastSuggestedFamSkillOffset);
            ulong suggestedPartnerPtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorLastSuggestedFamSkillPartnerOffset);
            bool hasSuggestedCombo = ReadByte(_cachedDirector + (ulong)_off.DirectorHasSuggestedFamSkillComboOffset) != 0;
            int? suggestedComboCost = ReadOptionalInt32(_cachedDirector + (ulong)_off.DirectorSuggestedFamSkillComboCostOffset);
            bool hasPendingRerolledFam = ReadByte(_cachedDirector + (ulong)_off.DirectorHasPendingRerolledFamSkillOffset) != 0;
            int pendingRerolledTurn = ReadInt32(_cachedDirector + (ulong)_off.DirectorPendingRerolledTurnOffset);

            // The active GA takes precedence over stale deck/gauge data during the reveal.
            ulong directorActorPtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorActorOffset);
            ActiveMainGameAbilities activeAbilities = ReadActiveMainGameAbilities(directorActorPtr, playerPtr);
            bool suggestingRule = activeAbilities.ActiveMainGameStateClass?.Contains("SuggestChangeRules", StringComparison.OrdinalIgnoreCase) == true;
            bool isFemmeRuleSuggestOpen =
                !isEventScene &&
                !playerBusted &&
                !femmeBusted &&
                suggestedPrimaryPtr != 0 &&
                lastFamChangeTurn == currentTurn &&
                (suggestingRule || (cups.Count == 0 && drinkDeckPtrs.Length == 0 &&
                    ((hasPendingRerolledFam && pendingRerolledTurn == currentTurn) ||
                     currentFamPrimaryPtr != suggestedPrimaryPtr || famGauge >= 3)));

            BottleRackPreview? rackPreview = null;
            FemmeRuleSuggestionPreview? ruleSuggestion = null;

            if (isFemmeRuleSuggestOpen || drinkDeckPtrs.Length > 0)
            {
                ResolveGameLevelAndDifficultyCosts(
                    gameLevel,
                    rawCoinUsedMult,
                    isFemmeRuleSuggestOpen ? suggestedPrimaryPtr : 0,
                    isFemmeRuleSuggestOpen ? suggestedPartnerPtr : 0,
                    isFemmeRuleSuggestOpen && hasSuggestedCombo,
                    isFemmeRuleSuggestOpen ? suggestedComboCost : -1,
                    famChangeCountRaw,
                    out int rerollCostBase,
                    out float drinkRerollDiffMult,
                    out int famRuleChangeCost);

                if (isFemmeRuleSuggestOpen)
                {
                    ActiveFemmeRule? sugPrimary = ResolveFemmeRuleFromPtr(suggestedPrimaryPtr);
                    if (sugPrimary != null)
                    {
                        var sugCombo = new List<ActiveFemmeRule>();
                        if (suggestedPartnerPtr != 0 && suggestedPartnerPtr != suggestedPrimaryPtr)
                        {
                            ActiveFemmeRule? sugPartner = ResolveFemmeRuleFromPtr(suggestedPartnerPtr);
                            if (sugPartner != null) sugCombo.Add(sugPartner);
                        }
                        ruleSuggestion = new FemmeRuleSuggestionPreview(
                            PrimaryRule: sugPrimary,
                            ComboRules: sugCombo.Count > 0 ? sugCombo : null,
                            ChangeCoinCost: famRuleChangeCost,
                            CanChange: famRuleChangeCost >= 0 && (suggestedPartnerPtr == 0 ||
                                suggestedPartnerPtr == suggestedPrimaryPtr || sugCombo.Count > 0),
                            ChangesUsedThisTurn: famChangeCountThisTurn);
                    }
                }
                else if (drinkDeckPtrs.Length > 0)
                {
                    if (round != _rackRound || currentTurn != _rackTurn)
                    {
                        _rackRound = round;
                        _rackTurn = currentTurn;
                        _rackLastDeckSig = string.Empty;
                        _rackRerollsObservedThisTurn = 0;
                    }
                    string deckSig = string.Join(",", drinkDeckPtrs.Select(p => p.ToString("X")));
                    if (string.IsNullOrEmpty(_rackLastDeckSig))
                    {
                        _rackLastDeckSig = deckSig;
                    }
                    else if (deckSig != _rackLastDeckSig)
                    {
                        _rackLastDeckSig = deckSig;
                        _rackRerollsObservedThisTurn++;
                    }

                    var deckBottles = new List<BottleSpec>(drinkDeckPtrs.Length);
                    var abvCounts = new Dictionary<int, int>();
                    int sumDeckAbv = 0;
                    int deckSpecialCount = 0;
                    foreach (ulong dp in drinkDeckPtrs)
                    {
                        if (dp == 0) continue;
                        BottleSpec bSpec = ReadBottleSpecFromDrinkPtr(dp, activeRuleProofMult, femmeDrunk);
                        deckBottles.Add(bSpec);
                        int deckAlc = ReadInt32(dp + (ulong)_off.DrinkDataAlcoholOffset);
                        int effAbv = Math.Abs(deckAlc) <= 99 && deckAlc != 0 ? deckAlc : Math.Clamp(bSpec.BaseProof * activeRuleProofMult, -99, 99);
                        sumDeckAbv += effAbv;
                        bool isSpecFlag = ReadByte(dp + (ulong)_off.DrinkDataIsSpecialOffset) != 0 || bSpec.IsSpecial;
                        if (isSpecFlag) deckSpecialCount++;
                        abvCounts[effAbv] = abvCounts.TryGetValue(effAbv, out int c) ? c + 1 : 1;
                    }

                    int maxSameAbv = abvCounts.Count > 0 ? abvCounts.Values.Max() : 0;
                    double bonusCoins = Math.Max(0, sumDeckAbv + deckSpecialCount * 5);
                    if (maxSameAbv == 2) bonusCoins = Math.Floor(bonusCoins * 1.5);
                    else if (maxSameAbv >= 3) bonusCoins *= 2.0;
                    int projectedCoins = Math.Clamp((int)Math.Floor(bonusCoins * coinGainedMult), 0, 1_000_000);

                    int nextRerollIndex = _rackRerollsObservedThisTurn + 1;
                    int paidIndex = Math.Max(0, nextRerollIndex - soulFreeChangesPerTurn);
                    int freeRemaining = Math.Max(0, soulFreeChangesPerTurn - _rackRerollsObservedThisTurn);
                    int rerollCost = Math.Clamp(
                        (int)Math.Floor((double)paidIndex * rerollCostBase * coinUsedMult * drinkRerollDiffMult),
                        0,
                        1_000_000);

                    if (deckBottles.Count > 0)
                    {
                        rackPreview = new BottleRackPreview(
                            Bottles: deckBottles,
                            RerollCoinCost: rerollCost,
                            ProjectedCoinReward: projectedCoins,
                            CanReroll: true,
                            FreeRerollsRemaining: freeRemaining,
                            RerollsUsedThisTurn: _rackRerollsObservedThisTurn);
                    }
                }
            }

            string phaseStr;
            TurnPhase solverPhase;
            Seat currentActor;
            if (isEventScene)
            {
                phaseStr = "bar_exploration";
                solverPhase = TurnPhase.BarExploration;
                currentActor = Seat.Player;
            }
            else if (activeAbilities.ActiveMainGameStateClass != null)
            {
                string st = activeAbilities.ActiveMainGameStateClass;
                if (suggestingRule)
                {
                    phaseStr = "femme_rule_reveal";
                    solverPhase = TurnPhase.FemmeRuleReveal;
                    currentActor = Seat.Player;
                }
                else if (st.Contains("PlayDrinkToBoard", StringComparison.OrdinalIgnoreCase))
                {
                    phaseStr = "bottle_rack_setup";
                    solverPhase = TurnPhase.BottleRackSetup;
                    currentActor = Seat.Player;
                }
                else if (activeAbilities.ActiveMainGameStatePhase == 1 ||
                         st.Contains("SelectTrickCard", StringComparison.OrdinalIgnoreCase))
                {
                    phaseStr = "trick_and_drink";
                    solverPhase = TurnPhase.TrickAndDrink;
                    currentActor = Seat.Player;
                }
                else if (activeAbilities.ActiveMainGameStatePhase == 2 ||
                         st.Contains("SelectGlassPlayer", StringComparison.OrdinalIgnoreCase))
                {
                    phaseStr = "trick_and_drink";
                    solverPhase = TurnPhase.TrickAndDrink;
                    currentActor = Seat.Player;
                }
                else if (st.Contains("SelectGlassBartender", StringComparison.OrdinalIgnoreCase))
                {
                    phaseStr = "trick_and_drink";
                    solverPhase = TurnPhase.TrickAndDrink;
                    currentActor = Seat.Femme;
                }
                else if (st.Contains("Bust", StringComparison.OrdinalIgnoreCase) ||
                         st.Contains("SelectedGlassBoth", StringComparison.OrdinalIgnoreCase) ||
                         st.Contains("Cheer", StringComparison.OrdinalIgnoreCase) ||
                         st.Contains("Ending", StringComparison.OrdinalIgnoreCase) ||
                         st.Contains("GameOver", StringComparison.OrdinalIgnoreCase))
                {
                    phaseStr = "round_settling";
                    solverPhase = TurnPhase.RoundSettling;
                    currentActor = Seat.Player;
                    if (st.Contains("SelectedGlassBoth", StringComparison.OrdinalIgnoreCase) ||
                        st.Contains("Bust", StringComparison.OrdinalIgnoreCase))
                    {
                        playerActedThisTray = true;
                        femmeActedThisTray = true;
                    }
                }
                else if (ruleSuggestion != null)
                {
                    phaseStr = "femme_rule_reveal";
                    solverPhase = TurnPhase.FemmeRuleReveal;
                    currentActor = Seat.Player;
                }
                else if (cups.Count == 0 || isPourPreviewBeforeCover)
                {
                    phaseStr = "bottle_rack_setup";
                    solverPhase = TurnPhase.BottleRackSetup;
                    currentActor = Seat.Player;
                }
                else
                {
                    phaseStr = "trick_and_drink";
                    solverPhase = TurnPhase.TrickAndDrink;
                    currentActor = (wonFlip || anyPlayerRevealed || hasUsablePlayerTrick || _trayPlayerUsedAnyTrick) ? Seat.Player : Seat.Femme;
                }
            }
            else if (ruleSuggestion != null)
            {
                phaseStr = "femme_rule_reveal";
                solverPhase = TurnPhase.FemmeRuleReveal;
                currentActor = Seat.Player;
            }
            else if (cups.Count == 0 || isPourPreviewBeforeCover)
            {
                phaseStr = "bottle_rack_setup";
                solverPhase = TurnPhase.BottleRackSetup;
                currentActor = Seat.Player;
            }
            else if ((playerActedThisTray && femmeActedThisTray) || isDiscardedThirdGlass || playerBusted || femmeBusted)
            {
                phaseStr = "round_settling";
                solverPhase = TurnPhase.RoundSettling;
                currentActor = Seat.Player;
                playerActedThisTray = true;
                femmeActedThisTray = true;
            }
            else if (femmeActedThisTray && !playerActedThisTray)
            {
                phaseStr = "trick_and_drink";
                solverPhase = TurnPhase.TrickAndDrink;
                currentActor = Seat.Player;
            }
            else if (playerActedThisTray && !femmeActedThisTray)
            {
                phaseStr = "trick_and_drink";
                solverPhase = TurnPhase.TrickAndDrink;
                currentActor = Seat.Femme;
            }
            else
            {
                phaseStr = "trick_and_drink";
                solverPhase = TurnPhase.TrickAndDrink;
                currentActor = (wonFlip || anyPlayerRevealed || hasUsablePlayerTrick || _trayPlayerUsedAnyTrick) ? Seat.Player : Seat.Femme;
            }

            bool isSelectGlassPlayerActive =
                activeAbilities.ActiveMainGameStatePhase == 2 ||
                (activeAbilities.ActiveMainGameStateClass?.Contains("SelectGlassPlayer", StringComparison.OrdinalIgnoreCase) == true);

            // Live multi-drink / turn-buff states from ASC & DrinkResultEffects (+0x1A8):
            // - Double-Fist (GA_SkillEffect_SelectGlassTwice_C): Player drinks 2 cups this tray (2 left before 1st pick, 1 left on 2nd pick).
            // - Bell of Confusion (GA_SkillEffect_SelectGlassTwice_Fam_C): Player picks 1 cup, then Femme is forced to drink 2 cups!
            // - Pukey Kiss (UBCS_DrinkResultEffect_GiveDeltaAlcohol): Player immediately picks 1 cup whose positive gain transfers to Femme!
            int forcedDrinksRemaining = 0;
            if (currentActor == Seat.Player && phaseStr == "trick_and_drink" && playerSelectedCount < 2)
            {
                if (activeAbilities.PlayerSelectGlassTwiceActive)
                {
                    forcedDrinksRemaining = playerSelectedCount == 0 ? 2 : 1;
                }
                else if (isSelectGlassPlayerActive && activeAbilities.ActiveSkillSelectGlassClass == null)
                {
                    forcedDrinksRemaining = 1;
                }
                else if (playerRedirectGainToOpponent || activeAbilities.FamSelectGlassTwiceActive)
                {
                    forcedDrinksRemaining = 1;
                }
            }
            int pendingOpponentForcedDrinks = activeAbilities.FamSelectGlassTwiceActive ? 2 : 0;

            // The first selection is unavailable but still in the joint draw. In particular,
            // SelectedBy alone does not authorize revealing its value or its drink identity.
            int? pendingGlassSlot = null;
            if (forcedDrinksRemaining == 1 && playerSelectedCount == 1 && unconsumedCups > 0 &&
                (activeAbilities.PlayerSelectGlassTwiceActive || isSelectGlassPlayerActive))
            {
                var entry = rawGlassEntries[playerSelectedIndex];
                BottleSpec bottle = boardPool[playerSelectedIndex];
                CupSlot pending = PendingPlayerGlass(cups[playerSelectedIndex], bottle,
                    entry.Opened && !isPourPreviewBeforeCover, _cupOrderEpoch);
                cups[playerSelectedIndex] = pending;
                pendingGlassSlot = pending.SlotIndex;
                unconsumedPool.Add(bottle);
                unconsumedPool.Sort((a, b) => a.BaseProof.CompareTo(b.BaseProof));
            }

            // While Double-Fist is still letting Player pick Cup #1/#2, keep PlayerActedThisTray=false so Expectiminimax
            // knows the tray is not over and Femme will still drink the remaining glass(es) afterward.
            bool effectivePlayerActedThisTray = forcedDrinksRemaining > 0 && currentActor == Seat.Player
                ? false
                : playerActedThisTray;

            bool inMatchNow = !isEventScene && (cups.Count > 0 || rackPreview != null || ruleSuggestion != null || currentTurn > 0 || playerDrunk > 0 || femmeDrunk > 0 || activeAbilities.ActiveMainGameStateClass != null);
            bool heavenQteContext =
                activeAbilities.ActiveCoinFlipIsHeavenOrHell ||
                DateTime.UtcNow < _trayWaitingHeavenUntilUtc ||
                string.Equals(_pendingTrickRuleId, "heaven_or_hell", StringComparison.OrdinalIgnoreCase) ||
                (activeAbilities.ActiveSkillSelectGlassClass?.Contains("ChangeDrinkByCoinflip", StringComparison.OrdinalIgnoreCase) == true) ||
                (phaseStr == "trick_and_drink" && cups.Count > 0);
            CoinFlipQteHandle? coinFlipQte = inMatchNow ? TryDetectActiveCoinFlipQte(activeAbilities, heavenQteContext) : null;
            UiFocusTelemetry? uiFocus = ReadUiFocusTelemetry(glassPtrToSlot, playerPtr, out NativeActionHandles nativeHandles, coinFlipQte, directorActorPtr, activeAbilities);
            if (ruleSuggestion is { CanChange: true } &&
                (solverPhase != TurnPhase.FemmeRuleReveal || !IsRuleChangeEnabled(nativeHandles.HandChoiceLeftCompPtr)))
                ruleSuggestion = ruleSuggestion with { CanChange = false };

            TableState tableState = prelimTable with
            {
                Phase = solverPhase,
                CurrentActor = currentActor,
                Player = prelimSeat with { HandTricks = handTricks },
                PlayerActedThisTray = effectivePlayerActedThisTray,
                FemmeActedThisTray = femmeActedThisTray,
                PukeyKissUsedThisRound = !isEventScene &&
                    ReadInt32TArray(_cachedDirector + (ulong)_off.DirectorUsedTrickIdsOffset, maxCount: 64).Contains(9),
                ForcedDrinksRemaining = forcedDrinksRemaining,
                PendingGlassSlot = pendingGlassSlot,
                PendingOpponentForcedDrinks = pendingOpponentForcedDrinks,
                RackPreview = rackPreview,
                RuleSuggestion = ruleSuggestion
            };

            int proofMult = _registry.ResolveProofMultiplier(tableState);
            PosteriorAnalysis post = PosteriorCalculator.Compute(tableState, Seat.Player, proofMult, RuleConfig.Default);

            // Track exact per-tray trick card usage & landed outcomes so advisors/LLMs never miscount used cards
            UpdatePerTrayTrickUsageLedger(
                phaseStr,
                isPourPreviewBeforeCover,
                waitingRevealAnim,
                handTricks,
                post.CupPosteriors,
                slotLabels,
                cupMultipliers,
                playerDrunk,
                playerCap);
            if (currentActor == Seat.Player) tableState = tableState with { TricksUsedThisTurn = _trayTricksUsed };

            // Build concise human-readable restriction/modifier tags for telemetry & LLM clarity
            var restrictions = new List<string>();
            if (actualTrickTaxCost > 0)
            {
                restrictions.Add(coinUsedMult > 1.01f
                    ? $"诡计税:用卡耗{actualTrickTaxCost}币(基准{baseTrickCoinCost}×{coinUsedMult:0.#})"
                    : $"诡计税:用卡耗{actualTrickTaxCost}币");
            }
            if (tableState.EffectiveRequiredAlcoholAddition > 0)
            {
                restrictions.Add($"脑雾/门槛增量:+{tableState.EffectiveRequiredAlcoholAddition}");
            }
            if (soulReqOffset != 0)
            {
                restrictions.Add($"灵魂门槛修正:{soulReqOffset:+#;-#;0}");
            }
            if (reqPlayerGeFemme)
            {
                restrictions.Add("限制:需玩家醉酒度≥梵");
            }
            if (!string.IsNullOrWhiteSpace(lockedTrickRuleId))
            {
                string lockName = GameCatalog.FindTrick(lockedTrickRuleId)?.NameZh ?? lockedTrickRuleId;
                restrictions.Add($"限制:本回合仅限「{lockName}」");
            }
            if (handTricks.Any(t => t.IsSealed))
            {
                restrictions.Add("禁止:部分手牌已封印");
            }
            if (handTricks.Any(t => t.IsFaceDown))
            {
                restrictions.Add("障眼洗牌:可用手牌已盖牌");
            }
            if (playerLiverReduction > 0)
            {
                restrictions.Add($"恶魔之肝:正度数酒增醉-{playerLiverReduction}");
            }
            if (playerBadBuzzAddition > 0)
            {
                restrictions.Add($"烂醉:饮酒增醉+{playerBadBuzzAddition}");
            }
            if (isReverseGlassSelect)
            {
                restrictions.Add("选杯互换生效");
            }
            if (forcedDrinksRemaining >= 2)
            {
                restrictions.Add($"双杯双饮:须连喝{forcedDrinksRemaining}杯");
            }
            if (pendingOpponentForcedDrinks >= 2)
            {
                restrictions.Add($"错乱之钟:梵将连喝{pendingOpponentForcedDrinks}杯");
            }
            if (playerRedirectGainToOpponent)
            {
                restrictions.Add("呕吐之吻:增醉转嫁给梵");
            }
            if (tableState.PukeyKissUsedThisRound)
            {
                restrictions.Add("本轮已使用呕吐之吻");
            }
            if (playerHalvePositiveGain)
            {
                restrictions.Add("双杯减半:合计增醉减半");
            }
            if (effectiveHandLimit > 0 && handTricks.Count > effectiveHandLimit)
            {
                restrictions.Add($"手牌超限:{handTricks.Count}/{effectiveHandLimit}(需弃{handTricks.Count - effectiveHandLimit})");
            }
            else if (effectiveHandLimit > 0 && handTricks.Count == effectiveHandLimit)
            {
                restrictions.Add($"手牌已满:{handTricks.Count}/{effectiveHandLimit}");
            }

            // Compute optional 11-ending target route plan (only active when user/pet selects a target ending)
            EndingRoutePlan? activePlan = ComputeActiveEndingPlan(
                ReadEndingProgressState(gameLevel, round, coins, isWinSearch: true, handTricks) with
                {
                    PukeyKissUsedThisRound = tableState.PukeyKissUsedThisRound,
                    PukeyKissPending = !isEventScene && playerRedirectGainToOpponent
                });
            SolveBudget activeBudget = activePlan != null
                ? ProbeSolveBudget with { Objective = activePlan.Objective, ActiveEndingPlan = activePlan }
                : ProbeSolveBudget;

            // Compute cached real-time Expectiminimax Top-3 advice (covers trick_and_drink, bottle_rack_setup, and femme_rule_reveal)
            string? solverSeat = null;
            double? solverBaseline = null;
            IReadOnlyList<SolverAdviceItem> solverTopK = Array.Empty<SolverAdviceItem>();
            bool canSolveTrickAndDrink = !isEventScene && !playerBusted && !femmeBusted && phaseStr == "trick_and_drink" &&
                (currentActor != Seat.Player || playerSelectedCount < 2) && cups.Any(c => !c.Consumed) && unconsumedPool.Count > 0;
            bool canSolveRack = !isEventScene && !playerBusted && !femmeBusted && phaseStr == "bottle_rack_setup" && !isPourPreviewBeforeCover && rackPreview != null && rackPreview.Bottles.Count > 0;
            bool canSolveRuleSuggest = !isEventScene && !playerBusted && !femmeBusted && phaseStr == "femme_rule_reveal" && ruleSuggestion != null;
            bool canSolveNow = canSolveTrickAndDrink || canSolveRack || canSolveRuleSuggest;
            if (canSolveNow)
            {
                string solveKey = BuildSolveCacheKey(tableState, proofMult, activePlan) + (NativeCoinAim ? "|aim" : "|random");
                if (solveKey != _lastSolveKey)
                {
                    SolveReport report = _solver.Solve(tableState, currentActor,
                        NativeCoinAim ? RuleConfig.NativeAutopilot : RuleConfig.Default, activeBudget);
                    _lastSolveKey = solveKey;
                    _cachedSolverSeat = currentActor.ToProtocolId();
                    _cachedSolverBaseline = Math.Round(report.BaselineWinProb, 4);
                    _cachedSolverTopK = report.RankedCandidates
                        .Take(3)
                        .Select((c, idx) => new SolverAdviceItem(
                            Rank: idx + 1,
                            ActionId: c.Action.ActionId,
                            LabelZh: HumanizeCupLabel(c.Action.LabelZh, slotLabels),
                            WinProb: Math.Round(c.WinProb, 4),
                            ImmediateBustProb: Math.Round(c.ImmediateBustProb, 4),
                            ExpectedSelfDrunkDelta: Math.Round(c.ExpectedSelfDrunkDelta, 2),
                            RiskTag: FormatRiskTag(c.RiskTag),
                            ReasonZh: HumanizeCupLabel(c.ShortReasonZh, slotLabels)
                        ) { Coin = c.Action.Coin })
                        .ToArray();
                }
                solverSeat = _cachedSolverSeat;
                solverBaseline = _cachedSolverBaseline;
                solverTopK = _cachedSolverTopK;
            }
            else
            {
                _lastSolveKey = string.Empty;
                _cachedSolverSeat = null;
                _cachedSolverBaseline = null;
                _cachedSolverTopK = Array.Empty<SolverAdviceItem>();
            }

            // When Hand-Limit Discard Mode is active, surface ranked discard recommendations in SolverTopK for WebUI / advisor!
            if (nativeHandles.HandCardsDiscardMode && handTricks.Count > 0)
            {
                int reqDiscard = nativeHandles.DiscardRequiredCount > 0
                    ? nativeHandles.DiscardRequiredCount
                    : Math.Max(1, handTricks.Count - effectiveHandLimit);
                DiscardPlan discardPlan = ExpectiminimaxSolver.EvaluateDiscardPlan(tableState, reqDiscard, activePlan);
                if (discardPlan.RankedDiscardFirst.Count > 0)
                {
                    solverSeat = Seat.Player.ToProtocolId();
                    solverTopK = discardPlan.RankedDiscardFirst
                        .Take(3)
                        .Select((c, idx) => new SolverAdviceItem(
                            Rank: idx + 1,
                            ActionId: $"discard:item_{c.HandIndex}",
                            LabelZh: c.RecommendDiscard ? $"弃置「{c.DisplayNameZh}」" : $"保留「{c.DisplayNameZh}」",
                            WinProb: 1.0,
                            ImmediateBustProb: 0.0,
                            ExpectedSelfDrunkDelta: 0.0,
                            RiskTag: c.RecommendDiscard ? "safe" : "moderate",
                            ReasonZh: c.ReasonZh))
                        .ToArray();
                }
            }

            return new LiveSnapshot(
                ProcessFound: true,
                InMatch: inMatchNow,
                SceneLabel: isEventScene ? "剧情/酒吧探索" : $"Lv.{gameLevel} 第{round}轮 第{currentTurn}回合",
                GameLevel: gameLevel,
                Round: round,
                Turn: currentTurn,
                CupOrderEpoch: _cupOrderEpoch,
                Phase: phaseStr,
                CurrentActor: currentActor.ToProtocolId(),
                PlayerDrunk: playerDrunk,
                PlayerCap: playerCap,
                PlayerCoins: coins,
                PlayerBusted: playerBusted,
                FemmeDrunk: femmeDrunk,
                FemmeCap: femmeCap,
                FemmeBusted: femmeBusted,
                FamRuleGauge: famGauge,
                ActiveRule: primaryRule,
                ComboRules: comboRules,
                PlayerTricks: handTricks,
                RemainingPool: unconsumedPool,
                CupPosteriors: post.CupPosteriors,
                RawPhase: rawPhase,
                WonCoinFlip: wonFlip,
                PlayerActedThisTray: effectivePlayerActedThisTray,
                FemmeActedThisTray: femmeActedThisTray,
                SolverSeat: solverSeat,
                SolverBaselineWinProb: solverBaseline,
                SolverTopK: solverTopK,
                SlotLabels: slotLabels,
                WaitingRevealAnimation: waitingRevealAnim,
                TrickTaxCoinCost: actualTrickTaxCost,
                RequiredAlcoholAddition: tableState.EffectiveRequiredAlcoholAddition,
                RequiredAlcoholMultiplier: reqAlcMult,
                SoulRequiredAlcoholOffset: soulReqOffset,
                ReservedTrickTaxCoins: reservedTaxCoins,
                RequirePlayerAlcoholAtLeastFemme: reqPlayerGeFemme,
                LockedTrickRuleId: lockedTrickRuleId,
                CoinUsedMultiplier: Math.Max(coinUsedMult, activeRuleCoinMult),
                PlayerLiverReduction: playerLiverReduction,
                PlayerBadBuzzAddition: playerBadBuzzAddition,
                IsReverseGlassSelect: isReverseGlassSelect,
                CupMultipliers: cupMultipliers,
                ActiveRestrictions: restrictions,
                RackPreview: rackPreview,
                RuleSuggestion: ruleSuggestion,
                EndingPlan: activePlan,
                TurnUsedTricks: _trayUsedTricks.Count > 0 ? _trayUsedTricks.ToArray() : null,
                UiFocus: uiFocus,
                NativeHandles: nativeHandles,
                PlayerHandLimit: effectiveHandLimit,
                PlayerBaseHandLimit: baseHandLimit,
                PlayerSoulHandLimitBonus: soulHandLimitBonus,
                PlayerHandOverflowCount: Math.Max(handOverflowCount, Math.Max(0, handTricks.Count - effectiveHandLimit)),
                DiscardRewardCoinsPerCard: discardCoinPerCard,
                IsDiscardMode: nativeHandles.HandCardsDiscardMode,
                DiscardRequiredCount: nativeHandles.DiscardRequiredCount,
                DiscardSelectedCount: nativeHandles.DiscardSelectedCount,
                ForcedDrinksRemaining: forcedDrinksRemaining,
                PendingOpponentForcedDrinks: pendingOpponentForcedDrinks,
                PlayerRedirectGainToOpponent: playerRedirectGainToOpponent,
                PlayerHalvePositiveGain: playerHalvePositiveGain,
                OverkillMargin: overkillMargin,
                PlayerGlassesDrunkThisMatch: playerGlassesDrunk
            ) { SolverTable = tableState };
        }

        internal static CupSlot PendingPlayerGlass(CupSlot slot, BottleSpec bottle, bool opened, int epoch)
        {
            var pending = slot with { Consumed = true, PublicKnownBaseProof = null, DrinkId = opened ? slot.DrinkId : null };
            return opened ? pending.WithPrivateKnowledge(Seat.Player, bottle.BaseProof, epoch) : pending;
        }

        private void UpdatePerTrayTrickUsageLedger(
            string phaseStr,
            bool isPourPreviewBeforeCover,
            bool waitingRevealAnim,
            IReadOnlyList<TrickCardInstance> handTricks,
            IReadOnlyList<CupPosterior> cupPosteriors,
            IReadOnlyDictionary<int, string> slotLabels,
            IReadOnlyDictionary<int, int> cupMultipliers,
            int playerDrunk,
            int playerCap)
        {
            if (phaseStr != "trick_and_drink" || isPourPreviewBeforeCover || cupPosteriors.Count == 0)
            {
                return;
            }

            var curCounts = new Dictionary<string, (string RuleId, string DisplayNameZh, int Count)>(StringComparer.Ordinal);
            foreach (TrickCardInstance t in handTricks)
            {
                if (t.IsPassive || t.IsFaceDown) continue;
                // The displayed level can change on sobriety without consuming a card.
                string key = t.RuleId;
                curCounts[key] = curCounts.TryGetValue(key, out var prev)
                    ? (prev.RuleId, prev.DisplayNameZh, prev.Count + 1)
                    : (t.RuleId, t.DisplayNameZh, 1);
            }

            if (!_trayHandBaselineInitialized)
            {
                _trayPrevActiveHandCounts = curCounts;
                _trayHandBaselineInitialized = true;
                return;
            }

            // Detect newly consumed active trick card(s) by comparing against previous tick's hand counts
            var decreased = new List<(string RuleId, string DisplayNameZh, int Delta)>();
            foreach (KeyValuePair<string, (string RuleId, string DisplayNameZh, int Count)> kv in _trayPrevActiveHandCounts)
            {
                int nowCnt = curCounts.TryGetValue(kv.Key, out var cur) ? cur.Count : 0;
                if (nowCnt < kv.Value.Count)
                {
                    decreased.Add((kv.Value.RuleId, kv.Value.DisplayNameZh, kv.Value.Count - nowCnt));
                }
            }

            if (decreased.Count > 0)
            {
                // If Resetting Shot vanished while other cards also got swapped, log only Resetting Shot
                var resetCard = decreased.FirstOrDefault(d => d.RuleId == "resetting_shot");
                if (!string.IsNullOrEmpty(resetCard.RuleId))
                {
                    decreased.Clear();
                    decreased.Add(resetCard);
                }

                // If another card was already pending (rare back-to-back play), flush it first
                if (_pendingTrickRuleId != null)
                {
                    FinalizePendingTrickEntry(cupPosteriors, slotLabels, cupMultipliers, playerDrunk, playerCap);
                }

                foreach (var dec in decreased)
                {
                    _trayPlayerUsedAnyTrick = true;
                    _trayTricksUsed += dec.Delta;
                    bool hasDelayedEffect = dec.RuleId is "check" or "cool_off" or "heaven_or_hell" or "demons_blessing";
                    if (hasDelayedEffect && dec.Delta == 1 && _pendingTrickRuleId == null)
                    {
                        _pendingTrickRuleId = dec.RuleId;
                        _pendingTrickNameZh = dec.DisplayNameZh;
                        _pendingPreRevealedSlots = new HashSet<int>(
                            cupPosteriors.Where(c => !c.Consumed && c.KnowledgeSource == CupKnowledgeSource.Revealed).Select(c => c.SlotIndex));
                        _pendingPreDrunk = playerDrunk;
                        _pendingPreCap = playerCap;
                        _pendingPreCupMults = new Dictionary<int, int>(cupMultipliers);
                        _pendingPreCupProofs = cupPosteriors
                            .Where(c => !c.Consumed && c.KnownEffectiveProof.HasValue)
                            .ToDictionary(c => c.SlotIndex, c => c.KnownEffectiveProof!.Value);
                    }
                    else
                    {
                        _trayUsedTricks.Add($"{dec.DisplayNameZh}×{dec.Delta}");
                    }
                }
            }

            _trayPrevActiveHandCounts = curCounts;

            // Finalize delayed-animation card once animation wait finishes (or immediately if effect already landed)
            if (_pendingTrickRuleId != null && !waitingRevealAnim)
            {
                FinalizePendingTrickEntry(cupPosteriors, slotLabels, cupMultipliers, playerDrunk, playerCap);
            }
        }

        private void FinalizePendingTrickEntry(
            IReadOnlyList<CupPosterior> cupPosteriors,
            IReadOnlyDictionary<int, string> slotLabels,
            IReadOnlyDictionary<int, int> cupMultipliers,
            int playerDrunk,
            int playerCap)
        {
            string ruleId = _pendingTrickRuleId ?? string.Empty;
            string nameZh = _pendingTrickNameZh ?? ruleId;
            _pendingTrickRuleId = null;
            _pendingTrickNameZh = null;

            string? detail = null;
            if (ruleId == "check")
            {
                var newlyRevealed = cupPosteriors
                    .Where(c => !c.Consumed && c.KnowledgeSource == CupKnowledgeSource.Revealed && !_pendingPreRevealedSlots.Contains(c.SlotIndex))
                    .Select(c =>
                    {
                        string pos = slotLabels.TryGetValue(c.SlotIndex, out string? lbl) ? lbl : $"第{c.SlotIndex + 1}杯";
                        return c.KnownEffectiveProof.HasValue ? $"{pos}={c.KnownEffectiveProof.Value}°" : pos;
                    })
                    .ToList();
                if (newlyRevealed.Count > 0)
                {
                    detail = $"翻出{string.Join("、", newlyRevealed)}";
                }
            }
            else if (ruleId == "cool_off")
            {
                if (playerDrunk != _pendingPreDrunk || playerCap != _pendingPreCap)
                {
                    detail = $"醉酒{_pendingPreDrunk}→{playerDrunk},上限{_pendingPreCap}→{playerCap}";
                }
            }
            else if (ruleId == "demons_blessing")
            {
                var boosted = cupMultipliers
                    .Where(kv => kv.Value > (_pendingPreCupMults.TryGetValue(kv.Key, out int pm) ? pm : 1))
                    .Select(kv =>
                    {
                        string pos = slotLabels.TryGetValue(kv.Key, out string? lbl) ? lbl : $"第{kv.Key + 1}杯";
                        return $"{pos}×{kv.Value}";
                    })
                    .ToList();
                if (boosted.Count > 0)
                {
                    detail = string.Join("、", boosted);
                }
            }
            else if (ruleId == "heaven_or_hell")
            {
                var changed = cupPosteriors
                    .Where(c => !c.Consumed && c.KnownEffectiveProof.HasValue &&
                        (!_pendingPreCupProofs.TryGetValue(c.SlotIndex, out int oldP) || oldP != c.KnownEffectiveProof.Value))
                    .Select(c =>
                    {
                        string pos = slotLabels.TryGetValue(c.SlotIndex, out string? lbl) ? lbl : $"第{c.SlotIndex + 1}杯";
                        return $"{pos}→{c.KnownEffectiveProof!.Value}°";
                    })
                    .ToList();
                detail = changed.Count > 0 ? string.Join("、", changed) : "已改杯酒种";
            }

            _trayUsedTricks.Add(string.IsNullOrEmpty(detail) ? $"{nameZh}×1" : $"{nameZh}×1({detail})");
        }

        private ActiveFemmeRule? ResolveFemmeRuleFromPtr(ulong fptr)
        {
            if (fptr == 0) return null;
            string fname = ReadObjectName(fptr);
            if (string.IsNullOrEmpty(fname)) return null;
            FemmeRuleDefinition? def = GameCatalog.FemmeRules.FirstOrDefault(r => fname.Contains(r.AssetId, StringComparison.OrdinalIgnoreCase));
            if (def == null) return null;
            return new ActiveFemmeRule(
                def.RuleId,
                def.NameZh,
                def.ProofMultiplier,
                def.CoinMultiplier,
                GameCatalog.FormatFemmeRuleDescZh(def.RuleId));
        }

        private static int GlassSlot(double x) => x < -10.0 ? 0 : x > 10.0 ? 2 : 1;

        private BottleSpec ReadBottleSpecFromDrinkPtr(ulong drinkPtr, int activeRuleProofMult, int femmeDrunk)
        {
            int drinkId = drinkPtr != 0 ? ReadInt32(drinkPtr + (ulong)_off.DrinkDataIdOffset) : 0;
            int defaultAlcohol = drinkPtr != 0 ? ReadInt32(drinkPtr + (ulong)_off.DrinkDataDefaultAlcoholOffset) : 0;
            int rawAlcohol = drinkPtr != 0 ? ReadInt32(drinkPtr + (ulong)_off.DrinkDataAlcoholOffset) : 1;
            int appliedBlessing = drinkPtr != 0 ? Math.Clamp(ReadInt32(drinkPtr + (ulong)_off.DrinkDataAppliedBlessingCountOffset), 0, 8) : 0;
            DrinkDefinition? drinkDef = GameCatalog.FindDrink(drinkId);

            if (drinkDef != null)
            {
                if (drinkDef.DynamicMatchesHalfFemmeDrunk)
                {
                    int astAbv = (rawAlcohol > 0 && rawAlcohol <= 99)
                        ? (activeRuleProofMult > 1 && rawAlcohol % activeRuleProofMult == 0 ? rawAlcohol / activeRuleProofMult : rawAlcohol)
                        : (defaultAlcohol > 1 && defaultAlcohol <= 99 ? defaultAlcohol : Math.Max(1, femmeDrunk / 2));
                    return new BottleSpec(drinkDef.Slug, drinkDef.NameZh, Math.Clamp(astAbv, 1, 99), true, null, drinkId, drinkDef.RewardCoins);
                }
                if (appliedBlessing > 0)
                {
                    int blessedBase = drinkDef.BaseAlcohol;
                    for (int b = 0; b < appliedBlessing; b++)
                    {
                        blessedBase = Math.Clamp(blessedBase * 2, -99, 99);
                    }
                    return drinkDef.ToBottleSpec(femmeDrunk) with { BaseProof = blessedBase };
                }
                return drinkDef.ToBottleSpec(femmeDrunk);
            }

            int unscaled = defaultAlcohol != 0 && Math.Abs(defaultAlcohol) <= 99
                ? defaultAlcohol
                : (activeRuleProofMult > 1 && rawAlcohol % activeRuleProofMult == 0 ? rawAlcohol / activeRuleProofMult : rawAlcohol);
            bool isSpecial = drinkPtr != 0 && ReadByte(drinkPtr + (ulong)_off.DrinkDataIsSpecialOffset) != 0;
            return new BottleSpec($"drink_{drinkId}", $"{unscaled}度酒", unscaled, isSpecial, null, drinkId);
        }

        /// <summary>
        /// Exact mirror of BCS_GetRerollCostBase (0x144DE3BE0), BCS_GetRerollCost_sub (0x144E079B0),
        /// and BCS_GetFamRuleChangeCost (0x144DEE470) using live MainGameRule &amp; GameLevelData memory.
        /// Only the rack uses the Lv.1..4 estimate when soft references are unloaded.
        /// A rule price of -1 is unknown and cannot authorize a reroll.
        /// </summary>
        private void ResolveGameLevelAndDifficultyCosts(
            int gameLevel,
            float coinUsedMult,
            ulong suggestedPrimaryPtr,
            ulong suggestedPartnerPtr,
            bool hasSuggestedCombo,
            int? suggestedComboCost,
            int famRuleChangeCountThisTurn,
            out int rerollCostBase,
            out float drinkRerollDiffMult,
            out int famRuleChangeCost)
        {
            rerollCostBase = Math.Clamp(gameLevel, 1, 4) * 10;
            drinkRerollDiffMult = 1.0f;
            float famRuleDiffMult = 1.0f;
            famRuleChangeCost = -1;
            int? ruleBase = null;

            ulong mainGameRulePtr = _cachedProgress != 0
                ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressMainGameRuleOffset)
                : 0;
            if (mainGameRulePtr == 0 && _cachedDirector != 0)
            {
                mainGameRulePtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorMainGameRuleOffset);
            }

            int levelWinCount = _cachedProgress != 0
                ? ReadOptionalInt32(_cachedProgress + (ulong)_off.ProgressCurrentLevelWinCountOffset) ?? -1 : 0;
            bool isHardMode = _cachedProgress != 0 && ReadByte(_cachedProgress + (ulong)_off.ProgressIsHardModeOffset) != 0;

            ulong gameLevelDataPtr = 0;
            ulong levelsData = 0;
            int levelsNum = 0;
            bool isChallengeLevel = false;
            if (mainGameRulePtr != 0)
            {
                levelsData = ReadUInt64(mainGameRulePtr + (ulong)_off.MainGameRuleGameLevelDatasOffset);
                levelsNum = ReadInt32(mainGameRulePtr + (ulong)_off.MainGameRuleGameLevelDatasOffset + 8);
                if (levelsData != 0 && levelsNum > 0 && levelsNum <= 16)
                {
                    isChallengeLevel = levelsNum > 1 && gameLevel == levelsNum;
                    if (isHardMode || isChallengeLevel)
                    {
                        ulong hardModAddr = mainGameRulePtr + (ulong)_off.MainGameRuleHardModifiersOffset;
                        drinkRerollDiffMult = SanitizeMultiplier(ReadFloat(hardModAddr + 0x14), 1.0f);
                        famRuleDiffMult = ReadBytes(hardModAddr + 0x18, 4) is { } mult ? BitConverter.ToSingle(mult) : float.NaN;
                    }

                    int idx = Math.Clamp(gameLevel - 1, 0, levelsNum - 1);
                    int weakObjIdx = ReadInt32(levelsData + (ulong)(idx * 0x28));
                    gameLevelDataPtr = ReadObjectByInternalIndex(weakObjIdx);
                }
            }

            int famTableLevel = gameLevel;
            if (gameLevelDataPtr != 0)
            {
                // BCS_GetRerollCostBase (0x144DE3BE0): check Rounds[levelWinCount].RerollCostBaseOverride (+0x0C), fallback +0x50
                ulong roundsData = ReadUInt64(gameLevelDataPtr + (ulong)_off.GameLevelRoundsOffset);
                int roundsNum = ReadOptionalInt32(gameLevelDataPtr + (ulong)_off.GameLevelRoundsOffset + 8) ?? -1;
                byte[]? round = roundsData != 0 && roundsNum is > 0 and <= 128
                    ? ReadBytes(roundsData + (ulong)(Math.Clamp(levelWinCount, 0, roundsNum - 1) * 0x10), 0x10) : null;
                int roundOverride = round == null ? 0 : BitConverter.ToInt32(round, 0x0C);
                int? baseVal = roundOverride > 0 ? roundOverride : ReadOptionalInt32(gameLevelDataPtr + (ulong)_off.GameLevelRerollCostBaseOffset);
                if (baseVal is > 0 and <= 10_000) rerollCostBase = baseVal.Value;
                if ((roundsNum == 0 || (round != null && levelWinCount >= 0)) && baseVal is >= 0 and <= 10_000)
                    ruleBase = baseVal;
                if (isChallengeLevel && suggestedPrimaryPtr != 0)
                {
                    // Challenge draws its explicit prices from the selected rule pool, but uses its own base.
                    if (levelWinCount < 0 || (roundsNum != 0 && round == null)) return;
                    int pool = round == null ? 0 : BitConverter.ToInt32(round, 4);
                    if (pool > 0) famTableLevel = pool;
                    if (ReadInt32(_cachedProgress + (ulong)_off.ProgressChallengeOverrideRoundOffset) == levelWinCount + 1 &&
                        ReadByte(_cachedProgress + (ulong)_off.ProgressChallengeUseLevel4Offset) != 0) famTableLevel = 4;
                }
            }

            if (suggestedPrimaryPtr == 0 || _cachedProgress == 0 || gameLevel > levelsNum || famTableLevel > levelsNum ||
                famRuleChangeCountThisTurn < 0 || !float.IsFinite(coinUsedMult) || coinUsedMult < 0 ||
                !float.IsFinite(famRuleDiffMult) || famRuleDiffMult < 0 ||
                !IsLiveNonGarbageUObject(gameLevelDataPtr) || !IsObjectSubclassOf(gameLevelDataPtr, "GameLevelDataAsset") ||
                !IsLiveNonGarbageUObject(suggestedPrimaryPtr) || (suggestedPartnerPtr != 0 && !IsLiveNonGarbageUObject(suggestedPartnerPtr))) return;
            if (famTableLevel != gameLevel)
            {
                gameLevelDataPtr = ReadObjectByInternalIndex(ReadInt32(levelsData + (ulong)((famTableLevel - 1) * 0x28)));
                if (!IsLiveNonGarbageUObject(gameLevelDataPtr) || !IsObjectSubclassOf(gameLevelDataPtr, "GameLevelDataAsset")) return;
            }

            // BCS_GetFamRuleChangeCost: a combo only has its own price if the level has a combo table.
            int comboCount = ReadOptionalInt32(gameLevelDataPtr + (ulong)_off.GameLevelFamSkillCombosOffset + 8) ?? -1;
            if (comboCount is < 0 or > 128) return;
            bool combo = (hasSuggestedCombo || suggestedPartnerPtr != 0) && comboCount > 0;
            int? explicitCost = combo ? suggestedComboCost : -1;
            if (explicitCost == -1)
            {
                int tableOffset = combo ? _off.GameLevelFamSkillCombosOffset : _off.GameLevelFamSkillItemsOffset;
                int count = combo ? comboCount : ReadOptionalInt32(gameLevelDataPtr + (ulong)tableOffset + 8) ?? -1;
                if (count is < 0 or > 128) return;
                ulong table = ReadUInt64(gameLevelDataPtr + (ulong)tableOffset);
                int stride = combo ? 0x68 : 0x38;
                if (count > 0)
                {
                    byte[]? rows = ReadBytes(table, count * stride);
                    if (rows == null) return;
                    for (int row = 0; row < rows.Length; row += stride)
                    {
                        if (combo && rows[row] != 0) continue; // Random pair
                        if (!MatchesRuleAsset(rows, row + (combo ? 8 : 0), suggestedPrimaryPtr)) continue;
                        if (combo && !MatchesRuleAsset(rows, row + 0x30, suggestedPartnerPtr)) continue;
                        explicitCost = BitConverter.ToInt32(rows, row + (combo ? 0x60 : 0x30));
                        break;
                    }
                }
            }
            if (explicitCost is null or < -1 || (explicitCost == -1 && ruleBase == null)) return;
            double price = explicitCost >= 0 ? explicitCost.Value : (1.0 + famRuleChangeCountThisTurn) * ruleBase!.Value;
            famRuleChangeCost = (int)Math.Clamp(Math.Floor(price * coinUsedMult * famRuleDiffMult), 0, int.MaxValue);
        }

        private bool MatchesRuleAsset(byte[] rows, int offset, ulong asset)
        {
            // Weighted rule tables use TSoftObjectPtr: weak reference followed by the top-level asset path.
            ulong packageName = BitConverter.ToUInt64(rows, offset + 8);
            if (asset == 0) return packageName == 0;
            int index = BitConverter.ToInt32(rows, offset);
            if (index > 0 && index == ReadInt32(asset + (ulong)_off.UObjectInternalIndexOffset)) return true;
            if (packageName == 0 || BitConverter.ToUInt64(rows, offset + 0x10) != ReadUInt64(asset + (ulong)_off.UObjectNameOffset)) return false;
            ulong outer = ReadUInt64(asset + (ulong)_off.UObjectOuterOffset);
            return IsLikelyUserPtr(outer) && ReadUInt64(outer + (ulong)_off.UObjectNameOffset) == packageName;
        }

        private ulong ReadObjectByInternalIndex(int objIndex)
        {
            if (objIndex <= 0 || objIndex >= 2_000_000) return 0;
            ulong chunksPtr = ReadUInt64(_moduleBase + _off.GUObjectArrayObjectsRva);
            if (chunksPtr == 0) return 0;
            int chunkIdx = objIndex / _off.GUObjectChunkSize;
            int inChunk = objIndex % _off.GUObjectChunkSize;
            ulong chunkAddr = ReadUInt64(chunksPtr + (ulong)(chunkIdx * 8));
            if (chunkAddr == 0) return 0;
            return ReadUInt64(chunkAddr + (ulong)(inChunk * _off.FUObjectItemSize + _off.FUObjectItemObjectOffset));
        }

        private bool IsSearchModeActiveNow()
        {
            if (_cachedSearch == 0) return false;
            ulong searchPlayer = ReadUInt64(_cachedSearch + (ulong)_off.SearchPlayerOffset);
            ulong interactingObj = ReadUInt64(_cachedSearch + (ulong)_off.SearchCurrentInteractingObjectOffset);
            return searchPlayer != 0 || interactingObj != 0;
        }

        /// <summary>
        /// Reads live Bar Exploration (UBCS_SearchModeSubsystem + UBCS_SoulSubsystem) telemetry.
        /// STRICT ZERO-SPOILER DEFAULT: when EnableSearchRadar == false, reads ONLY CurrentInteractingObject (+0xC0)
        /// for the soul popup the player has already opened, and never exposes unvisited map spots.
        /// When EnableSearchRadar == true (user opt-in), also reads SearchAssignments (+0x140) to rank unvisited spots.
        /// </summary>
        private LiveSnapshot BuildBarExplorationSnapshot(int gameLevel, int round, int coins, int playerCap, ulong[] skillPtrs)
        {
            bool isWinSearch = _cachedSearch != 0 && ReadByte(_cachedSearch + (ulong)_off.SearchIsWonOffset) != 0;
            int maxSearch = _cachedSearch != 0 ? Math.Clamp(ReadInt32(_cachedSearch + (ulong)_off.SearchMaxCountOffset), 0, 32) : 0;
            int remSearch = _cachedSearch != 0 ? Math.Clamp(ReadInt32(_cachedSearch + (ulong)_off.SearchRemainingCountOffset), 0, 32) : 0;
            float soulCostMult = ResolveSoulCostMultiplier(gameLevel);

            Dictionary<string, int> acquiredSouls = _cachedSoul != 0
                ? ReadFNameInt32Map(_cachedSoul + (ulong)_off.SoulAcquiredCountsMapOffset)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<string> ownedKeys = _cachedSoul != 0
                ? ReadFNameTArray(_cachedSoul + (ulong)_off.SoulOwnedKeyItemsOffset, 16)
                : new List<string>();
            int pendingNextRoundCount = _cachedSoul != 0
                ? Math.Clamp(ReadInt32(_cachedSoul + (ulong)_off.SoulPendingNextRoundIdsOffset + 8), 0, 32)
                : 0;

            int ownedUniqueCount = 0;
            int ownedCursedCount = 0;
            foreach (var kv in acquiredSouls)
            {
                if (kv.Value <= 0) continue;
                SoulDefinition? sd = GameCatalog.FindSoul(kv.Key);
                if (sd != null && !sd.IsSingleRound) ownedUniqueCount++;
                if (sd != null && sd.IsCursed) ownedCursedCount++;
            }

            // Read non-spoiler exploration flags & cross-run ending/painting/tip state from SearchMode + SaveGame
            bool barDrinkUsed = _cachedSearch != 0 && ReadByte(_cachedSearch + (ulong)_off.SearchBarDrinkUsedOffset) != 0;
            bool famRetreatOnWin = _cachedSearch != 0 && ReadByte(_cachedSearch + (ulong)_off.SearchFamRetreatOnWinOffset) != 0;
            bool isChallengeMode = ResolveIsChallengeMode(gameLevel);

            ulong activeSavePtr = _cachedProgress != 0 ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressSaveDataOffset) : 0;
            ulong normalSavePtr = _cachedProgress != 0 ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressNormalSaveDataOffset) : 0;
            bool isChallengeSaveFlag = _cachedProgress != 0 && ReadByte(_cachedProgress + (ulong)_off.ProgressIsChallengeSaveFlagOffset) != 0;
            if (normalSavePtr == 0 && !isChallengeSaveFlag)
            {
                normalSavePtr = activeSavePtr;
            }

            bool famInRoom = famRetreatOnWin || (activeSavePtr != 0 && ReadByte(activeSavePtr + (ulong)_off.SaveFamInRoomOffset) != 0);
            int oneNightCount = activeSavePtr != 0 ? Math.Clamp(ReadInt32(activeSavePtr + (ulong)_off.SaveOneNightCountOffset), 0, 999) : 0;
            int[] achievedEndings = normalSavePtr != 0
                ? ReadInt32TArray(normalSavePtr + (ulong)_off.SaveAchievedEndingIdsOffset, 32)
                : Array.Empty<int>();
            List<string> acquiredTips = normalSavePtr != 0
                ? ReadFNameTArray(normalSavePtr + (ulong)_off.SaveAcquiredTipIdsOffset, 64)
                : new List<string>();
            List<string> seenPaintings = normalSavePtr != 0
                ? ReadFNameTArray(normalSavePtr + (ulong)_off.SaveSeenPaintingIdsOffset, 16)
                : new List<string>();

            bool pandoraAchieved = achievedEndings.Contains(7);
            bool oneNightEndingAchieved = achievedEndings.Contains(2);
            bool tripDeathAchieved = achievedEndings.Contains(5);
            bool lustSoulUnlocked = oneNightCount > 0 || acquiredTips.Any(t => t.Equals("LustSoul", StringComparison.OrdinalIgnoreCase));
            bool seenFamRoomPainting = seenPaintings.Any(p => p.Equals("FamRoomPainting", StringComparison.OrdinalIgnoreCase));
            bool seenToiletPainting = seenPaintings.Any(p => p.Equals("ToiletPainting", StringComparison.OrdinalIgnoreCase));
            bool seenBarPainting = seenPaintings.Any(p => p.Equals("BarPainting", StringComparison.OrdinalIgnoreCase));
            bool tripDeathArmed = !isWinSearch && _cachedDirector != 0 && ReadByte(_cachedDirector + (ulong)_off.DirectorPlayerOverkilledOffset) != 0;
            bool ownsLustSoul1 = IsSoulOwnedInMap(acquiredSouls, "unique_lust01", "Unique_Lust01");
            int remainLp = _cachedProgress != 0 ? Math.Clamp(ReadInt32(_cachedProgress + (ulong)_off.ProgressLpOffset), -1, 99) : -1;

            EndingRoutePlan? activePlan = ComputeActiveEndingPlan(new EndingProgressState(
                GameLevel: gameLevel,
                Round: round,
                RemainLp: remainLp,
                PlayerCoins: coins,
                IsChallengeMode: isChallengeMode,
                IsWinSearch: isWinSearch,
                AchievedEndingIds: achievedEndings,
                OwnedKeyItems: ownedKeys,
                OwnedCursedSoulCount: ownedCursedCount,
                OwnsLustSoul1: ownsLustSoul1,
                LustSoulUnlocked: lustSoulUnlocked,
                FamInRoom: famInRoom,
                OneNightCount: oneNightCount,
                SeenFamRoomPainting: seenFamRoomPainting,
                SeenToiletPainting: seenToiletPainting,
                SeenBarPainting: seenBarPainting,
                TripDeathArmed: tripDeathArmed,
                HasPukeyKissInHand: skillPtrs.Any(ptr => IsLikelyUserPtr(ptr) &&
                    ReadBytes(ptr + (ulong)_off.SkillItemIsFaceDownOffset, 1) is [0] &&
                    ReadInt32(ptr + (ulong)_off.SkillItemIdOffset) == 9)
            ));

            // Read active unfound Black Rabbits (+50 free coins / optional clue memo); coordinates are ONLY surfaced when EnableSearchRadar == true!
            List<(int SpotId, bool HasMemo)> unfoundRabbits = _cachedSearch != 0
                ? ReadActiveUnfoundRabbits(_cachedSearch + (ulong)_off.SearchActiveRabbitsOffset)
                : new List<(int SpotId, bool HasMemo)>();

            // Zero-spoiler active popup read: ONLY inspects CurrentInteractingObject (+0xC0)
            SoulChoicePreview? activeSoulChoice = null;
            ulong interactingObj = _cachedSearch != 0
                ? ReadUInt64(_cachedSearch + (ulong)_off.SearchCurrentInteractingObjectOffset)
                : 0;
            if (interactingObj != 0)
            {
                int spotId = ReadByte(interactingObj + (ulong)_off.InteractObjectSpotIdOffset);
                string? rawSoulId = ResolveSoulIdForInteractingObject(interactingObj, spotId);
                if (!string.IsNullOrWhiteSpace(rawSoulId))
                {
                    activeSoulChoice = BuildSoulChoicePreview(rawSoulId, spotId, soulCostMult, coins, acquiredSouls);
                }
            }

            // Optional opt-in Search Radar (DEFAULT OFF): reads SearchAssignments (+0x140) and rabbit spots only when explicitly enabled
            List<SearchRadarTarget>? radarTargets = null;
            if (EnableSearchRadar)
            {
                var combined = new List<SearchRadarTarget>();
                foreach (var rb in unfoundRabbits)
                {
                    combined.Add(ExpectiminimaxSolver.ScoreRabbitRadarTarget(rb.SpotId, rb.HasMemo, isChallengeMode));
                }
                if (_cachedSoul != 0)
                {
                    Dictionary<int, string> spotMap = ReadSpotSoulAssignmentMap(_cachedSoul + (ulong)_off.SoulSearchAssignmentsMapOffset);
                    foreach (var kv in spotMap)
                    {
                        SoulDefinition? cat = GameCatalog.FindSoul(kv.Value);
                        if (cat != null && !cat.IsSingleRound && IsSoulOwnedInMap(acquiredSouls, cat.Key, kv.Value))
                        {
                            continue;
                        }
                        int effCost = ComputeEffectiveSoulCoinCost(kv.Value, cat, soulCostMult);
                        combined.Add(ExpectiminimaxSolver.ScoreRadarTarget(
                            spotId: kv.Key,
                            soulKey: cat?.Key ?? kv.Value,
                            effectiveCoinCost: effCost,
                            playerCoins: coins,
                            gameLevel: gameLevel,
                            hasOwnedKeys: ownedKeys.Count > 0,
                            ownedCursedSoulCount: ownedCursedCount,
                            plan: activePlan));
                    }
                }
                if (combined.Count > 0)
                {
                    combined.Sort((a, b) => b.PriorityScore.CompareTo(a.PriorityScore));
                    radarTargets = combined;
                }
            }

            var explorationDraft = new BarExplorationSnapshot(
                IsWinSearch: isWinSearch,
                RemainingSearchCount: remSearch,
                MaxSearchCount: maxSearch,
                GameLevel: gameLevel,
                OwnedKeyItems: ownedKeys,
                OwnedUniqueSoulCount: ownedUniqueCount,
                PendingNextRoundSoulCount: pendingNextRoundCount,
                ActiveSoulChoice: activeSoulChoice,
                RadarEnabled: EnableSearchRadar,
                RadarTargets: radarTargets != null && radarTargets.Count > 0 ? radarTargets : null,
                OwnedCursedSoulCount: ownedCursedCount,
                BarDrinkUsed: barDrinkUsed,
                FamInRoom: famInRoom,
                OneNightCount: oneNightCount,
                LustSoulUnlocked: lustSoulUnlocked,
                SeenPaintingCount: seenPaintings.Count,
                SeenFamRoomPainting: seenFamRoomPainting,
                SeenToiletPainting: seenToiletPainting,
                SeenBarPainting: seenBarPainting,
                PandoraEndingAchieved: pandoraAchieved,
                OneNightEndingAchieved: oneNightEndingAchieved,
                TripDeathEndingAchieved: tripDeathAchieved,
                TripDeathArmed: tripDeathArmed,
                IsChallengeMode: isChallengeMode,
                ActiveUnfoundRabbitCount: unfoundRabbits.Count,
                AchievedEndingIds: achievedEndings.Length > 0 ? achievedEndings : null,
                OwnsLustSoul1: ownsLustSoul1,
                RemainLp: remainLp
            );
            IReadOnlyList<string> advisoriesZh = ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(explorationDraft, coins, activePlan);
            BarExplorationSnapshot exploration = explorationDraft with
            {
                AdvisoriesZh = advisoriesZh.Count > 0 ? advisoriesZh : null
            };

            string? solverSeat = null;
            double? solverBaseline = null;
            IReadOnlyList<SolverAdviceItem> solverTopK = Array.Empty<SolverAdviceItem>();

            if (activeSoulChoice != null)
            {
                var expState = new TableState(
                    RoundIndex: round,
                    TurnIndex: 0,
                    CupOrderEpoch: _cupOrderEpoch,
                    Phase: TurnPhase.BarExploration,
                    CurrentActor: Seat.Player,
                    Player: new SeatState(Seat.Player, Drunk: 0, Cap: playerCap, Coins: coins),
                    Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 18),
                    ActiveRule: ActiveFemmeRule.None,
                    RemainingPool: Array.Empty<BottleSpec>(),
                    Cups: Array.Empty<CupSlot>(),
                    Exploration: exploration
                );

                string solveKey = $"EXP|{gameLevel}|{round}|{coins}|{remSearch}/{maxSearch}|{ownedKeys.Count}|{ownedCursedCount}|{activeSoulChoice.SoulKey}|{activeSoulChoice.EffectiveCoinCost}|{activeSoulChoice.CanAcquire}|{activeSoulChoice.AlreadyOwned}|{activePlan?.ResolvedEndingKey ?? "none"}|{activePlan?.ObjectiveProtocolId ?? "win_normal"}|{activePlan?.PrioritySoulKey}";
                if (solveKey != _lastSolveKey)
                {
                    SolveBudget expBudget = activePlan != null
                        ? ProbeSolveBudget with { Objective = activePlan.Objective, ActiveEndingPlan = activePlan }
                        : ProbeSolveBudget;
                    SolveReport report = _solver.Solve(expState, Seat.Player, RuleConfig.Default, expBudget);
                    _lastSolveKey = solveKey;
                    _cachedSolverSeat = "player";
                    _cachedSolverBaseline = Math.Round(report.BaselineWinProb, 4);
                    _cachedSolverTopK = report.RankedCandidates
                        .Take(3)
                        .Select((c, idx) => new SolverAdviceItem(
                            Rank: idx + 1,
                            ActionId: c.Action.ActionId,
                            LabelZh: c.Action.LabelZh,
                            WinProb: Math.Round(c.WinProb, 4),
                            ImmediateBustProb: Math.Round(c.ImmediateBustProb, 4),
                            ExpectedSelfDrunkDelta: 0.0,
                            RiskTag: FormatRiskTag(c.RiskTag),
                            ReasonZh: c.ShortReasonZh
                        ))
                        .ToArray();
                }
                solverSeat = _cachedSolverSeat;
                solverBaseline = _cachedSolverBaseline;
                solverTopK = _cachedSolverTopK;
            }
            else
            {
                _lastSolveKey = string.Empty;
                _cachedSolverSeat = null;
                _cachedSolverBaseline = null;
                _cachedSolverTopK = Array.Empty<SolverAdviceItem>();
            }

            string sceneLabel = activeSoulChoice != null
                ? $"酒吧探索·灵魂弹窗({activeSoulChoice.NameZh})"
                : $"酒吧探索({(isWinSearch ? "胜局" : "败局")} 剩{remSearch}/{maxSearch}次)";

            ulong searchPlayerPtr = _cachedSearch != 0 ? ReadUInt64(_cachedSearch + (ulong)_off.SearchPlayerOffset) : 0;
            UiFocusTelemetry? uiFocus = ReadUiFocusTelemetry(null, searchPlayerPtr, out NativeActionHandles nativeHandles);

            int expBaseHandLimit = 5;
            int expDiscardCoins = 0;
            if (_cachedProgress != 0)
            {
                int rawBase = ReadInt32(_cachedProgress + (ulong)_off.ProgressBaseHandLimitOffset);
                expBaseHandLimit = (rawBase >= 0 && rawBase <= 32) ? rawBase : 5;
                ulong prule = ReadUInt64(_cachedProgress + (ulong)_off.ProgressMainGameRuleOffset);
                if (IsLikelyUserPtr(prule) && IsLiveNonGarbageUObject(prule))
                {
                    int rawDc = ReadInt32(prule + (ulong)_off.MainGameRuleDiscardCoinRewardOffset);
                    if (rawDc >= 0 && rawDc <= 100) expDiscardCoins = rawDc;
                }
            }
            int expSoulHandBonus = 0;
            if (_cachedSoul != 0)
            {
                int rawBonus = ReadInt32(_cachedSoul + (ulong)_off.SoulPersistentHandLimitBonusOffset);
                if (Math.Abs(rawBonus) <= 20) expSoulHandBonus = rawBonus;
            }
            int expHandLimit = Math.Max(0, expBaseHandLimit + expSoulHandBonus);
            int expOverflow = Math.Max(0, skillPtrs.Length - expHandLimit);

            return new LiveSnapshot(
                ProcessFound: true,
                InMatch: false,
                SceneLabel: sceneLabel,
                GameLevel: gameLevel,
                Round: round,
                Turn: 0,
                CupOrderEpoch: _cupOrderEpoch,
                Phase: "bar_exploration",
                CurrentActor: "player",
                PlayerDrunk: 0,
                PlayerCap: playerCap,
                PlayerCoins: coins,
                PlayerBusted: false,
                FemmeDrunk: 0,
                FemmeCap: 18,
                FemmeBusted: false,
                FamRuleGauge: 0,
                ActiveRule: ActiveFemmeRule.None,
                ComboRules: Array.Empty<ActiveFemmeRule>(),
                PlayerTricks: Array.Empty<TrickCardInstance>(),
                RemainingPool: Array.Empty<BottleSpec>(),
                CupPosteriors: Array.Empty<CupPosterior>(),
                SolverSeat: solverSeat,
                SolverBaselineWinProb: solverBaseline,
                SolverTopK: solverTopK,
                Exploration: exploration,
                EndingPlan: activePlan,
                UiFocus: uiFocus,
                NativeHandles: nativeHandles,
                PlayerHandLimit: expHandLimit,
                PlayerBaseHandLimit: expBaseHandLimit,
                PlayerSoulHandLimitBonus: expSoulHandBonus,
                PlayerHandOverflowCount: expOverflow,
                DiscardRewardCoinsPerCard: expDiscardCoins,
                IsDiscardMode: nativeHandles.HandCardsDiscardMode,
                DiscardRequiredCount: nativeHandles.DiscardRequiredCount,
                DiscardSelectedCount: nativeHandles.DiscardSelectedCount
            );
        }

        private float ResolveSoulCostMultiplier(int gameLevel)
        {
            ulong mainGameRulePtr = _cachedProgress != 0
                ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressMainGameRuleOffset)
                : 0;
            if (mainGameRulePtr == 0 && _cachedDirector != 0)
            {
                mainGameRulePtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorMainGameRuleOffset);
            }
            if (mainGameRulePtr == 0) return 1.0f;

            bool isHardMode = _cachedProgress != 0 && ReadByte(_cachedProgress + (ulong)_off.ProgressIsHardModeOffset) != 0;
            int levelsNum = ReadInt32(mainGameRulePtr + (ulong)_off.MainGameRuleGameLevelDatasOffset + 8);
            bool isChallengeLevel = levelsNum > 1 && gameLevel == levelsNum;
            if (!isHardMode && !isChallengeLevel) return 1.0f;

            return SanitizeMultiplier(ReadFloat(mainGameRulePtr + (ulong)_off.MainGameRuleHardModifiersOffset + 0x20), 1.0f);
        }

        private string? ResolveSoulIdForInteractingObject(ulong interactingObj, int spotId)
        {
            // 1. Check UBCS_SearchModeSubsystem + 0xD0 dynamic soul spot bindings (stride 0x14: WeakObj+0x00, FName SoulID+0x08)
            int objIdx = ReadInt32(interactingObj + (ulong)_off.UObjectInternalIndexOffset);
            if (_cachedSearch != 0 && objIdx > 0)
            {
                ulong bindData = ReadUInt64(_cachedSearch + (ulong)_off.SearchSoulBindingsOffset);
                int bindNum = ReadInt32(_cachedSearch + (ulong)_off.SearchSoulBindingsOffset + 8);
                if (bindData != 0 && bindNum > 0 && bindNum <= 64)
                {
                    byte[]? raw = ReadBytes(bindData, bindNum * 0x14);
                    if (raw != null)
                    {
                        for (int i = 0; i < bindNum; i++)
                        {
                            int weakIdx = BitConverter.ToInt32(raw, i * 0x14);
                            if (weakIdx == objIdx)
                            {
                                uint compIdx = BitConverter.ToUInt32(raw, i * 0x14 + 8);
                                int num = BitConverter.ToInt32(raw, i * 0x14 + 12);
                                string fname = FormatFName(compIdx, num);
                                if (!string.IsNullOrWhiteSpace(fname) && !fname.Equals("None", StringComparison.OrdinalIgnoreCase))
                                {
                                    return fname;
                                }
                            }
                        }
                    }
                }
            }

            // 2. Check ABCS_InteractObject::RewardEffects (+0x378) for UBCS_RewardEffect_AcquireSoul::SoulID (+0x60)
            ulong[] effects = ReadPointerTArray(interactingObj + (ulong)_off.InteractObjectRewardEffectsOffset, maxCount: 8);
            foreach (ulong effPtr in effects)
            {
                if (effPtr == 0) continue;
                ulong cls = ReadUInt64(effPtr + (ulong)_off.UObjectClassOffset);
                string clsName = cls != 0 ? ReadObjectName(cls) : string.Empty;
                if (clsName.Contains("AcquireSoul", StringComparison.OrdinalIgnoreCase))
                {
                    string fname = ReadFNameString(effPtr + (ulong)_off.RewardAcquireSoulIdOffset);
                    if (!string.IsNullOrWhiteSpace(fname) && !fname.Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        return fname;
                    }
                }
            }

            // 3. Fallback: check ONLY this exact opened spotId in SearchAssignments (+0x140)
            if (spotId > 0 && _cachedSoul != 0)
            {
                Dictionary<int, string> map = ReadSpotSoulAssignmentMap(_cachedSoul + (ulong)_off.SoulSearchAssignmentsMapOffset);
                if (map.TryGetValue(spotId, out string? assigned) && !string.IsNullOrWhiteSpace(assigned))
                {
                    return assigned;
                }
            }

            return null;
        }

        private SoulChoicePreview BuildSoulChoicePreview(
            string rawSoulId,
            int spotId,
            float soulCostMult,
            int playerCoins,
            Dictionary<string, int> acquiredSouls)
        {
            SoulDefinition? cat = GameCatalog.FindSoul(rawSoulId);
            string key = cat?.Key ?? rawSoulId;
            int effCost = ComputeEffectiveSoulCoinCost(rawSoulId, cat, soulCostMult);
            bool isSingleRound = cat?.IsSingleRound ?? false;
            bool alreadyOwned = !isSingleRound && IsSoulOwnedInMap(acquiredSouls, key, rawSoulId);
            bool canAcquire = !alreadyOwned && (playerCoins < 0 || playerCoins >= effCost);

            return new SoulChoicePreview(
                SoulKey: key,
                NameZh: cat?.NameZh ?? rawSoulId,
                Category: cat?.Category.ToString().ToLowerInvariant() ?? "common",
                EffectiveCoinCost: effCost,
                EffectDescZh: cat?.EffectDescZh ?? rawSoulId,
                CanAcquire: canAcquire,
                IsCursed: cat?.IsCursed ?? false,
                IsKeySoul: cat?.IsKeySoul ?? false,
                IsSingleRound: isSingleRound,
                AlreadyOwned: alreadyOwned,
                SpotId: spotId,
                SpotLabelZh: spotId > 0 ? GameCatalog.FormatInteractSpotNameZh(spotId) : null
            );
        }

        private int ComputeEffectiveSoulCoinCost(string rawSoulId, SoulDefinition? cat, float soulCostMult)
        {
            int baseCost = cat?.BaseCoinCost ?? 50;
            if (_cachedSoul != 0)
            {
                ulong assetPtr = LookupSoulAssetPtrInCache(_cachedSoul + (ulong)_off.SoulCacheMapOffset, rawSoulId, cat?.Key);
                if (assetPtr != 0)
                {
                    int liveReq = ReadInt32(assetPtr + (ulong)_off.SoulDataRequiredCoinOffset);
                    if (liveReq >= 0 && liveReq <= 5000)
                    {
                        baseCost = liveReq;
                    }
                }
            }
            return Math.Clamp((int)Math.Floor((double)baseCost * soulCostMult), 0, 1_000_000);
        }

        private static bool IsSoulOwnedInMap(Dictionary<string, int> acquired, string normalizedKey, string rawSoulId)
        {
            foreach (var kv in acquired)
            {
                if (kv.Value <= 0) continue;
                if (string.Equals(kv.Key, rawSoulId, StringComparison.OrdinalIgnoreCase)) return true;
                SoulDefinition? found = GameCatalog.FindSoul(kv.Key);
                if (found != null && string.Equals(found.Key, normalizedKey, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private Dictionary<string, int> ReadFNameInt32Map(ulong mapAddr)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (mapAddr == 0) return result;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 512) return result;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 1024) return result;

            var visited = new HashSet<int>();
            for (int b = 0; b < hashSize; b++)
            {
                int idx = ReadInt32(hashBase + (ulong)(b * 4));
                int hops = 0;
                while (idx >= 0 && idx < arrayNum && hops++ < 64 && visited.Add(idx))
                {
                    byte[]? entry = ReadBytes(dataPtr + (ulong)((long)idx * 0x14), 0x10);
                    if (entry == null) break;
                    uint compIdx = BitConverter.ToUInt32(entry, 0);
                    int num = BitConverter.ToInt32(entry, 4);
                    int count = BitConverter.ToInt32(entry, 8);
                    string key = FormatFName(compIdx, num);
                    if (!string.IsNullOrWhiteSpace(key) && count > 0)
                    {
                        result[key] = count;
                    }
                    idx = BitConverter.ToInt32(entry, 12);
                }
            }
            return result;
        }

        private Dictionary<int, string> ReadSpotSoulAssignmentMap(ulong mapAddr)
        {
            var result = new Dictionary<int, string>();
            if (mapAddr == 0) return result;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 256) return result;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 512) return result;

            var visited = new HashSet<int>();
            for (int b = 0; b < hashSize; b++)
            {
                int idx = ReadInt32(hashBase + (ulong)(b * 4));
                int hops = 0;
                while (idx >= 0 && idx < arrayNum && hops++ < 64 && visited.Add(idx))
                {
                    byte[]? entry = ReadBytes(dataPtr + (ulong)((long)idx * 0x14), 0x10);
                    if (entry == null) break;
                    int spotId = entry[0];
                    uint compIdx = BitConverter.ToUInt32(entry, 4);
                    int num = BitConverter.ToInt32(entry, 8);
                    string soulId = FormatFName(compIdx, num);
                    if (spotId > 0 && !string.IsNullOrWhiteSpace(soulId) && !soulId.Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        result[spotId] = soulId;
                    }
                    idx = BitConverter.ToInt32(entry, 12);
                }
            }
            return result;
        }

        private ulong LookupSoulAssetPtrInCache(ulong mapAddr, string rawSoulId, string? normalizedKey)
        {
            if (mapAddr == 0) return 0;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 256) return 0;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 512) return 0;

            var visited = new HashSet<int>();
            for (int b = 0; b < hashSize; b++)
            {
                int idx = ReadInt32(hashBase + (ulong)(b * 4));
                int hops = 0;
                while (idx >= 0 && idx < arrayNum && hops++ < 64 && visited.Add(idx))
                {
                    byte[]? entry = ReadBytes(dataPtr + (ulong)((long)idx * 0x18), 0x14);
                    if (entry == null) break;
                    uint compIdx = BitConverter.ToUInt32(entry, 0);
                    int num = BitConverter.ToInt32(entry, 4);
                    ulong ptr = BitConverter.ToUInt64(entry, 8);
                    string key = FormatFName(compIdx, num);
                    if (ptr != 0 &&
                        (string.Equals(key, rawSoulId, StringComparison.OrdinalIgnoreCase) ||
                         (normalizedKey != null && GameCatalog.FindSoul(key)?.Key.Equals(normalizedKey, StringComparison.OrdinalIgnoreCase) == true)))
                    {
                        return ptr;
                    }
                    idx = BitConverter.ToInt32(entry, 16);
                }
            }
            return 0;
        }

        private List<string> ReadFNameTArray(ulong tarrayAddr, int maxCount)
        {
            var res = new List<string>();
            ulong dataPtr = ReadUInt64(tarrayAddr);
            int count = ReadInt32(tarrayAddr + 8);
            if (dataPtr == 0 || count <= 0 || count > maxCount) return res;
            byte[]? raw = ReadBytes(dataPtr, count * 8);
            if (raw == null) return res;
            for (int i = 0; i < count; i++)
            {
                string nm = FormatFName(BitConverter.ToUInt32(raw, i * 8), BitConverter.ToInt32(raw, i * 8 + 4));
                if (!string.IsNullOrWhiteSpace(nm) && !nm.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    res.Add(nm);
                }
            }
            return res;
        }

        /// <summary>
        /// Reads unfound Black Rabbits from UBCS_SearchModeSubsystem + 0x200 (stride 0x20:
        /// +0x00 uint8 SpotID, +0x04 FName MemoID, +0x1C uint8 bFound). Verified via 0x144E13960.
        /// </summary>
        private List<(int SpotId, bool HasMemo)> ReadActiveUnfoundRabbits(ulong tarrayAddr)
        {
            var res = new List<(int SpotId, bool HasMemo)>();
            ulong dataPtr = ReadUInt64(tarrayAddr);
            int count = ReadInt32(tarrayAddr + 8);
            if (dataPtr == 0 || count <= 0 || count > 16) return res;
            byte[]? raw = ReadBytes(dataPtr, count * 0x20);
            if (raw == null) return res;
            var seenSpots = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int off = i * 0x20;
                int spotId = raw[off];
                bool found = raw[off + 0x1C] != 0;
                if (spotId <= 0 || found || !seenSpots.Add(spotId)) continue;
                uint memoCompIdx = BitConverter.ToUInt32(raw, off + 4);
                int memoNum = BitConverter.ToInt32(raw, off + 8);
                string memoName = FormatFName(memoCompIdx, memoNum);
                bool hasMemo = !string.IsNullOrWhiteSpace(memoName) && !memoName.Equals("None", StringComparison.OrdinalIgnoreCase);
                res.Add((spotId, hasMemo));
            }
            return res;
        }

        private bool ResolveIsChallengeMode(int gameLevel)
        {
            ulong mainGameRulePtr = _cachedProgress != 0
                ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressMainGameRuleOffset)
                : 0;
            if (mainGameRulePtr == 0 && _cachedDirector != 0)
            {
                mainGameRulePtr = ReadUInt64(_cachedDirector + (ulong)_off.DirectorMainGameRuleOffset);
            }
            if (mainGameRulePtr != 0)
            {
                int levelsNum = ReadInt32(mainGameRulePtr + (ulong)_off.MainGameRuleGameLevelDatasOffset + 8);
                if (levelsNum > 1 && levelsNum <= 16)
                {
                    return gameLevel == levelsNum;
                }
            }
            return gameLevel >= 5;
        }

        private string ReadFNameString(ulong fnameAddr)
        {
            byte[]? b = ReadBytes(fnameAddr, 8);
            if (b == null) return string.Empty;
            return FormatFName(BitConverter.ToUInt32(b, 0), BitConverter.ToInt32(b, 4));
        }

        private string FormatFName(uint compIdx, int number)
        {
            string baseName = ResolveFName(compIdx);
            if (string.IsNullOrEmpty(baseName)) return string.Empty;
            return number > 0 ? $"{baseName}_{number - 1}" : baseName;
        }

        private EndingProgressState ReadEndingProgressState(
            int gameLevel,
            int round,
            int coins,
            bool isWinSearch,
            IReadOnlyList<TrickCardInstance>? handTricks = null)
        {
            Dictionary<string, int> acquiredSouls = _cachedSoul != 0
                ? ReadFNameInt32Map(_cachedSoul + (ulong)_off.SoulAcquiredCountsMapOffset)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<string> ownedKeys = _cachedSoul != 0
                ? ReadFNameTArray(_cachedSoul + (ulong)_off.SoulOwnedKeyItemsOffset, 16)
                : new List<string>();

            int ownedCursedCount = 0;
            foreach (var kv in acquiredSouls)
            {
                if (kv.Value <= 0) continue;
                SoulDefinition? sd = GameCatalog.FindSoul(kv.Key);
                if (sd != null && sd.IsCursed) ownedCursedCount++;
            }

            bool isChallengeMode = ResolveIsChallengeMode(gameLevel);
            ulong activeSavePtr = _cachedProgress != 0 ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressSaveDataOffset) : 0;
            ulong normalSavePtr = _cachedProgress != 0 ? ReadUInt64(_cachedProgress + (ulong)_off.ProgressNormalSaveDataOffset) : 0;
            bool isChallengeSaveFlag = _cachedProgress != 0 && ReadByte(_cachedProgress + (ulong)_off.ProgressIsChallengeSaveFlagOffset) != 0;
            if (normalSavePtr == 0 && !isChallengeSaveFlag)
            {
                normalSavePtr = activeSavePtr;
            }

            bool famRetreatOnWin = _cachedSearch != 0 && ReadByte(_cachedSearch + (ulong)_off.SearchFamRetreatOnWinOffset) != 0;
            bool famInRoom = famRetreatOnWin || (activeSavePtr != 0 && ReadByte(activeSavePtr + (ulong)_off.SaveFamInRoomOffset) != 0);
            int oneNightCount = activeSavePtr != 0 ? Math.Clamp(ReadInt32(activeSavePtr + (ulong)_off.SaveOneNightCountOffset), 0, 999) : 0;
            int[] achievedEndings = normalSavePtr != 0
                ? ReadInt32TArray(normalSavePtr + (ulong)_off.SaveAchievedEndingIdsOffset, 32)
                : Array.Empty<int>();
            List<string> acquiredTips = normalSavePtr != 0
                ? ReadFNameTArray(normalSavePtr + (ulong)_off.SaveAcquiredTipIdsOffset, 64)
                : new List<string>();
            List<string> seenPaintings = normalSavePtr != 0
                ? ReadFNameTArray(normalSavePtr + (ulong)_off.SaveSeenPaintingIdsOffset, 16)
                : new List<string>();

            bool lustSoulUnlocked = oneNightCount > 0 || acquiredTips.Any(t => t.Equals("LustSoul", StringComparison.OrdinalIgnoreCase));
            bool seenFamRoomPainting = seenPaintings.Any(p => p.Equals("FamRoomPainting", StringComparison.OrdinalIgnoreCase));
            bool seenToiletPainting = seenPaintings.Any(p => p.Equals("ToiletPainting", StringComparison.OrdinalIgnoreCase));
            bool seenBarPainting = seenPaintings.Any(p => p.Equals("BarPainting", StringComparison.OrdinalIgnoreCase));
            bool tripDeathArmed = _cachedDirector != 0 && ReadByte(_cachedDirector + (ulong)_off.DirectorPlayerOverkilledOffset) != 0;
            bool ownsLustSoul1 = IsSoulOwnedInMap(acquiredSouls, "unique_lust01", "Unique_Lust01");
            int remainLp = _cachedProgress != 0 ? Math.Clamp(ReadInt32(_cachedProgress + (ulong)_off.ProgressLpOffset), -1, 99) : -1;
            bool hasPukeyKiss = handTricks != null && handTricks.Any(PukeyKissTrickRule.IsHeld);
            bool hasCoolOff = handTricks != null && handTricks.Any(t => !t.IsSealed && t.UsesLeft > 0 && string.Equals(t.RuleId, "cool_off", StringComparison.OrdinalIgnoreCase));

            return new EndingProgressState(
                GameLevel: gameLevel,
                Round: round,
                RemainLp: remainLp,
                PlayerCoins: coins,
                IsChallengeMode: isChallengeMode,
                IsWinSearch: isWinSearch,
                AchievedEndingIds: achievedEndings,
                OwnedKeyItems: ownedKeys,
                OwnedCursedSoulCount: ownedCursedCount,
                OwnsLustSoul1: ownsLustSoul1,
                LustSoulUnlocked: lustSoulUnlocked,
                FamInRoom: famInRoom,
                OneNightCount: oneNightCount,
                SeenFamRoomPainting: seenFamRoomPainting,
                SeenToiletPainting: seenToiletPainting,
                SeenBarPainting: seenBarPainting,
                TripDeathArmed: tripDeathArmed,
                HasPukeyKissInHand: hasPukeyKiss,
                HasCoolOffInHand: hasCoolOff
            );
        }

        private EndingRoutePlan? ComputeActiveEndingPlan(EndingProgressState progress)
        {
            string norm = EndingRoutePlanner.NormalizeTargetEnding(TargetEnding);
            if (norm == EndingRoutePlanner.TargetNone)
            {
                return null;
            }
            return EndingRoutePlanner.ComputePlan(norm, progress);
        }

        private LiveSnapshot BuildOutOfMatchSnapshot(string sceneLabel, string phase, int gameLevel, int round, int coins)
        {
            if (FemmeView)
            {
                _publicPour = Array.Empty<int>();
                _trayRound = -1;
            }
            EndingRoutePlan? activePlan = FemmeView ? null : ComputeActiveEndingPlan(
                ReadEndingProgressState(gameLevel, round, coins, isWinSearch: true));
            UiFocusTelemetry? uiFocus = ReadUiFocusTelemetry(null, 0, out NativeActionHandles nativeHandles);
            return new LiveSnapshot(
                ProcessFound: true,
                InMatch: false,
                SceneLabel: sceneLabel,
                GameLevel: gameLevel,
                Round: round,
                Turn: 0,
                CupOrderEpoch: _cupOrderEpoch,
                Phase: phase,
                CurrentActor: "player",
                PlayerDrunk: 0,
                PlayerCap: 15,
                PlayerCoins: coins,
                PlayerBusted: false,
                FemmeDrunk: 0,
                FemmeCap: 6,
                FemmeBusted: false,
                FamRuleGauge: 0,
                ActiveRule: ActiveFemmeRule.None,
                ComboRules: Array.Empty<ActiveFemmeRule>(),
                PlayerTricks: Array.Empty<TrickCardInstance>(),
                RemainingPool: Array.Empty<BottleSpec>(),
                CupPosteriors: Array.Empty<CupPosterior>(),
                EndingPlan: activePlan,
                UiFocus: uiFocus,
                NativeHandles: nativeHandles
            );
        }

        /// <summary>
        /// Reads verified UE 5.8 M2 focus, dialogue, safety modal telemetry, and live native handles from:
        /// UBCS_ActorSelectionSubsystem, UUINavPCComponent, UUINavWidget/Component,
        /// UBCS_ChoiceListWidget, UBCS_HandChoiceWidget, UBCS_DialogueSubsystem,
        /// UBCS_SettingConfirmDialog, UBCS_GameMenuWidget, and UBCS_DifficultySelectDialog.
        /// Strictly read-only (zero writes).
        /// </summary>
        private readonly record struct ActiveMainGameAbilities(
            ulong DirectorAscPtr,
            string? ActiveMainGameStateClass,
            byte ActiveMainGameStatePhase,
            string? ActiveSkillSelectGlassClass,
            bool PlayerSelectGlassTwiceActive = false,
            bool FamSelectGlassTwiceActive = false,
            ulong ActiveCoinFlipAbilityPtr = 0,
            ulong ActiveCoinFlipAscPtr = 0,
            bool ActiveCoinFlipIsHeavenOrHell = false
        );

        /// <summary>
        /// Strictly distinguishes the 4 targeted skill-glass selection abilities (WaitSelectForSkill)
        /// from passive/modifier abilities whose names also contain "SelectGlass"
        /// (GA_SkillEffect_SelectGlassTwice, GA_SkillEffect_SelectGlassTwice_Fam,
        /// GA_SkillEffect_SkipSelectGlass, GA_Fam_SelectGlass).
        /// </summary>
        public static bool IsTargetedSkillSelectGlassAbility(string? clsName)
        {
            if (string.IsNullOrWhiteSpace(clsName)) return false;
            return clsName.Contains("SelectGlass_CheckGlass", StringComparison.OrdinalIgnoreCase) ||
                   clsName.Contains("SelectGlass_MultiplyAlcohol", StringComparison.OrdinalIgnoreCase) ||
                   clsName.Contains("SelectGlass_RemoveGlass", StringComparison.OrdinalIgnoreCase) ||
                   clsName.Contains("SelectGlass_ChangeDrink", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Reads live UBCS_DrinkerStatusComponent::DrinkResultEffects (+0x1A8, verified BCS_Drink_sub_144da7670)
        /// to detect active turn-scoped drink modifiers:
        /// - UBCS_DrinkResultEffect_GiveDeltaAlcohol -> Pukey Kiss active (RedirectGainToOpponentThisTurn)
        /// - BP_DrinkResultEffect_MultiplyAlco (Multiplier &lt; 1) -> Double-Fist Lv.2..MAX halve gain active
        /// </summary>
        private void ReadPlayerActiveDrinkResultEffects(
            ulong playerStatusPtr,
            out bool redirectGainToOpponent,
            out bool halvePositiveGain)
        {
            redirectGainToOpponent = false;
            halvePositiveGain = false;
            if (!IsLikelyUserPtr(playerStatusPtr)) return;

            ulong[] effectPtrs = ReadPointerTArray(playerStatusPtr + (ulong)_off.StatusDrinkResultEffectsOffset, maxCount: 16);
            foreach (ulong effPtr in effectPtrs)
            {
                if (!IsLikelyUserPtr(effPtr) || !IsLiveNonGarbageUObject(effPtr)) continue;
                // +0x60 is bDoOnce. A live entry still applies; removal follows PostApply.

                string? cls = ReadClassName(effPtr);
                if (!redirectGainToOpponent &&
                    ((cls != null && cls.Contains("GiveDeltaAlcohol", StringComparison.OrdinalIgnoreCase)) ||
                     IsObjectSubclassOf(effPtr, "GiveDeltaAlcohol")))
                {
                    redirectGainToOpponent = true;
                }

                if (!halvePositiveGain && cls != null && cls.Contains("MultiplyAlco", StringComparison.OrdinalIgnoreCase))
                {
                    int multOff = FindPropertyOffsetByName(effPtr, "Multiplier");
                    if (multOff >= 0)
                    {
                        byte[]? raw = ReadBytes(effPtr + (ulong)multOff, 8);
                        if (raw != null)
                        {
                            double d = BitConverter.ToDouble(raw, 0);
                            if (double.IsFinite(d) && d > 0.01 && d < 0.99)
                            {
                                halvePositiveGain = true;
                            }
                            else
                            {
                                float f = BitConverter.ToSingle(raw, 0);
                                if (float.IsFinite(f) && f > 0.01f && f < 0.99f)
                                {
                                    halvePositiveGain = true;
                                }
                            }
                        }
                    }
                    else
                    {
                        halvePositiveGain = true;
                    }
                }
            }
        }

        /// <summary>
        /// Mirrors BCS_HandCheck_GetPhaseOwner (0x144E88180) &amp; BCS_ASC_SpecIsActive (0x1448E3EF0) &amp;
        /// BCS_ASC_GetPrimaryInstance (0x1448DD410): reads authoritative active GA_MainGameState_*
        /// (with +0x49D phase byte: 1=SelectTrickCard, 2=SelectGlassPlayer), targeted GA_SkillEffect_SelectGlass_*
        /// (ONLY the 4 WaitSelectForSkill abilities), and passive SelectGlassTwice / SelectGlassTwice_Fam modifiers
        /// from Director->ASC and Player->ASC.
        /// </summary>
        private ActiveMainGameAbilities ReadActiveMainGameAbilities(ulong directorActorPtr, ulong playerActorPtr)
        {
            ulong directorAscPtr = IsLikelyUserPtr(directorActorPtr)
                ? ReadUInt64(directorActorPtr + (ulong)_off.DirectorAscOffset)
                : 0;
            if (!IsLikelyUserPtr(directorAscPtr))
            {
                directorAscPtr = 0;
            }

            string? bestStateClass = null;
            byte bestStatePhase = 0;
            uint bestStateHandle = 0;
            bool hasState = false;
            string? activeSkillSelectGlass = null;
            bool playerSelectGlassTwiceActive = false;
            bool famSelectGlassTwiceActive = false;
            ulong activeCoinFlipAbilityPtr = 0;
            ulong activeCoinFlipAscPtr = 0;
            bool activeCoinFlipIsHeavenOrHell = false;

            void ScanAsc(ulong ascPtr, bool scanStateAbilities)
            {
                if (!IsLikelyUserPtr(ascPtr)) return;
                ulong itemsPtr = ReadUInt64(ascPtr + (ulong)_off.AscActivatableAbilitiesItemsOffset);
                int count = ReadInt32(ascPtr + (ulong)_off.AscActivatableAbilitiesItemsOffset + 0x08);
                if (!IsLikelyUserPtr(itemsPtr) || count <= 0 || count > 256) return;

                int stride = Math.Max(0x100, _off.AbilitySpecStride);
                for (int i = 0; i < count; i++)
                {
                    ulong specAddr = itemsPtr + (ulong)((long)i * stride);
                    ulong abilityCdo = ReadUInt64(specAddr + (ulong)_off.AbilitySpecAbilityOffset);
                    if (!IsLikelyUserPtr(abilityCdo)) continue;
                    byte activeCount = ReadByte(specAddr + (ulong)_off.AbilitySpecActiveCountOffset);
                    if (activeCount == 0) continue;

                    ulong inst = 0;
                    int nonRepNum = ReadInt32(specAddr + (ulong)_off.AbilitySpecNonReplicatedInstancesOffset + 0x08);
                    if (nonRepNum > 0 && nonRepNum <= 32)
                    {
                        ulong nonRepData = ReadUInt64(specAddr + (ulong)_off.AbilitySpecNonReplicatedInstancesOffset);
                        if (IsLikelyUserPtr(nonRepData))
                        {
                            inst = ReadUInt64(nonRepData);
                        }
                    }
                    if (!IsLikelyUserPtr(inst))
                    {
                        int repNum = ReadInt32(specAddr + (ulong)_off.AbilitySpecReplicatedInstancesOffset + 0x08);
                        if (repNum > 0 && repNum <= 32)
                        {
                            ulong repData = ReadUInt64(specAddr + (ulong)_off.AbilitySpecReplicatedInstancesOffset);
                            if (IsLikelyUserPtr(repData))
                            {
                                inst = ReadUInt64(repData);
                            }
                        }
                    }
                    if (!IsLikelyUserPtr(inst))
                    {
                        inst = abilityCdo;
                    }

                    string? clsName = ReadClassName(inst);
                    if (string.IsNullOrWhiteSpace(clsName)) continue;

                    bool isStateAbility =
                        IsObjectSubclassOf(inst, "MainGameStateAbility") ||
                        clsName.Contains("GA_MainGameState_", StringComparison.OrdinalIgnoreCase);

                    if (scanStateAbilities && isStateAbility)
                    {
                        uint handle = ReadUInt32(specAddr + (ulong)_off.AbilitySpecHandleOffset);
                        if (!hasState || handle >= bestStateHandle)
                        {
                            hasState = true;
                            bestStateHandle = handle;
                            bestStateClass = clsName;
                            bestStatePhase = ReadByte(inst + (ulong)_off.MainGameStateAbilityPhaseOffset);
                        }
                        if (clsName.Contains("CoinFlip", StringComparison.OrdinalIgnoreCase) && !activeCoinFlipIsHeavenOrHell)
                        {
                            activeCoinFlipAbilityPtr = inst;
                            activeCoinFlipAscPtr = ascPtr;
                            activeCoinFlipIsHeavenOrHell = false;
                        }
                    }
                    else if (!isStateAbility)
                    {
                        if (activeSkillSelectGlass == null && IsTargetedSkillSelectGlassAbility(clsName))
                        {
                            activeSkillSelectGlass = clsName;
                        }
                        if (clsName.Contains("ChangeDrinkByCoinflip", StringComparison.OrdinalIgnoreCase))
                        {
                            activeCoinFlipAbilityPtr = inst;
                            activeCoinFlipAscPtr = ascPtr;
                            activeCoinFlipIsHeavenOrHell = true;
                        }
                        else if (clsName.Contains("SelectGlassTwice_Fam", StringComparison.OrdinalIgnoreCase))
                        {
                            famSelectGlassTwiceActive = true;
                        }
                        else if (clsName.Contains("SelectGlassTwice", StringComparison.OrdinalIgnoreCase))
                        {
                            playerSelectGlassTwiceActive = true;
                        }
                    }
                }
            }

            if (directorAscPtr != 0)
            {
                ScanAsc(directorAscPtr, scanStateAbilities: true);
            }

            if (IsLikelyUserPtr(playerActorPtr))
            {
                int ascOff = FindPropertyOffsetByName(playerActorPtr, "AbilitySystemComponent");
                if (ascOff >= 0)
                {
                    ulong playerAscPtr = ReadUInt64(playerActorPtr + (ulong)ascOff);
                    if (IsLikelyUserPtr(playerAscPtr) && playerAscPtr != directorAscPtr)
                    {
                        ScanAsc(playerAscPtr, scanStateAbilities: false);
                    }
                }
            }

            return new ActiveMainGameAbilities(
                directorAscPtr,
                bestStateClass,
                bestStatePhase,
                activeSkillSelectGlass,
                playerSelectGlassTwiceActive,
                famSelectGlassTwiceActive,
                activeCoinFlipAbilityPtr,
                activeCoinFlipAscPtr,
                activeCoinFlipIsHeavenOrHell);
        }

        private UiFocusTelemetry? ReadUiFocusTelemetry(
            IReadOnlyDictionary<ulong, int>? glassPtrToSlot,
            ulong playerActorPtr,
            out NativeActionHandles nativeHandles,
            CoinFlipQteHandle? coinFlipQte = null,
            ulong directorActorPtr = 0,
            ActiveMainGameAbilities? activeAbilities = null)
        {
            ActiveMainGameAbilities ab = activeAbilities ?? default;
            IReadOnlyDictionary<int, ulong>? slotToGlassPtr = null;
            if (glassPtrToSlot != null && glassPtrToSlot.Count > 0)
            {
                var inv = new Dictionary<int, ulong>(glassPtrToSlot.Count);
                foreach (var kv in glassPtrToSlot)
                {
                    inv[kv.Value] = kv.Key;
                }
                slotToGlassPtr = inv;
            }

            IReadOnlyList<int>? activeSearchSpotIds = null;
            bool isSearchEventScene = false;
            ulong currentInteractingObj = 0;
            if (_cachedSearch != 0)
            {
                isSearchEventScene = ReadByte(_cachedSearch + (ulong)_off.SearchIsEventSceneOffset) != 0;
                currentInteractingObj = ReadUInt64(_cachedSearch + (ulong)_off.SearchCurrentInteractingObjectOffset);
                if (!FemmeView) activeSearchSpotIds = ReadActiveSearchSpotIds();
            }

            if (_cachedActorSelection == 0 && _cachedUINavPc == 0 && _cachedDialogue == 0)
            {
                ReadHandCardsWidgetHandles(
                    directorActorPtr,
                    0,
                    out ulong hcPtr0,
                    out bool hcDiscard0,
                    out ulong duelBtn0,
                    out IReadOnlyList<HandCardWidgetHandle>? hcCards0,
                    out ulong discardSelPtr0,
                    out int discardReq0,
                    out int discardSelCnt0,
                    out bool discardCanConfirm0,
                    out IReadOnlyList<ulong>? discardSelItems0);
                nativeHandles = new NativeActionHandles(
                    MainGameSubsystemPtr: _cachedDirector,
                    PlayerActorPtr: playerActorPtr,
                    SearchModeSubsystemPtr: _cachedSearch,
                    ComicSkipSubsystemPtr: _cachedComicSkip,
                    CupSlotActorPtrs: slotToGlassPtr,
                    ActiveSearchSpotIds: activeSearchSpotIds,
                    IsSearchEventScene: isSearchEventScene,
                    CurrentInteractingObjectPtr: currentInteractingObj,
                    CoinFlipQte: coinFlipQte,
                    DirectorAscPtr: ab.DirectorAscPtr,
                    ActiveMainGameStateClass: ab.ActiveMainGameStateClass,
                    ActiveMainGameStatePhase: ab.ActiveMainGameStatePhase,
                    ActiveSkillSelectGlassClass: ab.ActiveSkillSelectGlassClass,
                    HandCardsWidgetPtr: hcPtr0,
                    HandCardsDiscardMode: hcDiscard0,
                    DuelButtonCompPtr: duelBtn0,
                    HandCardWidgets: hcCards0,
                    DiscardSelectorPtr: discardSelPtr0,
                    DiscardRequiredCount: discardReq0,
                    DiscardSelectedCount: discardSelCnt0,
                    DiscardCanConfirm: discardCanConfirm0,
                    DiscardSelectedItemPtrs: discardSelItems0);
                return null;
            }

            bool actorSelectionEnabled = false;
            int actorInputMode = 0;
            int? selectedCupSlot = null;
            string? selectedActorClass = null;
            string? selectedActorName = null;
            IReadOnlyList<SkillCardActorHandle>? skillCardActors = null;
            IReadOnlyList<int>? registeredCupSlots = null;

            if (!FemmeView && _cachedActorSelection != 0)
            {
                actorSelectionEnabled = ReadByte(_cachedActorSelection + (ulong)_off.ActorSelEnabledOffset) != 0;
                actorInputMode = ReadByte(_cachedActorSelection + (ulong)_off.ActorSelInputModeOffset);
                ulong selectedActor = ReadUInt64(_cachedActorSelection + (ulong)_off.ActorSelSelectedActorOffset);
                if (selectedActor != 0)
                {
                    if (glassPtrToSlot != null && glassPtrToSlot.TryGetValue(selectedActor, out int slotIdx))
                    {
                        selectedCupSlot = slotIdx;
                    }
                    selectedActorClass = ReadClassName(selectedActor);
                    selectedActorName = ReadObjectName(selectedActor);
                }
                if (actorSelectionEnabled)
                {
                    ReadRegisteredSelectableActors(
                        _cachedActorSelection + (ulong)_off.ActorSelRegisteredActorsOffset,
                        glassPtrToSlot,
                        out skillCardActors,
                        out registeredCupSlots);
                }
            }

            string? activeWidgetClass = null;
            string? activeSubWidgetClass = null;
            string? activeInputContext = null;
            bool allowDirectional = false;
            bool allowSelect = false;
            bool allowReturn = false;
            bool waitingCooldown = false;
            string? focusedButtonText = null;
            int? focusedChoiceIndex = null;
            int choiceCount = 0;
            List<string>? choiceTexts = null;
            string? handChoiceSide = null;
            bool isSettingConfirmModalOpen = false;
            bool isGameMenuOpen = false;
            bool isDangerSaveResetModal = false;
            bool isDifficultySelectOpen = false;

            ulong topWidgetHandle = 0;
            ulong handChoiceLeftPtr = 0;
            ulong handChoiceRightPtr = 0;
            ulong[]? choiceButtonPtrs = null;

            if (_cachedUINavPc != 0)
            {
                ulong activeWidget = ReadUInt64(_cachedUINavPc + (ulong)_off.UINavActiveWidgetOffset);
                ulong activeSubWidget = ReadUInt64(_cachedUINavPc + (ulong)_off.UINavActiveSubWidgetOffset);
                allowDirectional = ReadByte(_cachedUINavPc + (ulong)_off.UINavAllowDirectionalOffset) != 0;
                allowSelect = ReadByte(_cachedUINavPc + (ulong)_off.UINavAllowSelectOffset) != 0;
                allowReturn = ReadByte(_cachedUINavPc + (ulong)_off.UINavAllowReturnOffset) != 0;
                waitingCooldown = ReadByte(_cachedUINavPc + (ulong)_off.UINavWaitingCooldownOffset) != 0;

                ulong imcPtr = ReadUInt64(_cachedUINavPc + (ulong)_off.UINavCurrentInputContextOffset);
                if (imcPtr != 0)
                {
                    string imcName = ReadObjectName(imcPtr);
                    if (!string.IsNullOrWhiteSpace(imcName)) activeInputContext = imcName;
                }

                if (activeWidget != 0) activeWidgetClass = ReadClassName(activeWidget);
                if (activeSubWidget != 0) activeSubWidgetClass = ReadClassName(activeSubWidget);

                ulong topWidget = activeSubWidget != 0 ? activeSubWidget : activeWidget;
                topWidgetHandle = topWidget;
                string topClass = activeSubWidget != 0 ? (activeSubWidgetClass ?? string.Empty) : (activeWidgetClass ?? string.Empty);

                if (topWidget != 0)
                {
                    ulong currentComp = FemmeView ? 0 : ReadUInt64(topWidget + (ulong)_off.UINavWidgetCurrentCompOffset);
                    if (currentComp != 0)
                    {
                        focusedButtonText = ReadFTextSafe(currentComp + (ulong)_off.UINavCompTextOffset);
                    }

                    if (IsObjectSubclassOf(topWidget, "ChoiceListWidget"))
                    {
                        ulong[] choicePtrs = ReadPointerTArray(topWidget + (ulong)_off.ChoiceListButtonsOffset, maxCount: 16);
                        choiceCount = choicePtrs.Length;
                        if (!FemmeView && choicePtrs.Length > 0)
                        {
                            choiceButtonPtrs = choicePtrs;
                            choiceTexts = new List<string>(choicePtrs.Length);
                            for (int i = 0; i < choicePtrs.Length; i++)
                            {
                                ulong cp = choicePtrs[i];
                                if (currentComp != 0 && cp == currentComp)
                                {
                                    focusedChoiceIndex = i;
                                }
                                string? txt = cp != 0 ? ReadFTextSafe(cp + (ulong)_off.UINavCompTextOffset) : null;
                                choiceTexts.Add(string.IsNullOrWhiteSpace(txt) ? $"选项{i + 1}" : txt);
                            }
                        }
                    }

                    if (!FemmeView && IsObjectSubclassOf(topWidget, "HandChoiceWidget"))
                    {
                        ulong navLeft = ReadUInt64(topWidget + (ulong)_off.HandChoiceNavLeftOffset);
                        ulong navRight = ReadUInt64(topWidget + (ulong)_off.HandChoiceNavRightOffset);
                        handChoiceLeftPtr = navLeft;
                        handChoiceRightPtr = navRight;
                        if (currentComp != 0)
                        {
                            if (navLeft != 0 && currentComp == navLeft) handChoiceSide = "left";
                            else if (navRight != 0 && currentComp == navRight) handChoiceSide = "right";
                        }
                    }

                    // Safety Guardrail #5: detect SettingConfirmDialog / GameMenuWidget / DifficultySelectDialog (incl. BP subclasses!)
                    bool activeIsConfirm = activeWidget != 0 && IsObjectSubclassOf(activeWidget, "SettingConfirmDialog");
                    bool subIsConfirm = activeSubWidget != 0 && IsObjectSubclassOf(activeSubWidget, "SettingConfirmDialog");
                    if (activeIsConfirm || subIsConfirm)
                    {
                        ulong dlgPtr = subIsConfirm ? activeSubWidget : activeWidget;
                        bool modalOpen = dlgPtr != 0 && ReadByte(dlgPtr + (ulong)_off.ConfirmDialogModalWhileOpenOffset) != 0;
                        isSettingConfirmModalOpen = modalOpen || dlgPtr != 0;
                        // Conservatively hard-block ALL SettingConfirmDialog modals (including Save Reset / Clear Progress)
                        isDangerSaveResetModal = isSettingConfirmModalOpen;
                    }

                    isGameMenuOpen =
                        (activeWidget != 0 && IsObjectSubclassOf(activeWidget, "GameMenuWidget")) ||
                        (activeSubWidget != 0 && IsObjectSubclassOf(activeSubWidget, "GameMenuWidget"));

                    isDifficultySelectOpen =
                        (activeWidget != 0 && IsObjectSubclassOf(activeWidget, "DifficultySelectDialog")) ||
                        (activeSubWidget != 0 && IsObjectSubclassOf(activeSubWidget, "DifficultySelectDialog"));
                }
            }

            bool dialogueVisible = false;
            bool dialogueWaitingForNext = false;
            int dialogueRequestId = 0;
            string? dialogueText = null;

            if (_cachedDialogue != 0)
            {
                dialogueVisible = ReadByte(_cachedDialogue + (ulong)_off.DialogueVisibleOffset) != 0;
                dialogueRequestId = ReadInt32(_cachedDialogue + (ulong)_off.DialogueRequestIdOffset);
                dialogueWaitingForNext = ReadDialogueWaitingForNext(_cachedDialogue + (ulong)_off.DialogueWaitingForNextSetOffset);
                if (dialogueVisible)
                {
                    dialogueText = ReadFTextSafe(_cachedDialogue + (ulong)_off.DialogueCurrentTextOffset);
                }
            }

            ReadHandCardsWidgetHandles(
                directorActorPtr,
                topWidgetHandle,
                out ulong handCardsWidgetPtr,
                out bool handCardsDiscardMode,
                out ulong duelButtonCompPtr,
                out IReadOnlyList<HandCardWidgetHandle>? handCardWidgets,
                out ulong discardSelectorPtr,
                out int discardRequiredCount,
                out int discardSelectedCount,
                out bool discardCanConfirm,
                out IReadOnlyList<ulong>? discardSelectedItemPtrs);

            nativeHandles = new NativeActionHandles(
                MainGameSubsystemPtr: _cachedDirector,
                PlayerActorPtr: playerActorPtr,
                SearchModeSubsystemPtr: _cachedSearch,
                ActorSelectionSubsystemPtr: _cachedActorSelection,
                UINavPcPtr: _cachedUINavPc,
                TopUINavWidgetPtr: topWidgetHandle,
                HandChoiceLeftCompPtr: handChoiceLeftPtr,
                HandChoiceRightCompPtr: handChoiceRightPtr,
                ChoiceButtonCompPtrs: choiceButtonPtrs,
                DialogueSubsystemPtr: _cachedDialogue,
                ComicSkipSubsystemPtr: _cachedComicSkip,
                CupSlotActorPtrs: slotToGlassPtr,
                SkillCardActors: skillCardActors,
                ActiveSearchSpotIds: activeSearchSpotIds,
                IsSearchEventScene: isSearchEventScene,
                CurrentInteractingObjectPtr: currentInteractingObj,
                CoinFlipQte: coinFlipQte,
                DirectorAscPtr: ab.DirectorAscPtr,
                ActiveMainGameStateClass: ab.ActiveMainGameStateClass,
                ActiveMainGameStatePhase: ab.ActiveMainGameStatePhase,
                ActiveSkillSelectGlassClass: ab.ActiveSkillSelectGlassClass,
                HandCardsWidgetPtr: handCardsWidgetPtr,
                HandCardsDiscardMode: handCardsDiscardMode,
                DuelButtonCompPtr: duelButtonCompPtr,
                HandCardWidgets: handCardWidgets,
                RegisteredCupSlots: registeredCupSlots,
                DiscardSelectorPtr: discardSelectorPtr,
                DiscardRequiredCount: discardRequiredCount,
                DiscardSelectedCount: discardSelectedCount,
                DiscardCanConfirm: discardCanConfirm,
                DiscardSelectedItemPtrs: discardSelectedItemPtrs);

            return new UiFocusTelemetry(
                ActorSelectionEnabled: actorSelectionEnabled,
                ActorInputMode: actorInputMode,
                SelectedCupSlot: selectedCupSlot,
                SelectedActorClass: string.IsNullOrWhiteSpace(selectedActorClass) ? null : selectedActorClass,
                SelectedActorName: string.IsNullOrWhiteSpace(selectedActorName) ? null : selectedActorName,
                ActiveWidgetClass: string.IsNullOrWhiteSpace(activeWidgetClass) ? null : activeWidgetClass,
                ActiveSubWidgetClass: string.IsNullOrWhiteSpace(activeSubWidgetClass) ? null : activeSubWidgetClass,
                ActiveInputContext: activeInputContext,
                AllowDirectionalInput: allowDirectional,
                AllowSelectInput: allowSelect,
                AllowReturnInput: allowReturn,
                WaitingInputCooldown: waitingCooldown,
                FocusedButtonText: focusedButtonText,
                FocusedChoiceIndex: focusedChoiceIndex,
                ChoiceCount: choiceCount,
                ChoiceTexts: choiceTexts != null && choiceTexts.Count > 0 ? choiceTexts : null,
                HandChoiceSide: handChoiceSide,
                DialogueVisible: dialogueVisible,
                DialogueWaitingForNext: dialogueWaitingForNext,
                DialogueRequestId: dialogueRequestId,
                DialogueText: dialogueText,
                IsSettingConfirmModalOpen: isSettingConfirmModalOpen,
                IsGameMenuOpen: isGameMenuOpen,
                IsDangerSaveResetModal: isDangerSaveResetModal,
                IsDifficultySelectOpen: isDifficultySelectOpen
            );
        }

        /// <summary>
        /// Reads live selectable ABCS_SkillItem actors AND registered ABCS_Glass cup slots from
        /// UBCS_ActorSelectionSubsystem::RegisteredActors (+0x68, TMap stride 0x38).
        /// Respects Blind Shuffle (bIsFaceDown +0x131) so hidden card identities are never leaked.
        /// </summary>
        private void ReadRegisteredSelectableActors(
            ulong mapAddr,
            IReadOnlyDictionary<ulong, int>? glassPtrToSlot,
            out IReadOnlyList<SkillCardActorHandle>? skillCards,
            out IReadOnlyList<int>? registeredCupSlots)
        {
            skillCards = null;
            registeredCupSlots = null;
            if (mapAddr == 0) return;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 64) return;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 128) return;

            int stride = Math.Max(0x30, _off.ActorSelRegisteredActorsStride);
            var cards = new List<SkillCardActorHandle>();
            var cups = new List<int>();
            var seenCups = new HashSet<int>();
            var visited = new HashSet<int>();
            for (int b = 0; b < hashSize; b++)
            {
                int idx = ReadInt32(hashBase + (ulong)(b * 4));
                int hops = 0;
                while (idx >= 0 && idx < arrayNum && hops++ < 32 && visited.Add(idx))
                {
                    ulong entryAddr = dataPtr + (ulong)((long)idx * stride);
                    byte[]? entry = ReadBytes(entryAddr, stride);
                    if (entry == null) break;
                    ulong actorPtr = BitConverter.ToUInt64(entry, 0);
                    int nextIdx = BitConverter.ToInt32(entry, stride - 8);
                    idx = nextIdx;

                    if (!IsLikelyUserPtr(actorPtr)) continue;
                    if (glassPtrToSlot != null && glassPtrToSlot.TryGetValue(actorPtr, out int slotIdx))
                    {
                        if (seenCups.Add(slotIdx)) cups.Add(slotIdx);
                        continue;
                    }
                    if (!IsObjectSubclassOf(actorPtr, "SkillItem")) continue;

                    ulong dataAssetPtr = ReadUInt64(actorPtr + (ulong)_off.SkillItemActorDataAssetOffset);
                    if (!IsLikelyUserPtr(dataAssetPtr)) continue;
                    bool isFaceDown = ReadByte(dataAssetPtr + (ulong)_off.SkillItemIsFaceDownOffset) != 0;
                    int skillId = isFaceDown ? 0 : ReadInt32(dataAssetPtr + (ulong)_off.SkillItemIdOffset);
                    string? ruleId = isFaceDown ? "facedown_hidden" : GameCatalog.FindTrick(skillId)?.RuleId;
                    cards.Add(new SkillCardActorHandle(actorPtr, dataAssetPtr, skillId, ruleId, isFaceDown));
                }
            }
            if (cards.Count > 0) skillCards = cards;
            if (cups.Count > 0)
            {
                cups.Sort();
                registeredCupSlots = cups;
            }
        }

        /// <summary>
        /// Reads live WB_MainGame_BeforeStart_V2_C (UBCS_HandCardsWidget) handles:
        /// - bDiscardMode (+0x568)
        /// - WB_ChoiseHandItem_Right (bottom-right 「对决」 button)
        /// - Active WB_MainGame_SkillCard_C widgets via WidgetSwitcher -> ActiveWidgetIndex -> Overlay Slots (fallback Overlay/Overlay_Many)
        /// Verified via BCS_MainGame_ShowHandCards_Impl (0x144DE4B00), BCS_MainGame_HideHandCards_Impl (0x144DE4510),
        /// BCS_HandCheck_CheckSub (0x144E87B60), and WB_MainGame_BeforeStart_V2.uasset.
        /// </summary>
        private void ReadHandCardsWidgetHandles(
            ulong directorActorPtr,
            ulong topWidgetHandle,
            out ulong handCardsWidgetPtr,
            out bool discardMode,
            out ulong duelButtonCompPtr,
            out IReadOnlyList<HandCardWidgetHandle>? handCardWidgets,
            out ulong discardSelectorPtr,
            out int discardRequiredCount,
            out int discardSelectedCount,
            out bool discardCanConfirm,
            out IReadOnlyList<ulong>? discardSelectedItemPtrs)
        {
            handCardsWidgetPtr = 0;
            discardMode = false;
            duelButtonCompPtr = 0;
            handCardWidgets = null;
            discardSelectorPtr = 0;
            discardRequiredCount = 0;
            discardSelectedCount = 0;
            discardCanConfirm = false;
            discardSelectedItemPtrs = null;
            if (FemmeView) return;

            ulong hcPtr = 0;
            if (IsLikelyUserPtr(topWidgetHandle) &&
                (IsObjectSubclassOf(topWidgetHandle, "HandCards") || IsObjectSubclassOf(topWidgetHandle, "BeforeStart")))
            {
                hcPtr = topWidgetHandle;
            }
            else if (IsLikelyUserPtr(directorActorPtr))
            {
                ulong cachedHc = ReadUInt64(directorActorPtr + (ulong)_off.DirectorHandCardsWidgetOffset);
                ulong ownerWeak = ReadUInt64(directorActorPtr + (ulong)_off.DirectorHandCardsOwnerWeakOffset);
                if (IsLikelyUserPtr(cachedHc) && ownerWeak != 0 && IsLiveNonGarbageUObject(cachedHc) &&
                    (IsObjectSubclassOf(cachedHc, "HandCards") || IsObjectSubclassOf(cachedHc, "BeforeStart")))
                {
                    hcPtr = cachedHc;
                }
            }

            if (hcPtr == 0) return;

            handCardsWidgetPtr = hcPtr;
            discardMode = ReadByte(hcPtr + (ulong)_off.HandCardsDiscardModeOffset) != 0;

            HashSet<ulong>? selectedForDiscardSet = null;
            HashSet<ulong>? discardCandidateSet = null;
            if (discardMode)
            {
                ulong selPtr = ReadUInt64(hcPtr + (ulong)_off.HandCardsDiscardSelectorOffset);
                if (IsLikelyUserPtr(selPtr) && IsLiveNonGarbageUObject(selPtr))
                {
                    discardSelectorPtr = selPtr;
                    int req = ReadInt32(selPtr + (ulong)_off.DiscardSelectorRequiredCountOffset);
                    if (req >= 0 && req <= 32) discardRequiredCount = req;
                    ulong[] candItems = ReadPointerTArray(selPtr + (ulong)_off.DiscardSelectorCandidatesOffset, maxCount: 24);
                    if (candItems.Length > 0)
                    {
                        discardCandidateSet = new HashSet<ulong>(candItems);
                    }
                    ulong[] selItems = ReadPointerTArray(selPtr + (ulong)_off.DiscardSelectorSelectedItemsOffset, maxCount: 16);
                    discardSelectedCount = selItems.Length;
                    discardCanConfirm = discardRequiredCount > 0 && discardSelectedCount == discardRequiredCount;
                    if (selItems.Length > 0)
                    {
                        discardSelectedItemPtrs = selItems;
                        selectedForDiscardSet = new HashSet<ulong>(selItems);
                    }
                }
            }

            int rightOff = FindPropertyOffsetByName(hcPtr, "WB_ChoiseHandItem_Right");
            if (rightOff >= 0)
            {
                ulong rightPtr = ReadUInt64(hcPtr + (ulong)rightOff);
                if (IsLikelyUserPtr(rightPtr) && IsLiveNonGarbageUObject(rightPtr))
                {
                    if (IsObjectSubclassOf(rightPtr, "UINavComponent"))
                    {
                        duelButtonCompPtr = rightPtr;
                    }
                    else
                    {
                        int navBtnOff = FindPropertyOffsetByName(rightPtr, "NavButton");
                        ulong navBtnPtr = navBtnOff >= 0 ? ReadUInt64(rightPtr + (ulong)navBtnOff) : 0;
                        duelButtonCompPtr = (IsLikelyUserPtr(navBtnPtr) && IsLiveNonGarbageUObject(navBtnPtr))
                            ? navBtnPtr
                            : rightPtr;
                    }
                }
            }

            var rawCardPtrs = new List<ulong>(12);
            var visited = new HashSet<ulong>();

            int switcherOff = FindPropertyOffsetByName(hcPtr, "WidgetSwitcher");
            if (switcherOff >= 0)
            {
                ulong switcherPtr = ReadUInt64(hcPtr + (ulong)switcherOff);
                if (IsLikelyUserPtr(switcherPtr) && IsLiveNonGarbageUObject(switcherPtr))
                {
                    // Exact mirror of UWidgetSwitcher::GetActiveWidget (0x143DCB040):
                    // prefer live Slate SWidgetSwitcher::WidgetIndex (+0x198 -> +0x1D8), fallback to UWidgetSwitcher::ActiveWidgetIndex (+0x190).
                    int activeIdxOff = FindPropertyOffsetByName(switcherPtr, "ActiveWidgetIndex");
                    if (activeIdxOff < 0) activeIdxOff = _off.WidgetSwitcherActiveIndexOffset;
                    int slotsOff = FindPropertyOffsetByName(switcherPtr, "Slots");
                    if (slotsOff < 0) slotsOff = _off.PanelWidgetSlotsOffset;

                    int activeIdx = ReadInt32(switcherPtr + (ulong)activeIdxOff);
                    ulong slateSwitcherPtr = ReadUInt64(switcherPtr + (ulong)_off.WidgetSwitcherSlatePtrOffset);
                    if (IsLikelyUserPtr(slateSwitcherPtr))
                    {
                        int slateIdx = ReadInt32(slateSwitcherPtr + (ulong)_off.SlateWidgetSwitcherIndexOffset);
                        if (slateIdx >= 0 && slateIdx < 32) activeIdx = slateIdx;
                    }

                    ulong[] swSlots = ReadPointerTArray(switcherPtr + (ulong)slotsOff, maxCount: 32);
                    if (activeIdx >= 0 && activeIdx < swSlots.Length && IsLikelyUserPtr(swSlots[activeIdx]))
                    {
                        int contentOff = FindPropertyOffsetByName(swSlots[activeIdx], "Content");
                        if (contentOff < 0) contentOff = _off.PanelSlotContentOffset;
                        ulong pagePanel = ReadUInt64(swSlots[activeIdx] + (ulong)contentOff);
                        CollectSkillCardWidgetsFromPanel(pagePanel, rawCardPtrs, visited, depth: 0);
                    }
                }
            }

            if (rawCardPtrs.Count == 0)
            {
                foreach (string panelName in new[] { "Overlay", "Overlay_Many" })
                {
                    int panelOff = FindPropertyOffsetByName(hcPtr, panelName);
                    if (panelOff < 0) continue;
                    ulong panelPtr = ReadUInt64(hcPtr + (ulong)panelOff);
                    CollectSkillCardWidgetsFromPanel(panelPtr, rawCardPtrs, visited, depth: 0);
                }
            }

            if (rawCardPtrs.Count == 0) return;

            var cards = new List<HandCardWidgetHandle>(rawCardPtrs.Count);
            foreach (ulong cardPtr in rawCardPtrs)
            {
                int dataOff = FindPropertyOffsetByName(cardPtr, "SkillData");
                if (dataOff < 0) continue;
                ulong dataAssetPtr = ReadUInt64(cardPtr + (ulong)dataOff);
                if (!IsLikelyUserPtr(dataAssetPtr) || !IsLiveNonGarbageUObject(dataAssetPtr)) continue;
                if (discardMode && discardCandidateSet != null && !discardCandidateSet.Contains(dataAssetPtr)) continue;

                bool widgetCanSelect = !TryReadBoolProperty(cardPtr, "bCanSelect", out bool wcs) || wcs;
                bool widgetFaceDown = TryReadBoolProperty(cardPtr, "bIsFaceDown", out bool wfd) && wfd;
                bool isFaceDown = widgetFaceDown || ReadByte(dataAssetPtr + (ulong)_off.SkillItemIsFaceDownOffset) != 0;
                bool assetCanSelect = ReadByte(dataAssetPtr + (ulong)_off.SkillItemCanSelectOffset) != 0;
                bool isSealed = ReadByte(dataAssetPtr + (ulong)_off.SkillItemIsSealedOffset) != 0;
                bool canSelect = discardMode || (widgetCanSelect && assetCanSelect && !isSealed);
                bool isSelectedForDiscard = selectedForDiscardSet != null && selectedForDiscardSet.Contains(dataAssetPtr);

                int skillId = isFaceDown ? 0 : ReadInt32(dataAssetPtr + (ulong)_off.SkillItemIdOffset);
                TrickDefinition? cardDef = isFaceDown ? null : GameCatalog.FindTrick(skillId);
                if (!isFaceDown && cardDef == null)
                {
                    cardDef = GameCatalog.FindTrickByAssetName(ReadObjectName(dataAssetPtr));
                }
                string? ruleId = isFaceDown ? "facedown_hidden" : cardDef?.RuleId;

                ulong clickPtr;
                if (IsObjectSubclassOf(cardPtr, "UINavComponent"))
                {
                    clickPtr = cardPtr;
                }
                else
                {
                    int navBtnOff = FindPropertyOffsetByName(cardPtr, "NavButton");
                    ulong navBtnPtr = navBtnOff >= 0 ? ReadUInt64(cardPtr + (ulong)navBtnOff) : 0;
                    clickPtr = (IsLikelyUserPtr(navBtnPtr) && IsLiveNonGarbageUObject(navBtnPtr)) ? navBtnPtr : cardPtr;
                }

                cards.Add(new HandCardWidgetHandle(cardPtr, clickPtr, dataAssetPtr, skillId, ruleId, canSelect, isFaceDown, isSelectedForDiscard));
            }

            if (cards.Count > 0)
            {
                handCardWidgets = cards;
            }
        }

        private void CollectSkillCardWidgetsFromPanel(ulong widgetPtr, List<ulong> outCards, HashSet<ulong> visited, int depth)
        {
            if (depth > 3 || !IsLikelyUserPtr(widgetPtr) || !visited.Add(widgetPtr) || !IsLiveNonGarbageUObject(widgetPtr))
            {
                return;
            }

            string? clsName = ReadClassName(widgetPtr);
            if (!string.IsNullOrEmpty(clsName) &&
                (clsName.Contains("SkillCard", StringComparison.OrdinalIgnoreCase) || IsObjectSubclassOf(widgetPtr, "SkillCard")))
            {
                outCards.Add(widgetPtr);
                return;
            }

            int slotsOff = FindPropertyOffsetByName(widgetPtr, "Slots");
            if (slotsOff >= 0)
            {
                ulong[] slots = ReadPointerTArray(widgetPtr + (ulong)slotsOff, maxCount: 24);
                foreach (ulong slotPtr in slots)
                {
                    if (!IsLikelyUserPtr(slotPtr)) continue;
                    int contentOff = FindPropertyOffsetByName(slotPtr, "Content");
                    if (contentOff < 0) continue;
                    ulong child = ReadUInt64(slotPtr + (ulong)contentOff);
                    if (IsLikelyUserPtr(child))
                    {
                        CollectSkillCardWidgetsFromPanel(child, outCards, visited, depth + 1);
                    }
                }
                return;
            }

            int singleContentOff = FindPropertyOffsetByName(widgetPtr, "Content");
            if (singleContentOff >= 0)
            {
                ulong child = ReadUInt64(widgetPtr + (ulong)singleContentOff);
                if (IsLikelyUserPtr(child))
                {
                    CollectSkillCardWidgetsFromPanel(child, outCards, visited, depth + 1);
                }
            }
        }

        /// <summary>
        /// Reads a UE 5.8 FBoolProperty honoring Offset_Internal (+0x44), ByteOffset (+0x71), and FieldMask (+0x73)
        /// (verified in BCS_HandCards_InitShow 0x144E6D5A0).
        /// </summary>
        public bool TryReadBoolProperty(ulong objPtr, string propertyName, out bool value)
        {
            value = false;
            if (!IsLikelyUserPtr(objPtr) || string.IsNullOrWhiteSpace(propertyName)) return false;
            ulong rootStruct = ReadUInt64(objPtr + (ulong)_off.UObjectClassOffset);
            if (!IsLikelyUserPtr(rootStruct)) return false;

            var cacheKey = (rootStruct, propertyName);
            if (!_boolPropCache.TryGetValue(cacheKey, out var info))
            {
                ulong curStruct = rootStruct;
                bool found = false;
                for (int depth = 0; depth < 32 && IsLikelyUserPtr(curStruct) && !found; depth++)
                {
                    ulong prop = ReadUInt64(curStruct + (ulong)_off.UStructChildPropertiesOffset);
                    for (int step = 0; step < 512 && IsLikelyUserPtr(prop); step++)
                    {
                        uint compIdx = ReadUInt32(prop + (ulong)_off.FFieldNamePrivateOffset);
                        string nm = ResolveFName(compIdx);
                        if (string.Equals(nm, propertyName, StringComparison.OrdinalIgnoreCase))
                        {
                            int off = ReadInt32(prop + (ulong)_off.FPropertyOffsetInternalOffset);
                            if (off >= 0 && off < 0x10000)
                            {
                                byte byteOff = ReadByte(prop + 0x71);
                                byte fieldMask = ReadByte(prop + 0x73);
                                info = (off, byteOff, fieldMask);
                                if (_boolPropCache.Count < 1024) _boolPropCache[cacheKey] = info;
                                found = true;
                                break;
                            }
                        }
                        prop = ReadUInt64(prop + (ulong)_off.FFieldNextOffset);
                    }
                    curStruct = ReadUInt64(curStruct + (ulong)_off.UStructSuperStructOffset);
                }
                if (!found) return false;
            }

            if (info.FieldMask == 0)
            {
                value = ReadByte(objPtr + (ulong)info.Offset) != 0;
            }
            else
            {
                value = (ReadByte(objPtr + (ulong)info.Offset + info.ByteOffset) & info.FieldMask) != 0;
            }
            return true;
        }

        private bool IsRuleChangeEnabled(ulong component)
        {
            // WB_Choise_C can disable the component or its underlying UButton independently.
            if (!TryReadBoolProperty(component, "bIsEnabled", out bool enabled) || !enabled) return false;
            int offset = FindPropertyOffsetByName(component, "NavButton");
            if (offset < 0) return false;
            ulong button = ReadUInt64(component + (ulong)offset);
            return TryReadBoolProperty(button, "bIsEnabled", out bool buttonEnabled) && buttonEnabled;
        }

        private IReadOnlyList<int>? ReadActiveSearchSpotIds()
        {
            if (_cachedSearch == 0) return null;
            ulong[] objPtrs = ReadPointerTArray(_cachedSearch + (ulong)_off.SearchInteractObjectsOffset, maxCount: 64);
            var spots = new List<int>(objPtrs.Length + 4);
            var seen = new HashSet<int>();
            foreach (ulong ptr in objPtrs)
            {
                if (!IsLikelyUserPtr(ptr)) continue;
                int spotId = ReadByte(ptr + (ulong)_off.InteractObjectSpotIdOffset);
                if (spotId > 0 && seen.Add(spotId))
                {
                    spots.Add(spotId);
                }
            }
            foreach (var rb in ReadActiveUnfoundRabbits(_cachedSearch + (ulong)_off.SearchActiveRabbitsOffset))
            {
                if (rb.SpotId > 0 && seen.Add(rb.SpotId))
                {
                    spots.Add(rb.SpotId);
                }
            }
            return spots.Count > 0 ? spots : null;
        }

        /// <summary>
        /// Mirrors UBCS_DialogueSubsystem::IsWaitingForNext (0x144DE0420):
        /// iterates TSparseArray/TSet&lt;TWeakObjectPtr&lt;UObject&gt;&gt; at +0xC8 (NumBits at +0xF0, NumFree at +0xFC)
        /// and checks whether any allocated slot references a live UObject in GUObjectArray.
        /// </summary>
        private bool ReadDialogueWaitingForNext(ulong setAddr)
        {
            if (setAddr == 0) return false;
            ulong dataPtr = ReadUInt64(setAddr);
            int arrayNum = ReadInt32(setAddr + 0x08);
            int numBits = ReadInt32(setAddr + 0x28); // +0xF0 relative to UBCS_DialogueSubsystem
            int numFree = ReadInt32(setAddr + 0x34); // +0xFC relative to UBCS_DialogueSubsystem
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum > 64 || numBits <= 0 || numBits > 256 || arrayNum <= numFree)
            {
                return false;
            }

            int limit = Math.Min(arrayNum, numBits);
            ulong allocBitsPtr = numBits <= 128 ? (setAddr + 0x10) : ReadUInt64(setAddr + 0x20);
            if (allocBitsPtr == 0) return false;

            int numWords = (limit + 31) / 32;
            byte[]? maskBytes = ReadBytes(allocBitsPtr, numWords * 4);
            byte[]? entries = ReadBytes(dataPtr, limit * 0x10);
            if (maskBytes == null || entries == null) return false;

            for (int i = 0; i < limit; i++)
            {
                uint word = BitConverter.ToUInt32(maskBytes, (i / 32) * 4);
                if ((word & (1u << (i % 32))) == 0) continue;

                int objIndex = BitConverter.ToInt32(entries, i * 0x10);
                if (objIndex > 0 && ReadObjectByInternalIndex(objIndex) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        private string? ReadClassName(ulong objPtr)
        {
            if (objPtr == 0) return null;
            ulong cls = ReadUInt64(objPtr + (ulong)_off.UObjectClassOffset);
            if (cls == 0) return null;
            string nm = ReadObjectName(cls);
            return string.IsNullOrWhiteSpace(nm) ? null : nm;
        }

        /// <summary>
        /// Walks UE 5.8 ClassPrivate (+0x10) -> UStruct::SuperStruct (+0x40) inheritance chain with O(1) UClass caching.
        /// Essential for Blueprint widgets (e.g. WB_Choise_C -> BCS_HandChoiceWidget -> BCS_MenuRootWidget -> UINavWidget).
        /// </summary>
        public bool IsObjectSubclassOf(ulong objPtr, string baseClassFragment)
        {
            if (objPtr == 0 || string.IsNullOrEmpty(baseClassFragment)) return false;
            ulong cls = ReadUInt64(objPtr + (ulong)_off.UObjectClassOffset);
            if (!IsLikelyUserPtr(cls)) return false;

            if (!_classChainCache.TryGetValue(cls, out HashSet<string>? chain))
            {
                chain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ulong cur = cls;
                int depth = 0;
                while (IsLikelyUserPtr(cur) && depth++ < 24)
                {
                    string nm = ReadObjectName(cur);
                    if (!string.IsNullOrWhiteSpace(nm))
                    {
                        chain.Add(nm);
                    }
                    cur = ReadUInt64(cur + (ulong)_off.UStructSuperStructOffset);
                }
                if (_classChainCache.Count < 1024)
                {
                    _classChainCache[cls] = chain;
                }
            }

            foreach (string name in chain)
            {
                if (name.Contains(baseClassFragment, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Best-effort read-only UE 5.8 FText display string extractor with strict UTF-16 validation.
        /// Supports direct FString, 1-hop TSharedPtr&lt;FString&gt;, and verified UE 5.8 FTextHistory_StringTableEntry
        /// localized 2-hop chain (+0x20/+0x18 -> +0x38/+0x08 active locale, fallback +0x30/+0x20 source).
        /// </summary>
        private string? ReadFTextSafe(ulong ftextAddr)
        {
            if (ftextAddr == 0) return null;
            ulong textDataPtr = ReadUInt64(ftextAddr);
            if (!IsLikelyUserPtr(textDataPtr)) return null;

            // 1. Check direct FString members inside FTextHistory_Base / ITextData subclasses
            int[] directOffsets = { 0x28, 0x30, 0x38, 0x20, 0x18 };
            foreach (int off in directOffsets)
            {
                string? s = TryReadValidatedFString(textDataPtr + (ulong)off);
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }

            // 2. Check TSharedPtr<FString> localized display string indirection (1-hop)
            int[] indirectOffsets = { 0x10, 0x18, 0x20, 0x28 };
            foreach (int off in indirectOffsets)
            {
                ulong innerPtr = ReadUInt64(textDataPtr + (ulong)off);
                if (!IsLikelyUserPtr(innerPtr)) continue;
                string? s = TryReadValidatedFString(innerPtr);
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }

            // 3. Verified UE 5.8 FTextHistory_StringTableEntry 2-hop chain (active locale -> source string)
            int[] histOffsets = { 0x20, 0x18 };
            foreach (int hOff in histOffsets)
            {
                ulong histPtr = ReadUInt64(textDataPtr + (ulong)hOff);
                if (!IsLikelyUserPtr(histPtr)) continue;

                ulong locEntryPtr = ReadUInt64(histPtr + 0x38);
                if (IsLikelyUserPtr(locEntryPtr))
                {
                    string? locStr = TryReadValidatedFString(locEntryPtr + 0x08);
                    if (!string.IsNullOrWhiteSpace(locStr)) return locStr;
                }

                ulong srcHolderPtr = ReadUInt64(histPtr + 0x30);
                if (IsLikelyUserPtr(srcHolderPtr))
                {
                    string? srcStr = TryReadValidatedFString(srcHolderPtr + 0x20);
                    if (!string.IsNullOrWhiteSpace(srcStr)) return srcStr;
                }
            }

            return null;
        }

        private string? TryReadValidatedFString(ulong fstringAddr)
        {
            byte[]? hdr = ReadBytes(fstringAddr, 16);
            if (hdr == null) return null;
            ulong strPtr = BitConverter.ToUInt64(hdr, 0);
            int num = BitConverter.ToInt32(hdr, 8);
            int max = BitConverter.ToInt32(hdr, 12);
            if (!IsLikelyUserPtr(strPtr) || num < 2 || num > 256 || max < num || max > 4096)
            {
                return null;
            }

            byte[]? raw = ReadBytes(strPtr, num * 2);
            if (raw == null) return null;
            // Must be null-terminated UTF-16LE
            if (raw[raw.Length - 2] != 0 || raw[raw.Length - 1] != 0) return null;

            string decoded = Encoding.Unicode.GetString(raw, 0, (num - 1) * 2);
            if (string.IsNullOrWhiteSpace(decoded)) return null;

            int validPrintable = 0;
            foreach (char ch in decoded)
            {
                if (ch == '\0' || ch == '\uFFFD' || char.IsSurrogate(ch)) return null;
                if (ch < 0x20 && ch != '\r' && ch != '\n' && ch != '\t') return null;
                if (!char.IsWhiteSpace(ch)) validPrintable++;
            }
            if (validPrintable == 0) return null;

            string trimmed = decoded.Replace("\r", " ").Replace("\n", " ").Trim();
            return trimmed.Length > 80 ? trimmed.Substring(0, 80) + "…" : trimmed;
        }

        private static bool IsLikelyUserPtr(ulong ptr) => ptr >= 0x10000UL && ptr < 0x00007FFFFFFFFFFFUL && (ptr & 0x7UL) == 0;

        private static float SanitizeMultiplier(float raw, float fallback)
        {
            return float.IsFinite(raw) && raw > 0.01f && raw <= 20.0f ? raw : fallback;
        }

        private static string HumanizeCupLabel(string text, IReadOnlyDictionary<int, string> slotLabels)
        {
            string res = text;
            foreach (var kv in slotLabels)
            {
                res = res.Replace($"{kv.Key}号杯", kv.Value, StringComparison.Ordinal);
            }
            return res
                .Replace("0号杯", "左杯", StringComparison.Ordinal)
                .Replace("1号杯", "中杯", StringComparison.Ordinal)
                .Replace("2号杯", "右杯", StringComparison.Ordinal);
        }

        private static string BuildSolveCacheKey(TableState state, int proofMult, EndingRoutePlan? activePlan = null)
        {
            var sb = new StringBuilder(280);
            sb.Append((byte)state.Phase).Append('|')
              .Append(activePlan?.ResolvedEndingKey ?? "none").Append(':')
              .Append(activePlan?.ObjectiveProtocolId ?? "win_normal").Append('|')
              .Append(state.RoundIndex).Append('|')
              .Append(state.TurnIndex).Append('|')
              .Append(state.CupOrderEpoch).Append('|')
              .Append((byte)state.CurrentActor).Append('|')
              .Append(state.PlayerActedThisTray ? 'p' : '_')
              .Append(state.FemmeActedThisTray ? 'f' : '_')
              .Append('F').Append(state.ForcedDrinksRemaining).Append('/').Append(state.PendingOpponentForcedDrinks).Append('|')
              .Append(state.PendingGlassSlot ?? -1).Append('|').Append(state.TricksUsedThisTurn).Append('|')
              .Append(state.Player.Capacity).Append('|').Append(state.OverkillMargin).Append('|')
              .Append(state.Player.Drunk).Append('/').Append(state.Player.Cap).Append(':').Append(state.Player.Coins)
              .Append('L').Append(state.Player.EffectiveLiverReduction)
              .Append('B').Append(state.Player.EffectiveBadBuzzAddition)
              .Append('G').Append(state.Player.GlassesDrunkThisMatch)
              .Append('H').Append(state.EffectivePlayerHandLimit)
              .Append(state.Player.RedirectGainToOpponentThisTurn ? 'P' : '_')
              .Append(state.PukeyKissUsedThisRound ? '9' : '_')
              .Append(state.Player.HalvePositiveGainThisTurn ? 'V' : '_').Append('|')
              .Append(state.Femme.Drunk).Append('/').Append(state.Femme.Cap).Append('|')
              .Append(state.ActiveRule.RuleId).Append('x').Append(proofMult)
              .Append('T').Append(state.TrickTaxCoinCost)
              .Append('/').Append(state.ReservedTrickTaxCoins)
              .Append('M').Append(state.RequiredAlcoholMultiplier)
              .Append(state.RequirePlayerAlcoholAtLeastFemme ? 'F' : '_')
              .Append('A').Append(state.EffectiveRequiredAlcoholAddition)
              .Append('S').Append(state.SoulRequiredAlcoholOffset)
              .Append('R').Append(state.IsReverseGlassSelect ? '1' : '0')
              .Append('K').Append(state.LockedTrickRuleId ?? "").Append('|');
            if (state.ComboRules != null)
            {
                foreach (ActiveFemmeRule r in state.ComboRules) sb.Append(r.RuleId).Append('+');
            }
            if (state.RackPreview != null)
            {
                sb.Append("|RK:").Append(state.RackPreview.RerollCoinCost)
                  .Append('/').Append(state.RackPreview.FreeRerollsRemaining)
                  .Append('/').Append(state.RackPreview.CanReroll ? '1' : '0').Append(':');
                foreach (BottleSpec b in state.RackPreview.Bottles)
                {
                    sb.Append(b.BottleId).Append('@').Append(b.BaseProof).Append(',');
                }
            }
            if (state.RuleSuggestion != null)
            {
                sb.Append("|RS:").Append(state.RuleSuggestion.PrimaryRule.RuleId)
                  .Append('/').Append(state.RuleSuggestion.ChangesUsedThisTurn)
                  .Append('/').Append(state.RuleSuggestion.ChangeCoinCost)
                  .Append('/').Append(state.RuleSuggestion.CanChange ? '1' : '0');
                if (state.RuleSuggestion.ComboRules != null)
                {
                    foreach (ActiveFemmeRule cr in state.RuleSuggestion.ComboRules) sb.Append('+').Append(cr.RuleId);
                }
            }
            sb.Append('|');
            foreach (BottleSpec b in state.RemainingPool) sb.Append(b.BaseProof).Append(',');
            sb.Append('|');
            foreach (CupSlot c in state.Cups)
            {
                if (c.Consumed && c.SlotIndex != state.PendingGlassSlot) sb.Append('X');
                else
                {
                    int? pk = c.GetKnownBaseProofFor(Seat.Player, state.CupOrderEpoch);
                    sb.Append(c.SlotIndex).Append(':').Append(c.DrinkId ?? -1).Append(':')
                      .Append(pk?.ToString() ?? "?").Append('x').Append(c.SafeMultiplier);
                }
                sb.Append(',');
            }
            sb.Append('|');
            foreach (TrickCardInstance t in state.Player.SafeHandTricks)
            {
                sb.Append(t.InstanceId).Append(':').Append(t.RuleId).Append(':').Append(t.Level).Append('/').Append(t.UnlockedLevel)
                  .Append(':').Append(t.MinDrunkReq).Append(t.UsesOffsetFromCap ? 'O' : '_').Append(t.CoinCost)
                  .Append(':').Append(t.IsSealed ? 'S' : '_').Append(t.IsFaceDown ? 'F' : '_').Append((byte)t.DenyReason).Append(',');
            }
            return sb.ToString();
        }

        private static string FormatRiskTag(RiskTag tag) => tag switch
        {
            RiskTag.Safe => "safe",
            RiskTag.Balanced => "balanced",
            RiskTag.Gamble => "gamble",
            RiskTag.LethalRisk => "lethal_risk",
            RiskTag.InfoGain => "info_gain",
            _ => "balanced"
        };

        private bool ValidateCachedObject(ulong objPtr, string expectedSubstr)
        {
            if (objPtr == 0) return false;
            ulong cls = ReadUInt64(objPtr + (ulong)_off.UObjectClassOffset);
            if (cls == 0) return false;
            string clsName = ReadObjectName(cls);
            return clsName.Contains(expectedSubstr, StringComparison.Ordinal);
        }

        private bool IsLiveNonGarbageUObject(ulong objPtr)
        {
            if (!IsLikelyUserPtr(objPtr)) return false;
            int numElements = ReadInt32(_moduleBase + _off.GUObjectArrayNumElementsRva);
            ulong chunksPtr = ReadUInt64(_moduleBase + _off.GUObjectArrayObjectsRva);
            if (chunksPtr == 0 || numElements <= 0 || numElements > 2_000_000) return false;

            int idx = ReadInt32(objPtr + (ulong)_off.UObjectInternalIndexOffset);
            if (idx < 0 || idx >= numElements) return false;

            int chunkIdx = idx / _off.GUObjectChunkSize;
            int inChunk = idx % _off.GUObjectChunkSize;
            ulong chunkAddr = ReadUInt64(chunksPtr + (ulong)(chunkIdx * 8));
            if (!IsLikelyUserPtr(chunkAddr)) return false;

            ulong itemAddr = chunkAddr + (ulong)(inChunk * _off.FUObjectItemSize);
            ulong flags64 = ReadUInt64(itemAddr);
            ulong slotObj = ReadUInt64(itemAddr + (ulong)_off.FUObjectItemObjectOffset);
            if (slotObj != objPtr) return false;
            uint highFlags = (uint)(flags64 >> 32);
            return (highFlags & 0x10200000u) == 0;
        }

        /// <summary>
        /// Dynamically resolves a UE 5.8 Blueprint/native FProperty byte offset via verified offsets:
        /// UObject::ClassPrivate (+0x10) -> UStruct::SuperStruct (+0x40) / ChildProperties (+0x50)
        /// -> FField::Next (+0x18) / NamePrivate (+0x20) -> FProperty::Offset_Internal (+0x44).
        /// </summary>
        public int FindPropertyOffsetByName(ulong uobjectOrStructPtr, string propertyName, bool isStructPtr = false)
        {
            if (!IsLikelyUserPtr(uobjectOrStructPtr) || string.IsNullOrWhiteSpace(propertyName)) return -1;
            ulong rootStruct = isStructPtr
                ? uobjectOrStructPtr
                : ReadUInt64(uobjectOrStructPtr + (ulong)_off.UObjectClassOffset);
            if (!IsLikelyUserPtr(rootStruct)) return -1;

            var cacheKey = (rootStruct, propertyName);
            if (_propertyOffsetCache.TryGetValue(cacheKey, out int cached))
            {
                return cached;
            }

            ulong curStruct = rootStruct;
            for (int depth = 0; depth < 32 && IsLikelyUserPtr(curStruct); depth++)
            {
                ulong prop = ReadUInt64(curStruct + (ulong)_off.UStructChildPropertiesOffset);
                for (int step = 0; step < 512 && IsLikelyUserPtr(prop); step++)
                {
                    uint compIdx = ReadUInt32(prop + (ulong)_off.FFieldNamePrivateOffset);
                    string nm = ResolveFName(compIdx);
                    if (string.Equals(nm, propertyName, StringComparison.OrdinalIgnoreCase))
                    {
                        int off = ReadInt32(prop + (ulong)_off.FPropertyOffsetInternalOffset);
                        if (off >= 0 && off < 0x10000)
                        {
                            if (_propertyOffsetCache.Count < 1024) _propertyOffsetCache[cacheKey] = off;
                            return off;
                        }
                    }
                    prop = ReadUInt64(prop + (ulong)_off.FFieldNextOffset);
                }
                curStruct = ReadUInt64(curStruct + (ulong)_off.UStructSuperStructOffset);
            }
            return -1;
        }

        private CoinFlipQteHandle? TryDetectActiveCoinFlipQte(ActiveMainGameAbilities ab, bool heavenQteFallback)
        {
            // Authoritative active-ability gate: NEVER match stale un-GC'd WB_CoinFlip_C widgets left in GUObjectArray
            // after GA_MainGameState_CoinFlip or GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip has ended!
            bool coinFlipAbilityActive =
                ab.ActiveCoinFlipAbilityPtr != 0 ||
                (ab.ActiveMainGameStateClass?.Contains("CoinFlip", StringComparison.OrdinalIgnoreCase) == true) ||
                (ab.ActiveSkillSelectGlassClass?.Contains("ChangeDrink", StringComparison.OrdinalIgnoreCase) == true);
            if (!coinFlipAbilityActive)
            {
                _cachedCoinFlipWidget = 0;
                _cachedPaperFlipbookWidget = 0;
                return null;
            }

            // O(1) direct Blueprint property path: both GA_MainGameState_CoinFlip_C and
            // GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip_C store their live widget in UProperty "WB CoinFlip"
            // (and spawn "WB CoinFlip Result" / "Result" once the coin has been stopped!).
            bool usedDirectAbilityProp = false;
            if (ab.ActiveCoinFlipAbilityPtr != 0 && IsLiveNonGarbageUObject(ab.ActiveCoinFlipAbilityPtr))
            {
                int resOff = FindPropertyOffsetByName(ab.ActiveCoinFlipAbilityPtr, "WB CoinFlip Result");
                if (resOff >= 0)
                {
                    ulong resPtr = ReadUInt64(ab.ActiveCoinFlipAbilityPtr + (ulong)resOff);
                    if (IsLikelyUserPtr(resPtr) && IsLiveNonGarbageUObject(resPtr))
                    {
                        // Result banner is already displayed -> coin-flip QTE has already completed!
                        _cachedCoinFlipWidget = 0;
                        _cachedPaperFlipbookWidget = 0;
                        return null;
                    }
                }
                else
                {
                    int altResOff = FindPropertyOffsetByName(ab.ActiveCoinFlipAbilityPtr, "Result");
                    if (altResOff >= 0)
                    {
                        ulong altResPtr = ReadUInt64(ab.ActiveCoinFlipAbilityPtr + (ulong)altResOff);
                        if (IsLikelyUserPtr(altResPtr) && IsLiveNonGarbageUObject(altResPtr))
                        {
                            string? resCls = ReadClassName(altResPtr);
                            if (resCls != null && resCls.Contains("CoinFlipResult", StringComparison.OrdinalIgnoreCase))
                            {
                                _cachedCoinFlipWidget = 0;
                                _cachedPaperFlipbookWidget = 0;
                                return null;
                            }
                        }
                    }
                }

                int wbOff = FindPropertyOffsetByName(ab.ActiveCoinFlipAbilityPtr, "WB CoinFlip");
                if (wbOff < 0)
                {
                    wbOff = FindPropertyOffsetByName(ab.ActiveCoinFlipAbilityPtr, "WB_CoinFlip");
                }
                if (wbOff >= 0)
                {
                    usedDirectAbilityProp = true;
                    ulong liveCoinPtr = ReadUInt64(ab.ActiveCoinFlipAbilityPtr + (ulong)wbOff);
                    if (!IsLikelyUserPtr(liveCoinPtr) || !IsLiveNonGarbageUObject(liveCoinPtr))
                    {
                        // Still in Step 1 (e.g. WaitSelectForSkill cup selection before WB_CoinFlip spawns) or already torn down!
                        _cachedCoinFlipWidget = 0;
                        _cachedPaperFlipbookWidget = 0;
                        return null;
                    }
                    if (_cachedCoinFlipWidget != liveCoinPtr)
                    {
                        _cachedCoinFlipWidget = liveCoinPtr;
                        _cachedPaperFlipbookWidget = 0;
                    }
                    if (_cachedPaperFlipbookWidget != 0 &&
                        (!IsLiveNonGarbageUObject(_cachedPaperFlipbookWidget) || !ValidateCachedObject(_cachedPaperFlipbookWidget, "WB_PaperFlipbook")))
                    {
                        _cachedPaperFlipbookWidget = 0;
                    }
                    if (_cachedPaperFlipbookWidget == 0)
                    {
                        _cachedPaperFlipbookWidget = ResolvePaperFlipbookFromCoinFlipWidget(liveCoinPtr);
                        if (_cachedPaperFlipbookWidget == 0)
                        {
                            DateTime scanNow = DateTime.UtcNow;
                            if ((scanNow - _lastCoinFlipScanUtc).TotalMilliseconds >= 120)
                            {
                                _lastCoinFlipScanUtc = scanNow;
                                ScanLiveCoinFlipWidgets(requiredCoinFlipPtr: liveCoinPtr);
                            }
                        }
                    }
                }
            }

            if (!usedDirectAbilityProp)
            {
                // Fallback path (only while a CoinFlip ability is confirmed active)
                if (_cachedCoinFlipWidget != 0 &&
                    (!IsLiveNonGarbageUObject(_cachedCoinFlipWidget) || !ValidateCachedObject(_cachedCoinFlipWidget, "WB_CoinFlip")))
                {
                    _cachedCoinFlipWidget = 0;
                    _cachedPaperFlipbookWidget = 0;
                }
                if (_cachedPaperFlipbookWidget != 0 &&
                    (!IsLiveNonGarbageUObject(_cachedPaperFlipbookWidget) || !ValidateCachedObject(_cachedPaperFlipbookWidget, "WB_PaperFlipbook")))
                {
                    _cachedPaperFlipbookWidget = 0;
                }

                DateTime now = DateTime.UtcNow;
                if ((_cachedCoinFlipWidget == 0 || _cachedPaperFlipbookWidget == 0) &&
                    (now - _lastCoinFlipScanUtc).TotalMilliseconds >= 180)
                {
                    _lastCoinFlipScanUtc = now;
                    ScanLiveCoinFlipWidgets(requiredCoinFlipPtr: 0);
                }
            }

            if (_cachedCoinFlipWidget == 0 || _cachedPaperFlipbookWidget == 0)
            {
                return null;
            }

            int counterOffset = FindPropertyOffsetByName(_cachedPaperFlipbookWidget, "Counter");
            if (counterOffset < 0)
            {
                return null;
            }

            int counter = ReadInt32(_cachedPaperFlipbookWidget + (ulong)counterOffset);
            if (counter < 0 || counter > 64)
            {
                return null;
            }

            bool isHeaven = ab.ActiveCoinFlipAbilityPtr != 0 ? ab.ActiveCoinFlipIsHeavenOrHell : heavenQteFallback;
            ulong ownerAsc = ab.ActiveCoinFlipAscPtr != 0 ? ab.ActiveCoinFlipAscPtr : ab.DirectorAscPtr;

            return new CoinFlipQteHandle(
                CoinFlipWidgetPtr: _cachedCoinFlipWidget,
                PaperFlipbookWidgetPtr: _cachedPaperFlipbookWidget,
                CounterOffset: counterOffset,
                CurrentCounter: counter,
                IsHeavenOrHellQte: isHeaven,
                OwnerAscPtr: ownerAsc);
        }

        /// <summary>
        /// O(1) property walk on WB_CoinFlip_C (and its SuperStruct chain) to locate its embedded WB_PaperFlipbook_C child
        /// without scanning GUObjectArray.
        /// </summary>
        private ulong ResolvePaperFlipbookFromCoinFlipWidget(ulong coinFlipPtr)
        {
            if (!IsLikelyUserPtr(coinFlipPtr)) return 0;
            ulong curStruct = ReadUInt64(coinFlipPtr + (ulong)_off.UObjectClassOffset);
            for (int depth = 0; depth < 8 && IsLikelyUserPtr(curStruct); depth++)
            {
                ulong prop = ReadUInt64(curStruct + (ulong)_off.UStructChildPropertiesOffset);
                for (int step = 0; step < 128 && IsLikelyUserPtr(prop); step++)
                {
                    int off = ReadInt32(prop + (ulong)_off.FPropertyOffsetInternalOffset);
                    if (off > 0 && off < 0x1000)
                    {
                        ulong candidate = ReadUInt64(coinFlipPtr + (ulong)off);
                        if (IsLikelyUserPtr(candidate) && IsLiveNonGarbageUObject(candidate) &&
                            ValidateCachedObject(candidate, "WB_PaperFlipbook"))
                        {
                            return candidate;
                        }
                    }
                    prop = ReadUInt64(prop + (ulong)_off.FFieldNextOffset);
                }
                curStruct = ReadUInt64(curStruct + (ulong)_off.UStructSuperStructOffset);
            }
            return 0;
        }

        private void ScanLiveCoinFlipWidgets(ulong requiredCoinFlipPtr = 0)
        {
            int numElements = ReadInt32(_moduleBase + _off.GUObjectArrayNumElementsRva);
            ulong chunksPtr = ReadUInt64(_moduleBase + _off.GUObjectArrayObjectsRva);
            if (chunksPtr == 0 || numElements <= 0 || numElements > 2_000_000) return;

            ulong foundCoinFlip = requiredCoinFlipPtr;
            var flipbooks = new List<ulong>(4);

            int numChunks = (numElements + _off.GUObjectChunkSize - 1) / _off.GUObjectChunkSize;
            // Scan backwards since active UI widgets are spawned late in GUObjectArray
            for (int ci = numChunks - 1; ci >= 0; ci--)
            {
                ulong chunkAddr = ReadUInt64(chunksPtr + (ulong)(ci * 8));
                if (chunkAddr == 0) continue;

                int countInChunk = Math.Min(_off.GUObjectChunkSize, numElements - ci * _off.GUObjectChunkSize);
                byte[]? buf = ReadBytes(chunkAddr, countInChunk * _off.FUObjectItemSize);
                if (buf == null) continue;

                for (int i = countInChunk - 1; i >= 0; i--)
                {
                    int itemOff = i * _off.FUObjectItemSize;
                    ulong flags64 = BitConverter.ToUInt64(buf, itemOff);
                    if (((uint)(flags64 >> 32) & 0x10200000u) != 0) continue;

                    ulong obj = BitConverter.ToUInt64(buf, itemOff + _off.FUObjectItemObjectOffset);
                    if (!IsLikelyUserPtr(obj)) continue;

                    ulong cls = ReadUInt64(obj + (ulong)_off.UObjectClassOffset);
                    if (!IsLikelyUserPtr(cls)) continue;

                    uint clsCompIdx = ReadUInt32(cls + (ulong)_off.UObjectNameOffset);
                    string clsName = ResolveFName(clsCompIdx);
                    if (clsName.Length == 0) continue;

                    bool isCoin = requiredCoinFlipPtr == 0 && clsName.Equals("WB_CoinFlip_C", StringComparison.OrdinalIgnoreCase);
                    bool isFlip = !isCoin && clsName.Equals("WB_PaperFlipbook_C", StringComparison.OrdinalIgnoreCase);
                    if (!isCoin && !isFlip) continue;

                    // Exclude CDOs (RF_ClassDefaultObject = 0x10 or Default__ prefix)
                    if ((ReadUInt32(obj + (ulong)_off.UObjectFlagsOffset) & 0x10u) != 0) continue;
                    string objName = ReadObjectName(obj);
                    if (objName.StartsWith("Default__", StringComparison.Ordinal)) continue;

                    if (isCoin && foundCoinFlip == 0)
                    {
                        foundCoinFlip = obj;
                    }
                    else if (isFlip)
                    {
                        flipbooks.Add(obj);
                    }
                }
            }

            _cachedCoinFlipWidget = foundCoinFlip;
            _cachedPaperFlipbookWidget = 0;
            if (foundCoinFlip == 0) return;

            // 1. Match WB_PaperFlipbook_C whose Outer chain belongs to foundCoinFlip (WidgetTree -> WB_CoinFlip_C)
            foreach (ulong fb in flipbooks)
            {
                ulong curOuter = ReadUInt64(fb + (ulong)_off.UObjectOuterOffset);
                for (int hop = 0; hop < 4 && IsLikelyUserPtr(curOuter); hop++)
                {
                    if (curOuter == foundCoinFlip)
                    {
                        _cachedPaperFlipbookWidget = fb;
                        return;
                    }
                    curOuter = ReadUInt64(curOuter + (ulong)_off.UObjectOuterOffset);
                }
            }

            // 2. Fallback: walk WB_CoinFlip_C ChildProperties looking for any object pointer referencing a WB_PaperFlipbook_C
            ulong fromProps = ResolvePaperFlipbookFromCoinFlipWidget(foundCoinFlip);
            if (fromProps != 0)
            {
                _cachedPaperFlipbookWidget = fromProps;
                return;
            }

            // 3. Final fallback: single live WB_PaperFlipbook_C when WB_CoinFlip_C is active
            if (flipbooks.Count == 1)
            {
                _cachedPaperFlipbookWidget = flipbooks[0];
            }
        }

        private void ScanKeySingletons()
        {
            _cachedDirector = 0;
            _cachedProgress = 0;
            _cachedSoul = 0;
            _cachedSearch = 0;
            _cachedActorSelection = 0;
            _cachedUINavPc = 0;
            _cachedDialogue = 0;
            _cachedComicSkip = 0;

            int numElements = ReadInt32(_moduleBase + _off.GUObjectArrayNumElementsRva);
            ulong chunksPtr = ReadUInt64(_moduleBase + _off.GUObjectArrayObjectsRva);
            if (chunksPtr == 0 || numElements <= 0 || numElements > 2_000_000) return;

            int numChunks = (numElements + _off.GUObjectChunkSize - 1) / _off.GUObjectChunkSize;
            for (int ci = 0; ci < numChunks; ci++)
            {
                ulong chunkAddr = ReadUInt64(chunksPtr + (ulong)(ci * 8));
                if (chunkAddr == 0) continue;

                int countInChunk = Math.Min(_off.GUObjectChunkSize, numElements - ci * _off.GUObjectChunkSize);
                int chunkBytes = countInChunk * _off.FUObjectItemSize;
                byte[]? buf = ReadBytes(chunkAddr, chunkBytes);
                if (buf == null) continue;

                for (int i = 0; i < countInChunk; i++)
                {
                    ulong obj = BitConverter.ToUInt64(buf, i * _off.FUObjectItemSize + _off.FUObjectItemObjectOffset);
                    if (obj == 0) continue;

                    ulong cls = ReadUInt64(obj + (ulong)_off.UObjectClassOffset);
                    if (cls == 0) continue;

                    uint clsCompIdx = ReadUInt32(cls + (ulong)_off.UObjectNameOffset);
                    string clsName = ResolveFName(clsCompIdx);
                    if (clsName.Length == 0) continue;

                    if (clsName == "BCS_MainGameSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            ulong pCheck = ReadUInt64(obj + (ulong)_off.DirectorPlayerOffset);
                            if (pCheck != 0 || _cachedDirector == 0)
                            {
                                _cachedDirector = obj;
                            }
                        }
                    }
                    else if (_cachedProgress == 0 && clsName == "BCS_PlayerProgressSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            _cachedProgress = obj;
                        }
                    }
                    else if (_cachedSoul == 0 && clsName == "BCS_SoulSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            _cachedSoul = obj;
                        }
                    }
                    else if (clsName == "BCS_SearchModeSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            ulong spCheck = ReadUInt64(obj + (ulong)_off.SearchPlayerOffset);
                            if (spCheck != 0 || _cachedSearch == 0)
                            {
                                _cachedSearch = obj;
                            }
                        }
                    }
                    else if (clsName == "BCS_ActorSelectionSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            ulong selCheck = ReadUInt64(obj + (ulong)_off.ActorSelSelectedActorOffset);
                            if (selCheck != 0 || _cachedActorSelection == 0)
                            {
                                _cachedActorSelection = obj;
                            }
                        }
                    }
                    else if (clsName == "UINavPCComponent")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            ulong pcCheck = ReadUInt64(obj + (ulong)_off.UINavPcOffset);
                            if (pcCheck != 0 || _cachedUINavPc == 0)
                            {
                                _cachedUINavPc = obj;
                            }
                        }
                    }
                    else if (clsName == "BCS_DialogueSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            _cachedDialogue = obj;
                        }
                    }
                    else if (clsName == "BCS_ChobiComicSkipSubsystem")
                    {
                        string objName = ReadObjectName(obj);
                        if (!objName.StartsWith("Default__", StringComparison.Ordinal))
                        {
                            _cachedComicSkip = obj;
                        }
                    }

                    if (_cachedDirector != 0 && _cachedProgress != 0 && _cachedSoul != 0 && _cachedSearch != 0 &&
                        _cachedActorSelection != 0 && _cachedUINavPc != 0 && _cachedDialogue != 0 && _cachedComicSkip != 0)
                    {
                        if (ReadUInt64(_cachedDirector + (ulong)_off.DirectorPlayerOffset) != 0 &&
                            ReadUInt64(_cachedUINavPc + (ulong)_off.UINavPcOffset) != 0)
                        {
                            return;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Exact UE 5.8 TMap&lt;int32, int32&gt; bucket lookup matching BCS_GetSkillRank (0x144E08670)
        /// and BCS_GetDrinkBlessingCount (0x144DEE0D0): entry stride 0x10 [key:i32, val:i32, nextIdx:i32, hashIdx:i32].
        /// </summary>
        private int LookupInt32Map(ulong mapAddr, int key)
        {
            if (mapAddr == 0) return 0;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 4096) return 0;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 8192) return 0;

            uint bucket = (uint)(hashSize - 1) & (uint)key;
            int idx = ReadInt32(hashBase + (ulong)(bucket * 4));
            int hops = 0;
            while (idx >= 0 && idx < arrayNum && hops++ < 64)
            {
                ulong entryAddr = dataPtr + (ulong)((long)idx * 0x10);
                byte[]? entry = ReadBytes(entryAddr, 12);
                if (entry == null) break;
                int k = BitConverter.ToInt32(entry, 0);
                if (k == key)
                {
                    return BitConverter.ToInt32(entry, 4);
                }
                idx = BitConverter.ToInt32(entry, 8);
            }
            return 0;
        }

        /// <summary>
        /// Sums glasses drunk across all turns in UBCS_DrinkerStatusComponent + 0x138
        /// (TMap&lt;int32, TArray&lt;UBCS_DrinkDataAsset*&gt;&gt;, stride 0x20, verified via BCS_GetLastDrink 0x144DA8040)
        /// so Doping (兴奋剂) knows the exact number of Demon's Liver cards it will draw.
        /// </summary>
        private int CountDrinksInStatusHistoryMap(ulong mapAddr)
        {
            if (mapAddr == 0) return 0;
            ulong dataPtr = ReadUInt64(mapAddr);
            int arrayNum = ReadInt32(mapAddr + 0x08);
            int numFree = ReadInt32(mapAddr + 0x34);
            if (dataPtr == 0 || arrayNum <= 0 || arrayNum == numFree || arrayNum > 2048) return 0;

            ulong hashPtr = ReadUInt64(mapAddr + 0x40);
            ulong hashBase = hashPtr != 0 ? hashPtr : (mapAddr + 0x38);
            int hashSize = ReadInt32(mapAddr + 0x48);
            if (hashSize <= 0 || hashSize > 4096) return 0;

            int totalGlasses = 0;
            var visited = new HashSet<int>();
            for (int b = 0; b < hashSize; b++)
            {
                int idx = ReadInt32(hashBase + (ulong)(b * 4));
                int hops = 0;
                while (idx >= 0 && idx < arrayNum && hops++ < 64 && visited.Add(idx))
                {
                    ulong entryAddr = dataPtr + (ulong)((long)idx * 0x20);
                    byte[]? entry = ReadBytes(entryAddr, 28);
                    if (entry == null) break;
                    int glassesThisTurn = BitConverter.ToInt32(entry, 0x10);
                    if (glassesThisTurn > 0 && glassesThisTurn <= 16)
                    {
                        totalGlasses += glassesThisTurn;
                    }
                    idx = BitConverter.ToInt32(entry, 0x18);
                }
            }
            return Math.Clamp(totalGlasses, 0, 64);
        }

        private string ReadObjectName(ulong objPtr)
        {
            if (objPtr == 0) return string.Empty;
            uint compIdx = ReadUInt32(objPtr + (ulong)_off.UObjectNameOffset);
            return ResolveFName(compIdx);
        }

        private string ResolveFName(uint comparisonIndex)
        {
            if (_fnameCache.TryGetValue(comparisonIndex, out string? cached)) return cached;

            uint blockIdx = comparisonIndex >> 16;
            uint byteOffset = (comparisonIndex & 0xFFFF) * 2;
            ulong blockPtr = ReadUInt64(_moduleBase + _off.GNamePoolRva + (ulong)_off.GNamePoolBlocksOffset + (ulong)(blockIdx * 8));
            if (blockPtr == 0) return string.Empty;

            byte[]? hdrBytes = ReadBytes(blockPtr + byteOffset, 2);
            if (hdrBytes == null) return string.Empty;
            ushort hdr = BitConverter.ToUInt16(hdrBytes, 0);
            bool isWide = (hdr & 1) != 0;
            int len = hdr >> 6;
            if (len <= 0 || len > 256) return string.Empty;

            byte[]? strBytes = ReadBytes(blockPtr + byteOffset + 2, isWide ? len * 2 : len);
            if (strBytes == null) return string.Empty;

            string result = isWide ? Encoding.Unicode.GetString(strBytes) : Encoding.ASCII.GetString(strBytes);
            if (_fnameCache.Count < 65536) _fnameCache[comparisonIndex] = result;
            return result;
        }

        private ulong[] ReadPointerTArray(ulong tarrayAddr, int maxCount)
        {
            ulong dataPtr = ReadUInt64(tarrayAddr);
            int count = ReadInt32(tarrayAddr + 8);
            if (dataPtr == 0 || count <= 0 || count > maxCount) return Array.Empty<ulong>();

            byte[]? raw = ReadBytes(dataPtr, count * 8);
            if (raw == null) return Array.Empty<ulong>();
            var res = new ulong[count];
            for (int i = 0; i < count; i++)
            {
                res[i] = BitConverter.ToUInt64(raw, i * 8);
            }
            return res;
        }

        private int[] ReadInt32TArray(ulong tarrayAddr, int maxCount)
        {
            ulong dataPtr = ReadUInt64(tarrayAddr);
            int count = ReadInt32(tarrayAddr + 8);
            if (dataPtr == 0 || count <= 0 || count > maxCount) return Array.Empty<int>();

            byte[]? raw = ReadBytes(dataPtr, count * 4);
            if (raw == null) return Array.Empty<int>();
            var res = new int[count];
            for (int i = 0; i < count; i++)
            {
                res[i] = BitConverter.ToInt32(raw, i * 4);
            }
            return res;
        }

        private byte[]? ReadBytes(ulong addr, int size)
        {
            if (!_accessor.IsAttached || addr == 0 || size <= 0) return null;
            var buf = new byte[size];
            return _accessor.TryReadBytes(addr, buf, size) ? buf : null;
        }

        private byte ReadByte(ulong addr) => ReadBytes(addr, 1)?[0] ?? 0;
        private int? ReadOptionalInt32(ulong addr) => ReadBytes(addr, 4) is { } b ? BitConverter.ToInt32(b) : null;
        private int ReadInt32(ulong addr) => ReadOptionalInt32(addr) ?? 0;
        private uint ReadUInt32(ulong addr) { byte[]? b = ReadBytes(addr, 4); return b != null ? BitConverter.ToUInt32(b, 0) : 0; }
        private float ReadFloat(ulong addr) { byte[]? b = ReadBytes(addr, 4); return b != null ? BitConverter.ToSingle(b, 0) : 0f; }
        private ulong ReadUInt64(ulong addr) { byte[]? b = ReadBytes(addr, 8); return b != null ? BitConverter.ToUInt64(b, 0) : 0; }

        public void Detach()
        {
            _profileReady = !_detectBuild;
            _accessor.Detach();
            ResetCachedPointers();
        }

        public void Dispose()
        {
            _profileReady = false;
            _accessor.Dispose();
            ResetCachedPointers();
        }
    }
}

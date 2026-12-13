using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Rules;

namespace Dgr.Ue5Probe.Actuator
{
    /// <summary>
    /// Stage 2 In-Process Native Supervisor (Scheme A: version.dll + hostfxr):
    /// - Zero SendInput, zero W/A/S/D focus stepping, zero foreground window requirement (works minimized/background).
    /// - Directly invokes verified UE 5.8 C++ functions on GameThread via INativeGameBridge:
    ///   * Table cups &amp; exact trick cards (SetInputMode + SetSelectedActor + HandleConfirmInput)
    ///   * UINav buttons (NotifyNavigatedTo + SimulateSelect / SimulateReturn)
    ///   * Non-branching dialogue &amp; comic skip (CompleteDialogueReveal + ASC HandleGameplayEvent(Input.Next) + RequestSkip)
    ///   * 3D Bar Exploration zero-walking interaction (FindInteractObject + CanAcceptInteractInput + virtual Interacted)
    ///   * Global TimeDilation (1.0x..10.0x) with automatic 1.0x restore on pause/guardrail/disconnect
    /// - Enforces all hard safety guardrails (#1 hardware lock, #3 pause/emergency stop, #4 anti-replay/readiness, #5 SettingConfirmDialog &amp; 11-ending redlines).
    /// </summary>
    public sealed class InProcessNativeSupervisor : IAutopilotSupervisor
    {
        private const int MinNativeActionIntervalMs = 130;
        private const int SameActionProgressCooldownMs = 450;
        private const int L1StallTimeoutMs = 1500;
        private const int DuelTransitionTimeoutMs = 3000;
        private const int L1MaxRetries = 2;
        private const int TimeDilationRefreshMs = 2000;
        private const int PendingTargetCupTimeoutMs = 15000;

        private static readonly ExpectiminimaxSolver SkillTargetSolver = new();
        private static readonly SolveBudget SkillTargetSolveBudget = new(
            MaxDepth: 4,
            MaxNodes: 8000,
            MaxTimeMs: 120,
            TopK: 1,
            Opponent: OpponentModel.CanonicalScripted);

        private readonly INativeGameBridge _native;
        private readonly Func<DateTime> _utcNow;

        private AutopilotRuntimeConfig _config = new();
        private AutopilotStatusId _status = AutopilotStatusId.Idle;
        private string _detailZh = "进程内原生观战模式";
        private bool _humanTakeoverPaused;
        private string? _humanTakeoverReasonZh;

        private int _tokenSeq;
        private int _rescueSeq;
        private DateTime _lastActionUtc = DateTime.MinValue;
        private DateTime _lastTimeDilationSyncUtc = DateTime.MinValue;
        private float _appliedTimeDilation = 1.0f;

        // Stage 3: 0ms ProcessEvent watchlist & 60fps CoinFlip / Heaven-or-Hell QTE sniper state
        private string _lastWatchSig = string.Empty;
        private string _armedCoinFlipSig = string.Empty;
        private string _firedCoinFlipSig = string.Empty;
        private bool _coinFlipSnipeArmed;
        private int _activeTickDirtyFlags;

        // Dual-track pet_play decision state
        private PendingDecisionRequest? _pendingDecision;
        private string? _approvedDecisionKey;
        private string? _approvedActionId;

        // Two-step trick card target cup state (for Check / Demon's Blessing / Breakthrough / Heaven or Hell)
        private PendingTrickTarget? _pendingTrickTarget;
        private (int Round, int Turn, CoinIntent Intent)? _pendingCoin;
        private (int Level, int Round, int Turn, DateTime SentUtc)? _pendingDuel;

        // Per-requestId cooldowns so dirty ProcessEvent frames never spam CompleteDialogueReveal / Input.Next
        private int _lastDialogueRevealReqId = -1;
        private DateTime _lastDialogueRevealUtc = DateTime.MinValue;
        private int _lastDialogueNextReqId = -1;
        private DateTime _lastDialogueNextUtc = DateTime.MinValue;

        // L0/L1 stall tracking
        private string _activeActionKey = string.Empty;
        private string _activeActionProgressSig = string.Empty;
        private DateTime _activeActionSinceUtc = DateTime.MinValue;
        private int _l1RetryCount;

        // L2 Visual Rescue state (kept as deterministic safety fallback for unknown modals)
        private string? _activeRescueToken;
        private string _rescueStalledSig = string.Empty;
        private int _rescueStepsUsed;
        private DateTime _lastRescueActionUtc = DateTime.MinValue;

        private sealed record PendingTrickTarget(
            int TargetCupSlot,
            string RuleId,
            int PreCardCount,
            int Round,
            int Turn,
            DateTime ArmedUtc,
            CoinIntent? Coin);

        public InProcessNativeSupervisor(INativeGameBridge nativeBridge, Func<DateTime>? utcNow = null)
        {
            _native = nativeBridge ?? throw new ArgumentNullException(nameof(nativeBridge));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public AutopilotRuntimeConfig Config => _config;
        public AutopilotStatusId Status => _status;
        public string DetailZh => _detailZh;
        public string? ActiveRescueToken => _activeRescueToken;
        public PendingDecisionRequest? PendingDecision => _pendingDecision;
        public int RescueStepsUsed => _rescueStepsUsed;
        public bool IsHumanTakeoverPaused => _humanTakeoverPaused;
        public float AppliedTimeDilation => _appliedTimeDilation;

        public void UpdateConfig(AutopilotRuntimeConfig nextConfig)
        {
            bool wasPaused = _config.AutopilotPaused;
            bool wasAutopilot = _config.IsAutopilotMode && _config.AllowAutopilotInput;
            string prevMode = _config.BridgeMode;
            _config = nextConfig;

            bool nowAutopilot = _config.IsAutopilotMode && _config.AllowAutopilotInput;
            if (!nowAutopilot || _config.AutopilotPaused)
            {
                ClearPendingDecision();
                _pendingTrickTarget = null;
                if (!nowAutopilot)
                {
                    ClearVisualRescue();
                }
            }

            if (wasPaused && !_config.AutopilotPaused)
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                if (_status is AutopilotStatusId.PausedHuman or AutopilotStatusId.Stopped or AutopilotStatusId.Degraded)
                {
                    _status = AutopilotStatusId.Idle;
                    _detailZh = "进程内原生托管已恢复";
                    ResetStallTracker();
                }
            }
            else if (nowAutopilot && !_config.AutopilotPaused &&
                     (!wasAutopilot || !string.Equals(prevMode, _config.BridgeMode, StringComparison.OrdinalIgnoreCase) || _config.IsSolverAutopilotMode))
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                if (_status is AutopilotStatusId.Degraded or AutopilotStatusId.Stopped)
                {
                    _status = AutopilotStatusId.Idle;
                    _detailZh = "全自动速刷已重新就绪";
                }
                ResetStallTracker();
            }
        }

        public void ResetTimeDilationImmediate()
        {
            DisarmCoinFlipIfArmed();
            if (Math.Abs(_appliedTimeDilation - 1.0f) > 0.01f)
            {
                _native.SetTimeDilation(1.0f);
                _appliedTimeDilation = 1.0f;
            }
        }

        private void DisarmCoinFlipIfArmed()
        {
            if (_coinFlipSnipeArmed || !string.IsNullOrEmpty(_firedCoinFlipSig))
            {
                _native.DisarmCoinFlipSnipe();
                _coinFlipSnipeArmed = false;
                _pendingCoin = null;
                _armedCoinFlipSig = string.Empty;
                _firedCoinFlipSig = string.Empty;
            }
        }

        private void SyncProcessEventWatchlist(NativeActionHandles? handles)
        {
            if (handles == null) return;
            ulong coinPtr = handles.CoinFlipQte?.CoinFlipWidgetPtr ?? 0;
            string sig = $"{handles.MainGameSubsystemPtr:X}|{handles.DirectorAscPtr:X}|{handles.ActorSelectionSubsystemPtr:X}|{handles.UINavPcPtr:X}|{handles.DialogueSubsystemPtr:X}|{handles.SearchModeSubsystemPtr:X}|{handles.TopUINavWidgetPtr:X}|{handles.HandCardsWidgetPtr:X}|{coinPtr:X}";
            if (sig == _lastWatchSig) return;
            _lastWatchSig = sig;

            Span<ulong> ptrs = stackalloc ulong[10];
            Span<int> bits = stackalloc int[10];
            int n = 0;
            AddWatch(ptrs, bits, ref n, handles.MainGameSubsystemPtr, NativeDirtyFlags.MainGame);
            AddWatch(ptrs, bits, ref n, handles.DirectorAscPtr, NativeDirtyFlags.MainGame);
            AddWatch(ptrs, bits, ref n, handles.ActorSelectionSubsystemPtr, NativeDirtyFlags.ActorSel);
            AddWatch(ptrs, bits, ref n, handles.UINavPcPtr, NativeDirtyFlags.UINav);
            AddWatch(ptrs, bits, ref n, handles.DialogueSubsystemPtr, NativeDirtyFlags.Dialogue);
            AddWatch(ptrs, bits, ref n, handles.SearchModeSubsystemPtr, NativeDirtyFlags.Search);
            AddWatch(ptrs, bits, ref n, handles.TopUINavWidgetPtr, NativeDirtyFlags.Widget);
            if (handles.HandCardsWidgetPtr != 0 && handles.HandCardsWidgetPtr != handles.TopUINavWidgetPtr)
            {
                AddWatch(ptrs, bits, ref n, handles.HandCardsWidgetPtr, NativeDirtyFlags.Widget);
            }
            AddWatch(ptrs, bits, ref n, coinPtr, NativeDirtyFlags.CoinFlip);
            _native.SetWatchObjects(ptrs.Slice(0, n), bits.Slice(0, n));
        }

        private static void AddWatch(Span<ulong> ptrs, Span<int> bits, ref int n, ulong p, int bit)
        {
            if (p != 0 && n < ptrs.Length)
            {
                ptrs[n] = p;
                bits[n] = bit;
                n++;
            }
        }

        /// <summary>
        /// Decides whether to snipe Front (0..5 / 15..17: Opening Player-First or Heaven Water -3°)
        /// or Back (6..14: Hell Hellspirytus +9°) on a live WB_CoinFlip_C / WB_PaperFlipbook_C QTE.
        /// </summary>
        public static bool DecideCoinFlipWantFront(LiveSnapshot snap, CoinFlipQteHandle qte)
        {
            if (!qte.IsHeavenOrHellQte)
            {
                // Opening coin flip: Front wins first turn for Player.
                return true;
            }

            // Heaven or Hell (GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip):
            // Front (0..5 or 15..17) = DA_Drink_0030 Water (-3°)
            // Back  (6..14)          = DA_Drink_0040 Hellspirytus (+9°)
            TacticalObjective obj = snap.EndingPlan is { IsActive: true } ? snap.EndingPlan.Objective : TacticalObjective.WinNormal;
            bool demonsDecree =
                string.Equals(snap.ActiveRule.RuleId, "demons_decree", StringComparison.OrdinalIgnoreCase) ||
                snap.ComboRules.Any(r => string.Equals(r.RuleId, "demons_decree", StringComparison.OrdinalIgnoreCase));
            return HeavenOrHellTrickRule.AimForWater(snap.PlayerDrunk, snap.PlayerCap, snap.FemmeDrunk,
                snap.FemmeCap, demonsDecree, obj, snap.OverkillMargin);
        }

        public void NotifyHumanTakeover(string reasonZh)
        {
            if (!_config.IsAutopilotMode || !_config.AllowAutopilotInput) return;
            _humanTakeoverPaused = true;
            _humanTakeoverReasonZh = reasonZh;
            _pendingTrickTarget = null;
            _status = AutopilotStatusId.PausedHuman;
            _detailZh = $"{reasonZh}，进程内托管已挂起（按 {_config.EmergencyStopHotkey} 可恢复）";
            ResetStallTracker();
        }

        public AutopilotStatusId ToggleEmergencyStop()
        {
            _lastActionUtc = DateTime.MinValue;
            _pendingTrickTarget = null;
            if (_humanTakeoverPaused || _status is AutopilotStatusId.Stopped or AutopilotStatusId.Degraded)
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                ClearVisualRescue();
                ResetStallTracker();
                _status = _config.IsAutopilotMode && _config.AllowAutopilotInput ? AutopilotStatusId.Running : AutopilotStatusId.Idle;
                _detailZh = $"热键 {_config.EmergencyStopHotkey} 已恢复进程内原生托管";
            }
            else
            {
                _humanTakeoverPaused = true;
                _humanTakeoverReasonZh = $"热键 {_config.EmergencyStopHotkey} 一键急停";
                ClearVisualRescue();
                ResetStallTracker();
                _status = AutopilotStatusId.PausedHuman;
                _detailZh = $"热键 {_config.EmergencyStopHotkey} 已急停进程内原生托管并恢复原速";
            }
            return _status;
        }

        public void DegradeToAdvisor(string reasonZh)
        {
            ClearVisualRescue();
            ClearPendingDecision();
            _pendingTrickTarget = null;
            ResetStallTracker();
            _status = AutopilotStatusId.Degraded;
            _detailZh = $"L3 降级为参谋观战：{reasonZh}";
        }

        public void TripCircuitBreaker(string reasonZh)
        {
            ClearVisualRescue();
            ClearPendingDecision();
            _pendingTrickTarget = null;
            ResetStallTracker();
            _status = AutopilotStatusId.Stopped;
            _detailZh = $"L4 安全熔断已停机：{reasonZh}";
        }

        public DecisionAck SubmitPetDecision(string turnToken, string actionId, LiveSnapshot currentSnap)
        {
            if (_pendingDecision == null || !string.Equals(_pendingDecision.TurnToken, turnToken, StringComparison.Ordinal))
            {
                return new DecisionAck(turnToken, actionId, false, "动作令牌已过期或当前没有待拍板的桌宠回合");
            }
            actionId = AutopilotGuardrails.CanonicalActionId(actionId);
            LegalActionOption? match = _pendingDecision.LegalActions.FirstOrDefault(a =>
                string.Equals(a.ActionId, actionId, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                string allowed = string.Join(", ", _pendingDecision.LegalActions.Select(a => a.ActionId));
                return new DecisionAck(turnToken, actionId, false, $"非法动作 '{actionId}'，当前合法选项: {allowed}");
            }

            if (match.ActionId is "rule:accept" or "rule:reroll" &&
                (currentSnap.NativeHandles is not { } handles ||
                 BuildDecisionContext(currentSnap, handles)?.DecisionKey != _pendingDecision.DecisionKey))
            {
                return new DecisionAck(turnToken, match.ActionId, false, "梵诡提议或可用按钮已变化，请重新选择");
            }
            GuardrailCheckResult redline = AutopilotGuardrails.CheckIrreversibleRedlines(currentSnap, _config, proposedActionId: match.ActionId);
            if (!redline.Allowed)
            {
                return new DecisionAck(turnToken, match.ActionId, false, redline.ReasonZh);
            }

            _approvedDecisionKey = _pendingDecision.DecisionKey;
            _approvedActionId = match.ActionId;
            _pendingDecision = null;
            ResetStallTracker();
            return new DecisionAck(turnToken, match.ActionId, true, $"已收到桌宠拍板「{match.LabelZh}」，准备进程内原生直调执行");
        }

        public RescueCommandResult ExecuteRescueCommand(
            LiveSnapshot snap,
            int gamePid,
            string action,
            string? rescueToken,
            string? keyName,
            int? durationMs,
            double? deltaYaw,
            double? deltaPitch,
            double? nx,
            double? ny,
            bool showGrid,
            string? reasonZh)
        {
            string normAction = (action ?? string.Empty).Trim().ToLowerInvariant();
            int maxSteps = _config.SafeMaxRescueSteps;

            if (normAction == "capture")
            {
                return new RescueCommandResult(true, "capture", _activeRescueToken, _status.ToProtocolId(),
                    "已允许只读截取游戏窗口画面", _rescueStepsUsed, maxSteps, true, showGrid);
            }

            if (normAction == "give_up_to_human")
            {
                string msg = string.IsNullOrWhiteSpace(reasonZh) ? "模型主动请求真人接管" : reasonZh;
                TripCircuitBreaker(msg);
                return new RescueCommandResult(true, "give_up_to_human", null, _status.ToProtocolId(),
                    _detailZh, _rescueStepsUsed, maxSteps, false, false);
            }

            GuardrailCheckResult auth = AutopilotGuardrails.CheckHardwareAuth(_config, requireAutopilotMode: false);
            if (!auth.Allowed)
            {
                return FailRescue(normAction, auth.ReasonZh, maxSteps);
            }

            GuardrailCheckResult pause = AutopilotGuardrails.CheckPauseState(_humanTakeoverPaused, _humanTakeoverReasonZh, _config);
            if (!pause.Allowed)
            {
                return FailRescue(normAction, pause.ReasonZh, maxSteps);
            }

            if (_rescueStepsUsed >= maxSteps)
            {
                TripCircuitBreaker($"视觉救场步数达到上限({maxSteps}步)仍未脱困");
                return FailRescue(normAction, _detailZh, maxSteps);
            }

            ActuatorKey parsedKey = default;
            if (normAction == "press_key" && !ActuatorKeyParser.TryParse(keyName, out parsedKey))
            {
                return FailRescue(normAction, $"不支持的救场按键 '{keyName}'", maxSteps);
            }

            GuardrailCheckResult redline = AutopilotGuardrails.CheckIrreversibleRedlines(
                snap,
                _config,
                rescueAction: normAction,
                rescueKey: normAction == "press_key" ? parsedKey : null);
            if (!redline.Allowed)
            {
                if (redline.SuggestedStatus == AutopilotStatusId.Stopped) TripCircuitBreaker(redline.ReasonZh);
                return FailRescue(normAction, redline.ReasonZh, maxSteps);
            }

            // Translate safe native rescue primitives (Enter/Space -> SendNextInputEvent or SimulateSelect; Tab -> SimulateReturn)
            NativeActionHandles? h = snap.NativeHandles;
            bool ok = false;
            string desc = "进程内原生救场";
            if (normAction == "press_key" && h != null)
            {
                if (parsedKey == ActuatorKey.Tab && h.UINavPcPtr != 0)
                {
                    ok = _native.SimulateUINavReturn(h.UINavPcPtr);
                    desc = "已原生触发 SimulateReturn(取消/返回)";
                }
                else if (parsedKey is ActuatorKey.Enter or ActuatorKey.Space)
                {
                    if (h.UINavPcPtr != 0 && h.TopUINavWidgetPtr != 0)
                    {
                        ulong comp = h.ChoiceButtonCompPtrs?.FirstOrDefault() ?? h.HandChoiceLeftCompPtr;
                        ok = comp != 0
                            ? _native.ClickUINavComponent(h.UINavPcPtr, h.TopUINavWidgetPtr, comp)
                            : _native.SendNextInputEvent(h.PlayerActorPtr != 0 ? h.PlayerActorPtr : h.MainGameSubsystemPtr, h.PlayerActorPtr != 0);
                        desc = "已原生确认当前交互";
                    }
                    else if (h.PlayerActorPtr != 0 || h.MainGameSubsystemPtr != 0)
                    {
                        ok = _native.SendNextInputEvent(h.PlayerActorPtr != 0 ? h.PlayerActorPtr : h.MainGameSubsystemPtr, h.PlayerActorPtr != 0);
                        desc = "已原生发送 Next 推进事件";
                    }
                }
            }

            if (!ok)
            {
                return FailRescue(normAction, $"进程内救场动作 '{normAction}' 当前无可用原生目标，请交回真人处理", maxSteps);
            }

            _rescueStepsUsed++;
            _lastRescueActionUtc = _utcNow();
            _lastActionUtc = _lastRescueActionUtc;
            return new RescueCommandResult(true, normAction, _activeRescueToken, _status.ToProtocolId(),
                $"{desc}（救场步数 {_rescueStepsUsed}/{maxSteps}）", _rescueStepsUsed, maxSteps, true, showGrid);
        }

        /// <summary>
        /// Strictly runs on UE 5.8 GameThread inside UGameViewportClient::Tick!
        /// Executes at most ONE native state-changing call per tick; background-safe (zero foreground lock).
        /// </summary>
        public SupervisorTickOutput Tick(LiveSnapshot snap, int gamePid) => TickWithDirtyFlags(snap, gamePid, dirtyFlags: 0);

        public SupervisorTickOutput TickWithDirtyFlags(LiveSnapshot snap, int gamePid, int dirtyFlags)
        {
            AutopilotStatusId prevStatus = _status;
            DateTime now = _utcNow();
            _activeTickDirtyFlags = dirtyFlags;

            // A missing widget is transient. Only a confirmed phase change ends the wait early within a turn.
            if (_pendingDuel is { } duel && (!snap.InMatch || duel.Level != snap.GameLevel ||
                duel.Round != snap.Round || duel.Turn != snap.Turn ||
                (snap.NativeHandles is { } current && IsPlayerGlassPhase(current)) ||
                (now - duel.SentUtc).TotalMilliseconds >= DuelTransitionTimeoutMs))
            {
                _pendingDuel = null;
            }

            // Stage 3: Keep C++ ProcessEvent lock-free watchlist synchronized even in watch/advisor mode for 0ms telemetry.
            SyncProcessEventWatchlist(snap.NativeHandles);

            if ((dirtyFlags & NativeDirtyFlags.Sniped) != 0 && !string.IsNullOrEmpty(_armedCoinFlipSig))
            {
                _firedCoinFlipSig = _armedCoinFlipSig;
            }

            // Degraded / Stopped stay locked until user resumes
            if (_status is AutopilotStatusId.Degraded or AutopilotStatusId.Stopped)
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #1: Dual-lock hardware/automation authorization
            GuardrailCheckResult auth = AutopilotGuardrails.CheckHardwareAuth(_config, requireAutopilotMode: true);
            if (!auth.Allowed)
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                _status = AutopilotStatusId.Idle;
                _detailZh = auth.ReasonZh;
                ClearPendingDecision();
                _pendingTrickTarget = null;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #3: Pause / emergency stop
            GuardrailCheckResult pause = AutopilotGuardrails.CheckPauseState(_humanTakeoverPaused, _humanTakeoverReasonZh, _config);
            if (!pause.Allowed)
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                _status = AutopilotStatusId.PausedHuman;
                _detailZh = pause.ReasonZh;
                _pendingTrickTarget = null;
                return BuildTickOutput(prevStatus, highPriority: prevStatus != AutopilotStatusId.PausedHuman);
            }

            NativeActionHandles? handles = snap.NativeHandles;

            // Guardrail #5a: SettingConfirmDialog permanent hard block
            if (snap.UiFocus is { IsDangerSaveResetModal: true } || snap.UiFocus is { IsSettingConfirmModalOpen: true })
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                TripCircuitBreaker("检测到系统设置/重置确认弹窗(SettingConfirmDialog)，第5道安全护栏已硬熔断");
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            // Guardrail #5b: Accidental GameMenuWidget -> safely invoke native SimulateUINavReturn instead of sending Escape
            if (snap.UiFocus is { IsGameMenuOpen: true })
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                if (handles is { UINavPcPtr: > 0 })
                {
                    return ExecuteNativeActionWithStallGuard(
                        prevStatus,
                        snap,
                        now,
                        "NATIVE|CLOSE_MENU",
                        () => _native.SimulateUINavReturn(handles.UINavPcPtr),
                        "原生退出系统菜单(SimulateReturn)");
                }
                _status = AutopilotStatusId.PausedHuman;
                _detailZh = "检测到系统菜单已打开，暂挂托管";
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            // Active L2 Visual Rescue recovery check
            if (_status == AutopilotStatusId.VisualRescue)
            {
                DisarmCoinFlipIfArmed();
                SyncTimeDilation(1.0f, now);
                string curSig = BuildProgressSignature(snap);
                if ((now - _lastRescueActionUtc).TotalMilliseconds >= 450 &&
                    !string.IsNullOrEmpty(_rescueStalledSig) &&
                    curSig != _rescueStalledSig)
                {
                    ClearVisualRescue();
                    ResetStallTracker();
                    _status = AutopilotStatusId.Running;
                    _detailZh = "救场成功，画面恢复推进，重回进程内原生托管";
                    return BuildTickOutput(prevStatus, highPriority: true);
                }
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            if (handles == null)
            {
                SyncTimeDilation(_config.SafeTimeDilation, now);
                DisarmCoinFlipIfArmed();
                _status = AutopilotStatusId.Running;
                _detailZh = "等待进程内 UE 5.8 句柄绑定";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Stage 3 Priority: 60fps frame-exact CoinFlip / Heaven-or-Hell QTE sniping!
            // MUST run BEFORE WaitingRevealAnimation check because Heaven-or-Hell arms WaitingRevealAnimation while QTE is spinning.
            // Verified via UBCS_AbilityTask_WaitNextInput::Activate (0x144d464f0): BOTH GA_MainGameState_CoinFlip and
            // GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip bind TAG_Bacchus_Input_Next onto their owning ASC (DirectorAscPtr),
            // NOT ABCS_Player! Temporarily clamp TimeDilation=1.0x during active QTE so high-speed auto-grind never skips past a 9-frame window.
            if (handles.CoinFlipQte is { PaperFlipbookWidgetPtr: > 0, CounterOffset: >= 0 } qte)
            {
                ulong ascTarget = qte.OwnerAscPtr != 0
                    ? qte.OwnerAscPtr
                    : (handles.DirectorAscPtr != 0
                        ? handles.DirectorAscPtr
                        : (handles.PlayerActorPtr != 0 ? handles.PlayerActorPtr : handles.MainGameSubsystemPtr));
                bool isActor = qte.OwnerAscPtr == 0 && handles.DirectorAscPtr == 0 && handles.PlayerActorPtr != 0;
                if (ascTarget != 0)
                {
                    SyncTimeDilation(1.0f, now);
                    return HandleCoinFlipQte(prevStatus, snap, qte, ascTarget, isActor, now);
                }
            }
            else
            {
                DisarmCoinFlipIfArmed();
            }

            // Apply requested global time dilation (1.0x..10.0x) when actively running outside CoinFlip QTE
            SyncTimeDilation(_config.SafeTimeDilation, now);

            // Guardrail #4: Animation wait (note: in-process SimulateSelect does NOT need UINav keyboard cooldown!)
            if (snap.WaitingRevealAnimation)
            {
                _status = AutopilotStatusId.Running;
                _detailZh = "酒诡/翻杯动画结算中，暂缓原生直调";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Case 0: Optional comic/cutscene fast-skip (only when EnableFastSkip == true)
            if (_config.EnableFastSkip &&
                handles.ComicSkipSubsystemPtr != 0 &&
                snap.UiFocus?.ChoiceCount is null or 0 &&
                (!snap.InMatch || handles.IsSearchEventScene))
            {
                if ((now - _lastActionUtc).TotalMilliseconds >= MinNativeActionIntervalMs &&
                    _native.RequestComicSkip(handles.ComicSkipSubsystemPtr))
                {
                    _lastActionUtc = now;
                    _status = AutopilotStatusId.Running;
                    _detailZh = "已原生跳过可跳过漫画/过场(RequestSkip)";
                    return BuildTickOutput(prevStatus, highPriority: false, executedSummary: _detailZh);
                }
            }

            // Resolve ONLY the 4 verified WaitSelectForSkill targeted glass abilities
            // (CheckGlassAlcohol / MultiplyAlcohol / RemoveGlass / ChangeDrinkByCoinflip).
            // Passive/modifier abilities like GA_SkillEffect_SelectGlassTwice (Double-Fist),
            // GA_SkillEffect_SelectGlassTwice_Fam (Bell of Confusion), GA_SkillEffect_SkipSelectGlass,
            // and GA_Fam_SelectGlass MUST return null so normal SelectGlassPlayer solver routing runs!
            string? activeTargetedSkillRuleId = ResolveTargetedSkillRuleId(handles.ActiveSkillSelectGlassClass);

            // Guard: Authoritative non-interactive MainGameState animation / opponent turns (NEVER click cups or cards!)
            // Exception: HandCardsDiscardMode (bDiscardMode=true) can open during DrawCard / round transition and MUST be handled!
            if (IsNonInteractiveMainGameState(handles.ActiveMainGameStateClass) &&
                !handles.HandCardsDiscardMode &&
                activeTargetedSkillRuleId == null &&
                snap.UiFocus?.ChoiceCount is null or 0 &&
                handles.HandChoiceLeftCompPtr == 0 &&
                handles.HandChoiceRightCompPtr == 0)
            {
                _status = AutopilotStatusId.Running;
                _detailZh = $"等待动画/对手阶段({handles.ActiveMainGameStateClass})";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Case 1: Two-step trick card target cup completion (4 targeted GA_SkillEffect_SelectGlass_* abilities or armed _pendingTrickTarget)
            if (_pendingTrickTarget != null)
            {
                bool activeMatchesPending = activeTargetedSkillRuleId != null &&
                                            string.Equals(activeTargetedSkillRuleId, _pendingTrickTarget.RuleId, StringComparison.OrdinalIgnoreCase);
                bool activeMismatchesPending = activeTargetedSkillRuleId != null && !activeMatchesPending;
                bool expired = !activeMatchesPending &&
                               (now - _pendingTrickTarget.ArmedUtc).TotalMilliseconds > PendingTargetCupTimeoutMs;
                if (_pendingTrickTarget.Round != snap.Round ||
                    _pendingTrickTarget.Turn != snap.Turn ||
                    activeMismatchesPending ||
                    expired)
                {
                    _pendingTrickTarget = null;
                }
                else
                {
                    int curCount = snap.PlayerTricks.Count(t => !t.IsPassive && string.Equals(t.RuleId, _pendingTrickTarget.RuleId, StringComparison.OrdinalIgnoreCase));
                    bool cardActivated = activeMatchesPending ||
                                         curCount < _pendingTrickTarget.PreCardCount ||
                                         (now - _pendingTrickTarget.ArmedUtc).TotalMilliseconds >= 260;
                    bool slotRegistered = handles.RegisteredCupSlots == null ||
                                          handles.RegisteredCupSlots.Contains(_pendingTrickTarget.TargetCupSlot);
                    if (cardActivated &&
                        slotRegistered &&
                        snap.UiFocus?.ActorSelectionEnabled == true &&
                        handles.ActorSelectionSubsystemPtr != 0 &&
                        handles.CupSlotActorPtrs != null &&
                        handles.CupSlotActorPtrs.TryGetValue(_pendingTrickTarget.TargetCupSlot, out ulong targetCupPtr) &&
                        targetCupPtr != 0)
                    {
                        int slot = _pendingTrickTarget.TargetCupSlot;
                        string ruleId = _pendingTrickTarget.RuleId;
                        SupervisorTickOutput stepRes = ExecuteNativeActionWithStallGuard(
                            prevStatus,
                            snap,
                            now,
                            $"TRICK_TARGET|{snap.Round}|{snap.Turn}|{ruleId}@{slot}",
                            () => _native.SelectAndConfirmActor(handles.ActorSelectionSubsystemPtr, targetCupPtr),
                            $"酒诡「{ruleId}」直指目标{FormatCupPos(slot, snap.SlotLabels)}");
                        if (!string.IsNullOrEmpty(stepRes.ExecutedKeySummary))
                        {
                            _pendingCoin = _pendingTrickTarget.Coin is { } intent
                                ? (snap.Round, snap.Turn, intent) : null;
                            _pendingTrickTarget = null;
                        }
                        return stepRes;
                    }
                }
            }

            if (_pendingTrickTarget == null &&
                activeTargetedSkillRuleId != null &&
                _config.IsSolverAutopilotMode &&
                snap.UiFocus?.ActorSelectionEnabled == true &&
                handles.ActorSelectionSubsystemPtr != 0 &&
                handles.CupSlotActorPtrs != null)
            {
                int? solverSlot = PickSkillTargetGlassSlot(snap, handles, activeTargetedSkillRuleId);
                if (solverSlot.HasValue &&
                    handles.CupSlotActorPtrs.TryGetValue(solverSlot.Value, out ulong skillCupPtr) &&
                    skillCupPtr != 0)
                {
                    int slot = solverSlot.Value;
                    return ExecuteNativeActionWithStallGuard(
                        prevStatus,
                        snap,
                        now,
                        $"SKILL_GLASS|{snap.Round}|{snap.Turn}|{activeTargetedSkillRuleId}@{slot}",
                        () => _native.SelectAndConfirmActor(handles.ActorSelectionSubsystemPtr, skillCupPtr),
                        $"酒诡选杯({activeTargetedSkillRuleId})直指{FormatCupPos(slot, snap.SlotLabels)}");
                }
            }

            // Case 2: Actionable decision context FIRST (Choices / Rack / FemmeRule / Soul / HandCards->Duel / PlayerSelectGlass / 3D Search Spots)
            // Note: Must run BEFORE non-branching DialogueVisible advance because WB_Choise_C & table turns often keep DialogueVisible=true!
            NativeDecisionContext? ctx = BuildDecisionContext(snap, handles);
            if (ctx == null)
            {
                // Case 3: Non-branching dialogue -> complete reveal + send native TAG_Bacchus_Input_Next
                // Strictly suppress during active interactive MainGameState phases or when HandCards/HandChoice is visible,
                // and enforce per-DialogueRequestId cooldown so dirty ProcessEvent edges never spam CompleteDialogueReveal.
                if (snap.UiFocus is { DialogueVisible: true, ChoiceCount: 0, DialogueRequestId: > 0 } &&
                    (snap.InMatch || snap.Exploration != null) &&
                    handles.DialogueSubsystemPtr != 0 &&
                    handles.HandChoiceLeftCompPtr == 0 &&
                    handles.HandChoiceRightCompPtr == 0 &&
                    !IsInteractiveMainGameState(handles) &&
                    !(snap.InMatch && snap.Phase == "trick_and_drink" && snap.CurrentActor == "player" && snap.UiFocus.ActorSelectionEnabled))
                {
                    int reqId = snap.UiFocus.DialogueRequestId;
                    if (!snap.UiFocus.DialogueWaitingForNext)
                    {
                        if (reqId == _lastDialogueRevealReqId && (now - _lastDialogueRevealUtc).TotalMilliseconds < 500)
                        {
                            _status = AutopilotStatusId.Running;
                            return BuildTickOutput(prevStatus, highPriority: false);
                        }
                        return ExecuteNativeActionWithStallGuard(
                            prevStatus,
                            snap,
                            now,
                            $"DLG_REVEAL|{reqId}",
                            () =>
                            {
                                _lastDialogueRevealReqId = reqId;
                                _lastDialogueRevealUtc = now;
                                return _native.CompleteDialogueReveal(handles.DialogueSubsystemPtr, reqId);
                            },
                            "原生快展当前台词(CompleteDialogueReveal)");
                    }

                    ulong nextTarget = handles.PlayerActorPtr != 0 ? handles.PlayerActorPtr : handles.MainGameSubsystemPtr;
                    bool isActor = handles.PlayerActorPtr != 0;
                    if (nextTarget != 0)
                    {
                        if (reqId == _lastDialogueNextReqId && (now - _lastDialogueNextUtc).TotalMilliseconds < 250)
                        {
                            _status = AutopilotStatusId.Running;
                            return BuildTickOutput(prevStatus, highPriority: false);
                        }
                        return ExecuteNativeActionWithStallGuard(
                            prevStatus,
                            snap,
                            now,
                            $"DLG_NEXT|{reqId}",
                            () =>
                            {
                                _lastDialogueNextReqId = reqId;
                                _lastDialogueNextUtc = now;
                                return _native.SendNextInputEvent(nextTarget, isActor);
                            },
                            "原生推进非分支对白(Input.Next)");
                    }
                }

                ClearPendingDecision();
                ResetStallTracker();
                _status = AutopilotStatusId.Running;
                _detailZh = snap.CurrentActor == "femme" ? "等待梵·醺儿行动" : $"进程内原生监听({snap.SceneLabel})";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Cup motion and focus changes during the snap animation can change both decision and progress keys.
            if (ctx.IsHandCards && _pendingDuel.HasValue)
            {
                _status = AutopilotStatusId.Running;
                _detailZh = "已点击「对决」，等待进入选杯环节";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            if (_pendingDecision != null && _pendingDecision.DecisionKey != ctx.DecisionKey)
            {
                ClearPendingDecision();
            }
            if (_approvedDecisionKey != null && _approvedDecisionKey != ctx.DecisionKey)
            {
                _approvedDecisionKey = null;
                _approvedActionId = null;
            }

            // Dual-track arbitration: solver_autopilot vs pet_play (honoring wait_forever default)
            string? targetActionId;
            if (_config.IsSolverAutopilotMode)
            {
                targetActionId = ctx.DefaultActionId;
            }
            else
            {
                if (_approvedDecisionKey == ctx.DecisionKey && !string.IsNullOrEmpty(_approvedActionId))
                {
                    targetActionId = _approvedActionId;
                }
                else
                {
                    if (_pendingDecision == null)
                    {
                        string token = $"dgr_nat_{snap.Round}_{snap.Turn}_{snap.CupOrderEpoch}_{++_tokenSeq}";
                        _pendingDecision = new PendingDecisionRequest(
                            TurnToken: token,
                            DecisionKey: ctx.DecisionKey,
                            Phase: snap.Phase,
                            Round: snap.Round,
                            Turn: snap.Turn,
                            CupOrderEpoch: snap.CupOrderEpoch,
                            PromptZh: ctx.PromptZh,
                            LegalActions: ctx.LegalActions,
                            FallbackActionId: ctx.DefaultActionId,
                            WaitForever: _config.IsWaitForeverPolicy,
                            TimeoutMs: _config.IsWaitForeverPolicy ? 0 : Math.Max(3000, _config.PetDecisionTimeoutMs),
                            CreatedUtc: now);
                        _status = AutopilotStatusId.Running;
                        _detailZh = _config.IsWaitForeverPolicy
                            ? "进程内桌宠直玩：已下发决策请求，纯等桌宠拍板（后台安全）"
                            : $"进程内桌宠直玩：已下发决策请求，等待拍板（{_config.PetDecisionTimeoutMs / 1000}s 超时兜底）";
                        return new SupervisorTickOutput(
                            _status,
                            _detailZh,
                            StatusChanged: _status != prevStatus,
                            HighPriorityAlert: false,
                            NewDecisionRequest: _pendingDecision);
                    }

                    if (_config.IsWaitForeverPolicy)
                    {
                        _status = AutopilotStatusId.Running;
                        _detailZh = "进程内桌宠直玩：正在等待桌宠调用 dgr_act 拍板（不限时，不代打）";
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }

                    double waitedMs = (now - _pendingDecision.CreatedUtc).TotalMilliseconds;
                    if (waitedMs < Math.Max(3000, _config.PetDecisionTimeoutMs))
                    {
                        _status = AutopilotStatusId.Running;
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }

                    targetActionId = _pendingDecision.FallbackActionId ?? ctx.DefaultActionId;
                    _approvedDecisionKey = ctx.DecisionKey;
                    _approvedActionId = targetActionId;
                    _pendingDecision = null;
                }
            }

            if (string.IsNullOrEmpty(targetActionId))
            {
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #5c: Ending redline check right before native call
            GuardrailCheckResult actionRedline = AutopilotGuardrails.CheckIrreversibleRedlines(snap, _config, proposedActionId: targetActionId);
            if (!actionRedline.Allowed)
            {
                SyncTimeDilation(1.0f, now);
                _status = actionRedline.SuggestedStatus ?? AutopilotStatusId.PausedHuman;
                _detailZh = actionRedline.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            return ExecuteNativeDecision(prevStatus, snap, handles, now, ctx, targetActionId);
        }

        private SupervisorTickOutput ExecuteNativeDecision(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            NativeActionHandles handles,
            DateTime now,
            NativeDecisionContext ctx,
            string actionId)
        {
            string actionKey = $"{ctx.DecisionKey}|{actionId}";

            // 1. ChoiceListWidget (Dialogue branch / Ending branch / Multi-option modal)
            if (actionId.StartsWith("choice:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actionId.Substring("choice:".Length), out int choiceIdx))
            {
                if (handles.UINavPcPtr == 0 || handles.TopUINavWidgetPtr == 0 ||
                    handles.ChoiceButtonCompPtrs == null || choiceIdx < 0 || choiceIdx >= handles.ChoiceButtonCompPtrs.Count)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_choice_handle", $"未找到选项#{choiceIdx + 1}原生控件句柄");
                }
                ulong btnPtr = handles.ChoiceButtonCompPtrs[choiceIdx];
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => _native.ClickUINavComponent(handles.UINavPcPtr, handles.TopUINavWidgetPtr, btnPtr),
                    $"原生点击选项#{choiceIdx + 1}「{ResolveActionLabel(ctx, actionId)}」");
            }

            // 2. HandChoiceWidget (WB_Choise_C: verified live on Lv.3 R10 -> NavButtonLeft (+0x568) = "更改"/Reroll, NavButtonRight (+0x570) = "就是它了"/Confirm)
            if (actionId is "rack:confirm" or "rack:reroll" or "rule:accept" or "rule:reroll")
            {
                bool isRight = actionId is "rack:confirm" or "rule:accept";
                ulong btnPtr = isRight ? handles.HandChoiceRightCompPtr : handles.HandChoiceLeftCompPtr;
                if (handles.UINavPcPtr == 0 || handles.TopUINavWidgetPtr == 0 || btnPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_handchoice_handle", "未找到二选一原生按钮句柄");
                }
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => _native.ClickUINavComponent(handles.UINavPcPtr, handles.TopUINavWidgetPtr, btnPtr),
                    $"原生点击「{ResolveActionLabel(ctx, actionId)}」");
            }

            // 3. Soul choice modal (acquire / skip)
            if (actionId is "soul:acquire" or "soul:skip")
            {
                if (handles.UINavPcPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_uinav_handle", "未找到灵魂弹窗 UINavPC 句柄");
                }
                if (handles.ChoiceButtonCompPtrs is { Count: >= 2 } && handles.TopUINavWidgetPtr != 0)
                {
                    ulong btnPtr = handles.ChoiceButtonCompPtrs[actionId == "soul:acquire" ? 0 : 1];
                    return ExecuteNativeActionWithStallGuard(
                        prevStatus, snap, now, actionKey,
                        () => _native.ClickUINavComponent(handles.UINavPcPtr, handles.TopUINavWidgetPtr, btnPtr),
                        $"原生选择灵魂「{ResolveActionLabel(ctx, actionId)}」");
                }
                ulong handBtn = actionId == "soul:acquire" ? handles.HandChoiceLeftCompPtr : handles.HandChoiceRightCompPtr;
                if (handBtn != 0 && handles.TopUINavWidgetPtr != 0)
                {
                    return ExecuteNativeActionWithStallGuard(
                        prevStatus, snap, now, actionKey,
                        () => _native.ClickUINavComponent(handles.UINavPcPtr, handles.TopUINavWidgetPtr, handBtn),
                        $"原生选择灵魂「{ResolveActionLabel(ctx, actionId)}」");
                }
                if (actionId == "soul:skip")
                {
                    return ExecuteNativeActionWithStallGuard(
                        prevStatus, snap, now, actionKey,
                        () => _native.SimulateUINavReturn(handles.UINavPcPtr),
                        "原生跳过并关闭灵魂弹窗(SimulateReturn)");
                }
                return HandleStallOrEscalate(prevStatus, snap, now, "missing_soul_handle", "未找到灵魂弹窗确认按钮句柄");
            }

            // 3b. Hand-limit Discard Mode (WB_MainGame_BeforeStart_V2_C with bDiscardMode=true)
            // Direct native calls to BCS_HandCards_HandleDiscardCardSelected (0x144E6B000) & BCS_HandCards_ConfirmDiscard (0x144E693A0)
            // bypass the 5-tick InitDiscardTimer focus yank and WB_ChoiseHandItem_Right animation gate with 0ms reliability!
            if (actionId.StartsWith("discard:toggle_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actionId.Substring("discard:toggle_".Length), out int cardIdx))
            {
                if (handles.HandCardWidgets == null || cardIdx < 0 || cardIdx >= handles.HandCardWidgets.Count)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_discard_card", $"未找到弃牌候选卡#{cardIdx + 1}控件句柄");
                }
                HandCardWidgetHandle cardHandle = handles.HandCardWidgets[cardIdx];
                bool canDirectToggle = handles.HandCardsWidgetPtr != 0 && cardHandle.WidgetPtr != 0;
                if (!canDirectToggle && cardHandle.ClickTargetPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_discard_click_ptr", $"弃牌候选卡#{cardIdx + 1}控件指针为空");
                }
                ulong ownerWidget = handles.HandCardsWidgetPtr != 0 ? handles.HandCardsWidgetPtr : handles.TopUINavWidgetPtr;
                string verb = cardHandle.IsSelectedForDiscard ? "取消勾选" : "勾选弃置";
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => (canDirectToggle && _native.ToggleDiscardCard(handles.HandCardsWidgetPtr, cardHandle.WidgetPtr))
                          || (cardHandle.ClickTargetPtr != 0 && _native.ClickUINavComponent(handles.UINavPcPtr, ownerWidget, cardHandle.ClickTargetPtr)),
                    $"弃牌模式原生{verb} {ResolveActionLabel(ctx, actionId)}");
            }

            if (string.Equals(actionId, "discard:confirm", StringComparison.OrdinalIgnoreCase))
            {
                bool canDirectConfirm = handles.HandCardsWidgetPtr != 0;
                if (!canDirectConfirm && handles.DuelButtonCompPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_discard_confirm_btn", "未找到手牌容器或右下角确认弃牌按钮句柄");
                }
                if (!handles.DiscardCanConfirm)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "discard_not_ready", $"已选弃牌数({handles.DiscardSelectedCount}/{handles.DiscardRequiredCount})未满足确认条件");
                }
                ulong ownerWidget = handles.HandCardsWidgetPtr != 0 ? handles.HandCardsWidgetPtr : handles.TopUINavWidgetPtr;
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => (canDirectConfirm && _native.ConfirmDiscard(handles.HandCardsWidgetPtr))
                          || (handles.DuelButtonCompPtr != 0 && _native.ClickUINavComponent(handles.UINavPcPtr, ownerWidget, handles.DuelButtonCompPtr)),
                    $"原生直调确认弃牌({handles.DiscardSelectedCount}/{handles.DiscardRequiredCount})");
            }

            // 3c. HandCards phase -> bottom-right 「对决」 button (WB_ChoiseHandItem_Right inside WB_MainGame_BeforeStart_V2_C)
            if (string.Equals(actionId, "turn:duel", StringComparison.OrdinalIgnoreCase))
            {
                if (handles.DuelButtonCompPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_duel_button", "未找到右下角「对决」原生按钮句柄");
                }
                ulong ownerWidget = handles.HandCardsWidgetPtr != 0 ? handles.HandCardsWidgetPtr : handles.TopUINavWidgetPtr;
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () =>
                    {
                        if (!_native.ClickUINavComponent(handles.UINavPcPtr, ownerWidget, handles.DuelButtonCompPtr)) return false;
                        _pendingDuel = (snap.GameLevel, snap.Round, snap.Turn, now);
                        return true;
                    },
                    "原生点击右下角「对决」进入选杯环节");
            }

            // 4. Table cup direct selection (drink:cup_<slot>) — strictly forbidden during SelectTrickCard phase!
            if (actionId.StartsWith("drink:cup_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actionId.Substring("drink:cup_".Length), out int targetSlot))
            {
                if (handles.ActiveMainGameStatePhase == 1 ||
                    (handles.ActiveMainGameStateClass?.Contains("SelectTrickCard", StringComparison.OrdinalIgnoreCase) == true))
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "still_in_hand_cards_phase", "当前处于手牌环节(SelectTrickCard)，须先点击右下角「对决」再选杯");
                }
                if (snap.UiFocus?.ActorSelectionEnabled != true || handles.ActorSelectionSubsystemPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "selection_disabled", "桌面选杯通道暂未开放(bSelectionEnabled=false)");
                }
                if (handles.RegisteredCupSlots != null && !handles.RegisteredCupSlots.Contains(targetSlot))
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "cup_not_registered", $"{FormatCupPos(targetSlot, snap.SlotLabels)}尚未注册进可点选列表");
                }
                if (handles.CupSlotActorPtrs == null || !handles.CupSlotActorPtrs.TryGetValue(targetSlot, out ulong glassPtr) || glassPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_glass_actor", $"未找到{FormatCupPos(targetSlot, snap.SlotLabels)}原生 Actor 指针");
                }
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => _native.SelectAndConfirmActor(handles.ActorSelectionSubsystemPtr, glassPtr),
                    $"原生直选饮用{FormatCupPos(targetSlot, snap.SlotLabels)}");
            }

            // 5. Table trick card direct activation (trick:<ruleId>#<instanceId>[@cup_<targetSlot>])
            // Prefers WB_MainGame_SkillCard_C inside WB_MainGame_BeforeStart_V2_C (SelectTrickCard phase),
            // falling back to legacy 3D ABCS_SkillItem RegisteredActors when HandCardWidgets is unavailable.
            if (actionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase))
            {
                ParseTrickAction(actionId, out string ruleId, out int? skillItemId, out int? targetCupSlot);
                CoinIntent? coin = snap.SolverTopK?.FirstOrDefault(a => a.ActionId == actionId)?.Coin;
                _pendingCoin = null;
                int preCount = snap.PlayerTricks.Count(t => !t.IsPassive && string.Equals(t.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));

                ulong cardWidgetClickPtr = ResolveHandCardWidgetClickPtr(handles.HandCardWidgets, ruleId, skillItemId);
                if (cardWidgetClickPtr != 0)
                {
                    ulong ownerWidget = handles.HandCardsWidgetPtr != 0 ? handles.HandCardsWidgetPtr : handles.TopUINavWidgetPtr;
                    SupervisorTickOutput widgetRes = ExecuteNativeActionWithStallGuard(
                        prevStatus, snap, now, actionKey,
                        () => _native.ClickUINavComponent(handles.UINavPcPtr, ownerWidget, cardWidgetClickPtr),
                        $"原生点击手牌发动酒诡「{ResolveActionLabel(ctx, actionId)}」");
                    if (!string.IsNullOrEmpty(widgetRes.ExecutedKeySummary) && targetCupSlot.HasValue)
                    {
                        _pendingTrickTarget = new PendingTrickTarget(targetCupSlot.Value, ruleId, preCount, snap.Round, snap.Turn, now, coin);
                    }
                    return widgetRes;
                }

                if (snap.UiFocus?.ActorSelectionEnabled != true || handles.ActorSelectionSubsystemPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "selection_disabled", "手牌控件与桌面选卡通道暂未就绪");
                }
                ulong cardActorPtr = ResolveSkillCardActorPtr(handles.SkillCardActors, ruleId, skillItemId);
                if (cardActorPtr == 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "missing_skill_actor", $"未在手牌控件或 RegisteredActors 中匹配到酒诡「{ruleId}」");
                }
                SupervisorTickOutput res = ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => _native.SelectAndConfirmActor(handles.ActorSelectionSubsystemPtr, cardActorPtr),
                    $"原生精准发动酒诡「{ResolveActionLabel(ctx, actionId)}」");
                if (!string.IsNullOrEmpty(res.ExecutedKeySummary) && targetCupSlot.HasValue)
                {
                    _pendingTrickTarget = new PendingTrickTarget(targetCupSlot.Value, ruleId, preCount, snap.Round, snap.Turn, now, coin);
                }
                return res;
            }

            // 6. 3D Bar Exploration zero-walking direct interaction (search:spot_<id>)
            if (actionId.StartsWith("search:spot_", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actionId.Substring("search:spot_".Length), out int spotId) &&
                spotId > 0 && spotId <= 255)
            {
                if (handles.SearchModeSubsystemPtr == 0 || handles.IsSearchEventScene || handles.CurrentInteractingObjectPtr != 0)
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "search_busy", "3D 探索子系统忙或事件播放中，暂缓交互");
                }
                string spotName = GameCatalog.FormatInteractSpotNameZh(spotId);
                return ExecuteNativeActionWithStallGuard(
                    prevStatus, snap, now, actionKey,
                    () => _native.InteractSearchSpot(handles.SearchModeSubsystemPtr, (byte)spotId),
                    $"原生零走路直达交互「{spotName}(Spot {spotId})」");
            }

            return HandleStallOrEscalate(prevStatus, snap, now, "unsupported_native_action", $"未知的进程内动作 '{actionId}'");
        }

        private SupervisorTickOutput ExecuteNativeActionWithStallGuard(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            string actionKey,
            Func<bool> invokeNative,
            string stepDesc)
        {
            string progressSig = BuildProgressSignature(snap);
            bool isNewAction = _activeActionKey != actionKey;
            bool progressChanged = _activeActionProgressSig != progressSig;
            if (isNewAction || progressChanged)
            {
                // Stage 3: When UObject::ProcessEvent delivered a real dirty edge AND we transitioned to a NEW action,
                // fire with 0ms latency! When the actionKey is IDENTICAL (only noisy dialogue/widget progressSig churn),
                // enforce SameActionProgressCooldownMs so a single button/card is never rapid-fire clicked 4x in 40ms.
                double sinceLastMs = (now - _lastActionUtc).TotalMilliseconds;
                if (isNewAction)
                {
                    bool eventDrivenTransition = _activeTickDirtyFlags != 0 && !string.IsNullOrEmpty(_activeActionProgressSig) && progressChanged;
                    if (!eventDrivenTransition && sinceLastMs < MinNativeActionIntervalMs)
                    {
                        _status = AutopilotStatusId.Running;
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }
                }
                else
                {
                    if (sinceLastMs < SameActionProgressCooldownMs)
                    {
                        _status = AutopilotStatusId.Running;
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }
                }

                _activeActionKey = actionKey;
                _activeActionProgressSig = progressSig;
                _activeActionSinceUtc = now;
                _l1RetryCount = 0;

                bool ok = invokeNative();
                _lastActionUtc = now;
                _status = AutopilotStatusId.Running;
                _detailZh = ok ? stepDesc : $"原生调用返回未就绪: {stepDesc}";
                return BuildTickOutput(prevStatus, highPriority: false, executedSummary: ok ? stepDesc : null);
            }

            double elapsedMs = (now - _activeActionSinceUtc).TotalMilliseconds;
            if (elapsedMs < L1StallTimeoutMs)
            {
                _status = AutopilotStatusId.Running;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            if (_l1RetryCount < L1MaxRetries)
            {
                _l1RetryCount++;
                _activeActionSinceUtc = now;
                bool retryOk = invokeNative();
                _lastActionUtc = now;
                _status = AutopilotStatusId.Running;
                _detailZh = $"L1 原生重试({_l1RetryCount}/{L1MaxRetries})：{stepDesc}";
                return BuildTickOutput(prevStatus, highPriority: false, executedSummary: retryOk ? _detailZh : null);
            }

            return EscalateToL2VisualRescue(
                prevStatus,
                snap,
                now,
                "native_action_stalled",
                $"进程内原生动作「{stepDesc}」连续重试 {L1MaxRetries} 次后画面状态未跃迁，升级 L2 视觉救场");
        }

        private SupervisorTickOutput HandleStallOrEscalate(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            string reasonCode,
            string diagnosticZh)
        {
            string sig = $"{reasonCode}|{BuildProgressSignature(snap)}";
            if (_activeActionKey != sig)
            {
                _activeActionKey = sig;
                _activeActionProgressSig = BuildProgressSignature(snap);
                _activeActionSinceUtc = now;
                _l1RetryCount = 0;
                _status = AutopilotStatusId.Running;
                _detailZh = diagnosticZh;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            if ((now - _activeActionSinceUtc).TotalMilliseconds >= L1StallTimeoutMs)
            {
                return EscalateToL2VisualRescue(prevStatus, snap, now, reasonCode, diagnosticZh);
            }

            _status = AutopilotStatusId.Running;
            _detailZh = diagnosticZh;
            return BuildTickOutput(prevStatus, highPriority: false);
        }

        private SupervisorTickOutput EscalateToL2VisualRescue(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            string reasonCode,
            string diagnosticZh)
        {
            // Pure silent in-process solver_autopilot MUST NEVER send screenshots/events to the pet,
            // NEVER touch mouse/keyboard, and NEVER self-lock into permanent Degraded!
            // Instead, back off gently on this single stalled frame and immediately resume once the game state advances.
            if (_config.IsSolverAutopilotMode)
            {
                _activeActionSinceUtc = now.AddMilliseconds(2500);
                _l1RetryCount = 0;
                _status = AutopilotStatusId.Running;
                _detailZh = $"全自动静默退避等待画面变化（{diagnosticZh}）";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            SyncTimeDilation(1.0f, now);
            if (!_config.EnableVisualRescue)
            {
                DegradeToAdvisor($"{diagnosticZh}（已关闭视觉救场）");
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            _rescueSeq++;
            _activeRescueToken = $"rescue_nat_{snap.Round}_{snap.Turn}_{_rescueSeq}";
            _rescueStalledSig = BuildProgressSignature(snap);
            _rescueStepsUsed = 0;
            _lastRescueActionUtc = now;
            _status = AutopilotStatusId.VisualRescue;
            _detailZh = $"L2 视觉救场已触发：{diagnosticZh}";
            ResetStallTracker();

            return new SupervisorTickOutput(
                _status,
                _detailZh,
                StatusChanged: _status != prevStatus,
                HighPriorityAlert: true,
                NewVisualRescue: new VisualRescueTrigger(
                    RescueToken: _activeRescueToken,
                    ReasonCode: reasonCode,
                    DiagnosticZh: diagnosticZh,
                    StepsUsed: 0,
                    MaxSteps: _config.SafeMaxRescueSteps,
                    Phase: snap.Phase,
                    Round: snap.Round,
                    Turn: snap.Turn));
        }

        private SupervisorTickOutput HandleCoinFlipQte(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            CoinFlipQteHandle qte,
            ulong ascOrActorPtr,
            bool isActor,
            DateTime now)
        {
            string decisionKey = $"COINFLIP|{snap.Round}|{snap.Turn}|{qte.CoinFlipWidgetPtr:X}|{(qte.IsHeavenOrHellQte ? 1 : 0)}";
            bool defaultFront = _config.IsSolverAutopilotMode && qte.IsHeavenOrHellQte &&
                _pendingCoin is { } planned && planned.Round == snap.Round && planned.Turn == snap.Turn
                ? planned.Intent.WantFront : DecideCoinFlipWantFront(snap, qte);
            string defaultActionId = defaultFront ? "coinflip:front" : "coinflip:back";

            if (_pendingDecision != null && _pendingDecision.DecisionKey != decisionKey)
            {
                ClearPendingDecision();
            }
            if (_approvedDecisionKey != null && _approvedDecisionKey != decisionKey)
            {
                _approvedDecisionKey = null;
                _approvedActionId = null;
            }

            string targetActionId;
            if (_config.IsSolverAutopilotMode)
            {
                targetActionId = defaultActionId;
            }
            else if (_approvedDecisionKey == decisionKey && !string.IsNullOrEmpty(_approvedActionId))
            {
                targetActionId = _approvedActionId;
            }
            else
            {
                if (_pendingDecision == null)
                {
                    var legal = qte.IsHeavenOrHellQte
                        ? new List<LegalActionOption>
                        {
                            new("coinflip:front", "狙击正面·天堂(变为水 -3°)"),
                            new("coinflip:back", "狙击反面·地狱(变为地狱生命之水 +9°)")
                        }
                        : new List<LegalActionOption>
                        {
                            new("coinflip:front", "狙击正面(玩家先手)"),
                            new("coinflip:back", "狙击反面(梵·醺儿先手)")
                        };
                    string token = $"dgr_nat_{snap.Round}_{snap.Turn}_{snap.CupOrderEpoch}_{++_tokenSeq}";
                    _pendingDecision = new PendingDecisionRequest(
                        TurnToken: token,
                        DecisionKey: decisionKey,
                        Phase: snap.Phase,
                        Round: snap.Round,
                        Turn: snap.Turn,
                        CupOrderEpoch: snap.CupOrderEpoch,
                        PromptZh: qte.IsHeavenOrHellQte ? "天堂地狱抛硬币 QTE（60fps 原生精准狙帧）" : "先手抛硬币 QTE（60fps 原生精准狙帧）",
                        LegalActions: legal,
                        FallbackActionId: defaultActionId,
                        WaitForever: _config.IsWaitForeverPolicy,
                        TimeoutMs: _config.IsWaitForeverPolicy ? 0 : Math.Max(3000, _config.PetDecisionTimeoutMs),
                        CreatedUtc: now);
                    _status = AutopilotStatusId.Running;
                    _detailZh = "检测到抛硬币 QTE，等待桌宠选择狙击正/反面";
                    return new SupervisorTickOutput(
                        _status,
                        _detailZh,
                        StatusChanged: _status != prevStatus,
                        HighPriorityAlert: false,
                        NewDecisionRequest: _pendingDecision);
                }

                if (_config.IsWaitForeverPolicy)
                {
                    _status = AutopilotStatusId.Running;
                    return BuildTickOutput(prevStatus, highPriority: false);
                }
                if ((now - _pendingDecision.CreatedUtc).TotalMilliseconds < Math.Max(3000, _config.PetDecisionTimeoutMs))
                {
                    _status = AutopilotStatusId.Running;
                    return BuildTickOutput(prevStatus, highPriority: false);
                }
                targetActionId = _pendingDecision.FallbackActionId ?? defaultActionId;
                _approvedDecisionKey = decisionKey;
                _approvedActionId = targetActionId;
                _pendingDecision = null;
            }

            bool wantFront = !string.Equals(targetActionId, "coinflip:back", StringComparison.OrdinalIgnoreCase);
            string armSig = $"{qte.PaperFlipbookWidgetPtr:X}:{qte.CounterOffset}:{(wantFront ? 1 : 0)}:{ascOrActorPtr:X}";
            if (_coinFlipSnipeArmed && _armedCoinFlipSig == armSig && _firedCoinFlipSig != armSig)
            {
                NativeRuntimeTelemetry rtStats = _native.GetRuntimeStats();
                if (rtStats.CoinFlipSnipeState == 2)
                {
                    _firedCoinFlipSig = armSig;
                }
            }
            if (_firedCoinFlipSig == armSig)
            {
                int lastFrame = _native.GetRuntimeStats().LastSnipedFrame;
                _status = AutopilotStatusId.Running;
                _detailZh = lastFrame >= 0
                    ? $"已完成 60fps 狙帧(命中第 {lastFrame} 帧)，等待抛硬币结算动画结束"
                    : "已完成 60fps 狙帧，等待抛硬币结算动画结束";
                return BuildTickOutput(prevStatus, highPriority: false);
            }
            if (!_coinFlipSnipeArmed || _armedCoinFlipSig != armSig)
            {
                // Exact Kismet frame windows verified from WB_CoinFlip.uasset:
                // Front (Water -3° / Player First): 0..5 or 15..17; Back (Hell +9°): 6..14.
                int minFrame = wantFront ? 0 : 6;
                int maxFrame = wantFront ? 5 : 14;
                int wrapMin = wantFront ? 15 : -1;
                int wrapMax = wantFront ? 17 : -1;
                bool ok = _native.ArmCoinFlipSnipe(
                    qte.PaperFlipbookWidgetPtr,
                    qte.CounterOffset,
                    minFrame,
                    maxFrame,
                    wrapMin,
                    wrapMax,
                    ascOrActorPtr,
                    isActor);
                if (ok)
                {
                    _coinFlipSnipeArmed = true;
                    _armedCoinFlipSig = armSig;
                    _firedCoinFlipSig = string.Empty;
                    string label = qte.IsHeavenOrHellQte
                        ? (wantFront ? "天堂·水(-3°)[0..5/15..17]" : "地狱·生命之水(+9°)[6..14]")
                        : (wantFront ? "正面先手[0..5/15..17]" : "反面后手[6..14]");
                    _status = AutopilotStatusId.Running;
                    _detailZh = $"已启动 60fps 原生狙帧：{label}";
                    return BuildTickOutput(prevStatus, highPriority: false, executedSummary: _detailZh);
                }
            }

            _status = AutopilotStatusId.Running;
            return BuildTickOutput(prevStatus, highPriority: false);
        }

        private void SyncTimeDilation(float desiredRate, DateTime now)
        {
            float clamped = Math.Clamp(desiredRate, 1.0f, 10.0f);
            bool rateChanged = Math.Abs(_appliedTimeDilation - clamped) > 0.01f;
            bool periodicRefresh = clamped > 1.01f && (now - _lastTimeDilationSyncUtc).TotalMilliseconds >= TimeDilationRefreshMs;
            if (rateChanged || periodicRefresh)
            {
                if (_native.SetTimeDilation(clamped))
                {
                    _appliedTimeDilation = clamped;
                    _lastTimeDilationSyncUtc = now;
                }
            }
        }

        private sealed record NativeDecisionContext(
            string DecisionKey,
            string PromptZh,
            IReadOnlyList<LegalActionOption> LegalActions,
            string DefaultActionId,
            bool IsHandCards = false
        );

        private static NativeDecisionContext? BuildDecisionContext(LiveSnapshot snap, NativeActionHandles handles)
        {
            // 0. Highest-priority interactive modal: Hand-Limit Discard Mode (WB_MainGame_BeforeStart_V2_C bDiscardMode=true)
            // Can trigger during DrawCard, SelectTrickCard, or after Bar/Soul rewards; MUST resolve before any other action!
            if (handles.HandCardsDiscardMode &&
                (handles.HandCardsWidgetPtr != 0 || handles.DuelButtonCompPtr != 0 || handles.HandCardWidgets is { Count: > 0 }))
            {
                return BuildDiscardDecisionContext(snap, handles);
            }

            // Soul popups have their own legal actions even when rendered in a ChoiceListWidget.
            if (snap.UiFocus is { ChoiceCount: > 0, ChoiceTexts: { Count: > 0 } choices } &&
                !(snap.Phase == "bar_exploration" && snap.Exploration?.ActiveSoulChoice != null))
            {
                var opts = new List<LegalActionOption>(choices.Count);
                for (int i = 0; i < choices.Count; i++)
                {
                    opts.Add(new LegalActionOption($"choice:{i}", choices[i]));
                }
                int defaultIdx = AutopilotGuardrails.PreferredChoiceIndex(snap.EndingPlan, choices);

                string sig = string.Join("|", choices);
                return new NativeDecisionContext(
                    DecisionKey: $"CHOICE|{snap.Round}|{snap.Turn}|{defaultIdx}|{sig}",
                    PromptZh: $"选项弹窗({choices.Count}项)：{string.Join(" / ", choices)}",
                    LegalActions: opts,
                    DefaultActionId: $"choice:{defaultIdx}");
            }

            // 2. Bottle Rack Setup
            if (snap.InMatch && snap.Phase == "bottle_rack_setup" && snap.RackPreview != null &&
                (handles.HandChoiceLeftCompPtr != 0 || handles.HandChoiceRightCompPtr != 0))
            {
                var opts = new List<LegalActionOption>
                {
                    new("rack:confirm", "确认当前酒池"),
                    new("rack:reroll", $"花{snap.RackPreview.RerollCoinCost}币更改酒池")
                };
                string defId = snap.SolverTopK?.FirstOrDefault(c => c.ActionId is "rack:confirm" or "rack:reroll")?.ActionId ?? "rack:confirm";
                string deckSig = string.Join(",", snap.RackPreview.Bottles.Select(b => b.BottleId));
                return new NativeDecisionContext(
                    DecisionKey: $"RACK|{snap.Round}|{snap.Turn}|{snap.RackPreview.RerollsUsedThisTurn}|{deckSig}",
                    PromptZh: $"选酒架确认(更改费{snap.RackPreview.RerollCoinCost}币)",
                    LegalActions: opts,
                    DefaultActionId: defId);
            }

            // 3. Femme Rule Suggestion
            if (snap.InMatch && snap.Phase == "femme_rule_reveal" && snap.RuleSuggestion != null &&
                (handles.HandChoiceLeftCompPtr != 0 || handles.HandChoiceRightCompPtr != 0))
            {
                var rule = snap.RuleSuggestion;
                bool canChange = AutopilotGuardrails.CanRerollRule(snap) && handles.HandChoiceLeftCompPtr != 0;
                var opts = new List<LegalActionOption>();
                if (handles.HandChoiceRightCompPtr != 0)
                    opts.Add(new("rule:accept", $"接受梵诡「{rule.PrimaryRule.DisplayNameZh}」"));
                if (canChange) opts.Add(new("rule:reroll", $"花{rule.ChangeCoinCost}币更改梵诡"));
                string? defId = snap.SolverTopK?.Select(c => AutopilotGuardrails.CanonicalActionId(c.ActionId))
                    .FirstOrDefault(id => opts.Any(o => o.ActionId == id)) ?? opts.FirstOrDefault(o => o.ActionId == "rule:accept")?.ActionId;
                if (defId == null) return null;
                return new NativeDecisionContext(
                    DecisionKey: $"RULE|{snap.Round}|{snap.Turn}|{AutopilotGuardrails.RuleOfferKey(rule)}|{canChange}|{handles.HandChoiceRightCompPtr != 0}",
                    PromptZh: $"梵诡提议「{rule.PrimaryRule.DisplayNameZh}」" + (canChange ? $"(更改费{rule.ChangeCoinCost}币)" : "(不可更改)"),
                    LegalActions: opts,
                    DefaultActionId: defId);
            }

            // 3b. Fallback in-match HandChoiceWidget (WB_Choise_C) when live Left/Right handles are present
            // during bottle_rack_setup / femme_rule_reveal even if RackPreview/RuleSuggestion metadata wasn't populated.
            if (snap.InMatch &&
                snap.Phase is "bottle_rack_setup" or "femme_rule_reveal" &&
                snap.UiFocus?.ActorSelectionEnabled != true &&
                !snap.PlayerBusted &&
                !snap.FemmeBusted &&
                (snap.Phase == "femme_rule_reveal" || handles.HandChoiceLeftCompPtr != 0) &&
                handles.HandChoiceRightCompPtr != 0)
            {
                bool isRule = snap.Phase == "femme_rule_reveal";
                string confirmId = isRule ? "rule:accept" : "rack:confirm";
                var opts = new List<LegalActionOption>
                {
                    new(confirmId, isRule ? "接受当前规则（就是它了）" : "确认当前选择（就是它了）")
                };
                // Without a rule preview the price and permission to reroll are unknown.
                if (!isRule) opts.Add(new("rack:reroll", "更改选择"));
                string defId = snap.SolverTopK?.FirstOrDefault(c => opts.Any(o => o.ActionId == c.ActionId))?.ActionId ?? confirmId;
                return new NativeDecisionContext(
                    DecisionKey: $"HANDCHOICE|{snap.Round}|{snap.Turn}|{snap.Phase}|{handles.TopUINavWidgetPtr:X}",
                    PromptZh: "二选一确认面板(WB_Choise_C)",
                    LegalActions: opts,
                    DefaultActionId: defId);
            }

            // 4. Bar Exploration active Soul Choice popup
            if (snap.Phase == "bar_exploration" && snap.Exploration?.ActiveSoulChoice is { } sc &&
                (handles.HandChoiceLeftCompPtr != 0 || handles.HandChoiceRightCompPtr != 0 || handles.UINavPcPtr != 0))
            {
                var opts = new List<LegalActionOption>();
                if (sc.CanAcquire) opts.Add(new LegalActionOption("soul:acquire", $"获取「{sc.NameZh}」({sc.EffectiveCoinCost}币)"));
                opts.Add(new LegalActionOption("soul:skip", $"放弃「{sc.NameZh}」"));
                string defId = snap.SolverTopK?.Select(c => AutopilotGuardrails.CanonicalActionId(c.ActionId))
                    .FirstOrDefault(id => opts.Any(o => o.ActionId == id)) ?? opts[0].ActionId;
                return new NativeDecisionContext(
                    DecisionKey: $"SOUL|{snap.Round}|{sc.SoulKey}|{sc.EffectiveCoinCost}|{snap.PlayerCoins}|{sc.CanAcquire}|{defId}",
                    PromptZh: $"灵魂选择「{sc.NameZh}」({sc.EffectiveCoinCost}币)",
                    LegalActions: opts,
                    DefaultActionId: defId);
            }

            // 5a. Authoritative Stage 1: Hand Cards / Trick Phase (GA_MainGameState_SelectTrickCard / WB_MainGame_BeforeStart_V2_C)
            // Player MUST either click a clickable WB_MainGame_SkillCard_C OR click bottom-right 「对决」 (WB_ChoiseHandItem_Right)
            // to enter Stage 2 (GA_MainGameState_SelectGlassPlayer). NEVER click 3D glasses during SelectTrickCard!
            bool hasTargetedSkillGlass = ResolveTargetedSkillRuleId(handles.ActiveSkillSelectGlassClass) != null;
            bool isSelectTrickCardPhase =
                snap.InMatch &&
                !snap.PlayerBusted &&
                !snap.FemmeBusted &&
                !hasTargetedSkillGlass &&
                (handles.ActiveMainGameStatePhase == 1 ||
                 (handles.ActiveMainGameStateClass?.Contains("SelectTrickCard", StringComparison.OrdinalIgnoreCase) == true) ||
                 (handles.ActiveMainGameStatePhase == 0 && handles.ActiveMainGameStateClass == null &&
                  handles.HandCardsWidgetPtr != 0 && handles.DuelButtonCompPtr != 0));

            if (isSelectTrickCardPhase)
            {
                if (handles.HandCardsDiscardMode)
                {
                    return BuildDiscardDecisionContext(snap, handles);
                }

                var clickableTrickOpts = new List<LegalActionOption>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (snap.SolverTopK != null)
                {
                    foreach (SolverAdviceItem adv in snap.SolverTopK)
                    {
                        if (!adv.ActionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!seen.Add(adv.ActionId)) continue;
                        ParseTrickAction(adv.ActionId, out string ruleId, out int? skillItemId, out _);
                        bool hasClickableTarget = ResolveHandCardWidgetClickPtr(handles.HandCardWidgets, ruleId, skillItemId) != 0 ||
                                                  (handles.HandCardWidgets == null && ResolveSkillCardActorPtr(handles.SkillCardActors, ruleId, skillItemId) != 0);
                        if (hasClickableTarget)
                        {
                            clickableTrickOpts.Add(new LegalActionOption(adv.ActionId, adv.LabelZh, adv.WinProb, adv.ImmediateBustProb, adv.ReasonZh));
                        }
                    }
                }

                bool topIsClickableTrick =
                    snap.SolverTopK is { Count: > 0 } &&
                    snap.SolverTopK[0].ActionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase) &&
                    clickableTrickOpts.Any(o => string.Equals(o.ActionId, snap.SolverTopK[0].ActionId, StringComparison.OrdinalIgnoreCase));

                var opts = new List<LegalActionOption>(clickableTrickOpts.Count + 1);
                if (topIsClickableTrick)
                {
                    opts.AddRange(clickableTrickOpts);
                    if (handles.DuelButtonCompPtr != 0)
                    {
                        opts.Add(new LegalActionOption("turn:duel", "点击右下角「对决」进入选杯环节"));
                    }
                }
                else
                {
                    if (handles.DuelButtonCompPtr != 0)
                    {
                        opts.Add(new LegalActionOption("turn:duel", "点击右下角「对决」进入选杯环节"));
                    }
                    opts.AddRange(clickableTrickOpts);
                }

                if (opts.Count == 0) return null;
                return new NativeDecisionContext(
                    DecisionKey: $"HANDCARDS|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.PlayerDrunk}|{snap.PlayerTricks.Count}|{handles.HandCardsWidgetPtr:X}",
                    PromptZh: $"手牌酒诡环节(第{snap.Round}轮第{snap.Turn}回合)",
                    LegalActions: opts,
                    DefaultActionId: opts[0].ActionId,
                    IsHandCards: true);
            }

            // 5b. Authoritative Stage 2: Player Cup Selection Phase (GA_MainGameState_SelectGlassPlayer)
            // Hand cards are already closed (or skipped when empty) -> ONLY drink:cup_N on registered glasses!
            // Note: Passive GA_SkillEffect_SelectGlassTwice / _Fam stay active on ASC during SelectGlassPlayer,
            // so we check !hasTargetedSkillGlass (NOT handles.ActiveSkillSelectGlassClass == null)!
            bool isSelectGlassPlayerPhase =
                snap.InMatch &&
                !snap.PlayerBusted &&
                !snap.FemmeBusted &&
                !hasTargetedSkillGlass &&
                IsPlayerGlassPhase(handles);

            if (isSelectGlassPlayerPhase)
            {
                if (snap.UiFocus?.ActorSelectionEnabled != true) return null;
                HashSet<int>? regCups = handles.RegisteredCupSlots is { Count: > 0 }
                    ? new HashSet<int>(handles.RegisteredCupSlots)
                    : null;

                var opts = new List<LegalActionOption>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (snap.SolverTopK != null)
                {
                    foreach (SolverAdviceItem adv in snap.SolverTopK)
                    {
                        if (!adv.ActionId.StartsWith("drink:cup_", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!int.TryParse(adv.ActionId.Substring("drink:cup_".Length), out int slot)) continue;
                        if (regCups != null && !regCups.Contains(slot)) continue;
                        if (snap.CupPosteriors.Any(c => c.SlotIndex == slot && c.Consumed)) continue;
                        if (seen.Add(adv.ActionId))
                        {
                            opts.Add(new LegalActionOption(adv.ActionId, adv.LabelZh, adv.WinProb, adv.ImmediateBustProb, adv.ReasonZh));
                        }
                    }
                }
                bool wantStrongCup = snap.PlayerRedirectGainToOpponent ||
                                     snap.IsReverseGlassSelect ||
                                     snap.EndingPlan?.Objective == TacticalObjective.LoseHeavyBust;
                IEnumerable<CupPosterior> fallbackCups = snap.CupPosteriors
                    .Where(c => !c.Consumed && (regCups == null || regCups.Contains(c.SlotIndex)));
                fallbackCups = wantStrongCup
                    ? fallbackCups.OrderByDescending(c => c.ExpectedEffectiveProof)
                    : fallbackCups.OrderBy(c => c.BustProbIfSelfDrinks).ThenBy(c => c.ExpectedEffectiveProof);
                foreach (var cup in fallbackCups)
                {
                    string aid = $"drink:cup_{cup.SlotIndex}";
                    if (seen.Add(aid))
                    {
                        opts.Add(new LegalActionOption(aid, $"喝{FormatCupPos(cup.SlotIndex, snap.SlotLabels)}", null, cup.BustProbIfSelfDrinks));
                    }
                }
                if (opts.Count == 0) return null;
                return new NativeDecisionContext(
                    DecisionKey: $"GLASS|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.PlayerDrunk}|{snap.CupPosteriors.Count(c => !c.Consumed)}",
                    PromptZh: $"选杯饮酒环节(第{snap.Round}轮第{snap.Turn}回合)",
                    LegalActions: opts,
                    DefaultActionId: opts[0].ActionId);
            }

            // 5c. Legacy fallback (unit tests / synthetic snapshots without ASC state ability metadata)
            if (handles.ActiveMainGameStateClass == null &&
                handles.ActiveMainGameStatePhase == 0 &&
                handles.HandCardsWidgetPtr == 0 &&
                snap.InMatch &&
                snap.Phase == "trick_and_drink" &&
                snap.CurrentActor == "player" &&
                !snap.PlayerBusted &&
                !snap.FemmeBusted &&
                snap.UiFocus?.ActorSelectionEnabled == true)
            {
                var opts = new List<LegalActionOption>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (snap.SolverTopK != null)
                {
                    foreach (SolverAdviceItem adv in snap.SolverTopK)
                    {
                        if (seen.Add(adv.ActionId))
                        {
                            opts.Add(new LegalActionOption(adv.ActionId, adv.LabelZh, adv.WinProb, adv.ImmediateBustProb, adv.ReasonZh));
                        }
                    }
                }
                foreach (var cup in snap.CupPosteriors.Where(c => !c.Consumed))
                {
                    string aid = $"drink:cup_{cup.SlotIndex}";
                    if (seen.Add(aid))
                    {
                        opts.Add(new LegalActionOption(aid, $"喝{FormatCupPos(cup.SlotIndex, snap.SlotLabels)}", null, cup.BustProbIfSelfDrinks));
                    }
                }
                if (opts.Count == 0) return null;
                return new NativeDecisionContext(
                    DecisionKey: $"TABLE|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.PlayerDrunk}|{snap.PlayerTricks.Count}|{snap.CupPosteriors.Count(c => !c.Consumed)}",
                    PromptZh: $"牌桌决策(第{snap.Round}轮第{snap.Turn}回合)",
                    LegalActions: opts,
                    DefaultActionId: opts[0].ActionId);
            }

            // 6. 3D Bar Exploration zero-walking spot selection (no active popup, no event scene)
            if (snap.Phase == "bar_exploration" &&
                snap.Exploration is { ActiveSoulChoice: null } exp &&
                handles.SearchModeSubsystemPtr != 0 &&
                !handles.IsSearchEventScene &&
                handles.CurrentInteractingObjectPtr == 0 &&
                snap.UiFocus?.DialogueVisible != true)
            {
                var opts = new List<LegalActionOption>();
                var seenSpots = new HashSet<int>();
                HashSet<int>? activeSet = handles.ActiveSearchSpotIds != null && handles.ActiveSearchSpotIds.Count > 0
                    ? new HashSet<int>(handles.ActiveSearchSpotIds)
                    : null;

                void TryAddSpot(int spotId, string labelZh, string? reasonZh = null)
                {
                    if (spotId <= 0 || spotId > 255 || !seenSpots.Add(spotId)) return;
                    if (activeSet != null && !activeSet.Contains(spotId)) return;
                    opts.Add(new LegalActionOption($"search:spot_{spotId}", labelZh, ReasonZh: reasonZh));
                }

                // Priority 1: EndingRoutePlanner explicit PrioritySpotId (e.g. BackRoomDoor Spot 2, DoorToBar Spot 15, Paintings 32/19/31)
                if (snap.EndingPlan is { IsActive: true, PrioritySpotId: > 0 } plan)
                {
                    int ps = plan.PrioritySpotId.Value;
                    TryAddSpot(ps, $"直达目标点「{GameCatalog.FormatInteractSpotNameZh(ps)}」", plan.NextActionZh);
                }

                // Priority 2: Ranked radar targets (free Black Rabbits first, then affordable souls when search count > 0)
                if (exp.RadarTargets != null)
                {
                    foreach (SearchRadarTarget t in exp.RadarTargets)
                    {
                        bool isRabbit = string.Equals(t.TargetKind, "rabbit", StringComparison.OrdinalIgnoreCase);
                        if (!isRabbit && exp.RemainingSearchCount <= 0) continue;
                        if (!isRabbit && snap.PlayerCoins >= 0 && t.EffectiveCoinCost > snap.PlayerCoins) continue;
                        TryAddSpot(t.SpotId, $"直达「{t.SpotLabelZh}→{t.SoulNameZh}」", t.RecommendReasonZh);
                        if (opts.Count >= 5) break;
                    }
                }

                if (opts.Count > 0)
                {
                    return new NativeDecisionContext(
                        DecisionKey: $"SEARCH|{snap.Round}|{exp.RemainingSearchCount}|{snap.PlayerCoins}|{string.Join(",", opts.Select(o => o.ActionId))}",
                        PromptZh: $"3D 酒吧探索直调(剩{exp.RemainingSearchCount}/{exp.MaxSearchCount}次)",
                        LegalActions: opts,
                        DefaultActionId: opts[0].ActionId);
                }
            }

            return null;
        }

        internal static void ParseTrickAction(string actionId, out string ruleId, out int? skillItemId, out int? targetCupSlot)
        {
            ruleId = string.Empty;
            skillItemId = null;
            targetCupSlot = null;
            if (!actionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase)) return;

            string body = actionId.Substring("trick:".Length);
            int atIdx = body.IndexOf('@');
            if (atIdx >= 0)
            {
                string targetPart = body.Substring(atIdx + 1);
                if (targetPart.StartsWith("cup_", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(targetPart.Substring(4), out int slot))
                {
                    targetCupSlot = slot;
                }
                body = body.Substring(0, atIdx);
            }

            int hashIdx = body.IndexOf('#');
            if (hashIdx >= 0)
            {
                ruleId = body.Substring(0, hashIdx);
                string inst = body.Substring(hashIdx + 1);
                // InstanceId format: sk_<handIdx>_<skillItemId>
                string[] parts = inst.Split('_');
                if (parts.Length >= 3 && int.TryParse(parts[2], out int sid))
                {
                    skillItemId = sid;
                }
            }
            else
            {
                ruleId = body;
            }
        }

        internal static bool IsNonInteractiveMainGameState(string? cls)
        {
            if (string.IsNullOrWhiteSpace(cls)) return false;
            return cls.Contains("ShuffleDrinksOnBoard", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("SelectGlassBartender", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("1stCheers", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Cheer", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("SelectedGlassBoth", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Bust", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("DrawCard", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("ReduceAlcohol", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Ending", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("GameOver", StringComparison.OrdinalIgnoreCase) ||
                   cls.StartsWith("GA_MainGameState_Start", StringComparison.OrdinalIgnoreCase);
        }

        private static NativeDecisionContext? BuildDiscardDecisionContext(LiveSnapshot snap, NativeActionHandles handles)
        {
            if (!handles.HandCardsDiscardMode || handles.HandCardWidgets == null || handles.HandCardWidgets.Count == 0)
            {
                return null;
            }

            IReadOnlyList<HandCardWidgetHandle> widgets = handles.HandCardWidgets;
            int required = handles.DiscardRequiredCount > 0
                ? Math.Min(handles.DiscardRequiredCount, widgets.Count)
                : Math.Min(Math.Max(0, snap.PlayerHandOverflowCount), widgets.Count);
            if (required <= 0)
            {
                return null;
            }

            // Build 1-to-1 TrickCardInstance list aligned by EXACT DataAssetPtr pointer identity with live WB_MainGame_SkillCard widgets
            // (fallback to RuleId matching only for synthetic unit-test snapshots whose DataAssetPtr == 0).
            var usedSnapIndices = new HashSet<int>();
            var alignedCards = new List<TrickCardInstance>(widgets.Count);
            for (int i = 0; i < widgets.Count; i++)
            {
                HandCardWidgetHandle w = widgets[i];
                TrickCardInstance? matched = null;
                if (w.DataAssetPtr != 0)
                {
                    for (int s = 0; s < snap.PlayerTricks.Count; s++)
                    {
                        if (usedSnapIndices.Contains(s)) continue;
                        TrickCardInstance t = snap.PlayerTricks[s];
                        if (t.DataAssetPtr != 0 && t.DataAssetPtr == w.DataAssetPtr)
                        {
                            usedSnapIndices.Add(s);
                            matched = t;
                            break;
                        }
                    }
                }
                if (matched == null)
                {
                    for (int s = 0; s < snap.PlayerTricks.Count; s++)
                    {
                        if (usedSnapIndices.Contains(s)) continue;
                        TrickCardInstance t = snap.PlayerTricks[s];
                        if (w.DataAssetPtr != 0 && t.DataAssetPtr != 0 && t.DataAssetPtr != w.DataAssetPtr) continue;
                        if (w.IsFaceDown != t.IsFaceDown) continue;
                        if (!w.IsFaceDown && !string.Equals(w.RuleId, t.RuleId, StringComparison.OrdinalIgnoreCase)) continue;
                        usedSnapIndices.Add(s);
                        matched = t;
                        break;
                    }
                }

                if (matched == null)
                {
                    if (w.IsFaceDown)
                    {
                        matched = new TrickCardInstance($"dw_{i}_facedown", "facedown_hidden", "背面酒诡卡(障眼洗牌)", IsFaceDown: true, DataAssetPtr: w.DataAssetPtr);
                    }
                    else
                    {
                        TrickDefinition? def = w.SkillItemId > 0 ? GameCatalog.FindTrick(w.SkillItemId) : GameCatalog.FindTrick(w.RuleId ?? string.Empty);
                        bool isPassive = def?.IsPassiveStatus == true;
                        int lv = def != null && def.PassiveFixedLevel > 0 ? def.PassiveFixedLevel : 1;
                        string rid = def?.RuleId ?? w.RuleId ?? $"skill_{w.SkillItemId}";
                        string nameZh = def != null ? $"{def.NameZh} {GameCatalog.FormatLevelLabel(lv)}" : rid;
                        matched = new TrickCardInstance($"dw_{i}_{w.SkillItemId}", rid, nameZh, Level: lv, UnlockedLevel: lv, IsPassive: isPassive, DataAssetPtr: w.DataAssetPtr);
                    }
                }
                alignedCards.Add(matched);
            }

            var discardState = new TableState(
                RoundIndex: snap.Round,
                TurnIndex: snap.Turn,
                CupOrderEpoch: snap.CupOrderEpoch,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Player,
                Player: new SeatState(
                    Seat.Player,
                    snap.PlayerDrunk,
                    snap.PlayerCap,
                    snap.PlayerCoins,
                    alignedCards,
                    GlassesDrunkThisMatch: snap.PlayerGlassesDrunkThisMatch,
                    DemonsLiverReduction: snap.PlayerLiverReduction,
                    BadBuzzAddition: snap.PlayerBadBuzzAddition),
                Femme: new SeatState(Seat.Femme, snap.FemmeDrunk, snap.FemmeCap, -1),
                ActiveRule: snap.ActiveRule,
                RemainingPool: snap.RemainingPool,
                Cups: Array.Empty<CupSlot>(),
                ComboRules: snap.ComboRules,
                OverkillMargin: snap.OverkillMargin,
                TrickTaxCoinCost: snap.TrickTaxCoinCost,
                RequiredAlcoholAddition: snap.RequiredAlcoholAddition,
                RequiredAlcoholMultiplier: snap.RequiredAlcoholMultiplier,
                SoulRequiredAlcoholOffset: snap.SoulRequiredAlcoholOffset,
                PukeyKissUsedThisRound: snap.SolverTable?.PukeyKissUsedThisRound == true,
                PlayerHandLimit: snap.PlayerHandLimit > 0 ? snap.PlayerHandLimit : Math.Max(1, widgets.Count - required),
                PlayerBaseHandLimit: snap.PlayerBaseHandLimit,
                PlayerSoulHandLimitBonus: snap.PlayerSoulHandLimitBonus,
                DiscardRewardCoinsPerCard: snap.DiscardRewardCoinsPerCard);

            DiscardPlan plan = ExpectiminimaxSolver.EvaluateDiscardPlan(discardState, required, snap.EndingPlan);

            // Resolve exact target widget indices with anti-oscillation for equivalent duplicate cards:
            // if a duplicate copy of the same (RuleId, IsFaceDown, Level) is already selected in DiscardSelector,
            // keep it selected instead of deselecting it to pick a twin copy.
            var needBySig = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (DiscardCardCandidate c in plan.RankedDiscardFirst)
            {
                if (!c.RecommendDiscard) continue;
                TrickCardInstance card = alignedCards[c.HandIndex];
                string sig = $"{card.RuleId}|{(card.IsFaceDown ? 1 : 0)}|{card.EffectiveUnlockedLevel}|{(card.IsPassive ? 1 : 0)}";
                needBySig[sig] = needBySig.TryGetValue(sig, out int cnt) ? cnt + 1 : 1;
            }

            var targetIndices = new HashSet<int>();
            // Pass A: keep already-selected cards whose signature is needed
            for (int i = 0; i < widgets.Count && targetIndices.Count < required; i++)
            {
                if (!widgets[i].IsSelectedForDiscard) continue;
                TrickCardInstance card = alignedCards[i];
                string sig = $"{card.RuleId}|{(card.IsFaceDown ? 1 : 0)}|{card.EffectiveUnlockedLevel}|{(card.IsPassive ? 1 : 0)}";
                if (needBySig.TryGetValue(sig, out int rem) && rem > 0)
                {
                    targetIndices.Add(i);
                    needBySig[sig] = rem - 1;
                }
            }

            // Pass B: fill remaining target slots from lowest KeepValue unselected cards matching needed signatures
            foreach (DiscardCardCandidate c in plan.RankedDiscardFirst)
            {
                if (targetIndices.Count >= required) break;
                if (targetIndices.Contains(c.HandIndex)) continue;
                TrickCardInstance card = alignedCards[c.HandIndex];
                string sig = $"{card.RuleId}|{(card.IsFaceDown ? 1 : 0)}|{card.EffectiveUnlockedLevel}|{(card.IsPassive ? 1 : 0)}";
                if (needBySig.TryGetValue(sig, out int rem) && rem > 0)
                {
                    targetIndices.Add(c.HandIndex);
                    needBySig[sig] = rem - 1;
                }
            }

            // Safety fallback if any slots still unfilled
            foreach (DiscardCardCandidate c in plan.RankedDiscardFirst)
            {
                if (targetIndices.Count >= required) break;
                targetIndices.Add(c.HandIndex);
            }

            int selectedCount = 0;
            ulong selectedMask = 0;
            int wrongSelectedIdx = -1;
            for (int i = 0; i < widgets.Count; i++)
            {
                if (widgets[i].IsSelectedForDiscard)
                {
                    selectedCount++;
                    if (i < 63) selectedMask |= 1UL << i;
                    if (!targetIndices.Contains(i) && wrongSelectedIdx < 0)
                    {
                        wrongSelectedIdx = i;
                    }
                }
            }

            int nextSelectIdx = -1;
            foreach (DiscardCardCandidate c in plan.RankedDiscardFirst)
            {
                if (targetIndices.Contains(c.HandIndex) && !widgets[c.HandIndex].IsSelectedForDiscard)
                {
                    nextSelectIdx = c.HandIndex;
                    break;
                }
            }

            bool canTriggerConfirm = handles.HandCardsWidgetPtr != 0 || handles.DuelButtonCompPtr != 0;
            bool readyToConfirm =
                wrongSelectedIdx < 0 &&
                nextSelectIdx < 0 &&
                selectedCount == required &&
                handles.DiscardCanConfirm &&
                canTriggerConfirm;

            var opts = new List<LegalActionOption>(widgets.Count + 1);
            string defaultActionId;
            if (wrongSelectedIdx >= 0)
            {
                string nm = alignedCards[wrongSelectedIdx].DisplayNameZh;
                defaultActionId = $"discard:toggle_{wrongSelectedIdx}";
                opts.Add(new LegalActionOption(defaultActionId, $"#{wrongSelectedIdx + 1}/{widgets.Count}「{nm}」", ReasonZh: "改选保留价值更低的冗余/负面卡"));
            }
            else if (readyToConfirm)
            {
                defaultActionId = "discard:confirm";
                opts.Add(new LegalActionOption(defaultActionId, $"确认弃牌({selectedCount}/{required})", ReasonZh: plan.SummaryZh));
            }
            else if (nextSelectIdx >= 0)
            {
                DiscardCardCandidate? cand = plan.RankedDiscardFirst.FirstOrDefault(x => x.HandIndex == nextSelectIdx);
                string nm = alignedCards[nextSelectIdx].DisplayNameZh;
                defaultActionId = $"discard:toggle_{nextSelectIdx}";
                opts.Add(new LegalActionOption(defaultActionId, $"#{nextSelectIdx + 1}/{widgets.Count}「{nm}」({selectedCount + 1}/{required})", ReasonZh: cand?.ReasonZh ?? plan.SummaryZh));
            }
            else
            {
                return null;
            }

            foreach (DiscardCardCandidate c in plan.RankedDiscardFirst)
            {
                string aid = $"discard:toggle_{c.HandIndex}";
                if (opts.Any(o => string.Equals(o.ActionId, aid, StringComparison.OrdinalIgnoreCase))) continue;
                bool isSel = widgets[c.HandIndex].IsSelectedForDiscard;
                opts.Add(new LegalActionOption(aid, $"{(isSel ? "取消勾选" : "勾选弃置")} #{c.HandIndex + 1}/{widgets.Count}「{c.DisplayNameZh}」", ReasonZh: c.ReasonZh));
            }
            if (handles.DiscardCanConfirm && canTriggerConfirm &&
                opts.All(o => !string.Equals(o.ActionId, "discard:confirm", StringComparison.OrdinalIgnoreCase)))
            {
                opts.Add(new LegalActionOption("discard:confirm", $"确认弃牌({selectedCount}/{required})", ReasonZh: plan.SummaryZh));
            }

            return new NativeDecisionContext(
                DecisionKey: $"DISCARD|{snap.Round}|{snap.Turn}|{required}|{selectedMask:X}|{handles.HandCardsWidgetPtr:X}",
                PromptZh: $"手牌超限弃牌({widgets.Count}/{plan.HandLimit}，已选{selectedCount}/{required})",
                LegalActions: opts,
                DefaultActionId: defaultActionId);
        }

        private static bool IsPlayerGlassPhase(NativeActionHandles handles) =>
            handles.ActiveMainGameStatePhase == 2 ||
            handles.ActiveMainGameStateClass?.Contains("SelectGlassPlayer", StringComparison.OrdinalIgnoreCase) == true;

        private static bool IsInteractiveMainGameState(NativeActionHandles handles)
        {
            if (handles.HandCardsDiscardMode ||
                handles.HandCardsWidgetPtr != 0 ||
                handles.DuelButtonCompPtr != 0 ||
                ResolveTargetedSkillRuleId(handles.ActiveSkillSelectGlassClass) != null ||
                handles.ActiveMainGameStatePhase is 1 or 2)
            {
                return true;
            }
            string? cls = handles.ActiveMainGameStateClass;
            if (string.IsNullOrWhiteSpace(cls)) return false;
            return cls.Contains("SelectTrickCard", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("SelectGlassPlayer", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("PlayDrinkToBoard", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("SuggestChangeRules", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("CoinFlip", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Maps ONLY the 4 verified WaitSelectForSkill targeted glass abilities to their solver RuleId.
        /// Explicitly returns null for GA_SkillEffect_SelectGlassTwice (Double-Fist),
        /// GA_SkillEffect_SelectGlassTwice_Fam (Bell of Confusion), GA_SkillEffect_SkipSelectGlass,
        /// and GA_Fam_SelectGlass so they NEVER bypass SelectGlassPlayer solver routing.
        /// </summary>
        internal static string? ResolveTargetedSkillRuleId(string? activeSkillClass)
        {
            if (string.IsNullOrWhiteSpace(activeSkillClass)) return null;
            if (activeSkillClass.Contains("SelectGlass_CheckGlass", StringComparison.OrdinalIgnoreCase)) return "check";
            if (activeSkillClass.Contains("SelectGlass_MultiplyAlcohol", StringComparison.OrdinalIgnoreCase)) return "demons_blessing";
            if (activeSkillClass.Contains("SelectGlass_RemoveGlass", StringComparison.OrdinalIgnoreCase)) return "breakthrough";
            if (activeSkillClass.Contains("SelectGlass_ChangeDrink", StringComparison.OrdinalIgnoreCase)) return "heaven_or_hell";
            return null;
        }

        internal static int? PickSkillTargetGlassSlot(LiveSnapshot snap, NativeActionHandles handles, string? resolvedRuleId = null)
        {
            if (handles.CupSlotActorPtrs == null || handles.CupSlotActorPtrs.Count == 0) return null;
            string? ruleId = resolvedRuleId ?? ResolveTargetedSkillRuleId(handles.ActiveSkillSelectGlassClass);
            if (string.IsNullOrEmpty(ruleId)) return null;

            HashSet<int>? reg = handles.RegisteredCupSlots is { Count: > 0 }
                ? new HashSet<int>(handles.RegisteredCupSlots)
                : null;
            var candidates = snap.CupPosteriors
                .Where(c => !c.Consumed && handles.CupSlotActorPtrs.ContainsKey(c.SlotIndex) && (reg == null || reg.Contains(c.SlotIndex)))
                .ToList();
            if (candidates.Count == 0)
            {
                if (reg != null)
                {
                    foreach (int slot in reg)
                    {
                        if (handles.CupSlotActorPtrs.ContainsKey(slot)) return slot;
                    }
                }
                return null;
            }

            var candidateSlots = candidates.Select(c => c.SlotIndex).ToList();
            var candidateSlotSet = new HashSet<int>(candidateSlots);

            // 1. Solver-First: if live SolverTopK already has a targeted action for this exact ruleId on a legal slot, honor it.
            if (snap.SolverTopK != null)
            {
                foreach (SolverAdviceItem adv in snap.SolverTopK)
                {
                    if (!adv.ActionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase)) continue;
                    ParseTrickAction(adv.ActionId, out string advRule, out _, out int? advSlot);
                    if (advSlot.HasValue &&
                        string.Equals(advRule, ruleId, StringComparison.OrdinalIgnoreCase) &&
                        candidateSlotSet.Contains(advSlot.Value))
                    {
                        return advSlot.Value;
                    }
                }
            }

            // 2. Full Expectiminimax Evaluation for the active skill (works even after the card was already removed from hand!):
            // Correctly handles Check (Unknown > Deduced), Demon's Blessing (Water self-heal vs Femme poison trap),
            // Breakthrough (smash Water to trap Femme vs smash lethal cup), Heaven or Hell (never overwrite needed Water or poison trap),
            // and all active EndingPlan objectives (WinOverkill / LoseHeavyBust / WinWithPukeyKiss).
            if (snap.RemainingPool != null && snap.RemainingPool.Count > 0)
            {
                var cups = new List<CupSlot>(snap.CupPosteriors.Count);
                foreach (CupPosterior cp in snap.CupPosteriors)
                {
                    int cupMult = snap.CupMultipliers != null && snap.CupMultipliers.TryGetValue(cp.SlotIndex, out int m)
                        ? Math.Max(1, m)
                        : 1;
                    CupSlot slot = new(
                        SlotIndex: cp.SlotIndex,
                        Consumed: cp.Consumed,
                        PublicKnownBaseProof: cp.Consumed ? cp.KnownBaseProof : null,
                        CupProofOffset: 0,
                        PrivateKnowledge: null,
                        CupProofMultiplier: cupMult);
                    if (!cp.Consumed && cp.KnowledgeSource == CupKnowledgeSource.Revealed && cp.KnownBaseProof.HasValue)
                    {
                        slot = slot.WithPrivateKnowledge(Seat.Player, cp.KnownBaseProof.Value, snap.CupOrderEpoch);
                    }
                    cups.Add(slot);
                }

                var evalState = snap.SolverTable ?? new TableState(
                    RoundIndex: snap.Round,
                    TurnIndex: snap.Turn,
                    CupOrderEpoch: snap.CupOrderEpoch,
                    Phase: TurnPhase.TrickAndDrink,
                    CurrentActor: Seat.Player,
                    Player: new SeatState(
                        Seat.Player,
                        snap.PlayerDrunk,
                        snap.PlayerCap,
                        snap.PlayerCoins,
                        snap.PlayerTricks,
                        DrinkDeltaModifier: snap.PlayerBadBuzzAddition - snap.PlayerLiverReduction,
                        RedirectGainToOpponentThisTurn: snap.PlayerRedirectGainToOpponent,
                        HalvePositiveGainThisTurn: snap.PlayerHalvePositiveGain,
                        DemonsLiverReduction: snap.PlayerLiverReduction,
                        BadBuzzAddition: snap.PlayerBadBuzzAddition),
                    Femme: new SeatState(Seat.Femme, snap.FemmeDrunk, snap.FemmeCap, -1),
                    ActiveRule: snap.ActiveRule,
                    RemainingPool: snap.RemainingPool,
                    Cups: cups,
                    ComboRules: snap.ComboRules,
                    PlayerActedThisTray: snap.PlayerActedThisTray,
                    FemmeActedThisTray: snap.FemmeActedThisTray,
                    IsReverseGlassSelect: snap.IsReverseGlassSelect,
                    PendingOpponentForcedDrinks: snap.PendingOpponentForcedDrinks,
                    OverkillMargin: snap.OverkillMargin,
                    PlayerHandLimit: snap.PlayerHandLimit);

                SolveBudget budget = snap.EndingPlan is { IsActive: true } ep
                    ? SkillTargetSolveBudget with { Objective = ep.Objective, ActiveEndingPlan = ep }
                    : SkillTargetSolveBudget;
                ActionEvaluation? best = SkillTargetSolver.PickBestTargetCupForActiveSkill(
                    evalState,
                    ruleId,
                    candidateSlots,
                    RuleConfig.NativeAutopilot,
                    budget);
                if (best?.Action.TargetCupIndex is int solvedSlot && candidateSlotSet.Contains(solvedSlot))
                {
                    return solvedSlot;
                }
            }

            // 3. Minimal fallback only when RemainingPool is absent (synthetic snapshots without pool):
            if (string.Equals(ruleId, "check", StringComparison.OrdinalIgnoreCase))
            {
                CupPosterior? unknown = candidates.FirstOrDefault(c => c.KnowledgeSource == CupKnowledgeSource.Unknown);
                if (unknown != null) return unknown.SlotIndex;
                CupPosterior? unopened = candidates.FirstOrDefault(c => c.KnowledgeSource != CupKnowledgeSource.Revealed);
                return (unopened ?? candidates[0]).SlotIndex;
            }
            if (string.Equals(ruleId, "breakthrough", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ruleId, "demons_blessing", StringComparison.OrdinalIgnoreCase))
            {
                return candidates
                    .OrderByDescending(c => c.BustProbIfSelfDrinks)
                    .ThenByDescending(c => c.ExpectedEffectiveProof)
                    .First().SlotIndex;
            }
            // heaven_or_hell without pool: prefer an Unknown or non-beneficial cup rather than blindly overwriting Water
            return candidates
                .OrderByDescending(c => c.KnowledgeSource == CupKnowledgeSource.Unknown ? 1 : 0)
                .ThenByDescending(c => c.ExpectedEffectiveProof)
                .First().SlotIndex;
        }

        internal static ulong ResolveHandCardWidgetClickPtr(
            IReadOnlyList<HandCardWidgetHandle>? widgets,
            string ruleId,
            int? skillItemId)
        {
            if (widgets == null || widgets.Count == 0) return 0;

            if (string.Equals(ruleId, "facedown_hidden", StringComparison.OrdinalIgnoreCase))
            {
                HandCardWidgetHandle? fd = widgets.FirstOrDefault(w => w.CanSelect && w.IsFaceDown && w.ClickTargetPtr != 0);
                if (fd != null) return fd.ClickTargetPtr;
            }

            if (skillItemId.HasValue && skillItemId.Value > 0)
            {
                HandCardWidgetHandle? byId = widgets.FirstOrDefault(w => w.CanSelect && !w.IsFaceDown && w.SkillItemId == skillItemId.Value && w.ClickTargetPtr != 0);
                if (byId != null) return byId.ClickTargetPtr;
            }

            if (!string.IsNullOrWhiteSpace(ruleId))
            {
                HandCardWidgetHandle? byRule = widgets.FirstOrDefault(w => w.CanSelect && !w.IsFaceDown && string.Equals(w.RuleId, ruleId, StringComparison.OrdinalIgnoreCase) && w.ClickTargetPtr != 0);
                if (byRule != null) return byRule.ClickTargetPtr;
            }

            return 0;
        }

        internal static ulong ResolveSkillCardActorPtr(
            IReadOnlyList<SkillCardActorHandle>? actors,
            string ruleId,
            int? skillItemId)
        {
            if (actors == null || actors.Count == 0) return 0;

            if (string.Equals(ruleId, "facedown_hidden", StringComparison.OrdinalIgnoreCase))
            {
                SkillCardActorHandle? fd = actors.FirstOrDefault(a => a.IsFaceDown && a.ActorPtr != 0);
                if (fd != null) return fd.ActorPtr;
            }

            if (skillItemId.HasValue && skillItemId.Value > 0)
            {
                SkillCardActorHandle? byId = actors.FirstOrDefault(a => !a.IsFaceDown && a.SkillItemId == skillItemId.Value && a.ActorPtr != 0);
                if (byId != null) return byId.ActorPtr;
            }

            if (!string.IsNullOrWhiteSpace(ruleId))
            {
                SkillCardActorHandle? byRule = actors.FirstOrDefault(a => !a.IsFaceDown && string.Equals(a.RuleId, ruleId, StringComparison.OrdinalIgnoreCase) && a.ActorPtr != 0);
                if (byRule != null) return byRule.ActorPtr;
            }

            return 0;
        }

        private static string FormatCupPos(int slotIndex, IReadOnlyDictionary<int, string>? slotLabels)
        {
            if (slotLabels != null && slotLabels.TryGetValue(slotIndex, out string? name) && !string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
            return slotIndex switch { 0 => "左杯", 1 => "中杯", 2 => "右杯", _ => $"第{slotIndex + 1}杯" };
        }

        private static string ResolveActionLabel(NativeDecisionContext ctx, string actionId)
        {
            return ctx.LegalActions.FirstOrDefault(a => string.Equals(a.ActionId, actionId, StringComparison.OrdinalIgnoreCase))?.LabelZh ?? actionId;
        }

        private static string BuildProgressSignature(LiveSnapshot snap)
        {
            string uf = snap.UiFocus == null
                ? "no_uf"
                : $"{snap.UiFocus.SelectedCupSlot?.ToString() ?? "_"}:{snap.UiFocus.ActiveSubWidgetClass ?? snap.UiFocus.ActiveWidgetClass ?? "_"}:{snap.UiFocus.HandChoiceSide ?? "_"}:{snap.UiFocus.FocusedChoiceIndex?.ToString() ?? "_"}:{(snap.UiFocus.DialogueVisible ? 1 : 0)}:{(snap.UiFocus.DialogueWaitingForNext ? 1 : 0)}:{snap.UiFocus.DialogueRequestId}";
            NativeActionHandles? h = snap.NativeHandles;
            ulong discardSelMask = 0;
            if (h?.HandCardWidgets != null)
            {
                for (int i = 0; i < h.HandCardWidgets.Count && i < 63; i++)
                {
                    if (h.HandCardWidgets[i].IsSelectedForDiscard) discardSelMask |= 1UL << i;
                }
            }
            string gs = h == null
                ? "no_gs"
                : $"{h.ActiveMainGameStateClass ?? "_"}:{h.ActiveMainGameStatePhase}:{h.ActiveSkillSelectGlassClass ?? "_"}:{(h.HandCardsWidgetPtr != 0 ? 1 : 0)}:{(h.HandCardsDiscardMode ? 1 : 0)}:{h.DiscardSelectedCount}/{h.DiscardRequiredCount}:{(h.DiscardCanConfirm ? 1 : 0)}:{discardSelMask:X}:{(h.DuelButtonCompPtr != 0 ? 1 : 0)}:{h.RegisteredCupSlots?.Count ?? -1}";
            return $"{snap.Phase}|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.PlayerDrunk}|{snap.PlayerCoins}|{snap.PlayerTricks.Count}|{snap.CupPosteriors.Count(c => !c.Consumed)}|{snap.Exploration?.RemainingSearchCount ?? -1}|{snap.Exploration?.ActiveSoulChoice?.SoulKey ?? ""}|{uf}|{gs}";
        }

        private SupervisorTickOutput BuildTickOutput(AutopilotStatusId prevStatus, bool highPriority, string? executedSummary = null)
        {
            return new SupervisorTickOutput(
                Status: _status,
                DetailZh: _detailZh,
                StatusChanged: _status != prevStatus,
                HighPriorityAlert: highPriority,
                ExecutedKeySummary: executedSummary);
        }

        private RescueCommandResult FailRescue(string action, string reasonZh, int maxSteps)
        {
            return new RescueCommandResult(false, action, _activeRescueToken, _status.ToProtocolId(),
                reasonZh, _rescueStepsUsed, maxSteps, false, false);
        }

        private void ClearPendingDecision()
        {
            _pendingDecision = null;
            _approvedDecisionKey = null;
            _approvedActionId = null;
        }

        private void ClearVisualRescue()
        {
            _activeRescueToken = null;
            _rescueStalledSig = string.Empty;
            _rescueStepsUsed = 0;
        }

        private void ResetStallTracker()
        {
            _activeActionKey = string.Empty;
            _activeActionProgressSig = string.Empty;
            _activeActionSinceUtc = DateTime.MinValue;
            _l1RetryCount = 0;
        }
    }
}

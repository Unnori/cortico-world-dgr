using System;
using System.Collections.Generic;
using System.Linq;

namespace Dgr.Ue5Probe.Actuator
{
    public sealed record LegalActionOption(
        string ActionId,
        string LabelZh,
        double? WinProb = null,
        double? BustProb = null,
        string? ReasonZh = null
    );

    public sealed record PendingDecisionRequest(
        string TurnToken,
        string DecisionKey,
        string Phase,
        int Round,
        int Turn,
        int CupOrderEpoch,
        string PromptZh,
        IReadOnlyList<LegalActionOption> LegalActions,
        string? FallbackActionId,
        bool WaitForever,
        int TimeoutMs,
        DateTime CreatedUtc
    );

    public sealed record DecisionAck(
        string TurnToken,
        string ActionId,
        bool Ok,
        string DetailZh
    );

    public sealed record VisualRescueTrigger(
        string RescueToken,
        string ReasonCode,
        string DiagnosticZh,
        int StepsUsed,
        int MaxSteps,
        string Phase,
        int Round,
        int Turn
    );

    public sealed record RescueCommandResult(
        bool Ok,
        string Action,
        string? RescueToken,
        string Status,
        string DetailZh,
        int StepsUsed,
        int MaxSteps,
        bool ShouldCaptureScreenshot,
        bool ShowGrid
    );

    public sealed record SupervisorTickOutput(
        AutopilotStatusId Status,
        string DetailZh,
        bool StatusChanged,
        bool HighPriorityAlert,
        PendingDecisionRequest? NewDecisionRequest = null,
        VisualRescueTrigger? NewVisualRescue = null,
        string? ExecutedKeySummary = null
    );

    /// <summary>
    /// Phase 2 M2 discrete actuator supervisor implementing:
    /// - Dual-track execution: pet_play (honoring wait_forever default or solver_fallback) &amp; solver_autopilot
    /// - Strictly verified v1.0.0 W/A/S/D + Enter + Tab discrete navigation (zero arrow keys, zero DLL injection)
    /// - All 6 safety guardrails
    /// - L0 (Normal) -&gt; L1 (Local Retry, 1200ms x2) -&gt; L2 (Visual Rescue, up to maxRescueSteps) -&gt; L3 (Graceful Degrade) -&gt; L4 (Circuit Breaker)
    /// </summary>
    public sealed class DiscreteActuatorSupervisor : IAutopilotSupervisor
    {
        private const int L1StallTimeoutMs = 1200;
        private const int L1MaxRetries = 2;
        private const int MinKeyIntervalMs = 95;
        private const int RescueSettleMs = 450;

        private readonly IInputDriver _driver;
        private readonly Func<DateTime> _utcNow;

        private AutopilotRuntimeConfig _config = new();
        private AutopilotStatusId _status = AutopilotStatusId.Idle;
        private string _detailZh = "观战参谋模式";
        private bool _humanTakeoverPaused;
        private string? _humanTakeoverReasonZh;

        private int _tokenSeq;
        private int _rescueSeq;
        private DateTime _lastKeySentUtc = DateTime.MinValue;

        // Pending decision for pet_play
        private PendingDecisionRequest? _pendingDecision;
        private string? _approvedDecisionKey;
        private string? _approvedActionId;

        // L0/L1 stall tracking
        private string _activeActionKey = string.Empty;
        private string _activeActionProgressSig = string.Empty;
        private DateTime _activeActionSinceUtc = DateTime.MinValue;
        private int _l1RetryCount;

        // L2 Visual Rescue tracking
        private string? _activeRescueToken;
        private string _rescueStalledSig = string.Empty;
        private int _rescueStepsUsed;
        private DateTime _lastRescueActionUtc = DateTime.MinValue;

        public DiscreteActuatorSupervisor(IInputDriver driver, Func<DateTime>? utcNow = null)
        {
            _driver = driver;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public AutopilotRuntimeConfig Config => _config;
        public AutopilotStatusId Status => _status;
        public string DetailZh => _detailZh;
        public string? ActiveRescueToken => _activeRescueToken;
        public PendingDecisionRequest? PendingDecision => _pendingDecision;
        public int RescueStepsUsed => _rescueStepsUsed;
        public bool IsHumanTakeoverPaused => _humanTakeoverPaused;

        public void UpdateConfig(AutopilotRuntimeConfig nextConfig)
        {
            bool wasPaused = _config.AutopilotPaused;
            bool wasAutopilot = _config.IsAutopilotMode && _config.AllowAutopilotInput;
            _config = nextConfig;

            bool nowAutopilot = _config.IsAutopilotMode && _config.AllowAutopilotInput;
            if (!nowAutopilot || _config.AutopilotPaused)
            {
                _driver.ReleaseAllHeldKeys();
                ClearPendingDecision();
                if (!nowAutopilot)
                {
                    ClearVisualRescue();
                }
            }

            // Explicit unpause via config clears human takeover pause and degraded/stopped circuit breaker
            if (wasPaused && !_config.AutopilotPaused)
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                if (_status is AutopilotStatusId.PausedHuman or AutopilotStatusId.Stopped or AutopilotStatusId.Degraded)
                {
                    _status = AutopilotStatusId.Idle;
                    _detailZh = "托管已恢复，等待下一次安全巡检";
                    ResetStallTracker();
                }
            }
            else if (!wasAutopilot && nowAutopilot && !_config.AutopilotPaused)
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                if (_status is AutopilotStatusId.Degraded or AutopilotStatusId.Stopped)
                {
                    _status = AutopilotStatusId.Idle;
                }
                ResetStallTracker();
            }
        }

        public void NotifyHumanTakeover(string reasonZh)
        {
            if (!_config.IsAutopilotMode || !_config.AllowAutopilotInput) return;
            _driver.ReleaseAllHeldKeys();
            _humanTakeoverPaused = true;
            _humanTakeoverReasonZh = reasonZh;
            _status = AutopilotStatusId.PausedHuman;
            _detailZh = $"{reasonZh}，已瞬间松键并挂起托管（按 {_config.EmergencyStopHotkey} 可恢复）";
            ResetStallTracker();
        }

        public AutopilotStatusId ToggleEmergencyStop()
        {
            _driver.ReleaseAllHeldKeys();
            _lastKeySentUtc = DateTime.MinValue;
            if (_humanTakeoverPaused || _status == AutopilotStatusId.Stopped || _status == AutopilotStatusId.Degraded)
            {
                _humanTakeoverPaused = false;
                _humanTakeoverReasonZh = null;
                ClearVisualRescue();
                ResetStallTracker();
                _status = _config.IsAutopilotMode && _config.AllowAutopilotInput ? AutopilotStatusId.Running : AutopilotStatusId.Idle;
                _detailZh = $"热键 {_config.EmergencyStopHotkey} 已恢复托管";
            }
            else
            {
                _humanTakeoverPaused = true;
                _humanTakeoverReasonZh = $"热键 {_config.EmergencyStopHotkey} 一键急停";
                ClearVisualRescue();
                ResetStallTracker();
                _status = AutopilotStatusId.PausedHuman;
                _detailZh = $"热键 {_config.EmergencyStopHotkey} 已急停托管并释放所有按键";
            }
            return _status;
        }

        /// <summary>L3 Graceful Degrade (e.g. text-only model without vision or repeated capture failure).</summary>
        public void DegradeToAdvisor(string reasonZh)
        {
            _driver.ReleaseAllHeldKeys();
            ClearVisualRescue();
            ClearPendingDecision();
            ResetStallTracker();
            _status = AutopilotStatusId.Degraded;
            _detailZh = $"L3 降级为参谋观战：{reasonZh}";
        }

        /// <summary>L4 Circuit Breaker: release all held keys and lock stopped until manual resume.</summary>
        public void TripCircuitBreaker(string reasonZh)
        {
            _driver.ReleaseAllHeldKeys();
            ClearVisualRescue();
            ClearPendingDecision();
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

            if (match.ActionId is "rule:accept" or "rule:reroll" && BuildDecisionContext(currentSnap)?.DecisionKey != _pendingDecision.DecisionKey)
            {
                return new DecisionAck(turnToken, match.ActionId, false, "梵诡提议已变化，请重新选择");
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
            return new DecisionAck(turnToken, match.ActionId, true, $"已收到桌宠拍板「{match.LabelZh}」，准备零注入执行");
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

            // 1. Read-only capture: NEVER requires hardware input lock!
            if (normAction == "capture")
            {
                return new RescueCommandResult(
                    Ok: true,
                    Action: "capture",
                    RescueToken: _activeRescueToken,
                    Status: _status.ToProtocolId(),
                    DetailZh: "已允许只读截取游戏窗口画面",
                    StepsUsed: _rescueStepsUsed,
                    MaxSteps: maxSteps,
                    ShouldCaptureScreenshot: true,
                    ShowGrid: showGrid);
            }

            // 2. Safe human handoff: always allowed, trips L4 safely
            if (normAction == "give_up_to_human")
            {
                string msg = string.IsNullOrWhiteSpace(reasonZh) ? "模型主动请求真人接管" : reasonZh;
                TripCircuitBreaker(msg);
                return new RescueCommandResult(
                    Ok: true,
                    Action: "give_up_to_human",
                    RescueToken: null,
                    Status: _status.ToProtocolId(),
                    DetailZh: _detailZh,
                    StepsUsed: _rescueStepsUsed,
                    MaxSteps: maxSteps,
                    ShouldCaptureScreenshot: false,
                    ShowGrid: false);
            }

            // 3. Hardware input primitives require Guardrail #1 (AllowAutopilotInput)
            GuardrailCheckResult auth = AutopilotGuardrails.CheckHardwareAuth(_config, requireAutopilotMode: false);
            if (!auth.Allowed)
            {
                return FailRescue(normAction, auth.ReasonZh, maxSteps);
            }

            // Guardrail #2: Foreground game window PID lock
            GuardrailCheckResult fg = AutopilotGuardrails.CheckForegroundPidLock(gamePid, _driver, out IntPtr gameHwnd);
            if (!fg.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                return FailRescue(normAction, fg.ReasonZh, maxSteps);
            }

            // Guardrail #3: Human takeover / config pause check
            GuardrailCheckResult pause = AutopilotGuardrails.CheckPauseState(_humanTakeoverPaused, _humanTakeoverReasonZh, _config);
            if (!pause.Allowed)
            {
                return FailRescue(normAction, pause.ReasonZh, maxSteps);
            }

            // Rescue token validation when in active L2 rescue
            if (_status == AutopilotStatusId.VisualRescue &&
                !string.IsNullOrEmpty(_activeRescueToken) &&
                !string.IsNullOrEmpty(rescueToken) &&
                !string.Equals(_activeRescueToken, rescueToken, StringComparison.Ordinal))
            {
                return FailRescue(normAction, "视觉救场令牌已失效，请重新截屏确认当前画面", maxSteps);
            }

            // Step budget guard
            if (_rescueStepsUsed >= maxSteps)
            {
                TripCircuitBreaker($"视觉救场步数达到上限({maxSteps}步)仍未脱困");
                return FailRescue(normAction, _detailZh, maxSteps);
            }

            // Parse key if press_key / hold_move
            ActuatorKey parsedKey = default;
            if (normAction is "press_key" or "hold_move")
            {
                if (!ActuatorKeyParser.TryParse(keyName, out parsedKey))
                {
                    return FailRescue(normAction, $"不支持的救场按键 '{keyName}'（仅允许 W/A/S/D/Enter/Space/Tab/E/Q/Escape）", maxSteps);
                }
                if (normAction == "hold_move" && parsedKey is not (ActuatorKey.W or ActuatorKey.A or ActuatorKey.S or ActuatorKey.D))
                {
                    return FailRescue(normAction, "hold_move 仅允许 W/A/S/D 移动键", maxSteps);
                }
            }

            // Guardrail #5: HARD BLOCK on SettingConfirmDialog even during L2 Visual Rescue!
            GuardrailCheckResult redline = AutopilotGuardrails.CheckIrreversibleRedlines(
                snap,
                _config,
                rescueAction: normAction,
                rescueKey: normAction is "press_key" or "hold_move" ? parsedKey : null);
            if (!redline.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                if (redline.SuggestedStatus == AutopilotStatusId.Stopped)
                {
                    TripCircuitBreaker(redline.ReasonZh);
                }
                return FailRescue(normAction, redline.ReasonZh, maxSteps);
            }

            // Execute primitive via zero-injection IInputDriver
            bool executed;
            string actionDesc;
            switch (normAction)
            {
                case "press_key":
                    executed = _driver.TapKey(parsedKey, holdMs: 60);
                    actionDesc = $"已点按 {parsedKey.ToProtocolId().ToUpperInvariant()}";
                    break;
                case "hold_move":
                    int ms = Math.Clamp(durationMs ?? 350, 100, 1200);
                    executed = _driver.HoldKey(parsedKey, ms);
                    actionDesc = $"已按住 {parsedKey.ToProtocolId().ToUpperInvariant()} {ms}ms";
                    break;
                case "turn_view":
                    double yaw = Math.Clamp(deltaYaw ?? 0.0, -90.0, 90.0);
                    double pitch = Math.Clamp(deltaPitch ?? 0.0, -45.0, 45.0);
                    // Conservative 5 px/deg mouse delta; M3 will add live ControlRotation calibration
                    int dx = (int)Math.Round(yaw * 5.0);
                    int dy = (int)Math.Round(-pitch * 5.0);
                    executed = _driver.MoveMouseRelative(dx, dy);
                    actionDesc = $"已微调视角(yaw={yaw:+#0.#;-#0.#;0}°, pitch={pitch:+#0.#;-#0.#;0}°)";
                    break;
                case "click_norm":
                    if (!nx.HasValue || !ny.HasValue)
                    {
                        return FailRescue(normAction, "click_norm 缺少归一化坐标 nx / ny", maxSteps);
                    }
                    double cnx = Math.Clamp(nx.Value, 0.02, 0.98);
                    double cny = Math.Clamp(ny.Value, 0.02, 0.98);
                    executed = _driver.ClickClientNormalized(gameHwnd, cnx, cny);
                    actionDesc = $"已点击游戏客户区({cnx:0.00}, {cny:0.00})";
                    break;
                default:
                    return FailRescue(normAction, $"未知的救场动作 '{normAction}'", maxSteps);
            }

            if (!executed)
            {
                _driver.ReleaseAllHeldKeys();
                return FailRescue(normAction, $"执行救场动作 {normAction} 失败或被急停中断", maxSteps);
            }

            _rescueStepsUsed++;
            _lastRescueActionUtc = _utcNow();
            _lastKeySentUtc = _lastRescueActionUtc;
            return new RescueCommandResult(
                Ok: true,
                Action: normAction,
                RescueToken: _activeRescueToken,
                Status: _status.ToProtocolId(),
                DetailZh: $"{actionDesc}（救场步数 {_rescueStepsUsed}/{maxSteps}）",
                StepsUsed: _rescueStepsUsed,
                MaxSteps: maxSteps,
                ShouldCaptureScreenshot: true,
                ShowGrid: showGrid);
        }

        /// <summary>
        /// Main supervisor tick called on every probe snapshot (~250ms).
        /// </summary>
        public SupervisorTickOutput Tick(LiveSnapshot snap, int gamePid)
        {
            AutopilotStatusId prevStatus = _status;
            DateTime now = _utcNow();

            // Degraded / Stopped stay locked until user resumes via F8 or config update
            if (_status is AutopilotStatusId.Degraded or AutopilotStatusId.Stopped)
            {
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #1: Hardware Dual-Lock & mode check
            GuardrailCheckResult auth = AutopilotGuardrails.CheckHardwareAuth(_config, requireAutopilotMode: true);
            if (!auth.Allowed)
            {
                _status = AutopilotStatusId.Idle;
                _detailZh = auth.ReasonZh;
                ClearPendingDecision();
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #3: Pause / Human Takeover
            GuardrailCheckResult pause = AutopilotGuardrails.CheckPauseState(_humanTakeoverPaused, _humanTakeoverReasonZh, _config);
            if (!pause.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                _status = AutopilotStatusId.PausedHuman;
                _detailZh = pause.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: prevStatus != AutopilotStatusId.PausedHuman);
            }

            // Guardrail #5a/b: Safety modals checked BEFORE foreground so we catch danger modals immediately
            GuardrailCheckResult modalGuard = AutopilotGuardrails.CheckIrreversibleRedlines(snap, _config);
            if (!modalGuard.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                if (modalGuard.SuggestedStatus == AutopilotStatusId.Stopped)
                {
                    TripCircuitBreaker(modalGuard.ReasonZh);
                    return BuildTickOutput(prevStatus, highPriority: true);
                }
                if (modalGuard.ReasonCode == "game_menu_open")
                {
                    return HandleStallOrEscalate(prevStatus, snap, now, "game_menu_open", modalGuard.ReasonZh);
                }
                _status = modalGuard.SuggestedStatus ?? AutopilotStatusId.PausedHuman;
                _detailZh = modalGuard.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            // Guardrail #2: Foreground PID lock
            GuardrailCheckResult fg = AutopilotGuardrails.CheckForegroundPidLock(gamePid, _driver, out _);
            if (!fg.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                _status = AutopilotStatusId.PausedFocus;
                _detailZh = fg.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Active L2 Visual Rescue state: check if screen recovered back to normal L0!
            if (_status == AutopilotStatusId.VisualRescue)
            {
                string curSig = BuildProgressSignature(snap);
                bool settled = (now - _lastRescueActionUtc).TotalMilliseconds >= RescueSettleMs;
                if (settled && !string.IsNullOrEmpty(_rescueStalledSig) && curSig != _rescueStalledSig)
                {
                    ClearVisualRescue();
                    ResetStallTracker();
                    _status = AutopilotStatusId.Running;
                    _detailZh = "视觉救场成功，画面状态已恢复推进，重回 L0 常规托管";
                    return BuildTickOutput(prevStatus, highPriority: true);
                }
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #4: Animation lock & UINav cooldown
            GuardrailCheckResult ready = AutopilotGuardrails.CheckReadinessAndToken(snap);
            if (!ready.Allowed)
            {
                _status = AutopilotStatusId.Running;
                _detailZh = ready.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Case A: Actionable decision state FIRST (ChoiceList / BottleRack / FemmeRule / SoulChoice / TrickAndDrink)
            DecisionContext? ctx = BuildDecisionContext(snap);
            if (ctx == null)
            {
                // Case B: Non-branching dialogue waiting for Next -> advance automatically when no choice/rack/table action is active
                if (snap.UiFocus is { DialogueVisible: true, DialogueWaitingForNext: true, ChoiceCount: 0, HandChoiceSide: null })
                {
                    _status = AutopilotStatusId.Running;
                    string diagKey = $"DLG|{snap.UiFocus.DialogueRequestId}";
                    return ExecuteKeyWithStallGuard(prevStatus, snap, now, diagKey, ActuatorKey.Enter, "推进对白(Enter)");
                }

                // No actionable discrete input needed on this tick (e.g. Femme's turn, pour animation, settling)
                ClearPendingDecision();
                ResetStallTracker();
                _status = AutopilotStatusId.Running;
                _detailZh = snap.CurrentActor == "femme" ? "等待梵·醺儿行动" : $"监听状态({snap.SceneLabel})";
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Clear stale pending decision if the board moved on (e.g., player clicked manually)
            if (_pendingDecision != null && _pendingDecision.DecisionKey != ctx.DecisionKey)
            {
                ClearPendingDecision();
            }
            if (_approvedDecisionKey != null && _approvedDecisionKey != ctx.DecisionKey)
            {
                _approvedDecisionKey = null;
                _approvedActionId = null;
            }

            // Dual-track action selection: solver_autopilot vs pet_play
            string? targetActionId;
            if (_config.IsSolverAutopilotMode)
            {
                targetActionId = ctx.DefaultActionId;
            }
            else
            {
                // pet_play mode: require explicit pet approval unless solver_fallback expires
                if (_approvedDecisionKey == ctx.DecisionKey && !string.IsNullOrEmpty(_approvedActionId))
                {
                    targetActionId = _approvedActionId;
                }
                else
                {
                    if (_pendingDecision == null)
                    {
                        string token = $"dgr_{snap.Round}_{snap.Turn}_{snap.CupOrderEpoch}_{++_tokenSeq}";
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
                            ? "桌宠直玩：已下发决策请求，纯等桌宠拍板（不代打）"
                            : $"桌宠直玩：已下发决策请求，等待拍板（{_config.PetDecisionTimeoutMs / 1000}s 超时兜底）";
                        return new SupervisorTickOutput(
                            _status,
                            _detailZh,
                            StatusChanged: _status != prevStatus,
                            HighPriorityAlert: false,
                            NewDecisionRequest: _pendingDecision);
                    }

                    // Waiting on existing pending decision
                    if (_config.IsWaitForeverPolicy)
                    {
                        _status = AutopilotStatusId.Running;
                        _detailZh = "桌宠直玩：正在等待桌宠调用 dgr_act 拍板（不限时，不代打）";
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }

                    double waitedMs = (now - _pendingDecision.CreatedUtc).TotalMilliseconds;
                    if (waitedMs < Math.Max(3000, _config.PetDecisionTimeoutMs))
                    {
                        _status = AutopilotStatusId.Running;
                        return BuildTickOutput(prevStatus, highPriority: false);
                    }

                    // solver_fallback triggered after timeout
                    targetActionId = _pendingDecision.FallbackActionId;
                    _approvedDecisionKey = ctx.DecisionKey;
                    _approvedActionId = targetActionId;
                    _pendingDecision = null;
                }
            }

            if (string.IsNullOrEmpty(targetActionId))
            {
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            // Guardrail #5c: Check ending redlines on the chosen action right before sending any key
            GuardrailCheckResult actionRedline = AutopilotGuardrails.CheckIrreversibleRedlines(snap, _config, proposedActionId: targetActionId);
            if (!actionRedline.Allowed)
            {
                _driver.ReleaseAllHeldKeys();
                _status = actionRedline.SuggestedStatus ?? AutopilotStatusId.PausedHuman;
                _detailZh = actionRedline.ReasonZh;
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            // Translate high-level actionId to next verified W/A/S/D + Enter + Tab discrete step
            return ExecuteDiscreteActionStep(prevStatus, snap, now, ctx, targetActionId);
        }

        private SupervisorTickOutput ExecuteDiscreteActionStep(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            DecisionContext ctx,
            string actionId)
        {
            ActuatorKey? nextKey;
            string stepDesc;

            if (actionId.StartsWith("choice:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actionId.Substring("choice:".Length), out int targetIdx))
            {
                int? focusedIdx = snap.UiFocus?.FocusedChoiceIndex;
                if (focusedIdx == targetIdx)
                {
                    nextKey = ActuatorKey.Enter;
                    stepDesc = $"确认选项#{targetIdx + 1}(Enter)";
                }
                else if (focusedIdx.HasValue)
                {
                    nextKey = focusedIdx.Value > targetIdx ? ActuatorKey.W : ActuatorKey.S;
                    stepDesc = $"切换选项焦点({focusedIdx.Value}->{targetIdx}, {nextKey.Value.ToProtocolId().ToUpperInvariant()})";
                }
                else
                {
                    nextKey = ActuatorKey.S;
                    stepDesc = "对齐选项列表焦点(S)";
                }
            }
            else if (actionId is "rack:confirm" or "rack:reroll" or "rule:accept" or "rule:reroll")
            {
                // Live-verified on WB_Choise_C: NavButtonLeft = "更改"/Reroll, NavButtonRight = "就是它了"/Confirm
                string wantSide = actionId is "rack:confirm" or "rule:accept" ? "right" : "left";
                string? curSide = snap.UiFocus?.HandChoiceSide;
                if (string.Equals(curSide, wantSide, StringComparison.OrdinalIgnoreCase))
                {
                    nextKey = ActuatorKey.Enter;
                    stepDesc = $"确认「{ResolveActionLabel(ctx, actionId)}」(Enter)";
                }
                else
                {
                    nextKey = wantSide == "left" ? ActuatorKey.A : ActuatorKey.D;
                    stepDesc = $"切换二选一焦点至{(wantSide == "right" ? "右(确认)" : "左(更改)")}({nextKey.Value.ToProtocolId().ToUpperInvariant()})";
                }
            }
            else if (actionId is "soul:acquire" or "soul:skip")
            {
                if (actionId == "soul:skip" && snap.UiFocus?.AllowReturnInput == true && snap.UiFocus.FocusedChoiceIndex == null)
                {
                    nextKey = ActuatorKey.Tab;
                    stepDesc = "放弃/关闭灵魂弹窗(Tab)";
                }
                else if (snap.UiFocus?.ChoiceCount >= 2)
                {
                    int wantChoice = actionId == "soul:acquire" ? 0 : 1;
                    int? fi = snap.UiFocus.FocusedChoiceIndex;
                    if (fi == wantChoice)
                    {
                        nextKey = ActuatorKey.Enter;
                        stepDesc = $"确认灵魂选择「{ResolveActionLabel(ctx, actionId)}」(Enter)";
                    }
                    else
                    {
                        nextKey = (fi ?? 0) > wantChoice ? ActuatorKey.W : ActuatorKey.S;
                        stepDesc = $"切换灵魂弹窗选项({nextKey.Value.ToProtocolId().ToUpperInvariant()})";
                    }
                }
                else
                {
                    string wantSide = actionId == "soul:acquire" ? "left" : "right";
                    if (string.Equals(snap.UiFocus?.HandChoiceSide, wantSide, StringComparison.OrdinalIgnoreCase))
                    {
                        nextKey = ActuatorKey.Enter;
                        stepDesc = $"确认灵魂选择「{ResolveActionLabel(ctx, actionId)}」(Enter)";
                    }
                    else
                    {
                        nextKey = wantSide == "left" ? ActuatorKey.A : ActuatorKey.D;
                        stepDesc = $"切换灵魂弹窗焦点({nextKey.Value.ToProtocolId().ToUpperInvariant()})";
                    }
                }
            }
            else if (actionId.StartsWith("drink:cup_", StringComparison.OrdinalIgnoreCase) &&
                     int.TryParse(actionId.Substring("drink:cup_".Length), out int targetSlot))
            {
                if (snap.UiFocus != null && !snap.UiFocus.ActorSelectionEnabled)
                {
                    // Selection subsystem momentarily disabled (camera transition); track stall
                    return HandleStallOrEscalate(prevStatus, snap, now, "selection_disabled", "桌面选杯通道暂未开放(bSelectionEnabled=false)");
                }

                int? selSlot = snap.UiFocus?.SelectedCupSlot;
                if (selSlot == targetSlot)
                {
                    nextKey = ActuatorKey.Enter;
                    stepDesc = $"饮用{targetSlot}号杯(Enter)";
                }
                else if (selSlot.HasValue)
                {
                    nextKey = selSlot.Value > targetSlot ? ActuatorKey.A : ActuatorKey.D;
                    stepDesc = $"横移选杯焦点({selSlot.Value}->{targetSlot}, {nextKey.Value.ToProtocolId().ToUpperInvariant()})";
                }
                else
                {
                    // Focus may currently be on trick cards row -> press W (IA_Select_Up is ONLY W!)
                    nextKey = ActuatorKey.W;
                    stepDesc = "上移焦点至桌面酒杯行(W)";
                }
            }
            else if (actionId.StartsWith("trick:", StringComparison.OrdinalIgnoreCase))
            {
                // Trick card selection: if focus is still on cups, step down (S); if on card actor, confirm (Enter).
                // If multiple cards / uncertain focus causes a stall, L1->L2 Visual Rescue cleanly takes over!
                bool focusOnGlass = snap.UiFocus?.SelectedCupSlot != null ||
                                    (snap.UiFocus?.SelectedActorClass?.Contains("Glass", StringComparison.OrdinalIgnoreCase) == true);
                if (focusOnGlass)
                {
                    nextKey = ActuatorKey.S;
                    stepDesc = $"下移焦点至手牌行准备发动「{ResolveActionLabel(ctx, actionId)}」(S)";
                }
                else if (snap.UiFocus?.SelectedActorClass?.Contains("Skill", StringComparison.OrdinalIgnoreCase) == true ||
                         snap.UiFocus?.SelectedActorClass?.Contains("Card", StringComparison.OrdinalIgnoreCase) == true)
                {
                    nextKey = ActuatorKey.Enter;
                    stepDesc = $"尝试发动手牌「{ResolveActionLabel(ctx, actionId)}」(Enter)";
                }
                else
                {
                    nextKey = ActuatorKey.S;
                    stepDesc = $"定位酒诡手牌焦点(S)";
                }
            }
            else
            {
                return HandleStallOrEscalate(prevStatus, snap, now, "unsupported_action", $"无法映射动作 {actionId} 至离散按键");
            }

            return ExecuteKeyWithStallGuard(prevStatus, snap, now, $"{ctx.DecisionKey}|{actionId}", nextKey.Value, stepDesc);
        }

        private SupervisorTickOutput ExecuteKeyWithStallGuard(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            string actionKey,
            ActuatorKey key,
            string stepDesc)
        {
            string progressSig = BuildProgressSignature(snap);

            if (_activeActionKey != actionKey || _activeActionProgressSig != progressSig)
            {
                // Respect human-paced minimum interval between consecutive synthetic key presses
                if ((now - _lastKeySentUtc).TotalMilliseconds < MinKeyIntervalMs)
                {
                    _status = AutopilotStatusId.Running;
                    return BuildTickOutput(prevStatus, highPriority: false);
                }

                _activeActionKey = actionKey;
                _activeActionProgressSig = progressSig;
                _activeActionSinceUtc = now;
                _l1RetryCount = 0;

                bool ok = _driver.TapKey(key, holdMs: 55);
                _lastKeySentUtc = now;
                _status = AutopilotStatusId.Running;
                _detailZh = ok ? stepDesc : $"按键发送失败: {stepDesc}";
                return BuildTickOutput(prevStatus, highPriority: false, executedKeySummary: ok ? $"{key.ToProtocolId()}:{stepDesc}" : null);
            }

            // Same action and same progress signature: check L1 stall timeout (1200ms)
            double elapsedMs = (now - _activeActionSinceUtc).TotalMilliseconds;
            if (elapsedMs < L1StallTimeoutMs)
            {
                _status = AutopilotStatusId.Running;
                return BuildTickOutput(prevStatus, highPriority: false);
            }

            _l1RetryCount++;
            if (_l1RetryCount <= L1MaxRetries)
            {
                _activeActionSinceUtc = now;
                bool ok = _driver.TapKey(key, holdMs: 65);
                _lastKeySentUtc = now;
                _status = AutopilotStatusId.Running;
                _detailZh = $"L1 本地重试({_l1RetryCount}/{L1MaxRetries})：{stepDesc}";
                return BuildTickOutput(prevStatus, highPriority: false, executedKeySummary: ok ? $"retry#{_l1RetryCount}:{key.ToProtocolId()}" : null);
            }

            // L1 exhausted -> escalate to L2 Visual Rescue (or L3 Degrade if visual rescue disabled)
            return HandleStallOrEscalate(
                prevStatus,
                snap,
                now,
                "l1_stall_timeout",
                $"执行「{stepDesc}」连续重试 {L1MaxRetries} 次后画面焦点/状态仍未推进");
        }

        private SupervisorTickOutput HandleStallOrEscalate(
            AutopilotStatusId prevStatus,
            LiveSnapshot snap,
            DateTime now,
            string reasonCode,
            string diagnosticZh)
        {
            _driver.ReleaseAllHeldKeys();

            if (!_config.EnableVisualRescue)
            {
                DegradeToAdvisor($"{diagnosticZh}（视觉救场已关闭）");
                return BuildTickOutput(prevStatus, highPriority: true);
            }

            string token = $"rsc_{++_rescueSeq}_{snap.CupOrderEpoch}";
            _activeRescueToken = token;
            _rescueStalledSig = BuildProgressSignature(snap);
            _rescueStepsUsed = 0;
            _lastRescueActionUtc = now;
            _status = AutopilotStatusId.VisualRescue;
            _detailZh = $"L2 视觉救场已触发({reasonCode})：{diagnosticZh}";

            var trigger = new VisualRescueTrigger(
                RescueToken: token,
                ReasonCode: reasonCode,
                DiagnosticZh: diagnosticZh,
                StepsUsed: 0,
                MaxSteps: _config.SafeMaxRescueSteps,
                Phase: snap.Phase,
                Round: snap.Round,
                Turn: snap.Turn);

            return new SupervisorTickOutput(
                Status: _status,
                DetailZh: _detailZh,
                StatusChanged: _status != prevStatus,
                HighPriorityAlert: true,
                NewVisualRescue: trigger);
        }

        private sealed record DecisionContext(
            string DecisionKey,
            string PromptZh,
            IReadOnlyList<LegalActionOption> LegalActions,
            string? DefaultActionId
        );

        private DecisionContext? BuildDecisionContext(LiveSnapshot snap)
        {
            // 1. ChoiceListWidget (Dialogue / Ending branch choices, excluding SoulChoice which has dedicated solver ranking)
            if (snap.UiFocus is { ChoiceCount: > 0 } uf &&
                !(snap.Phase == "bar_exploration" && snap.Exploration?.ActiveSoulChoice != null))
            {
                var options = new List<LegalActionOption>(uf.ChoiceCount);
                for (int i = 0; i < uf.ChoiceCount; i++)
                {
                    string lbl = (uf.ChoiceTexts != null && i < uf.ChoiceTexts.Count) ? uf.ChoiceTexts[i] : $"选项{i + 1}";
                    options.Add(new LegalActionOption($"choice:{i}", lbl));
                }
                int preferredIdx = AutopilotGuardrails.PreferredChoiceIndex(snap.EndingPlan, options.Select(o => o.LabelZh).ToArray());
                string key = $"CHOICE|{snap.Round}|{snap.Turn}|{preferredIdx}|{uf.ChoiceCount}|{string.Join("/", options.Select(o => o.LabelZh))}";
                return new DecisionContext(key, $"分支选项待抉择({uf.ChoiceCount}项)", options, $"choice:{preferredIdx}");
            }

            // 2. Solver-backed phases: trick_and_drink / bottle_rack_setup / femme_rule_reveal / soul choice
            if (snap.SolverTopK == null || snap.SolverTopK.Count == 0)
            {
                return null;
            }
            if (snap.PlayerBusted || snap.FemmeBusted)
            {
                return null;
            }

            bool actionablePhase =
                (snap.InMatch && snap.Phase == "trick_and_drink" && snap.CurrentActor == "player" && snap.CupPosteriors.Count(c => !c.Consumed) >= 2) ||
                (snap.InMatch && snap.Phase == "bottle_rack_setup" && snap.RackPreview != null) ||
                (snap.InMatch && snap.Phase == "femme_rule_reveal" && snap.RuleSuggestion != null) ||
                (snap.Phase == "bar_exploration" && snap.Exploration?.ActiveSoulChoice != null);

            if (!actionablePhase)
            {
                return null;
            }

            var legal = new List<LegalActionOption>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SolverAdviceItem item in snap.SolverTopK)
            {
                string id = AutopilotGuardrails.CanonicalActionId(item.ActionId);
                if (snap.Phase == "femme_rule_reveal" && id is not ("rule:accept" or "rule:reroll")) continue;
                if (id == "rule:reroll" && !AutopilotGuardrails.CanRerollRule(snap)) continue;
                if (id == "soul:acquire" && snap.Exploration?.ActiveSoulChoice?.CanAcquire != true) continue;
                if (!seen.Add(id)) continue;
                legal.Add(new LegalActionOption(id, item.LabelZh, item.WinProb, item.ImmediateBustProb, item.ReasonZh));
            }
            if (snap.Phase == "femme_rule_reveal" && seen.Add("rule:accept"))
                legal.Add(new LegalActionOption("rule:accept", "接受当前梵诡"));
            if (legal.Count == 0) return null;
            // Ensure all unconsumed cups are selectable in trick_and_drink (in case pet wants a cup outside Top-3)
            if (snap.Phase == "trick_and_drink")
            {
                foreach (var cp in snap.CupPosteriors.Where(c => !c.Consumed))
                {
                    string aid = $"drink:cup_{cp.SlotIndex}";
                    if (!seen.Add(aid)) continue;
                    string lbl = snap.SlotLabels != null && snap.SlotLabels.TryGetValue(cp.SlotIndex, out string? nm)
                        ? $"喝{nm}"
                        : $"喝{cp.SlotIndex}号杯";
                    legal.Add(new LegalActionOption(aid, lbl, null, cp.BustProbIfSelfDrinks, "备选余杯"));
                }
            }

            // Pick first solver candidate that passes Guardrail #5 redlines as default
            string? bestSafeAction = legal
                .Select(a => a.ActionId)
                .FirstOrDefault(aid => AutopilotGuardrails.CheckIrreversibleRedlines(snap, _config, proposedActionId: aid).Allowed);

            string decisionKey = $"{snap.Phase}|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.CurrentActor}|{snap.PlayerDrunk}/{snap.PlayerCap}|{snap.PlayerCoins}|{legal[0].ActionId}|{snap.Exploration?.ActiveSoulChoice?.SoulKey ?? ""}";
            if (snap.RuleSuggestion is { } suggestion)
                decisionKey += $"|{AutopilotGuardrails.RuleOfferKey(suggestion)}";
            return new DecisionContext(decisionKey, $"轮到拍板({snap.Phase})", legal, bestSafeAction);
        }

        private static string ResolveActionLabel(DecisionContext ctx, string actionId)
        {
            return ctx.LegalActions.FirstOrDefault(a => string.Equals(a.ActionId, actionId, StringComparison.OrdinalIgnoreCase))?.LabelZh ?? actionId;
        }

        private static string BuildProgressSignature(LiveSnapshot snap)
        {
            string cupsSig = string.Join(",", snap.CupPosteriors.Select(c =>
                c.Consumed ? "X" : (c.KnownEffectiveProof?.ToString() ?? "?")));
            UiFocusTelemetry? uf = snap.UiFocus;
            string focusSig = uf == null
                ? "nofocus"
                : $"{uf.SelectedCupSlot?.ToString() ?? "_"}:{uf.SelectedActorName ?? "_"}:{uf.ActiveSubWidgetClass ?? uf.ActiveWidgetClass ?? "_"}:{uf.HandChoiceSide ?? "_"}:{uf.FocusedChoiceIndex?.ToString() ?? "_"}:{uf.DialogueRequestId}:{(uf.DialogueWaitingForNext ? 1 : 0)}";
            return $"{snap.Phase}|{snap.Round}|{snap.Turn}|{snap.CupOrderEpoch}|{snap.CurrentActor}|{snap.PlayerDrunk}/{snap.PlayerCap}|{snap.PlayerCoins}|{snap.PlayerTricks.Count}|{cupsSig}|{focusSig}";
        }

        private RescueCommandResult FailRescue(string action, string detailZh, int maxSteps) =>
            new(
                Ok: false,
                Action: action,
                RescueToken: _activeRescueToken,
                Status: _status.ToProtocolId(),
                DetailZh: detailZh,
                StepsUsed: _rescueStepsUsed,
                MaxSteps: maxSteps,
                ShouldCaptureScreenshot: false,
                ShowGrid: false);

        private SupervisorTickOutput BuildTickOutput(AutopilotStatusId prevStatus, bool highPriority, string? executedKeySummary = null) =>
            new(_status, _detailZh, StatusChanged: _status != prevStatus, HighPriorityAlert: highPriority, ExecutedKeySummary: executedKeySummary);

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

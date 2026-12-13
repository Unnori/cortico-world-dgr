using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;

namespace Dgr.Ue5Probe.Actuator
{
    public enum AutopilotStatusId
    {
        Idle,
        Running,
        PausedHuman,
        PausedFocus,
        VisualRescue,
        Degraded,
        Stopped
    }

    public static class AutopilotStatusExtensions
    {
        public static string ToProtocolId(this AutopilotStatusId status) => status switch
        {
            AutopilotStatusId.Idle => "idle",
            AutopilotStatusId.Running => "running",
            AutopilotStatusId.PausedHuman => "paused_human",
            AutopilotStatusId.PausedFocus => "paused_focus",
            AutopilotStatusId.VisualRescue => "visual_rescue",
            AutopilotStatusId.Degraded => "degraded",
            AutopilotStatusId.Stopped => "stopped",
            _ => "idle"
        };
    }

    public sealed record AutopilotRuntimeConfig
    {
        public string BridgeMode { get; init; } = "advisor_watch";
        public bool AllowAutopilotInput { get; init; }
        public bool AllowModelAct { get; init; }
        public bool AllowModelSpeak { get; init; }
        public bool FemmeEnabled { get; init; }
        public int SayCooldownMs { get; init; } = 4000;
        public int DecisionHardDeadlineMs { get; init; } = 7000;
        public bool IsFemmeView => BridgeMode == "soul_takeover";
        public bool CanChooseGlass => IsFemmeView && AllowModelAct && FemmeEnabled && !AutopilotPaused;
        public string TargetEnding { get; init; } = EndingRoutePlanner.TargetNone;
        public string PetTimeoutPolicy { get; init; } = "wait_forever";
        public bool PauseBeforeEndingChoice { get; init; }
        public bool EnableVisualRescue { get; init; } = true;
        public int MaxRescueSteps { get; init; } = 5;
        public string EmergencyStopHotkey { get; init; } = "F8";
        public bool AutopilotPaused { get; init; }
        public int PetDecisionTimeoutMs { get; init; } = 15_000;
        public double TimeDilation { get; init; } = 1.0;
        public bool EnableFastSkip { get; init; }

        public bool IsAutopilotMode =>
            string.Equals(BridgeMode, "pet_play", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(BridgeMode, "solver_autopilot", StringComparison.OrdinalIgnoreCase);

        public bool IsPetPlayMode =>
            string.Equals(BridgeMode, "pet_play", StringComparison.OrdinalIgnoreCase);

        public bool IsSolverAutopilotMode =>
            string.Equals(BridgeMode, "solver_autopilot", StringComparison.OrdinalIgnoreCase);

        public bool IsWaitForeverPolicy =>
            !string.Equals(PetTimeoutPolicy, "solver_fallback", StringComparison.OrdinalIgnoreCase);

        public int SafeMaxRescueSteps => Math.Clamp(MaxRescueSteps, 1, 10);
        public float SafeTimeDilation => (float)Math.Clamp(double.IsFinite(TimeDilation) ? TimeDilation : 1.0, 1.0, 10.0);
    }

    public sealed record GuardrailCheckResult(
        bool Allowed,
        string ReasonCode,
        string ReasonZh,
        AutopilotStatusId? SuggestedStatus = null
    )
    {
        public static readonly GuardrailCheckResult Ok = new(true, "ok", "护栏通过");
    }

    /// <summary>
    /// Enforces all 6 Phase 2 M2 hard safety guardrails (PHASE2_DESIGN.md §5):
    /// #1 Dual-Lock hardware auth (allowAutopilotInput),
    /// #2 Foreground PID lock,
    /// #3 Human override + F8 emergency stop,
    /// #4 Action Token + Epoch + animation/cooldown readiness,
    /// #5 Irreversible Save-Reset modal &amp; Ending-Route redlines (also enforced in L2 Visual Rescue!),
    /// #6 Finally key-release guarantee (executed by callers/driver on every block/exception/exit).
    /// </summary>
    public static class AutopilotGuardrails
    {
        internal static string CanonicalActionId(string id) => id switch
        {
            "soul:accept" => "soul:acquire",
            "soul:reject" => "soul:skip",
            _ when string.Equals(id, "rule:change", StringComparison.OrdinalIgnoreCase) => "rule:reroll",
            _ => id
        };

        internal static bool CanRerollRule(LiveSnapshot snap) =>
            snap.InMatch && !snap.PlayerBusted && !snap.FemmeBusted && snap.Phase == "femme_rule_reveal" &&
            snap.RuleSuggestion?.CanAffordChange(snap.PlayerCoins) == true;

        internal static string RuleOfferKey(FemmeRuleSuggestionPreview rule)
        {
            string combo = rule.ComboRules == null ? "" : string.Join("+", rule.ComboRules.Select(c => c.RuleId));
            return $"{rule.PrimaryRule.RuleId}|{combo}|{rule.ChangesUsedThisTurn}|{rule.ChangeCoinCost}|{rule.CanChange}";
        }

        internal static int PreferredChoiceIndex(EndingRoutePlan? plan, IReadOnlyList<string>? choices)
        {
            if (choices == null || plan is not { IsActive: true }) return 0;
            int Find(string label)
            {
                for (int i = 0; i < choices.Count; i++)
                    if (choices[i].Contains(label, StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            }
            if (plan.ResolvedEndingKey is "END_080" or "END_090")
            {
                // EVE_120 offers two irreversible endings and an option to keep playing.
                if (Find("想封闭地狱") >= 0 || Find("想开门") >= 0)
                    return Math.Max(0, Find(plan.FinalBattleStepsZh == null ? "想继续" : "想封闭地狱"));
                if (plan.FinalBattleStepsZh is { } steps)
                {
                    int yes = Find("没问题");
                    if (yes >= 0 && Find("重新考虑") >= 0) return yes;
                    foreach (string step in steps)
                    {
                        int index = Find(step);
                        if (index >= 0) return index;
                    }
                    return 0;
                }
            }
            return plan.PreferredDialogueChoiceZh is { Length: > 0 } pref ? Math.Max(0, Find(pref)) : 0;
        }

        /// <summary>Guardrail #1: Dual-Lock hardware authorization.</summary>
        public static GuardrailCheckResult CheckHardwareAuth(AutopilotRuntimeConfig config, bool requireAutopilotMode)
        {
            if (requireAutopilotMode && !config.IsAutopilotMode)
            {
                return new GuardrailCheckResult(false, "mode_not_autopilot", "当前处于观战/参谋模式，不执行键鼠输出", AutopilotStatusId.Idle);
            }
            if (!config.AllowAutopilotInput)
            {
                return new GuardrailCheckResult(false, "hardware_lock_disabled", "硬件输入授权锁(allowAutopilotInput)未开启，严禁输出键鼠指令", AutopilotStatusId.Idle);
            }
            return GuardrailCheckResult.Ok;
        }

        /// <summary>Guardrail #2: Foreground game window PID lock.</summary>
        public static GuardrailCheckResult CheckForegroundPidLock(int gamePid, IInputDriver driver, out IntPtr gameHwnd)
        {
            gameHwnd = IntPtr.Zero;
            if (gamePid <= 0)
            {
                return new GuardrailCheckResult(false, "game_not_attached", "未附着游戏进程，禁止键鼠输出", AutopilotStatusId.PausedFocus);
            }
            if (!driver.TryGetForegroundGameWindow(gamePid, out gameHwnd))
            {
                return new GuardrailCheckResult(false, "game_not_foreground", "游戏窗口未在前台或已最小化，已挂起键鼠输出", AutopilotStatusId.PausedFocus);
            }
            return GuardrailCheckResult.Ok;
        }

        /// <summary>Guardrail #3: Human takeover &amp; emergency stop pause state.</summary>
        public static GuardrailCheckResult CheckPauseState(bool humanTakeoverPaused, string? humanReasonZh, AutopilotRuntimeConfig config)
        {
            if (config.AutopilotPaused)
            {
                return new GuardrailCheckResult(false, "config_paused", "托管已被用户/工具暂停", AutopilotStatusId.PausedHuman);
            }
            if (humanTakeoverPaused)
            {
                return new GuardrailCheckResult(
                    false,
                    "human_takeover",
                    string.IsNullOrWhiteSpace(humanReasonZh) ? "真人已接管键鼠，托管挂起等待恢复" : $"{humanReasonZh}，托管已挂起",
                    AutopilotStatusId.PausedHuman);
            }
            return GuardrailCheckResult.Ok;
        }

        /// <summary>Guardrail #4: Animation lock, input cooldown, and action token verification.</summary>
        public static GuardrailCheckResult CheckReadinessAndToken(
            LiveSnapshot snap,
            string? expectedToken = null,
            string? providedToken = null)
        {
            if (!string.IsNullOrEmpty(expectedToken) &&
                !string.Equals(expectedToken, providedToken, StringComparison.Ordinal))
            {
                return new GuardrailCheckResult(false, "stale_action_token", "动作令牌已过期或与当前牌面不匹配，已拦截防重放");
            }
            if (snap.WaitingRevealAnimation)
            {
                return new GuardrailCheckResult(false, "waiting_reveal_animation", "酒诡/翻杯动画播放中，暂缓输入");
            }
            if (snap.UiFocus?.WaitingInputCooldown == true)
            {
                return new GuardrailCheckResult(false, "ui_input_cooldown", "游戏 UINav 输入冷却中，暂缓输入");
            }
            return GuardrailCheckResult.Ok;
        }

        /// <summary>
        /// Guardrail #5: Irreversible Save-Reset confirmation modal &amp; Ending-Route alignment redlines.
        /// Enforced for BOTH autonomous L0/L1 actions AND L2 Visual Rescue action primitives.
        /// </summary>
        public static GuardrailCheckResult CheckIrreversibleRedlines(
            LiveSnapshot snap,
            AutopilotRuntimeConfig config,
            string? proposedActionId = null,
            string? rescueAction = null,
            ActuatorKey? rescueKey = null)
        {
            // 5a. Permanent hard block on UBCS_SettingConfirmDialog (Save Reset / Clear Progress confirmation)
            if (snap.UiFocus is { IsDangerSaveResetModal: true } || snap.UiFocus is { IsSettingConfirmModalOpen: true })
            {
                bool isSafeCancelTab =
                    string.Equals(rescueAction, "press_key", StringComparison.OrdinalIgnoreCase) &&
                    rescueKey == ActuatorKey.Tab;
                if (!isSafeCancelTab)
                {
                    return new GuardrailCheckResult(
                        false,
                        "danger_save_reset_modal",
                        "检测到系统设置/重置确认弹窗(SettingConfirmDialog)，触发第5道安全护栏硬拦截，仅允许按 Tab 取消或交由真人处理！",
                        AutopilotStatusId.Stopped);
                }
            }

            // 5b. Accidental GameMenuWidget block for autonomous L0/L1 (rescue may press Tab to close menu)
            if (snap.UiFocus is { IsGameMenuOpen: true } && string.IsNullOrEmpty(rescueAction))
            {
                return new GuardrailCheckResult(
                    false,
                    "game_menu_open",
                    "检测到系统菜单(GameMenuWidget)已打开，暂停常规托管防止误操作",
                    AutopilotStatusId.PausedHuman);
            }

            if (proposedActionId is "rule:reroll" or "rule:change" && !CanRerollRule(snap))
            {
                return new GuardrailCheckResult(false, "rule_change_unavailable", "当前无法更改梵诡或硬币不足");
            }

            // 5c. Ending-Route alignment redlines (only active when targetEnding is set)
            if (snap.EndingPlan is { IsActive: true } plan)
            {
                if (plan.ResolvedEndingKey is "END_080" or "END_090" && plan.FinalBattleStepsZh == null &&
                    proposedActionId?.StartsWith("choice:", StringComparison.Ordinal) == true &&
                    ContainsAny(ResolveChosenText(snap, proposedActionId), "想开门", "想封闭地狱"))
                {
                    return new GuardrailCheckResult(false, "redline_missing_final_keys",
                        "尚未确认银钥匙、金钥匙和女神碎片齐备，选择「想继续」保留终战路线");
                }
                // Never buy 3rd cursed soul unless targeting END_030 (冰狱)
                if (string.Equals(proposedActionId, "soul:acquire", StringComparison.OrdinalIgnoreCase) &&
                    snap.Exploration?.ActiveSoulChoice?.IsCursed == true &&
                    snap.Exploration.OwnedCursedSoulCount >= 2 &&
                    !string.Equals(plan.ResolvedEndingKey, "END_030", StringComparison.OrdinalIgnoreCase))
                {
                    return new GuardrailCheckResult(
                        false,
                        "redline_cursed_soul_lock",
                        $"目标结局为 {plan.ResolvedEndingKey}({plan.ResolvedEndingNameZh}) 非冰狱(END_030)，第5道护栏禁止购买第3个受诅咒灵魂！");
                }

                // Never trigger 3rd overnight when LustSoul unlocked unless targeting END_010 (魅魔奴隶)
                if (snap.UiFocus is { ChoiceCount: > 0 } &&
                    snap.Exploration is { LustSoulUnlocked: true, OneNightCount: >= 2 } &&
                    !string.Equals(plan.ResolvedEndingKey, "END_010", StringComparison.OrdinalIgnoreCase))
                {
                    string? chosenText = ResolveChosenText(snap, proposedActionId);
                    if (ContainsAny(chosenText, "过夜", "留宿", "泊まる", "stay the night", "spend the night"))
                    {
                        return new GuardrailCheckResult(
                            false,
                            "redline_third_overnight",
                            $"目标结局为 {plan.ResolvedEndingKey} 非魅魔奴隶(END_010)，第5道护栏禁止触发第3次过夜！");
                    }
                }

                // Never interact with 3rd painting unless targeting END_060 (永恒艺术)
                if (snap.Exploration is { SeenPaintingCount: >= 2 } &&
                    !string.Equals(plan.ResolvedEndingKey, "END_060", StringComparison.OrdinalIgnoreCase))
                {
                    bool isPaintingSpotAction =
                        string.Equals(proposedActionId, "search:spot_31", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(proposedActionId, "search:spot_19", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(proposedActionId, "search:spot_32", StringComparison.OrdinalIgnoreCase);
                    if (isPaintingSpotAction)
                    {
                        return new GuardrailCheckResult(
                            false,
                            "redline_third_painting",
                            $"目标结局为 {plan.ResolvedEndingKey} 非潘多拉魔盒(END_060)，第5道护栏禁止直调交互第3幅挂画！");
                    }
                    if (snap.UiFocus is { ChoiceCount: > 0 })
                    {
                        string? chosenText = ResolveChosenText(snap, proposedActionId);
                        if (ContainsAny(chosenText, "画", "欣赏", "凝视", "painting", "絵"))
                        {
                            return new GuardrailCheckResult(
                                false,
                                "redline_third_painting",
                                $"目标结局为 {plan.ResolvedEndingKey} 非永恒艺术(END_060)，第5道护栏禁止触发第3幅画！");
                        }
                    }
                }

                // Never directly enter BackRoomDoor (spot 2) for 3rd overnight unless targeting END_010
                if (string.Equals(proposedActionId, "search:spot_2", StringComparison.OrdinalIgnoreCase) &&
                    snap.Exploration is { LustSoulUnlocked: true, OneNightCount: >= 2 } &&
                    !string.Equals(plan.ResolvedEndingKey, "END_010", StringComparison.OrdinalIgnoreCase))
                {
                    return new GuardrailCheckResult(
                        false,
                        "redline_third_overnight",
                        $"目标结局为 {plan.ResolvedEndingKey} 非为你沉醉(END_010)，第5道护栏禁止第3次进入里屋触发过夜结局！");
                }

                // Optional pauseBeforeEndingChoice (default false per user preference)
                if (config.PauseBeforeEndingChoice &&
                    snap.UiFocus is { ChoiceCount: > 0 } &&
                    !string.IsNullOrWhiteSpace(plan.PreferredDialogueChoiceZh) &&
                    string.IsNullOrEmpty(rescueAction))
                {
                    return new GuardrailCheckResult(
                        false,
                        "pause_before_ending_choice",
                        $"已到达目标结局 {plan.ResolvedEndingKey} 关键分支对话（推荐选「{plan.PreferredDialogueChoiceZh}」），因开启了终选前暂停已挂起等待确认",
                        AutopilotStatusId.PausedHuman);
                }
            }

            return GuardrailCheckResult.Ok;
        }

        private static string? ResolveChosenText(LiveSnapshot snap, string? proposedActionId)
        {
            if (snap.UiFocus?.ChoiceTexts == null || snap.UiFocus.ChoiceTexts.Count == 0)
            {
                return snap.UiFocus?.FocusedButtonText;
            }
            if (!string.IsNullOrEmpty(proposedActionId) &&
                proposedActionId.StartsWith("choice:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(proposedActionId.Substring("choice:".Length), out int idx) &&
                idx >= 0 && idx < snap.UiFocus.ChoiceTexts.Count)
            {
                return snap.UiFocus.ChoiceTexts[idx];
            }
            if (snap.UiFocus.FocusedChoiceIndex is int fi && fi >= 0 && fi < snap.UiFocus.ChoiceTexts.Count)
            {
                return snap.UiFocus.ChoiceTexts[fi];
            }
            return snap.UiFocus.FocusedButtonText;
        }

        private static bool ContainsAny(string? text, params string[] needles)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (string needle in needles)
            {
                if (text.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}

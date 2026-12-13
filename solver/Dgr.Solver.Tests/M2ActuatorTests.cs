using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.Solver.Tests
{
    internal sealed class MockInputDriver : IInputDriver
    {
        public bool IsForeground { get; set; } = true;
        public IntPtr FakeHwnd { get; set; } = new(0x123456);
        public List<(string Op, string Detail)> Log { get; } = new();
        public int ReleaseCalls { get; private set; }
        public int HeldKeyCount { get; private set; }

        public bool TapKey(ActuatorKey key, int holdMs = 55)
        {
            Log.Add(("tap", key.ToProtocolId()));
            return true;
        }

        public bool HoldKey(ActuatorKey key, int durationMs)
        {
            Log.Add(("hold", $"{key.ToProtocolId()}:{durationMs}"));
            return true;
        }

        public bool MoveMouseRelative(int dx, int dy)
        {
            Log.Add(("mouse", $"{dx},{dy}"));
            return true;
        }

        public bool ClickClientNormalized(IntPtr hwnd, double nx, double ny)
        {
            Log.Add(("click", $"{nx:0.00},{ny:0.00}"));
            return true;
        }

        public void ReleaseAllHeldKeys()
        {
            ReleaseCalls++;
            HeldKeyCount = 0;
        }

        public bool TryGetForegroundGameWindow(int gamePid, out IntPtr hwnd)
        {
            if (IsForeground && gamePid > 0)
            {
                hwnd = FakeHwnd;
                return true;
            }
            hwnd = IntPtr.Zero;
            return false;
        }

        public bool TryFindGameWindow(int gamePid, out IntPtr hwnd)
        {
            hwnd = gamePid > 0 ? FakeHwnd : IntPtr.Zero;
            return gamePid > 0;
        }

        public void Dispose() => ReleaseAllHeldKeys();
    }

    internal static class M2ActuatorTests
    {
        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static LiveSnapshot MakeTableSnap(
            int turn = 2,
            int epoch = 1,
            string topActionId = "drink:cup_0",
            UiFocusTelemetry? focus = null,
            bool waitingAnim = false,
            EndingRoutePlan? plan = null,
            BarExplorationSnapshot? exploration = null,
            string phase = "trick_and_drink",
            BottleRackPreview? rack = null)
        {
            var cups = new[]
            {
                new CupPosterior(0, false, 1, 1, 1.0, 0.0, 0.0, new Dictionary<int, double> { [1] = 1.0 }, CupKnowledgeSource.Revealed),
                new CupPosterior(1, false, 5, 5, 5.0, 0.0, 0.0, new Dictionary<int, double> { [5] = 1.0 }, CupKnowledgeSource.Deduced),
                new CupPosterior(2, false, 5, 5, 5.0, 0.0, 0.0, new Dictionary<int, double> { [5] = 1.0 }, CupKnowledgeSource.Deduced),
            };
            return new LiveSnapshot(
                ProcessFound: true,
                InMatch: phase != "bar_exploration",
                SceneLabel: $"Lv.1 第1轮 第{turn}回合",
                GameLevel: 1,
                Round: 1,
                Turn: turn,
                CupOrderEpoch: epoch,
                Phase: phase,
                CurrentActor: "player",
                PlayerDrunk: 5,
                PlayerCap: 15,
                PlayerCoins: 100,
                PlayerBusted: false,
                FemmeDrunk: 4,
                FemmeCap: 12,
                FemmeBusted: false,
                FamRuleGauge: 0,
                ActiveRule: ActiveFemmeRule.None,
                ComboRules: Array.Empty<ActiveFemmeRule>(),
                PlayerTricks: Array.Empty<TrickCardInstance>(),
                RemainingPool: new[] { new BottleSpec("hellmouth", "地狱味美思", 1), new BottleSpec("hellquila", "地狱龙舌兰", 5) },
                CupPosteriors: phase == "trick_and_drink" ? cups : Array.Empty<CupPosterior>(),
                SolverSeat: "player",
                SolverBaselineWinProb: 0.72,
                SolverTopK: new[]
                {
                    new SolverAdviceItem(1, topActionId, "首选动作", 0.72, 0.0, 1.0, "safe", "测试推荐")
                },
                SlotLabels: new Dictionary<int, string> { [0] = "左杯", [1] = "中杯", [2] = "右杯" },
                WaitingRevealAnimation: waitingAnim,
                RackPreview: rack,
                Exploration: exploration,
                EndingPlan: plan,
                UiFocus: focus
            );
        }

        private static UiFocusTelemetry MakeFocus(
            bool actorSelEnabled = true,
            int? selectedCupSlot = 0,
            string? activeWidget = null,
            string? handChoiceSide = null,
            int? focusedChoiceIndex = null,
            int choiceCount = 0,
            IReadOnlyList<string>? choiceTexts = null,
            bool dialogueVisible = false,
            bool dialogueWaitingNext = false,
            int dialogueReqId = 0,
            bool waitingCooldown = false,
            bool dangerModal = false,
            bool gameMenu = false)
        {
            return new UiFocusTelemetry(
                ActorSelectionEnabled: actorSelEnabled,
                ActorInputMode: 0,
                SelectedCupSlot: selectedCupSlot,
                SelectedActorClass: selectedCupSlot.HasValue ? "BCS_Glass" : null,
                SelectedActorName: selectedCupSlot.HasValue ? $"Glass_{selectedCupSlot.Value}" : null,
                ActiveWidgetClass: activeWidget,
                ActiveSubWidgetClass: null,
                ActiveInputContext: "IMC_MainGame",
                AllowDirectionalInput: true,
                AllowSelectInput: true,
                AllowReturnInput: true,
                WaitingInputCooldown: waitingCooldown,
                FocusedButtonText: null,
                FocusedChoiceIndex: focusedChoiceIndex,
                ChoiceCount: choiceCount,
                ChoiceTexts: choiceTexts,
                HandChoiceSide: handChoiceSide,
                DialogueVisible: dialogueVisible,
                DialogueWaitingForNext: dialogueWaitingNext,
                DialogueRequestId: dialogueReqId,
                DialogueText: dialogueVisible ? "测试对白" : null,
                IsSettingConfirmModalOpen: dangerModal,
                IsGameMenuOpen: gameMenu,
                IsDangerSaveResetModal: dangerModal,
                IsDifficultySelectOpen: false
            );
        }

        public static void Test_M2_Guardrails_HardwareLock_ForegroundPid_HumanTakeover_And_F8Toggle()
        {
            DateTime now = new(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc);
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver, () => now);
            var snap = MakeTableSnap(focus: MakeFocus(selectedCupSlot: 0));

            // Guardrail #1: Hardware lock OFF -> Idle, zero keys sent
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = false });
            var out1 = sup.Tick(snap, gamePid: 1001);
            Assert(out1.Status == AutopilotStatusId.Idle, $"Expected Idle when lock off, got {out1.Status}");
            Assert(driver.Log.Count == 0, "Zero keys must be sent when hardware lock is off");

            // Guardrail #2: Hardware lock ON, but game window NOT foreground -> PausedFocus + ReleaseAllHeldKeys
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            driver.IsForeground = false;
            var out2 = sup.Tick(snap, gamePid: 1001);
            Assert(out2.Status == AutopilotStatusId.PausedFocus, $"Expected PausedFocus, got {out2.Status}");
            Assert(driver.Log.Count == 0 && driver.ReleaseCalls > 0, "Background window must block input and release keys");

            // Foreground restored -> executes Enter on cup 0
            driver.IsForeground = true;
            var out3 = sup.Tick(snap, gamePid: 1001);
            Assert(out3.Status == AutopilotStatusId.Running, $"Expected Running, got {out3.Status}");
            Assert(driver.Log.Count == 1 && driver.Log[0].Detail == "enter", "Expected Enter on aligned cup 0");

            // Guardrail #3: Physical mouse movement (>12px) triggers instant human takeover pause
            int relBefore = driver.ReleaseCalls;
            sup.NotifyHumanTakeover("检测到物理鼠标移动(>12px)");
            Assert(sup.Status == AutopilotStatusId.PausedHuman, "Human takeover must set PausedHuman");
            Assert(driver.ReleaseCalls > relBefore, "Human takeover must immediately release held keys");

            now = now.AddMilliseconds(500);
            var out4 = sup.Tick(snap, gamePid: 1001);
            Assert(out4.Status == AutopilotStatusId.PausedHuman && driver.Log.Count == 1, "Must remain paused after human takeover");

            // F8 Emergency Stop toggles back to Running, then toggles again to PausedHuman
            var resumed = sup.ToggleEmergencyStop();
            Assert(resumed == AutopilotStatusId.Running, $"F8 toggle should resume Running, got {resumed}");
            var pausedAgain = sup.ToggleEmergencyStop();
            Assert(pausedAgain == AutopilotStatusId.PausedHuman, $"Second F8 toggle should pause, got {pausedAgain}");
        }

        public static void Test_M2_Guardrail5_SaveResetHardBlock_And_EndingRedlines()
        {
            DateTime now = new(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc);
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true, TargetEnding = "END_080" });

            // 5a: UBCS_SettingConfirmDialog hard block on BOTH autonomous tick AND L2 rescue Enter/click
            var dangerSnap = MakeTableSnap(focus: MakeFocus(activeWidget: "BCS_SettingConfirmDialog", dangerModal: true));
            var outDanger = sup.Tick(dangerSnap, gamePid: 1001);
            Assert(outDanger.Status == AutopilotStatusId.Stopped, $"Expected L4 Stopped on SettingConfirmDialog, got {outDanger.Status}");
            Assert(driver.Log.Count == 0, "Must never press keys on SettingConfirmDialog");

            var rescueEnterBlocked = sup.ExecuteRescueCommand(dangerSnap, 1001, "press_key", null, "enter", null, null, null, null, null, true, null);
            Assert(!rescueEnterBlocked.Ok && rescueEnterBlocked.DetailZh.Contains("SettingConfirmDialog"), "L2 rescue Enter must be hard-blocked on SettingConfirmDialog");

            var rescueClickBlocked = sup.ExecuteRescueCommand(dangerSnap, 1001, "click_norm", null, null, null, null, null, 0.5, 0.5, true, null);
            Assert(!rescueClickBlocked.Ok, "L2 rescue click_norm must be hard-blocked on SettingConfirmDialog");

            // Safe Tab cancel IS allowed on SettingConfirmDialog during rescue
            sup.ToggleEmergencyStop(); // clear Stopped -> Running
            var rescueTabAllowed = sup.ExecuteRescueCommand(dangerSnap, 1001, "press_key", null, "tab", null, null, null, null, null, true, null);
            Assert(rescueTabAllowed.Ok && driver.Log.Last().Detail == "tab", "Safe Tab cancel should be permitted to close modal");

            // 5c-1: Ending-route redline forbids buying 3rd cursed soul when target != END_030
            var planEnd080 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(2, 3, 2, 200, false, true, Array.Empty<int>(), Array.Empty<string>(), 2, false, true, false, 1, false, false, false, false));
            var cursedChoice = new SoulChoicePreview("unique_curse03", "受诅咒灵魂Ⅲ", "unique", 0, "诅咒", true, IsCursed: true, IsKeySoul: false, IsSingleRound: false, AlreadyOwned: false, SpotId: 5, SpotLabelZh: "货架");
            var cursedExp = new BarExplorationSnapshot(true, 2, 3, 2, Array.Empty<string>(), 2, 0, cursedChoice, false, null, OwnedCursedSoulCount: 2);
            var cursedSnap = MakeTableSnap(topActionId: "soul:acquire", focus: MakeFocus(handChoiceSide: "left"), plan: planEnd080, exploration: cursedExp, phase: "bar_exploration");
            var cursedGuard = AutopilotGuardrails.CheckIrreversibleRedlines(cursedSnap, sup.Config, proposedActionId: "soul:acquire");
            Assert(!cursedGuard.Allowed && cursedGuard.ReasonCode == "redline_cursed_soul_lock", "Must block 3rd cursed soul when targeting END_080");

            // 5c-2: PauseBeforeEndingChoice (optional, default false)
            var choiceSnap = MakeTableSnap(
                focus: MakeFocus(activeWidget: "BCS_ChoiceListWidget", focusedChoiceIndex: 0, choiceCount: 2, choiceTexts: new[] { "交出钥匙", "离开" }),
                plan: planEnd080 with { PreferredDialogueChoiceZh = "交出钥匙" });
            var autoCfg = sup.Config with { PauseBeforeEndingChoice = false };
            Assert(AutopilotGuardrails.CheckIrreversibleRedlines(choiceSnap, autoCfg, "choice:0").Allowed, "Default pauseBeforeEndingChoice=false must proceed automatically");
            var pauseCfg = sup.Config with { PauseBeforeEndingChoice = true };
            var pauseRes = AutopilotGuardrails.CheckIrreversibleRedlines(choiceSnap, pauseCfg, "choice:0");
            Assert(!pauseRes.Allowed && pauseRes.ReasonCode == "pause_before_ending_choice", "pauseBeforeEndingChoice=true must pause before ending branch");
        }

        public static void Test_M2_DiscreteKeyboardStepping_WASD_Enter_Tab_NoArrowKeys()
        {
            DateTime now = new(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc);
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            // 1. Cup focus is null -> sends W (IA_Select_Up = W, never Up arrow)
            sup.Tick(MakeTableSnap(topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: null)), 1001);
            Assert(driver.Log.Last().Detail == "w", $"Expected W when cup focus unset, got {driver.Log.Last().Detail}");

            // 2. Cup focus at slot 2, target cup_0 -> sends A -> focus becomes 1 -> A -> focus becomes 0 -> Enter
            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 2)), 1001);
            Assert(driver.Log.Last().Detail == "a", "Expected A from slot 2 -> 0");

            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 0)), 1001);
            Assert(driver.Log.Last().Detail == "enter", "Expected Enter once aligned on cup 0");

            // 3. Bottle rack (WB_Choise_C: Left=Reroll, Right=Confirm): HandChoiceSide = right, want rack:reroll -> sends A, then Enter once side == left
            var rack = new BottleRackPreview(new[] { new BottleSpec("hellquila", "地狱龙舌兰", 5) }, 10, 20, true, 0, 0);
            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(topActionId: "rack:reroll", focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "right"), phase: "bottle_rack_setup", rack: rack), 1001);
            Assert(driver.Log.Last().Detail == "a", "Expected A to move HandChoice focus from right to left (更改/Reroll)");

            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(topActionId: "rack:reroll", focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "left"), phase: "bottle_rack_setup", rack: rack), 1001);
            Assert(driver.Log.Last().Detail == "enter", "Expected Enter once HandChoiceSide == left");

            var reroll = MakeTableSnap(topActionId: "rule:reroll", phase: "femme_rule_reveal",
                focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "right")) with
            {
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("brain_fog", "脑雾"), null, 5, true, 0)
            };
            now = now.AddMilliseconds(200);
            sup.Tick(reroll, 1001);
            Assert(driver.Log.Last().Detail == "a", "Solver reroll must navigate to the left rule button");
            now = now.AddMilliseconds(200);
            sup.Tick(reroll with { UiFocus = MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "left") }, 1001);
            Assert(driver.Log.Last().Detail == "enter", "Rule reroll must confirm after reaching the left button");

            // 4. Non-branching dialogue waiting for next (no active table turn / choice) -> Enter
            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(focus: MakeFocus(actorSelEnabled: false, dialogueVisible: true, dialogueWaitingNext: true, dialogueReqId: 42)), 1001);
            Assert(driver.Log.Last().Detail == "enter", "Expected Enter to advance non-branching dialogue");

            // 5. Animation lock / cooldown suppresses key presses cleanly
            int countBefore = driver.Log.Count;
            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(focus: MakeFocus(selectedCupSlot: 0, waitingCooldown: true)), 1001);
            now = now.AddMilliseconds(200);
            sup.Tick(MakeTableSnap(focus: MakeFocus(selectedCupSlot: 0), waitingAnim: true), 1001);
            Assert(driver.Log.Count == countBefore, "Cooldown and animation lock must suppress synthetic keys");
        }

        public static void FragmentDecisions()
        {
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "pet_play", AllowAutopilotInput = true });
            var rule = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("brain_fog", "脑雾"), null, 5, true);
            var snap = MakeTableSnap(topActionId: "rule:change", phase: "femme_rule_reveal",
                focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "right")) with { RuleSuggestion = rule };
            var request = sup.Tick(snap, 1001).NewDecisionRequest!;
            Assert(request.FallbackActionId == "rule:reroll", "Normalize the legacy solver spelling");
            foreach (var stale in new[] { rule with { CanChange = false }, rule with { ChangeCoinCost = 6 },
                rule with { ComboRules = [new("double", "双倍")] } })
                Assert(!sup.SubmitPetDecision(request.TurnToken, "rule:reroll", snap with { RuleSuggestion = stale }).Ok,
                    "A changed rule or price invalidates the decision");
            Assert(sup.SubmitPetDecision(request.TurnToken, "rule:change", snap).Ok, "The active offer accepts its alias");
            var denied = sup.Tick(snap with { PlayerCoins = 4 }, 1001).NewDecisionRequest!;
            Assert(denied.LegalActions.Single().ActionId == "rule:accept" && driver.Log.Count == 0, "Do not act on an old approval");
            var plan = EndingRoutePlanner.ComputePlan("END_090", new EndingProgressState(OwnedKeyItems:
                ["KEY_GOLD", "KEY_SILVER", "KEY_GODDESS_FRAGMENT"], GameLevel: 3));
            var choice = MakeTableSnap(focus: MakeFocus(activeWidget: "BCS_ChoiceListWidget", choiceCount: 2,
                focusedChoiceIndex: 0, choiceTexts: ["畏惧现实的痛苦", "吞下现实的痛苦"])) with { EndingPlan = plan };
            Assert(sup.Tick(choice, 1001).NewDecisionRequest?.FallbackActionId == "choice:1", "Match the current step of the Lv.4 chain");
        }

        public static void Test_M2_PetPlay_WaitForeverDefault_Vs_SolverFallback()
        {
            DateTime now = new(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc);
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig
            {
                BridgeMode = "pet_play",
                AllowAutopilotInput = true,
                PetTimeoutPolicy = "wait_forever"
            });

            var snap = MakeTableSnap(topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 1));
            var t0 = sup.Tick(snap, 1001);
            Assert(t0.NewDecisionRequest != null && t0.NewDecisionRequest.WaitForever, "pet_play must emit WaitForever decision_request");
            string token = t0.NewDecisionRequest!.TurnToken;

            // Even after 120 seconds, wait_forever MUST NOT auto-execute solver fallback!
            now = now.AddSeconds(120);
            var t1 = sup.Tick(snap, 1001);
            Assert(t1.NewDecisionRequest == null && driver.Log.Count == 0, "wait_forever must NEVER override pet on timeout");

            // Invalid token & hallucinated action rejected
            var badTok = sup.SubmitPetDecision("stale_token", "drink:cup_1", snap);
            Assert(!badTok.Ok, "Stale token must be rejected");
            var badAct = sup.SubmitPetDecision(token, "drink:cup_99", snap);
            Assert(!badAct.Ok, "Illegal action must be rejected");

            // Pet chooses cup_1 (different from solver top-1 cup_0) -> supervisor executes cup_1!
            var okAck = sup.SubmitPetDecision(token, "drink:cup_1", snap);
            Assert(okAck.Ok, $"Valid pet decision should succeed: {okAck.DetailZh}");
            now = now.AddMilliseconds(200);
            sup.Tick(snap, 1001);
            Assert(driver.Log.Count == 1 && driver.Log[0].Detail == "enter", "Pet's chosen aligned cup_1 should confirm via Enter");

            // Switch to solver_fallback -> executes fallback automatically once deadline elapses
            sup.UpdateConfig(new AutopilotRuntimeConfig
            {
                BridgeMode = "pet_play",
                AllowAutopilotInput = true,
                PetTimeoutPolicy = "solver_fallback",
                PetDecisionTimeoutMs = 5000
            });
            var snap2 = MakeTableSnap(turn: 3, topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 0));
            var f0 = sup.Tick(snap2, 1001);
            Assert(f0.NewDecisionRequest != null && !f0.NewDecisionRequest.WaitForever, "solver_fallback should set WaitForever=false");
            now = now.AddMilliseconds(5200);
            sup.Tick(snap2, 1001);
            Assert(driver.Log.Count == 2 && driver.Log[1].Detail == "enter", "solver_fallback must execute fallback after timeout");
        }

        public static void Test_M2_ResilienceStateMachine_L0_L1_L2_Recovery_L3_L4()
        {
            DateTime now = new(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc);
            var driver = new MockInputDriver();
            var sup = new DiscreteActuatorSupervisor(driver, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig
            {
                BridgeMode = "solver_autopilot",
                AllowAutopilotInput = true,
                EnableVisualRescue = true,
                MaxRescueSteps = 2
            });

            var stuckSnap = MakeTableSnap(topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 0));

            // L0 initial attempt
            sup.Tick(stuckSnap, 1001);
            Assert(sup.Status == AutopilotStatusId.Running && driver.Log.Count == 1, "L0 attempt should tap once");

            // L1 Retry #1 after 1250ms stall
            now = now.AddMilliseconds(1250);
            sup.Tick(stuckSnap, 1001);
            Assert(sup.Status == AutopilotStatusId.Running && driver.Log.Count == 2, "L1 retry #1 should fire at >=1200ms");

            // L1 Retry #2 after another 1250ms stall
            now = now.AddMilliseconds(1250);
            sup.Tick(stuckSnap, 1001);
            Assert(sup.Status == AutopilotStatusId.Running && driver.Log.Count == 3, "L1 retry #2 should fire");

            // L1 exhausted -> L2 Visual Rescue!
            now = now.AddMilliseconds(1250);
            var l2 = sup.Tick(stuckSnap, 1001);
            Assert(l2.Status == AutopilotStatusId.VisualRescue && l2.NewVisualRescue != null, "L1 exhaustion must trigger L2 VisualRescue");
            string rescueToken = l2.NewVisualRescue!.RescueToken;

            // Execute rescue action #1 (Tab), wait 500ms, board changes -> auto-recover back to L0 Running!
            var cmd1 = sup.ExecuteRescueCommand(stuckSnap, 1001, "press_key", rescueToken, "tab", null, null, null, null, null, true, "关闭异常弹窗");
            Assert(cmd1.Ok && cmd1.StepsUsed == 1, "Rescue step 1 should succeed");
            now = now.AddMilliseconds(500);
            var recoveredSnap = MakeTableSnap(turn: 3, topActionId: "drink:cup_1", focus: MakeFocus(selectedCupSlot: 1));
            var recOut = sup.Tick(recoveredSnap, 1001);
            Assert(recOut.Status == AutopilotStatusId.Running && sup.ActiveRescueToken == null, "Board progress after L2 must auto-recover to L0 Running");

            // Exhaust rescue budget -> trips L4 Stopped
            var stall2 = MakeTableSnap(turn: 4, topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 0));
            sup.Tick(stall2, 1001);
            now = now.AddMilliseconds(1250); sup.Tick(stall2, 1001);
            now = now.AddMilliseconds(1250); sup.Tick(stall2, 1001);
            now = now.AddMilliseconds(1250); var l2b = sup.Tick(stall2, 1001);
            string tok2 = l2b.NewVisualRescue!.RescueToken;
            Assert(sup.ExecuteRescueCommand(stall2, 1001, "press_key", tok2, "tab", null, null, null, null, null, true, null).Ok, "Step 1/2 ok");
            Assert(sup.ExecuteRescueCommand(stall2, 1001, "press_key", tok2, "tab", null, null, null, null, null, true, null).Ok, "Step 2/2 ok");
            var overBudget = sup.ExecuteRescueCommand(stall2, 1001, "press_key", tok2, "tab", null, null, null, null, null, true, null);
            Assert(!overBudget.Ok && sup.Status == AutopilotStatusId.Stopped, "Exceeding maxRescueSteps must trip L4 Stopped");

            // EnableVisualRescue = false -> L1 exhaustion degrades directly to L3 Degraded
            sup.ToggleEmergencyStop();
            sup.UpdateConfig(sup.Config with { EnableVisualRescue = false });
            var stall3 = MakeTableSnap(turn: 5, topActionId: "drink:cup_0", focus: MakeFocus(selectedCupSlot: 0));
            sup.Tick(stall3, 1001);
            now = now.AddMilliseconds(1250); sup.Tick(stall3, 1001);
            now = now.AddMilliseconds(1250); sup.Tick(stall3, 1001);
            now = now.AddMilliseconds(1250); var l3 = sup.Tick(stall3, 1001);
            Assert(l3.Status == AutopilotStatusId.Degraded, $"Expected L3 Degraded when visual rescue disabled, got {l3.Status}");

            // give_up_to_human trips L4 cleanly
            var giveUp = sup.ExecuteRescueCommand(stall3, 1001, "give_up_to_human", null, null, null, null, null, null, null, false, "交回玩家");
            Assert(giveUp.Ok && sup.Status == AutopilotStatusId.Stopped, "give_up_to_human must safely stop autopilot");
        }

        public static void Test_M2_GdiPlusCapture_BlackFrameRejection_Resize_GridOverlay_JpegBytes()
        {
            // 1. Solid black buffer must be rejected as black/empty frame
            int w = 640, h = 360;
            var black = new byte[w * h * 4];
            for (int i = 3; i < black.Length; i += 4) black[i] = 255;
            Assert(GameWindowCapturer.IsBlackOrEmptyFrame(black, w, h), "Solid black frame must be detected");

            // 2. Colorful 1920x1080 buffer must pass luminance check, downscale to 1280x720, draw 0.1..0.9 grid, and produce valid JPEG bytes
            int srcW = 1920, srcH = 1080;
            var color = new byte[srcW * srcH * 4];
            for (int y = 0; y < srcH; y++)
            {
                for (int x = 0; x < srcW; x++)
                {
                    int idx = (y * srcW + x) * 4;
                    color[idx] = (byte)(x * 255 / srcW);       // B
                    color[idx + 1] = (byte)(y * 255 / srcH);   // G
                    color[idx + 2] = (byte)(((x + y) / 8) % 256); // R
                    color[idx + 3] = 255;                      // A
                }
            }
            Assert(!GameWindowCapturer.IsBlackOrEmptyFrame(color, srcW, srcH), "Colorful frame must not be classified as black");

            ScreenCaptureResult res = GameWindowCapturer.EncodeRawBgraToJpeg(color, srcW, srcH, showGrid: true, maxEdgePx: 1280, jpegQuality: 80, method: "test");
            Assert(res.Ok, $"GDI+ JPEG encode failed: {res.ErrorCode} {res.ErrorZh}");
            Assert(res.Width == 1280 && res.Height == 720, $"Expected 1280x720 downscale, got {res.Width}x{res.Height}");
            Assert(res.JpegBytes != null && res.JpegBytes.Length > 2000, "JPEG byte array should be non-trivial");
            Assert(res.JpegBytes![0] == 0xFF && res.JpegBytes[1] == 0xD8, "JPEG must start with SOI marker FF D8");
            Assert(res.JpegBytes[^2] == 0xFF && res.JpegBytes[^1] == 0xD9, "JPEG must end with EOI marker FF D9");
        }
    }
}

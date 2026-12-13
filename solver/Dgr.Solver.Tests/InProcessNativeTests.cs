using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.Solver.Tests
{
    internal sealed class RecordingNativeGameBridge : INativeGameBridge
    {
        public List<(string Op, string Detail)> Calls { get; } = new();
        public List<(ulong Ptr, int Bit)> LastWatchlist { get; } = new();
        public int SetWatchCalls { get; private set; }
        public (ulong Flipbook, int Offset, int Min, int Max, int WrapMin, int WrapMax, ulong Target, bool IsActor)? LastArmedSnipe { get; private set; }
        public int DisarmCount { get; private set; }
        public float LastTimeDilation { get; private set; } = 1.0f;
        public bool ReturnTrue { get; set; } = true;
        public int? OverrideSnipeState { get; set; }
        public int OverrideLastSnipedFrame { get; set; } = -1;

        public bool IsValidUObject(ulong objPtr) => objPtr != 0;

        public void Log(int level, string message)
        {
            Calls.Add(("log", $"{level}:{message}"));
        }

        public bool SelectAndConfirmActor(ulong actorSelSubsys, ulong targetActor)
        {
            Calls.Add(("SelectAndConfirmActor", $"0x{actorSelSubsys:X}->0x{targetActor:X}"));
            return ReturnTrue;
        }

        public bool ClickUINavComponent(ulong uinavPc, ulong activeWidget, ulong targetComp)
        {
            Calls.Add(("ClickUINavComponent", $"0x{uinavPc:X}:0x{activeWidget:X}->0x{targetComp:X}"));
            return ReturnTrue;
        }

        public bool SimulateUINavReturn(ulong uinavPc)
        {
            Calls.Add(("SimulateUINavReturn", $"0x{uinavPc:X}"));
            return ReturnTrue;
        }

        public bool InteractSearchSpot(ulong searchSubsys, byte spotId)
        {
            Calls.Add(("InteractSearchSpot", $"0x{searchSubsys:X}:{spotId}"));
            return ReturnTrue;
        }

        public bool SendNextInputEvent(ulong ascOrActor, bool isActor)
        {
            Calls.Add(("SendNextInputEvent", $"0x{ascOrActor:X}:actor={(isActor ? 1 : 0)}"));
            return ReturnTrue;
        }

        public bool CompleteDialogueReveal(ulong dialogueSubsys, int requestId)
        {
            Calls.Add(("CompleteDialogueReveal", $"0x{dialogueSubsys:X}:{requestId}"));
            return ReturnTrue;
        }

        public bool RequestComicSkip(ulong comicSkipSubsys)
        {
            Calls.Add(("RequestComicSkip", $"0x{comicSkipSubsys:X}"));
            return ReturnTrue;
        }

        public bool ToggleDiscardCard(ulong handCardsWidget, ulong skillCardWidget)
        {
            Calls.Add(("ToggleDiscardCard", $"0x{handCardsWidget:X}->0x{skillCardWidget:X}"));
            return ReturnTrue;
        }

        public bool ConfirmDiscard(ulong handCardsWidget)
        {
            Calls.Add(("ConfirmDiscard", $"0x{handCardsWidget:X}"));
            return ReturnTrue;
        }

        public bool SetTimeDilation(float rate)
        {
            LastTimeDilation = rate;
            Calls.Add(("SetTimeDilation", $"{rate:0.00}"));
            return true;
        }

        public int SetWatchObjects(ReadOnlySpan<ulong> objPtrs, ReadOnlySpan<int> dirtyBits)
        {
            SetWatchCalls++;
            LastWatchlist.Clear();
            int n = Math.Min(objPtrs.Length, dirtyBits.Length);
            for (int i = 0; i < n; i++)
            {
                LastWatchlist.Add((objPtrs[i], dirtyBits[i]));
            }
            return n;
        }

        public int FindPropertyOffset(ulong uobjectOrStructPtr, bool isStructPtr, string propertyName) => -1;

        public bool ArmCoinFlipSnipe(
            ulong flipbookWidgetPtr,
            int counterOffset,
            int minFrame,
            int maxFrame,
            int wrapMinFrame,
            int wrapMaxFrame,
            ulong ascOrActorPtr,
            bool isActor)
        {
            LastArmedSnipe = (flipbookWidgetPtr, counterOffset, minFrame, maxFrame, wrapMinFrame, wrapMaxFrame, ascOrActorPtr, isActor);
            Calls.Add(("ArmCoinFlipSnipe", $"0x{flipbookWidgetPtr:X}+0x{counterOffset:X}[{minFrame}..{maxFrame}/{wrapMinFrame}..{wrapMaxFrame}]"));
            return ReturnTrue;
        }

        public void DisarmCoinFlipSnipe()
        {
            DisarmCount++;
            LastArmedSnipe = null;
            Calls.Add(("DisarmCoinFlipSnipe", "off"));
        }

        public NativeRuntimeTelemetry GetRuntimeStats() =>
            new(true, OverrideSnipeState ?? (LastArmedSnipe.HasValue ? 1 : 0), OverrideLastSnipedFrame, OverrideSnipeState == 2 ? 1 : 0, 0, 0);
    }

    internal sealed class FakeInMemoryAccessor : IMemoryAccessor
    {
        private readonly Dictionary<ulong, byte[]> _segments = new();
        public bool IsAttached => true;
        public int AttachedPid => Environment.ProcessId;
        public ulong ModuleBase { get; } = 0x140000000UL;

        public void WriteSegment(ulong baseAddr, byte[] bytes) => _segments[baseAddr] = bytes;

        public bool TryAttach(out string statusMsg)
        {
            statusMsg = $"fake-inprocess pid={AttachedPid} base=0x{ModuleBase:X}";
            return true;
        }

        public bool TryReadBytes(ulong address, byte[] buffer, int length)
        {
            foreach (var kv in _segments)
            {
                if (address >= kv.Key && address + (ulong)length <= kv.Key + (ulong)kv.Value.Length)
                {
                    Buffer.BlockCopy(kv.Value, (int)(address - kv.Key), buffer, 0, length);
                    return true;
                }
            }
            return false;
        }

        public void Detach() { }
        public void Dispose() { }
    }

    internal static partial class InProcessNativeTests
    {
        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static LiveSnapshot MakeSnap(
            int turn = 2,
            int epoch = 1,
            string topActionId = "drink:cup_1",
            UiFocusTelemetry? focus = null,
            NativeActionHandles? handles = null,
            bool waitingAnim = false,
            EndingRoutePlan? plan = null,
            BarExplorationSnapshot? exploration = null,
            string phase = "trick_and_drink",
            BottleRackPreview? rack = null,
            FemmeRuleSuggestionPreview? ruleSuggestion = null,
            IReadOnlyList<TrickCardInstance>? tricks = null)
        {
            var cups = new[]
            {
                new CupPosterior(0, false, 1, 1, 1.0, 0.0, 0.0, new Dictionary<int, double> { [1] = 1.0 }, CupKnowledgeSource.Revealed),
                new CupPosterior(1, false, 2, 2, 2.0, 0.0, 0.0, new Dictionary<int, double> { [2] = 1.0 }, CupKnowledgeSource.Revealed),
                new CupPosterior(2, false, 5, 5, 5.0, 0.0, 0.0, new Dictionary<int, double> { [5] = 1.0 }, CupKnowledgeSource.Deduced),
            };
            return new LiveSnapshot(
                ProcessFound: true,
                InMatch: phase != "bar_exploration" && phase != "unknown",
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
                PlayerTricks: tricks ?? Array.Empty<TrickCardInstance>(),
                RemainingPool: new[] { new BottleSpec("hellmouth", "地狱味美思", 1), new BottleSpec("hellquila", "地狱龙舌兰", 5) },
                CupPosteriors: phase == "trick_and_drink" ? cups : Array.Empty<CupPosterior>(),
                SolverSeat: "player",
                SolverBaselineWinProb: 0.78,
                SolverTopK: new[]
                {
                    new SolverAdviceItem(1, topActionId, "首选动作", 0.78, 0.0, 1.0, "safe", "测试推荐")
                },
                SlotLabels: new Dictionary<int, string> { [0] = "左杯", [1] = "中杯", [2] = "右杯" },
                WaitingRevealAnimation: waitingAnim,
                RackPreview: rack,
                RuleSuggestion: ruleSuggestion,
                Exploration: exploration,
                EndingPlan: plan,
                UiFocus: focus,
                NativeHandles: handles
            );
        }

        private static UiFocusTelemetry MakeFocus(
            bool actorSelEnabled = true,
            int? selectedCupSlot = null,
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
                DialogueText: dialogueVisible ? "测试台词" : null,
                IsSettingConfirmModalOpen: dangerModal,
                IsGameMenuOpen: gameMenu,
                IsDangerSaveResetModal: dangerModal,
                IsDifficultySelectOpen: false
            );
        }

        private static NativeActionHandles MakeHandles(
            ulong actorSel = 0x1000,
            ulong uinavPc = 0x2000,
            ulong topWidget = 0x2100,
            ulong handLeft = 0x2110,
            ulong handRight = 0x2120,
            IReadOnlyList<ulong>? choiceBtns = null,
            ulong dialogueSubsys = 0x3000,
            ulong comicSkip = 0x3100,
            ulong searchSubsys = 0x4000,
            ulong playerActor = 0x5000,
            ulong mainGame = 0x6000,
            IReadOnlyDictionary<int, ulong>? cupPtrs = null,
            IReadOnlyList<SkillCardActorHandle>? skillCards = null,
            IReadOnlyList<int>? activeSpots = null,
            bool isSearchEvent = false,
            ulong interactingObj = 0,
            CoinFlipQteHandle? coinFlipQte = null,
            ulong directorAsc = 0,
            string? activeStateClass = null,
            byte activeStatePhase = 0,
            string? activeSkillSelectGlass = null,
            ulong handCardsWidget = 0,
            bool handCardsDiscard = false,
            ulong duelButton = 0,
            IReadOnlyList<HandCardWidgetHandle>? handCardWidgets = null,
            IReadOnlyList<int>? registeredCupSlots = null,
            ulong discardSelectorPtr = 0,
            int discardRequired = 0,
            int discardSelected = 0,
            bool discardCanConfirm = false)
        {
            return new NativeActionHandles(
                MainGameSubsystemPtr: mainGame,
                PlayerActorPtr: playerActor,
                SearchModeSubsystemPtr: searchSubsys,
                ActorSelectionSubsystemPtr: actorSel,
                UINavPcPtr: uinavPc,
                TopUINavWidgetPtr: topWidget,
                HandChoiceLeftCompPtr: handLeft,
                HandChoiceRightCompPtr: handRight,
                ChoiceButtonCompPtrs: choiceBtns,
                DialogueSubsystemPtr: dialogueSubsys,
                ComicSkipSubsystemPtr: comicSkip,
                CupSlotActorPtrs: cupPtrs ?? new Dictionary<int, ulong> { [0] = 0xA000, [1] = 0xA001, [2] = 0xA002 },
                SkillCardActors: skillCards,
                ActiveSearchSpotIds: activeSpots,
                IsSearchEventScene: isSearchEvent,
                CurrentInteractingObjectPtr: interactingObj,
                CoinFlipQte: coinFlipQte,
                DirectorAscPtr: directorAsc,
                ActiveMainGameStateClass: activeStateClass,
                ActiveMainGameStatePhase: activeStatePhase,
                ActiveSkillSelectGlassClass: activeSkillSelectGlass,
                HandCardsWidgetPtr: handCardsWidget,
                HandCardsDiscardMode: handCardsDiscard,
                DuelButtonCompPtr: duelButton,
                HandCardWidgets: handCardWidgets,
                RegisteredCupSlots: registeredCupSlots,
                DiscardSelectorPtr: discardSelectorPtr,
                DiscardRequiredCount: discardRequired,
                DiscardSelectedCount: discardSelected,
                DiscardCanConfirm: discardCanConfirm
            );
        }

        public static void Test_InProcess_BackgroundExec_Guardrails_TimeDilation_And_MenuReturn()
        {
            DateTime now = new(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            var snap = MakeSnap(topActionId: "drink:cup_1", focus: MakeFocus(selectedCupSlot: null), handles: MakeHandles());

            // 1. Hardware lock OFF -> Idle, zero native calls, 1.0x speed
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = false, TimeDilation = 5.0 });
            var outOff = sup.Tick(snap, gamePid: 0);
            Assert(outOff.Status == AutopilotStatusId.Idle, $"Expected Idle when lock off, got {outOff.Status}");
            Assert(bridge.Calls.Count == 0, "Zero native calls when allowAutopilotInput=false");
            Assert(Math.Abs(sup.AppliedTimeDilation - 1.0f) < 0.01f, "TimeDilation must stay 1.0x when idle");

            // 2. Hardware lock ON -> background-safe (even gamePid=0!), applies 5.0x TimeDilation & directly selects cup_1 in 1 tick!
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true, TimeDilation = 5.0 });
            var outBg = sup.Tick(snap, gamePid: 0);
            Assert(outBg.Status == AutopilotStatusId.Running, $"Expected Running in background, got {outBg.Status}");
            Assert(Math.Abs(bridge.LastTimeDilation - 5.0f) < 0.01f, $"Expected 5.0x TimeDilation, got {bridge.LastTimeDilation}");
            Assert(bridge.Calls.Any(c => c.Op == "SelectAndConfirmActor" && c.Detail == "0x1000->0xA001"),
                "Expected single-call direct SelectAndConfirmActor on cup_1 (0xA001) without focus stepping");

            // 3. GameMenuWidget -> invokes SimulateUINavReturn & resets TimeDilation to 1.0x
            now = now.AddMilliseconds(250);
            var menuSnap = MakeSnap(focus: MakeFocus(activeWidget: "BCS_GameMenuWidget", gameMenu: true), handles: MakeHandles());
            sup.Tick(menuSnap, gamePid: 0);
            Assert(Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f, "GameMenuWidget must restore TimeDilation to 1.0x");
            Assert(bridge.Calls.Last().Op == "SimulateUINavReturn", "GameMenuWidget must close via SimulateUINavReturn");

            // 4. SettingConfirmDialog -> permanent hard L4 Stopped, resets TimeDilation to 1.0x, blocks rescue Enter, allows rescue Tab
            now = now.AddMilliseconds(250);
            sup.Tick(MakeSnap(turn: 3, focus: MakeFocus(), handles: MakeHandles()), gamePid: 0); // back to 5.0x
            Assert(Math.Abs(bridge.LastTimeDilation - 5.0f) < 0.01f, "Should re-apply 5.0x once menu cleared");

            now = now.AddMilliseconds(250);
            var dangerSnap = MakeSnap(turn: 3, focus: MakeFocus(activeWidget: "BCS_SettingConfirmDialog", dangerModal: true), handles: MakeHandles());
            int callsBeforeDanger = bridge.Calls.Count;
            var outDanger = sup.Tick(dangerSnap, gamePid: 0);
            Assert(outDanger.Status == AutopilotStatusId.Stopped, $"Expected L4 Stopped on SettingConfirmDialog, got {outDanger.Status}");
            Assert(Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f, "SettingConfirmDialog must immediately restore TimeDilation to 1.0x");
            Assert(!bridge.Calls.Skip(callsBeforeDanger).Any(c => c.Op is "ClickUINavComponent" or "SelectAndConfirmActor"),
                "SettingConfirmDialog must NEVER trigger clicks or confirm");

            var rescueEnterBlocked = sup.ExecuteRescueCommand(dangerSnap, 0, "press_key", null, "enter", null, null, null, null, null, true, null);
            Assert(!rescueEnterBlocked.Ok && rescueEnterBlocked.DetailZh.Contains("SettingConfirmDialog"), "L2 rescue Enter must be hard-blocked");

            sup.ToggleEmergencyStop(); // resume from Stopped
            var rescueTabAllowed = sup.ExecuteRescueCommand(dangerSnap, 0, "press_key", null, "tab", null, null, null, null, null, true, null);
            Assert(rescueTabAllowed.Ok && bridge.Calls.Last().Op == "SimulateUINavReturn", "Safe Tab rescue should call SimulateUINavReturn");

            // 5. ResetTimeDilationImmediate restores 1.0x cleanly on WS disconnect
            now = now.AddMilliseconds(250);
            sup.Tick(MakeSnap(turn: 4, focus: MakeFocus(), handles: MakeHandles()), gamePid: 0);
            Assert(Math.Abs(sup.AppliedTimeDilation - 5.0f) < 0.01f, "Should be 5.0x before disconnect reset");
            sup.ResetTimeDilationImmediate();
            Assert(Math.Abs(sup.AppliedTimeDilation - 1.0f) < 0.01f && Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f,
                "ResetTimeDilationImmediate must force 1.0x");
        }

        public static void Test_InProcess_ExactSkillCard_TwoStepTargetCup_And_FaceDownBlindShuffle()
        {
            DateTime now = new(2026, 12, 10, 8, 5, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            var skillActors = new[]
            {
                new SkillCardActorHandle(0xB001, 0xD001, 1, "check", false),
                new SkillCardActorHandle(0xB002, 0xD002, 4, "cool_off", false),
                new SkillCardActorHandle(0xB003, 0xD003, 0, "facedown_hidden", true),
            };
            var handBefore = new[]
            {
                new TrickCardInstance("sk_0_1", "check", "查验 Lv.1", 1, 1, 0, 1),
                new TrickCardInstance("sk_1_4", "cool_off", "冷静 Lv.1", 1, 1, 0, 1),
            };

            // Step 1: trick:check#sk_0_1@cup_2 activates exact Check actor 0xB001
            var snap1 = MakeSnap(
                turn: 2,
                topActionId: "trick:check#sk_0_1@cup_2",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(skillCards: skillActors),
                tricks: handBefore);
            sup.Tick(snap1, gamePid: 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xB001"),
                $"Expected exact Check card actor 0xB001, got {bridge.Calls.Last()}");

            // Step 2: Check card consumed from hand -> next tick directly selects cup_2 (0xA002)!
            now = now.AddMilliseconds(200);
            var handAfter = new[] { new TrickCardInstance("sk_1_4", "cool_off", "冷静 Lv.1", 1, 1, 0, 1) };
            var snap2 = MakeSnap(
                turn: 2,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(skillCards: skillActors),
                tricks: handAfter);
            sup.Tick(snap2, gamePid: 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA002"),
                $"Expected two-step trick target cup_2 (0xA002), got {bridge.Calls.Last()}");

            // Blind Shuffle facedown card resolves exact IsFaceDown actor 0xB003
            now = now.AddMilliseconds(250);
            var snap3 = MakeSnap(
                turn: 3,
                topActionId: "trick:facedown_hidden",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(skillCards: skillActors));
            sup.Tick(snap3, gamePid: 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xB003"),
                $"Expected Blind Shuffle facedown actor 0xB003, got {bridge.Calls.Last()}");
        }

        public static void Test_InProcess_UINavDirectClick_Rack_Rule_Choice_Soul_And_DialogueSkip()
        {
            DateTime now = new(2026, 12, 10, 8, 10, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true, EnableFastSkip = true });

            // 1. Bottle rack reroll on WB_Choise_C clicks HandChoiceLeft (0x2110 = "更改") directly even when WaitingInputCooldown=true & DialogueVisible=true!
            var rack = new BottleRackPreview(new[] { new BottleSpec("hellquila", "地狱龙舌兰", 5) }, 10, 20, true, 0, 0);
            var rackSnap = MakeSnap(
                topActionId: "rack:reroll",
                focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "right", waitingCooldown: true, dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 4),
                handles: MakeHandles(),
                phase: "bottle_rack_setup",
                rack: rack);
            sup.Tick(rackSnap, 0);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x2100->0x2110"),
                $"Expected direct click on HandChoiceLeft 0x2110 (更改/Reroll), got {bridge.Calls.Last()}");

            // 2. Femme rule accept on WB_Choise_C clicks HandChoiceRight (0x2120 = "就是它了"/Confirm) even while DialogueVisible=true!
            now = now.AddMilliseconds(200);
            var ruleSug = new FemmeRuleSuggestionPreview(ActiveFemmeRule.None, null, 15, true, 0);
            var ruleSnap = MakeSnap(
                topActionId: "rule:accept",
                focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "left", dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 5),
                handles: MakeHandles(),
                phase: "femme_rule_reveal",
                ruleSuggestion: ruleSug);
            sup.Tick(ruleSnap, 0);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x2100->0x2120"),
                $"Expected direct click on HandChoiceRight 0x2120 (确认/Accept), got {bridge.Calls.Last()}");

            // 3. ChoiceListWidget picks preferred ending branch (choice:1 -> 0x2202)
            now = now.AddMilliseconds(200);
            var plan = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(3, 5, 3, 200, false, true, Array.Empty<int>(), new[] { "Key1", "Key2" }, 0, false, true, false, 0, false, false, false, false));
            var choiceSnap = MakeSnap(
                focus: MakeFocus(activeWidget: "BCS_ChoiceListWidget", choiceCount: 2, choiceTexts: new[] { "离开", "交出钥匙" }),
                handles: MakeHandles(choiceBtns: new ulong[] { 0x2201, 0x2202 }),
                plan: plan with { PreferredDialogueChoiceZh = "交出钥匙" });
            sup.Tick(choiceSnap, 0);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x2100->0x2202"),
                $"Expected direct click on choice[1] 0x2202, got {bridge.Calls.Last()}");

            // 4. Soul choice skip falls back to SimulateUINavReturn when buttons aren't bound
            now = now.AddMilliseconds(200);
            var sc = new SoulChoicePreview("common_01", "普通灵魂", "common", 50, "效果", true, false, false, true, false, 3, "留声机");
            var exp = new BarExplorationSnapshot(true, 2, 3, 1, Array.Empty<string>(), 0, 0, sc, false, null);
            var soulSnap = MakeSnap(
                topActionId: "soul:skip",
                focus: MakeFocus(activeWidget: "BCS_SoulPopup"),
                handles: MakeHandles(handLeft: 0, handRight: 0, choiceBtns: null, comicSkip: 0),
                exploration: exp,
                phase: "bar_exploration");
            sup.Tick(soulSnap, 0);
            Assert(bridge.Calls.Last() == ("SimulateUINavReturn", "0x2000"),
                $"Expected SimulateUINavReturn on soul:skip fallback, got {bridge.Calls.Last()}");

            // 5. Non-branching dialogue (no HandChoice/table decision active): CompleteDialogueReveal when typing -> SendNextInputEvent when waiting
            now = now.AddMilliseconds(200);
            var dlgTyping = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false, dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 77),
                handles: MakeHandles(handLeft: 0, handRight: 0, comicSkip: 0));
            sup.Tick(dlgTyping, 0);
            Assert(bridge.Calls.Last() == ("CompleteDialogueReveal", "0x3000:77"),
                $"Expected CompleteDialogueReveal(0x3000, 77), got {bridge.Calls.Last()}");

            now = now.AddMilliseconds(200);
            var dlgReady = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false, dialogueVisible: true, dialogueWaitingNext: true, dialogueReqId: 77),
                handles: MakeHandles(handLeft: 0, handRight: 0, comicSkip: 0));
            sup.Tick(dlgReady, 0);
            Assert(bridge.Calls.Last() == ("SendNextInputEvent", "0x5000:actor=1"),
                $"Expected SendNextInputEvent(playerActor=0x5000), got {bridge.Calls.Last()}");

            // 6. EnableFastSkip out-of-match calls RequestComicSkip
            now = now.AddMilliseconds(200);
            var comicSnap = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(comicSkip: 0x3100),
                phase: "unknown");
            sup.Tick(comicSnap, 0);
            Assert(bridge.Calls.Last() == ("RequestComicSkip", "0x3100"),
                $"Expected RequestComicSkip(0x3100), got {bridge.Calls.Last()}");
        }

        public static void Test_InProcess_3DBarExploration_ZeroWalkInteract_And_Redlines()
        {
            DateTime now = new(2026, 12, 10, 8, 15, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true, TargetEnding = "END_080", TimeDilation = 4.0 });

            var radar = new[]
            {
                new SearchRadarTarget(20, "吧台桌(黑兔点)", "black_rabbit", "黑兔(+50币)", "rabbit", 0, "+50币", 999, false, false, "免搜次", TargetKind: "rabbit"),
                new SearchRadarTarget(5, "书堆", "unique_01", "灵魂A", "unique", 20, "增益", 500, false, false, "高价值", TargetKind: "soul"),
            };
            var exp = new BarExplorationSnapshot(true, 2, 3, 2, Array.Empty<string>(), 1, 0, null, true, radar, SeenPaintingCount: 2, LustSoulUnlocked: true, OneNightCount: 2);
            var planEnd080 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(2, 3, 2, 100, false, true, Array.Empty<int>(), Array.Empty<string>(), 0, false, true, false, 2, true, true, false, false));

            // 1. PrioritySpotId = 15 takes precedence and invokes InteractSearchSpot(0x4000, 15)
            var snapPriority = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(comicSkip: 0, activeSpots: new[] { 2, 15, 20, 31 }),
                plan: planEnd080 with { PrioritySpotId = 15 },
                exploration: exp,
                phase: "bar_exploration");
            sup.Tick(snapPriority, 0);
            Assert(bridge.Calls.Last() == ("InteractSearchSpot", "0x4000:15"),
                $"Expected PrioritySpotId 15 interact, got {bridge.Calls.Last()}");

            // 2. Without PrioritySpotId -> selects Black Rabbit spot 20 (and skips spot 5 not in ActiveSearchSpotIds)
            now = now.AddMilliseconds(200);
            var snapRabbit = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(comicSkip: 0, activeSpots: new[] { 20 }),
                plan: planEnd080 with { PrioritySpotId = null },
                exploration: exp,
                phase: "bar_exploration");
            sup.Tick(snapRabbit, 0);
            Assert(bridge.Calls.Last() == ("InteractSearchSpot", "0x4000:20"),
                $"Expected Black Rabbit spot 20 direct interact, got {bridge.Calls.Last()}");

            // 3. Redline blocks 3rd painting (spot 31) when target != END_060 and restores TimeDilation=1.0x!
            now = now.AddMilliseconds(200);
            var snapPaintingRedline = MakeSnap(
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(comicSkip: 0, activeSpots: new[] { 31 }),
                plan: planEnd080 with { PrioritySpotId = 31 },
                exploration: exp with { RadarTargets = null },
                phase: "bar_exploration");
            int callsBefore = bridge.Calls.Count;
            var outPaint = sup.Tick(snapPaintingRedline, 0);
            Assert(outPaint.Status == AutopilotStatusId.PausedHuman, $"3rd painting redline must pause, got {outPaint.Status}");
            Assert(Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f, "Redline pause must restore TimeDilation=1.0x");
            Assert(!bridge.Calls.Skip(callsBefore).Any(c => c.Op == "InteractSearchSpot"), "Must NEVER interact with 3rd painting on non-END_060 route");

            // 4. Redline blocks BackRoomDoor (spot 2) on 3rd overnight when target != END_010
            var overnightCheck = AutopilotGuardrails.CheckIrreversibleRedlines(snapPaintingRedline, sup.Config, proposedActionId: "search:spot_2");
            Assert(!overnightCheck.Allowed && overnightCheck.ReasonCode == "redline_third_overnight",
                "Guardrail must block search:spot_2 on 3rd overnight for non-END_010");
        }

        public static void Test_InProcess_PetPlay_WaitForever_Vs_SolverFallback_And_L0L1L2_Rescue()
        {
            DateTime now = new(2026, 12, 10, 8, 20, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig
            {
                BridgeMode = "pet_play",
                AllowAutopilotInput = true,
                PetTimeoutPolicy = "wait_forever",
                TimeDilation = 3.0,
                EnableVisualRescue = true,
                MaxRescueSteps = 2
            });

            var snap = MakeSnap(turn: 2, topActionId: "drink:cup_0", focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles());
            var t0 = sup.Tick(snap, 0);
            Assert(t0.NewDecisionRequest != null && t0.NewDecisionRequest.WaitForever && t0.NewDecisionRequest.TurnToken.StartsWith("dgr_nat_"),
                "pet_play must emit WaitForever dgr_nat_ decision_request");
            string token = t0.NewDecisionRequest!.TurnToken;

            // Wait 120s: wait_forever MUST NOT auto-execute!
            now = now.AddSeconds(120);
            sup.Tick(snap, 0);
            Assert(!bridge.Calls.Any(c => c.Op == "SelectAndConfirmActor"), "wait_forever must never override pet on timeout");

            // Pet picks cup_2 (different from solver top-1 cup_0) -> executes cup_2 (0xA002)!
            var ack = sup.SubmitPetDecision(token, "drink:cup_2", snap);
            Assert(ack.Ok, $"SubmitPetDecision should accept cup_2: {ack.DetailZh}");
            now = now.AddMilliseconds(200);
            sup.Tick(snap, 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA002"), "Pet decision cup_2 must invoke 0xA002");

            // Simulate pet-approved stall in pet_play: L0 -> L1 retry 1 -> L1 retry 2 -> L2 VisualRescue (restores 1.0x!)
            now = now.AddMilliseconds(200);
            var stuck = MakeSnap(turn: 5, topActionId: "drink:cup_0", focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles());
            var stuckReq = sup.Tick(stuck, 0);
            Assert(stuckReq.NewDecisionRequest != null, "pet_play turn 5 must emit decision request");
            sup.SubmitPetDecision(stuckReq.NewDecisionRequest!.TurnToken, "drink:cup_0", stuck);
            now = now.AddMilliseconds(200);
            sup.Tick(stuck, 0); // L0
            now = now.AddMilliseconds(1550); sup.Tick(stuck, 0); // L1 #1
            now = now.AddMilliseconds(1550); sup.Tick(stuck, 0); // L1 #2
            now = now.AddMilliseconds(1550); var l2 = sup.Tick(stuck, 0); // L2
            Assert(l2.Status == AutopilotStatusId.VisualRescue && l2.NewVisualRescue != null, "L1 exhaustion in pet_play must trigger L2 VisualRescue");
            Assert(Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f, "L2 VisualRescue must restore TimeDilation to 1.0x");

            // Native rescue Tab + board change auto-recovers back to Running
            var rCmd = sup.ExecuteRescueCommand(stuck, 0, "press_key", l2.NewVisualRescue!.RescueToken, "tab", null, null, null, null, null, true, "关闭弹窗");
            Assert(rCmd.Ok && bridge.Calls.Last().Op == "SimulateUINavReturn", "Native rescue Tab should invoke SimulateUINavReturn");
            now = now.AddMilliseconds(500);
            var progressed = MakeSnap(turn: 6, topActionId: "drink:cup_1", focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles());
            var rec = sup.Tick(progressed, 0);
            Assert(rec.Status == AutopilotStatusId.Running && sup.ActiveRescueToken == null, "Progress after L2 must recover to Running");

            // In pure silent solver_autopilot:
            // 1) Title screen (inMatch=false, exploration=null) with stale DialogueVisible must NEVER call CompleteDialogueReveal!
            sup.UpdateConfig(sup.Config with { BridgeMode = "solver_autopilot", EnableVisualRescue = true });
            int callsBeforeTitle = bridge.Calls.Count;
            now = now.AddMilliseconds(300);
            var titleSnap = MakeSnap(focus: MakeFocus(actorSelEnabled: false, dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 1), handles: MakeHandles(handLeft: 0, handRight: 0, comicSkip: 0), phase: "unknown");
            sup.Tick(titleSnap, 0);
            Assert(!bridge.Calls.Skip(callsBeforeTitle).Any(c => c.Op is "CompleteDialogueReveal" or "SendNextInputEvent"),
                "Title screen (inMatch=false, exploration=null) must not trigger CompleteDialogueReveal or SendNextInputEvent");

            // 2) Stalled frame in solver_autopilot must NEVER emit VisualRescue or lock into Degraded; resumes immediately on next turn!
            now = now.AddMilliseconds(300);
            var stuckAuto = MakeSnap(turn: 7, topActionId: "drink:cup_0", focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles());
            sup.Tick(stuckAuto, 0); // L0
            now = now.AddMilliseconds(1550); sup.Tick(stuckAuto, 0); // L1 #1
            now = now.AddMilliseconds(1550); sup.Tick(stuckAuto, 0); // L1 #2
            now = now.AddMilliseconds(1550); var afterBackoff = sup.Tick(stuckAuto, 0);
            Assert(afterBackoff.Status == AutopilotStatusId.Running && afterBackoff.NewVisualRescue == null,
                "Silent solver_autopilot must back off cleanly instead of triggering VisualRescue or locking into Degraded");

            now = now.AddMilliseconds(250);
            var nextTurn = MakeSnap(turn: 8, topActionId: "drink:cup_2", focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles());
            sup.Tick(nextTurn, 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA002"),
                "Silent solver_autopilot must execute immediately once game advances to turn 8");
        }

        private static byte[] ShippingHeader(bool patch)
        {
            const int pe = 0x220;
            byte[] header = new byte[4096];
            "MZ"u8.CopyTo(header);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0x3C), pe);
            "PE\0\0"u8.CopyTo(header.AsSpan(pe));
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(pe + 4), 0x8664);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(pe + 24), 0x20B);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(pe + 8), patch ? 0xE5534AB5u : 0x231E6451u);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(pe + 80), patch ? 0x93E0000u : 0x93D9000u);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(pe + 88), patch ? 0x90612E3u : 0x905DD86u);
            return header;
        }

        public static void Test_ShippingBuildReattach()
        {
            var memory = new FakeInMemoryAccessor();
            using var reader = new Ue5MemoryReader(memory);
            foreach (bool patch in new[] { false, true })
            {
                memory.WriteSegment(memory.ModuleBase, ShippingHeader(patch));
                ulong objects = memory.ModuleBase + (patch ? 0x891DB00UL : 0x8916980UL);
                ulong names = memory.ModuleBase + (patch ? 0x884FB10UL : 0x8848990UL);
                ulong block = patch ? 0x33000000UL : 0x22000000UL;
                int count = patch ? 10544 : 9748;
                string name = patch ? "NewName" : "OldName";
                memory.WriteSegment(objects, BitConverter.GetBytes(block + 0x1000));
                memory.WriteSegment(objects + 8, BitConverter.GetBytes(count));
                memory.WriteSegment(names, BitConverter.GetBytes(block));
                memory.WriteSegment(block, BitConverter.GetBytes((ushort)(name.Length << 6)));
                memory.WriteSegment(block + 2, System.Text.Encoding.ASCII.GetBytes(name));
                string report = reader.RunDiagnostics();
                Assert(reader.GameVersion == (patch ? "1.0.1.3088-UE5.8" : "1.0.0-UE5.8"), "Hello must report the attached build");
                Assert(report.Contains($"NumElements={count}, ObjectsPtr=0x{block + 0x1000:X}") &&
                    report.Contains($"FName[0]='{name}'"), $"Wrong object table or stale name cache: {report}");
                reader.Detach();
            }
        }

        public static void Test_UnsupportedShippingBuild()
        {
            var memory = new FakeInMemoryAccessor();
            using var reader = new Ue5MemoryReader(memory);
            Assert(!reader.TryAttach(out _), "Missing PE header must not default to the launch build");
            foreach (int field in new[] { 0x3C, 0x220 + 4, 0x220 + 8, 0x220 + 80, 0x220 + 88 })
            {
                byte[] header = ShippingHeader(true);
                header[field] ^= 1;
                memory.WriteSegment(memory.ModuleBase, header);
                Assert(reader.TryReadSnapshot() == null && !reader.IsAttached && reader.GameVersion == null,
                    "Mismatched PE identity must not emit a fabricated snapshot");
            }
            memory.WriteSegment(memory.ModuleBase, ShippingHeader(true));
            Assert(reader.TryAttach(out _) && reader.IsAttached, "A subsequent supported process must still attach");
        }

        public static void Test_ShippingBuildOverride()
        {
            var memory = new FakeInMemoryAccessor();
            memory.WriteSegment(memory.ModuleBase, ShippingHeader(true));
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, """{"directorCurrentTurnOffset":928,"gameVersion":"obsolete"}""");
                var adjusted = Ue5Offsets.Resolve(memory, path);
                Assert(adjusted?.GameVersion == "1.0.1.3088-UE5.8" &&
                    adjusted.DirectorCurrentTurnOffset == 928 && adjusted.GNamePoolRva == 0x884FB00 &&
                    adjusted.GUObjectArrayObjectsRva == 0x891DB00 && adjusted.GUObjectArrayNumElementsRva == 0x891DB08,
                    "A local field override must not silently restore 1.0.0 global tables");
                var unknown = ShippingHeader(true);
                unknown[0x220 + 8] ^= 1;
                memory.WriteSegment(memory.ModuleBase, unknown);
                using var reader = new Ue5MemoryReader(memory) { OffsetsPath = path };
                Assert(!reader.TryAttach(out _), "Partial overrides cannot identify unknown global tables");
                File.WriteAllText(path, "{");
                Assert(!reader.TryAttach(out string failure) && failure.Contains("offsets") && !reader.IsAttached,
                    "Invalid profile JSON must fail cleanly without emitting a stale state");
                File.WriteAllText(path, """{"GNamePoolRva":8192,"GUObjectArrayObjectsRva":12288,"GUObjectArrayNumElementsRva":12296}""");
                Assert(reader.TryAttach(out _) && reader.GameVersion == "unknown", "Explicit custom globals must still work");
            }
            finally { File.Delete(path); }
        }

        public static void Test_InProcess_MemoryAccessorAbstraction_And_Ue5MemoryReader()
        {
            var accessor = new FakeInMemoryAccessor();
            var offsets = Ue5Offsets.Default;
            // Provide zeroed GUObjectArray header at ModuleBase + GUObjectArrayObjectsRva
            accessor.WriteSegment(accessor.ModuleBase + offsets.GUObjectArrayObjectsRva, new byte[16]);

            using var reader = new Ue5MemoryReader(accessor, offsets);
            Assert(reader.TryAttach(out string msg), $"IMemoryAccessor attach failed: {msg}");
            Assert(reader.IsAttached && reader.AttachedPid == Environment.ProcessId, "In-process accessor must expose current process PID");

            // With zeroed GUObjectArray, TryReadSnapshot degrades cleanly without throwing or touching Win32 OpenProcess
            LiveSnapshot? snap = reader.TryReadSnapshot();
            Assert(snap == null || !snap.InMatch, "Zeroed memory must never fabricate an in-match snapshot");
        }

        public static void Test_Stage3_DynamicUe58Reflection_FindPropertyOffsetByName()
        {
            var accessor = new FakeInMemoryAccessor();
            var off = Ue5Offsets.Default;

            // 1. Construct synthetic GNamePool block 0 with UE 5.8 FNameEntry headers (len << 6, ASCII)
            ulong nameBlockAddr = 0x20000000UL;
            var nameBlock = new byte[512];
            void WriteFNameEntry(int compIdx, string ascii)
            {
                int byteOff = compIdx * 2;
                ushort hdr = (ushort)(ascii.Length << 6);
                Buffer.BlockCopy(BitConverter.GetBytes(hdr), 0, nameBlock, byteOff, 2);
                byte[] chars = System.Text.Encoding.ASCII.GetBytes(ascii);
                Buffer.BlockCopy(chars, 0, nameBlock, byteOff + 2, chars.Length);
            }
            WriteFNameEntry(10, "OtherProp");
            WriteFNameEntry(30, "IgnoredProp");
            WriteFNameEntry(50, "Counter");
            WriteFNameEntry(70, "WB_Choise_C");
            WriteFNameEntry(90, "BCS_HandChoiceWidget");
            accessor.WriteSegment(nameBlockAddr, nameBlock);

            // Point GNamePool.Blocks[0] -> nameBlockAddr
            accessor.WriteSegment(accessor.ModuleBase + off.GNamePoolRva + (ulong)off.GNamePoolBlocksOffset, BitConverter.GetBytes(nameBlockAddr));

            // 2. Construct synthetic UObject -> ChildClass -> ParentStruct -> FProperty linked list
            // Using binary-verified UE 5.8 offsets: ClassPrivate(+0x10), SuperStruct(+0x40), ChildProperties(+0x50),
            // FField::Next(+0x18), FField::NamePrivate(+0x20), FProperty::Offset_Internal(+0x44).
            ulong widgetObj = 0x30000000UL;
            ulong childClass = 0x30010000UL;
            ulong parentStruct = 0x30020000UL;
            ulong propOther = 0x30030000UL;
            ulong propIgnored = 0x30040000UL;
            ulong propCounter = 0x30050000UL;

            var objBuf = new byte[0x40];
            Buffer.BlockCopy(BitConverter.GetBytes(childClass), 0, objBuf, off.UObjectClassOffset, 8);
            accessor.WriteSegment(widgetObj, objBuf);

            var childClsBuf = new byte[0x80];
            Buffer.BlockCopy(BitConverter.GetBytes(70u), 0, childClsBuf, off.UObjectNameOffset, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(parentStruct), 0, childClsBuf, off.UStructSuperStructOffset, 8);
            Buffer.BlockCopy(BitConverter.GetBytes(propOther), 0, childClsBuf, off.UStructChildPropertiesOffset, 8);
            accessor.WriteSegment(childClass, childClsBuf);

            var parentClsBuf = new byte[0x80];
            Buffer.BlockCopy(BitConverter.GetBytes(90u), 0, parentClsBuf, off.UObjectNameOffset, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(propIgnored), 0, parentClsBuf, off.UStructChildPropertiesOffset, 8);
            accessor.WriteSegment(parentStruct, parentClsBuf);

            byte[] MakeProp(ulong nextPtr, uint compIdx, int propOffset)
            {
                var b = new byte[0x70];
                Buffer.BlockCopy(BitConverter.GetBytes(nextPtr), 0, b, off.FFieldNextOffset, 8);
                Buffer.BlockCopy(BitConverter.GetBytes(compIdx), 0, b, off.FFieldNamePrivateOffset, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(propOffset), 0, b, off.FPropertyOffsetInternalOffset, 4);
                return b;
            }
            accessor.WriteSegment(propOther, MakeProp(0, 10, 0x120));
            accessor.WriteSegment(propIgnored, MakeProp(propCounter, 30, 0x200));
            accessor.WriteSegment(propCounter, MakeProp(0, 50, 0x3A4));

            using var reader = new Ue5MemoryReader(accessor, off);
            Assert(reader.FindPropertyOffsetByName(widgetObj, "OtherProp") == 0x120, "Child property offset mismatch");
            Assert(reader.FindPropertyOffsetByName(widgetObj, "Counter") == 0x3A4, "Inherited SuperStruct linked FProperty 'Counter' offset must resolve to 0x3A4");
            Assert(reader.FindPropertyOffsetByName(widgetObj, "counter") == 0x3A4, "Case-insensitive lookup should resolve Counter");
            Assert(reader.FindPropertyOffsetByName(widgetObj, "NonExistentProp") == -1, "Missing property must return -1");
            Assert(reader.IsObjectSubclassOf(widgetObj, "HandChoiceWidget"), "WB_Choise_C must resolve as subclass of BCS_HandChoiceWidget via SuperStruct (+0x40)");
            Assert(!reader.IsObjectSubclassOf(widgetObj, "SettingConfirmDialog"), "Unrelated class must return false");
        }

        public static void Test_Stage3_ProcessEventWatchlist_And_ZeroMsDirtyWakeup()
        {
            DateTime now = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            var handles = MakeHandles(mainGame: 0x6000, actorSel: 0x1000, uinavPc: 0x2000, topWidget: 0x2100);
            var snap1 = MakeSnap(turn: 1, topActionId: "drink:cup_0", focus: MakeFocus(actorSelEnabled: true), handles: handles);

            // 1. First tick registers ProcessEvent watchlist pointers once & executes cup_0
            sup.TickWithDirtyFlags(snap1, 0, dirtyFlags: 0);
            Assert(bridge.SetWatchCalls == 1, $"Expected 1 SetWatchObjects sync, got {bridge.SetWatchCalls}");
            Assert(bridge.LastWatchlist.Any(w => w.Ptr == 0x6000 && w.Bit == NativeDirtyFlags.MainGame), "MainGame must be watched");
            Assert(bridge.LastWatchlist.Any(w => w.Ptr == 0x1000 && w.Bit == NativeDirtyFlags.ActorSel), "ActorSelection must be watched");
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA000"), "First cup_0 action should fire");

            // 2. 20ms later on a NEW turn WITHOUT dirtyFlags -> throttled by 130ms interval (no redundant SetWatchObjects!)
            now = now.AddMilliseconds(20);
            var snap2 = MakeSnap(turn: 2, topActionId: "drink:cup_2", focus: MakeFocus(actorSelEnabled: true), handles: handles);
            int callsBefore = bridge.Calls.Count;
            sup.TickWithDirtyFlags(snap2, 0, dirtyFlags: 0);
            Assert(bridge.SetWatchCalls == 1, "Unchanged handles must not spam SetWatchObjects");
            Assert(bridge.Calls.Count == callsBefore, "Without dirtyFlags, 20ms gap must still honor 130ms debounce");

            // 3. Same 20ms timestamp WITH ProcessEvent dirtyFlags -> fires IMMEDIATELY (0ms latency!)
            sup.TickWithDirtyFlags(snap2, 0, dirtyFlags: NativeDirtyFlags.MainGame | NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA002"),
                "ProcessEvent dirty edge on transitioned state must bypass 130ms polling delay with 0ms latency");
        }

        public static void Test_CoinIntentThroughSelection()
        {
            DateTime now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            var card = new TrickCardInstance("sk_0_8", "heaven_or_hell", "天堂地狱");
            var handles = MakeHandles(skillCards: new[] { new SkillCardActorHandle(0xB008, 0xD008, 8, card.RuleId, false) });
            var snap = MakeSnap(turn: 4, topActionId: "trick:heaven_or_hell#sk_0_8@cup_1",
                focus: MakeFocus(), handles: handles, tricks: new[] { card });
            var planned = snap.SolverTopK![0] with { Coin = new CoinIntent(true, 0.95) };
            sup.Tick(snap with { SolverTopK = new[] { planned }, FemmeCap = 30 }, 0);
            now = now.AddMilliseconds(200);
            sup.Tick(MakeSnap(turn: 4, focus: MakeFocus(), handles: handles), 0);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"), "Target from the planned action");
            var qte = new CoinFlipQteHandle(0xC002, 0xF002, 0x3A8, 9, IsHeavenOrHellQte: true);
            var spin = MakeSnap(turn: 4, focus: MakeFocus(false), handles: MakeHandles(coinFlipQte: qte), waitingAnim: true);
            Assert(!InProcessNativeSupervisor.DecideCoinFlipWantFront(spin, qte), "Changed snapshot alone would choose the opposite face");
            sup.TickWithDirtyFlags(spin, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe?.Min == 0, "Use the original face after selecting the target");
            sup.Tick(spin with { NativeHandles = MakeHandles() }, 0);
            sup.TickWithDirtyFlags(spin, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe?.Min == 6, "Next independent QTE must not inherit the previous face");
        }

        public static void Test_Stage3_CoinFlip_And_HeavenOrHell_60fpsSnipe_And_Guardrails()
        {
            DateTime now = new(2026, 12, 10, 9, 10, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            // 1. Opening CoinFlip -> arms Front window [0..5 / 15..17]
            var openQte = new CoinFlipQteHandle(0xC001, 0xF001, 0x3A4, 8, IsHeavenOrHellQte: false);
            var openSnap = MakeSnap(focus: MakeFocus(actorSelEnabled: false), handles: MakeHandles(coinFlipQte: openQte));
            sup.TickWithDirtyFlags(openSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue, "Opening CoinFlip must arm 60fps sniper");
            Assert(bridge.LastArmedSnipe!.Value is { Flipbook: 0xF001, Offset: 0x3A4, Min: 0, Max: 5, WrapMin: 15, WrapMax: 17 },
                $"Opening CoinFlip must snipe Front [0..5/15..17], got {bridge.LastArmedSnipe}");

            // 2. Heaven or Hell QTE EVEN WHILE WaitingRevealAnimation == true!
            // Player near bust (13/15) -> snipes Front Water (-3°) [0..5 / 15..17]!
            var heavenQte = new CoinFlipQteHandle(0xC002, 0xF002, 0x3A8, 9, IsHeavenOrHellQte: true);
            var dangerPlayerSnap = MakeSnap(
                turn: 3,
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(coinFlipQte: heavenQte),
                waitingAnim: true) with { PlayerDrunk = 13, PlayerCap = 15 };
            sup.TickWithDirtyFlags(dangerPlayerSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value.Min == 0 && bridge.LastArmedSnipe.Value.Max == 5 && bridge.LastArmedSnipe.Value.WrapMin == 15,
                "Near-bust Heaven-or-Hell must snipe Water (-3°) even while WaitingRevealAnimation=true");

            // 3. Heaven or Hell with EndingPlan LoseHeavyBust -> snipes Back Hell (+9°) [6..14]!
            var losePlan = EndingRoutePlanner.ComputePlan("END_040", new EndingProgressState(1, 1, 1, 50, false, false, Array.Empty<int>(), Array.Empty<string>(), 0, false, false, false, 0, false, false, false, false))
                with { Objective = TacticalObjective.LoseHeavyBust };
            var loseSnap = dangerPlayerSnap with { PlayerDrunk = 4, PlayerCap = 15, EndingPlan = losePlan };
            sup.TickWithDirtyFlags(loseSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Min: 6, Max: 14, WrapMin: -1, WrapMax: -1 },
                $"LoseHeavyBust Heaven-or-Hell must snipe Hell (+9°) [6..14], got {bridge.LastArmedSnipe}");

            // 4. SettingConfirmDialog immediately disarms sniper!
            int disarmsBefore = bridge.DisarmCount;
            var modalSnap = loseSnap with { UiFocus = MakeFocus(activeWidget: "BCS_SettingConfirmDialog", dangerModal: true) };
            sup.TickWithDirtyFlags(modalSnap, 0, 0);
            Assert(bridge.DisarmCount > disarmsBefore && !bridge.LastArmedSnipe.HasValue, "SettingConfirmDialog must disarm CoinFlip sniper immediately");

            // 5. pet_play mode lets pet explicitly pick coinflip:back (Hell +9°) -> arms [6..14]
            sup.ToggleEmergencyStop();
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "pet_play", AllowAutopilotInput = true, PetTimeoutPolicy = "wait_forever" });
            var petSnap = MakeSnap(
                turn: 4,
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(coinFlipQte: new CoinFlipQteHandle(0xC003, 0xF003, 0x3AC, 2, IsHeavenOrHellQte: true)),
                waitingAnim: true);
            var reqOut = sup.TickWithDirtyFlags(petSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(reqOut.NewDecisionRequest != null && reqOut.NewDecisionRequest.LegalActions.Any(a => a.ActionId == "coinflip:back"),
                "pet_play on Heaven-or-Hell must expose coinflip:front/back legal choices");
            var ack = sup.SubmitPetDecision(reqOut.NewDecisionRequest!.TurnToken, "coinflip:back", petSnap);
            Assert(ack.Ok, $"Pet coinflip:back decision must succeed: {ack.DetailZh}");
            sup.TickWithDirtyFlags(petSnap, 0, 0);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Flipbook: 0xF003, Min: 6, Max: 14 },
                "Pet-chosen coinflip:back must arm Hell (+9°) [6..14]");

            // 6. While same widget is fading out right after Sniped -> MUST NOT double-arm!
            int armCallsBeforeFade = bridge.Calls.Count(c => c.Op == "ArmCoinFlipSnipe");
            sup.TickWithDirtyFlags(petSnap, 0, NativeDirtyFlags.Sniped);
            Assert(bridge.Calls.Count(c => c.Op == "ArmCoinFlipSnipe") == armCallsBeforeFade,
                "Fading QTE widget after Sniped must not re-arm sniper");

            // 7. When QTE widget disappears -> auto-disarms cleanly back to IDLE
            int disarmsBeforeEnd = bridge.DisarmCount;
            var afterQteSnap = MakeSnap(turn: 4, focus: MakeFocus(actorSelEnabled: true), handles: MakeHandles(coinFlipQte: null));
            sup.TickWithDirtyFlags(afterQteSnap, 0, NativeDirtyFlags.Sniped);
            Assert(bridge.DisarmCount > disarmsBeforeEnd && !bridge.LastArmedSnipe.HasValue, "Disappearing QTE widget must leave sniper disarmed");
        }

        private static LiveSnapshot DuelSnapshot(int turn = 2) => MakeSnap(
            turn: turn, focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_MainGame_BeforeStart_V2_C"),
            handles: MakeHandles(handLeft: 0, handRight: 0, topWidget: 0x7000, handCardsWidget: 0x7000,
                duelButton: 0x7200, activeStateClass: "GA_MainGameState_SelectTrickCard_C", activeStatePhase: 1));

        public static void Test_DuelTransition()
        {
            DateTime start = new(2026, 12, 12, 22, 58, 31, DateTimeKind.Utc);
            foreach (string mode in new[] { "solver_autopilot", "pet_play" })
            {
                DateTime now = start;
                var bridge = new RecordingNativeGameBridge();
                var sup = new InProcessNativeSupervisor(bridge, () => now);
                sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = mode, AllowAutopilotInput = true });
                var hand = DuelSnapshot();
                if (mode == "pet_play")
                {
                    var request = sup.Tick(hand, 0).NewDecisionRequest!;
                    Assert(sup.SubmitPetDecision(request.TurnToken, "turn:duel", hand).Ok, "Duel should be available");
                }
                var first = sup.Tick(hand, 0);
                Assert(first.ExecutedKeySummary != null && bridge.Calls.Single().Detail.EndsWith("->0x7200"),
                    "First duel click must dispatch immediately");

                // Observed frame spacing at 2x. Cup motion changes the epoch, then focus changes after 450 ms.
                foreach (int ms in new[] { 18, 33, 48, 545, 1600, 2128 })
                {
                    now = start.AddMilliseconds(ms);
                    var moving = hand with
                    {
                        CupOrderEpoch = Math.Min(ms, 48),
                        UiFocus = MakeFocus(actorSelEnabled: false, dialogueReqId: Math.Min(ms, 545)),
                    };
                    int dirty = ms < 50 ? NativeDirtyFlags.Widget : ms == 545 ? NativeDirtyFlags.MainGame : 0;
                    var tick = sup.TickWithDirtyFlags(moving, 0, dirty);
                    Assert(tick.ExecutedKeySummary == null && tick.NewDecisionRequest == null && bridge.Calls.Count == 1,
                        $"{mode}: duel repeated or requested again at +{ms}ms");
                }
                now = now.AddMilliseconds(10);
                var glass = hand with
                {
                    UiFocus = MakeFocus(),
                    NativeHandles = hand.NativeHandles! with
                    {
                        ActiveMainGameStateClass = null, ActiveMainGameStatePhase = 2, RegisteredCupSlots = new[] { 1 }
                    }
                };
                var next = sup.TickWithDirtyFlags(glass, 0, NativeDirtyFlags.ActorSel);
                if (mode == "pet_play")
                    Assert(next.NewDecisionRequest?.LegalActions.Single().ActionId == "drink:cup_1",
                        "Pet must be offered the registered cup, not another duel");
                else
                    Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"),
                        "Phase 2 must allow the cup immediately even while the previous widget is visible");

                now = now.AddMilliseconds(200);
                var returned = sup.TickWithDirtyFlags(hand, 0, NativeDirtyFlags.MainGame);
                Assert(mode == "pet_play"
                    ? returned.NewDecisionRequest?.LegalActions.Single().ActionId == "turn:duel"
                    : returned.ExecutedKeySummary != null && bridge.Calls.Last().Detail.EndsWith("->0x7200"),
                    $"{mode}: returning from cup selection must open another hand decision even in the same turn");
            }
        }

        public static void Test_DuelRecovery()
        {
            DateTime now = new(2026, 12, 12, 23, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge { ReturnTrue = false };
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            var hand = DuelSnapshot();
            Assert(sup.Tick(hand, 0).ExecutedKeySummary == null && bridge.Calls.Count == 1, "Native rejection is not a click");
            bridge.ReturnTrue = true;
            now = now.AddMilliseconds(1550);
            Assert(sup.Tick(hand, 0).ExecutedKeySummary != null && bridge.Calls.Count == 2, "A rejected click must remain retryable");
            now = now.AddMilliseconds(100);
            sup.Tick(hand with { NativeHandles = hand.NativeHandles! with { DuelButtonCompPtr = 0 } }, 0);
            now = now.AddMilliseconds(500);
            sup.TickWithDirtyFlags(hand, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Count == 2, "A transient missing widget must not re-arm duel");
            now = now.AddSeconds(4);
            Assert(sup.Tick(hand, 0).ExecutedKeySummary != null && bridge.Calls.Count == 3,
                "If the game never consumes the click, the same hand must eventually recover");
            now = now.AddMilliseconds(20);
            sup.TickWithDirtyFlags(DuelSnapshot(turn: 3), 0, NativeDirtyFlags.MainGame);
            Assert(bridge.Calls.Count == 4, "A new turn can reuse the same button without waiting for the last turn");
        }

        public static void Test_TwoStageTurnFlow_SelectTrickCard_DuelButton_SelectGlassPlayer_And_DialogueDedup()
        {
            DateTime now = new(2026, 12, 10, 9, 30, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            var handWidgets = new[]
            {
                new HandCardWidgetHandle(0x7101, 0x7101, 0xD001, 1, "check", CanSelect: true, IsFaceDown: false),
                new HandCardWidgetHandle(0x7102, 0x7102, 0xD002, 4, "cool_off", CanSelect: false, IsFaceDown: false),
            };
            var handTricks = new[]
            {
                new TrickCardInstance("sk_0_1", "check", "查验 Lv.1", 1, 1, 0, 1),
            };

            // 1. Non-interactive ShuffleDrinksOnBoard & SelectGlassBartender -> ZERO native clicks!
            int calls0 = bridge.Calls.Count;
            var shuffleSnap = MakeSnap(
                turn: 1,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true, dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 10),
                handles: MakeHandles(handLeft: 0, handRight: 0, activeStateClass: "GA_MainGameState_ShuffleDrinksOnBoard_C", registeredCupSlots: new[] { 0, 1, 2 }));
            sup.TickWithDirtyFlags(shuffleSnap, 0, NativeDirtyFlags.MainGame);
            Assert(bridge.Calls.Count == calls0, "ShuffleDrinksOnBoard must emit 0 native actions (no cup click, no dialogue spam)");

            var femmeSnap = MakeSnap(
                turn: 1,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(handLeft: 0, handRight: 0, activeStateClass: "GA_MainGameState_SelectGlassBartender_C", registeredCupSlots: new[] { 0, 1, 2 }));
            now = now.AddMilliseconds(200);
            sup.TickWithDirtyFlags(femmeSnap, 0, NativeDirtyFlags.MainGame);
            Assert(bridge.Calls.Count == calls0, "SelectGlassBartender must emit 0 native actions");

            // 2. Stage 1 (SelectTrickCard, phase=1): solver recommends drink:cup_0 (no trick needed)
            // MUST click bottom-right 「对决」 button (0x7200) via ClickUINavComponent, NEVER SelectAndConfirmActor on a glass!
            now = now.AddMilliseconds(200);
            var stage1DuelSnap = MakeSnap(
                turn: 2,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true, activeWidget: "WB_MainGame_BeforeStart_V2_C", dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 11),
                handles: MakeHandles(
                    handLeft: 0,
                    handRight: 0,
                    topWidget: 0x7000,
                    directorAsc: 0x6500,
                    activeStateClass: "GA_MainGameState_SelectTrickCard_C",
                    activeStatePhase: 1,
                    handCardsWidget: 0x7000,
                    duelButton: 0x7200,
                    handCardWidgets: handWidgets,
                    registeredCupSlots: Array.Empty<int>()),
                tricks: handTricks);
            sup.TickWithDirtyFlags(stage1DuelSnap, 0, NativeDirtyFlags.MainGame);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x7000->0x7200"),
                $"SelectTrickCard with drink Top-1 must click Duel button 0x7200, got {bridge.Calls.Last()}");
            Assert(!bridge.Calls.Any(c => c.Op == "SelectAndConfirmActor"),
                "SelectTrickCard must NEVER call SelectAndConfirmActor on 3D cups");
            Assert(!bridge.Calls.Any(c => c.Op == "CompleteDialogueReveal"),
                "SelectTrickCard must suppress CompleteDialogueReveal");
            Assert(bridge.LastWatchlist.Any(w => w.Ptr == 0x6500 && w.Bit == NativeDirtyFlags.MainGame),
                "DirectorAscPtr must be registered in ProcessEvent watchlist");

            // 3. Stage 2 (SelectGlassPlayer, phase=2): even if SolverTopK still had a trick or multiple cups,
            // actuator skips tricks and clicks the best registered drink:cup_N via SelectAndConfirmActor!
            now = now.AddMilliseconds(50);
            var stage2GlassSnap = MakeSnap(
                turn: 2,
                topActionId: "trick:check#sk_0_1@cup_1",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(
                    handLeft: 0,
                    handRight: 0,
                    directorAsc: 0x6500,
                    activeStateClass: "GA_MainGameState_SelectGlassPlayer_C",
                    activeStatePhase: 2,
                    registeredCupSlots: new[] { 0, 1, 2 }),
                tricks: handTricks) with
            {
                SolverTopK = new[]
                {
                    new SolverAdviceItem(1, "trick:check#sk_0_1@cup_1", "查验中杯", 0.9, 0.0, 0.0, "info_gain", "测试"),
                    new SolverAdviceItem(2, "drink:cup_0", "喝左杯", 0.85, 0.0, 1.0, "safe", "测试"),
                }
            };
            sup.TickWithDirtyFlags(stage2GlassSnap, 0, NativeDirtyFlags.MainGame | NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA000"),
                $"SelectGlassPlayer must skip trick and click registered drink:cup_0 (0xA000), got {bridge.Calls.Last()}");

            // 4. Stage 1 with trick recommendation -> clicks WB_MainGame_SkillCard_C (0x7101) via ClickUINavComponent,
            // then when GA_SkillEffect_SelectGlass_CheckGlassAlcohol_C activates with registered glasses -> clicks target cup_1 (0xA001)!
            now = now.AddMilliseconds(200);
            var stage1TrickSnap = MakeSnap(
                turn: 3,
                topActionId: "trick:check#sk_0_1@cup_1",
                focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_MainGame_BeforeStart_V2_C"),
                handles: MakeHandles(
                    handLeft: 0,
                    handRight: 0,
                    topWidget: 0x7000,
                    directorAsc: 0x6500,
                    activeStateClass: "GA_MainGameState_SelectTrickCard_C",
                    activeStatePhase: 1,
                    handCardsWidget: 0x7000,
                    duelButton: 0x7200,
                    handCardWidgets: handWidgets),
                tricks: handTricks);
            sup.TickWithDirtyFlags(stage1TrickSnap, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x7000->0x7101"),
                $"SelectTrickCard with trick Top-1 must click WB_MainGame_SkillCard 0x7101, got {bridge.Calls.Last()}");

            now = now.AddMilliseconds(50);
            var skillSelectGlassSnap = MakeSnap(
                turn: 3,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(
                    handLeft: 0,
                    handRight: 0,
                    directorAsc: 0x6500,
                    activeStateClass: "GA_MainGameState_SelectTrickCard_C",
                    activeStatePhase: 1,
                    activeSkillSelectGlass: "GA_SkillEffect_SelectGlass_CheckGlassAlcohol_C",
                    registeredCupSlots: new[] { 0, 1, 2 }),
                tricks: Array.Empty<TrickCardInstance>());
            sup.TickWithDirtyFlags(skillSelectGlassSnap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"),
                $"GA_SkillEffect_SelectGlass must click armed target cup_1 (0xA001), got {bridge.Calls.Last()}");

            // 5. CompleteDialogueReveal per-requestId cooldown: rapid dirty flickers on same DialogueRequestId=99 MUST NOT spam!
            now = now.AddMilliseconds(300);
            int revealBefore = bridge.Calls.Count(c => c.Op == "CompleteDialogueReveal");
            for (int f = 0; f < 5; f++)
            {
                now = now.AddMilliseconds(25);
                var dlgFlicker = MakeSnap(
                    turn: 4,
                    phase: "round_settling",
                    focus: MakeFocus(actorSelEnabled: false, activeWidget: f % 2 == 0 ? "W_A" : "W_B", dialogueVisible: true, dialogueWaitingNext: false, dialogueReqId: 99),
                    handles: MakeHandles(handLeft: 0, handRight: 0, comicSkip: 0));
                sup.TickWithDirtyFlags(dlgFlicker, 0, NativeDirtyFlags.Dialogue);
            }
            int revealAfter = bridge.Calls.Count(c => c.Op == "CompleteDialogueReveal");
            Assert(revealAfter - revealBefore == 1,
                $"Same DialogueRequestId=99 across 5 dirty frames in 125ms must fire CompleteDialogueReveal ONCE, got {revealAfter - revealBefore}");
        }

        public static void Test_Stage3_BoolPropertyBitfieldReflection()
        {
            var accessor = new FakeInMemoryAccessor();
            var off = Ue5Offsets.Default;

            ulong nameBlockAddr = 0x22000000UL;
            var nameBlock = new byte[512];
            void WriteFName(int compIdx, string ascii)
            {
                int byteOff = compIdx * 2;
                ushort hdr = (ushort)(ascii.Length << 6);
                Buffer.BlockCopy(BitConverter.GetBytes(hdr), 0, nameBlock, byteOff, 2);
                byte[] chars = System.Text.Encoding.ASCII.GetBytes(ascii);
                Buffer.BlockCopy(chars, 0, nameBlock, byteOff + 2, chars.Length);
            }
            WriteFName(10, "bCanSelect");
            WriteFName(30, "bIsFaceDown");
            accessor.WriteSegment(nameBlockAddr, nameBlock);
            accessor.WriteSegment(accessor.ModuleBase + off.GNamePoolRva + (ulong)off.GNamePoolBlocksOffset, BitConverter.GetBytes(nameBlockAddr));

            ulong cardObj = 0x32000000UL;
            ulong clsObj = 0x32010000UL;
            ulong propCanSel = 0x32020000UL;
            ulong propFaceDown = 0x32030000UL;

            var cardBuf = new byte[0x120];
            Buffer.BlockCopy(BitConverter.GetBytes(clsObj), 0, cardBuf, off.UObjectClassOffset, 8);
            // Offset 0x100 + ByteOffset 1 = 0x101 -> bit 0x04 set (bCanSelect=true), bit 0x08 clear (bIsFaceDown=false)
            cardBuf[0x101] = 0x04;
            accessor.WriteSegment(cardObj, cardBuf);

            var clsBuf = new byte[0x80];
            Buffer.BlockCopy(BitConverter.GetBytes(propCanSel), 0, clsBuf, off.UStructChildPropertiesOffset, 8);
            accessor.WriteSegment(clsObj, clsBuf);

            byte[] MakeBoolProp(ulong nextPtr, uint compIdx, int propOffset, byte byteOffset, byte fieldMask)
            {
                var b = new byte[0x80];
                Buffer.BlockCopy(BitConverter.GetBytes(nextPtr), 0, b, off.FFieldNextOffset, 8);
                Buffer.BlockCopy(BitConverter.GetBytes(compIdx), 0, b, off.FFieldNamePrivateOffset, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(propOffset), 0, b, off.FPropertyOffsetInternalOffset, 4);
                b[0x71] = byteOffset;
                b[0x73] = fieldMask;
                return b;
            }
            accessor.WriteSegment(propCanSel, MakeBoolProp(propFaceDown, 10, 0x100, 1, 0x04));
            accessor.WriteSegment(propFaceDown, MakeBoolProp(0, 30, 0x100, 1, 0x08));

            using var reader = new Ue5MemoryReader(accessor, off);
            Assert(reader.TryReadBoolProperty(cardObj, "bCanSelect", out bool canSel) && canSel, "Expected bCanSelect=true via bitfield mask 0x04");
            Assert(reader.TryReadBoolProperty(cardObj, "bIsFaceDown", out bool faceDown) && !faceDown, "Expected bIsFaceDown=false via bitfield mask 0x08");
        }

        public static void Test_InProcess_HandLimitDiscardMode_DrawCardOverride_And_Confirm()
        {
            DateTime now = new(2026, 12, 10, 9, 50, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            // 7 cards over dynamic HandLimit=5 (required=2):
            // [0]=cool_off, [1]=check1, [2]=check2, [3]=check3, [4]=check4, [5]=breakthrough, [6]=bad_buzz
            // Optimal discards: 1x bad_buzz + 1x redundant check!
            var tricks = new[]
            {
                new TrickCardInstance("sk_0", "cool_off", "冷静 Lv.1", 1, 2, 0, 1),
                new TrickCardInstance("sk_1", "check", "查验 Lv.1", 1, 1, 0, 1),
                new TrickCardInstance("sk_2", "check", "查验 Lv.1", 1, 1, 0, 1),
                new TrickCardInstance("sk_3", "check", "查验 Lv.1", 1, 1, 0, 1),
                new TrickCardInstance("sk_4", "check", "查验 Lv.1", 1, 1, 0, 1),
                new TrickCardInstance("sk_5", "breakthrough", "打破僵局 Lv.1", 1, 4, 0, 1),
                new TrickCardInstance("sk_6", "bad_buzz", "烂醉 Lv.1", 1, IsPassive: true),
            };

            HandCardWidgetHandle[] MakeCards(bool sel0, bool sel1, bool sel6) => new[]
            {
                new HandCardWidgetHandle(0x7100, 0x7100, 0xD000, 4,   "cool_off",     CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: sel0),
                new HandCardWidgetHandle(0x7101, 0x7101, 0xD001, 1,   "check",        CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: sel1),
                new HandCardWidgetHandle(0x7102, 0x7102, 0xD002, 1,   "check",        CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x7103, 0x7103, 0xD003, 1,   "check",        CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x7104, 0x7104, 0xD004, 1,   "check",        CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x7105, 0x7105, 0xD005, 5,   "breakthrough", CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x7106, 0x7106, 0xD006, 201, "bad_buzz",     CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: sel6),
            };

            // Step 1: Active state is GA_MainGameState_DrawCard_C (normally non-interactive!),
            // with cool_off (0x7100, WRONG!) and check1 (0x7101, VALID duplicate!) pre-selected.
            // Must override DrawCard guard and DESELECT cool_off (0x7100), NOT click confirm!
            var step1 = MakeSnap(
                turn: 3,
                focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_MainGame_BeforeStart_V2_C"),
                handles: MakeHandles(
                    handLeft: 0, handRight: 0, topWidget: 0x7000,
                    activeStateClass: "GA_MainGameState_DrawCard_C",
                    handCardsWidget: 0x7000,
                    handCardsDiscard: true,
                    duelButton: 0x7200,
                    handCardWidgets: MakeCards(sel0: true, sel1: true, sel6: false),
                    discardSelectorPtr: 0x7500,
                    discardRequired: 2,
                    discardSelected: 2,
                    discardCanConfirm: true),
                tricks: tricks) with
            {
                PlayerHandLimit = 5,
                PlayerBaseHandLimit = 5,
                PlayerHandOverflowCount = 2,
                IsDiscardMode = true,
                DiscardRequiredCount = 2,
                DiscardSelectedCount = 2
            };
            sup.TickWithDirtyFlags(step1, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ToggleDiscardCard", "0x7000->0x7100"),
                $"Discard Mode must override DrawCard guard and directly toggle wrong pre-selected cool_off (0x7100), got {bridge.Calls.Last()}");

            // Step 2: cool_off deselected; check1 (0x7101) stays selected -> anti-oscillation MUST keep check1
            // and select bad_buzz (0x7106) next (instead of toggling check1 off to pick check4)!
            now = now.AddMilliseconds(50);
            var step2 = step1 with
            {
                DiscardSelectedCount = 1,
                NativeHandles = MakeHandles(
                    handLeft: 0, handRight: 0, topWidget: 0x7000,
                    activeStateClass: "GA_MainGameState_DrawCard_C",
                    handCardsWidget: 0x7000,
                    handCardsDiscard: true,
                    duelButton: 0x7200,
                    handCardWidgets: MakeCards(sel0: false, sel1: true, sel6: false),
                    discardSelectorPtr: 0x7500,
                    discardRequired: 2,
                    discardSelected: 1,
                    discardCanConfirm: false)
            };
            sup.TickWithDirtyFlags(step2, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ToggleDiscardCard", "0x7000->0x7106"),
                $"Anti-oscillation must keep equivalent check1 selected and directly toggle bad_buzz (0x7106), got {bridge.Calls.Last()}");

            // Step 3: If DiscardCanConfirm is still false (selector syncing), must NOT confirm prematurely!
            now = now.AddMilliseconds(200);
            int callsBeforeSync = bridge.Calls.Count;
            var step3NotReady = step1 with
            {
                DiscardSelectedCount = 2,
                NativeHandles = MakeHandles(
                    handLeft: 0, handRight: 0, topWidget: 0x7000,
                    activeStateClass: "GA_MainGameState_DrawCard_C",
                    handCardsWidget: 0x7000,
                    handCardsDiscard: true,
                    duelButton: 0x7200,
                    handCardWidgets: MakeCards(sel0: false, sel1: true, sel6: true),
                    discardSelectorPtr: 0x7500,
                    discardRequired: 2,
                    discardSelected: 2,
                    discardCanConfirm: false)
            };
            sup.TickWithDirtyFlags(step3NotReady, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Count == callsBeforeSync,
                "Must wait for DiscardCanConfirm=true before confirming discard");

            // Step 4: Both optimal cards (check1 + bad_buzz) selected AND DiscardCanConfirm=true -> direct ConfirmDiscard(0x7000)!
            now = now.AddMilliseconds(50);
            var step4Confirm = step3NotReady with
            {
                NativeHandles = step3NotReady.NativeHandles! with { DiscardCanConfirm = true }
            };
            sup.TickWithDirtyFlags(step4Confirm, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ConfirmDiscard", "0x7000"),
                $"Once optimal 2/2 discard cards selected & CanConfirm=true, must call native ConfirmDiscard(0x7000), got {bridge.Calls.Last()}");
            Assert(!bridge.Calls.Any(c => c.Op == "ClickUINavComponent"),
                "Native ABI v3 discard flow must bypass UINav focus fighting completely when HandCardsWidgetPtr != 0");

            // Without a direct discard handle the same right button must still accept discard confirmation.
            now = now.AddMilliseconds(200);
            sup.Tick(DuelSnapshot(turn: 3), 0);
            now = now.AddMilliseconds(40);
            var fallback = step4Confirm with { NativeHandles = step4Confirm.NativeHandles! with { HandCardsWidgetPtr = 0 } };
            var discard = sup.TickWithDirtyFlags(fallback, 0, NativeDirtyFlags.Widget);
            Assert(discard.ExecutedKeySummary?.Contains("确认弃牌") == true &&
                bridge.Calls.Count(c => c.Op == "ClickUINavComponent" && c.Detail.EndsWith("->0x7200")) == 2,
                "A pending duel must not consume the discard confirmation that shares its button");
        }

        public static void Test_InProcess_DoubleFist_ExactLiveBug_BellOfConfusion_All4Skills_And_AntiSpam()
        {
            // 0. Ability classification guardrail: ONLY the 4 WaitSelectForSkill abilities match!
            Assert(Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlass_CheckGlassAlcohol_C"), "CheckGlassAlcohol must match");
            Assert(Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlass_MultiplyAlcohol_C"), "MultiplyAlcohol must match");
            Assert(Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlass_RemoveGlass_C"), "RemoveGlass must match");
            Assert(Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip_C"), "ChangeDrinkByCoinflip must match");
            Assert(!Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlassTwice_C"), "Double-Fist SelectGlassTwice MUST NOT match targeted skill glass");
            Assert(!Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SelectGlassTwice_Fam_C"), "Bell of Confusion SelectGlassTwice_Fam MUST NOT match targeted skill glass");
            Assert(!Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_SkillEffect_SkipSelectGlass_C"), "SkipSelectGlass MUST NOT match targeted skill glass");
            Assert(!Ue5MemoryReader.IsTargetedSkillSelectGlassAbility("GA_Fam_SelectGlass_C"), "GA_Fam_SelectGlass MUST NOT match targeted skill glass");

            DateTime now = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            // 1. EXACT LIVE BUG REPRODUCTION:
            // Left=+18° (+9°×2 Revealed poison trap!), Mid=-3° (Deduced Water), Right=-3° (Deduced Water).
            // Player just cast Double-Fist -> GA_SkillEffect_SelectGlassTwice_C is active alongside GA_MainGameState_SelectGlassPlayer_C!
            // MUST drink Mid (0xA001) then Right (0xA002), NEVER blindly drink Left (+18° 0xA000)!
            var poisonCups = new[]
            {
                new CupPosterior(0, false, 9, 18, 18.0, 1.0, 1.0, new Dictionary<int, double> { [18] = 1.0 }, CupKnowledgeSource.Revealed),
                new CupPosterior(1, false, -3, -3, -3.0, 0.0, 0.0, new Dictionary<int, double> { [-3] = 1.0 }, CupKnowledgeSource.Deduced),
                new CupPosterior(2, false, -3, -3, -3.0, 0.0, 0.0, new Dictionary<int, double> { [-3] = 1.0 }, CupKnowledgeSource.Deduced),
            };
            var doubleFistCup1Snap = MakeSnap(
                turn: 2,
                topActionId: "drink:cup_1",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(
                    handLeft: 0, handRight: 0,
                    activeStateClass: "GA_MainGameState_SelectGlassPlayer_C",
                    activeStatePhase: 2,
                    activeSkillSelectGlass: "GA_SkillEffect_SelectGlassTwice_C",
                    registeredCupSlots: new[] { 0, 1, 2 })) with
            {
                PlayerDrunk = 12,
                PlayerCap = 20,
                FemmeDrunk = 10,
                FemmeCap = 20,
                CupPosteriors = poisonCups,
                CupMultipliers = new Dictionary<int, int> { [0] = 2, [1] = 1, [2] = 1 },
                RemainingPool = new[] { new BottleSpec("hellspirytus", "地狱生命之水", 9), new BottleSpec("water", "水", -3), new BottleSpec("water", "水", -3) },
                ForcedDrinksRemaining = 2
            };
            sup.TickWithDirtyFlags(doubleFistCup1Snap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"),
                $"Double-Fist Cup #1 MUST drink Mid Water (0xA001), NEVER +18° Left (0xA000)! Got {bridge.Calls.Last()}");

            // Cup #2 after Mid consumed: only Left (+18°) and Right (-3°) remain -> MUST drink Right (0xA002)!
            now = now.AddMilliseconds(200);
            var poisonCupsAfterMid = new[]
            {
                poisonCups[0],
                poisonCups[1] with { Consumed = true },
                poisonCups[2]
            };
            var doubleFistCup2Snap = doubleFistCup1Snap with
            {
                PlayerDrunk = 9,
                CupPosteriors = poisonCupsAfterMid,
                RemainingPool = new[] { new BottleSpec("hellspirytus", "地狱生命之水", 9), new BottleSpec("water", "水", -3) },
                ForcedDrinksRemaining = 1,
                SolverTopK = new[] { new SolverAdviceItem(1, "drink:cup_2", "喝右杯", 0.99, 0.0, -3.0, "safe", "留+18给梵") },
                NativeHandles = doubleFistCup1Snap.NativeHandles! with
                {
                    ActiveSkillSelectGlassClass = null,
                    RegisteredCupSlots = new[] { 0, 2 }
                }
            };
            sup.TickWithDirtyFlags(doubleFistCup2Snap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA002"),
                $"Double-Fist Cup #2 MUST drink Right Water (0xA002), leaving +18° Left for Femme! Got {bridge.Calls.Last()}");

            // 2. Bell of Confusion (GA_SkillEffect_SelectGlassTwice_Fam_C): MUST NOT hijack into candidates[0] (+18° Left)!
            now = now.AddMilliseconds(250);
            var bellSnap = doubleFistCup1Snap with
            {
                Turn = 3,
                ForcedDrinksRemaining = 1,
                PendingOpponentForcedDrinks = 2,
                NativeHandles = doubleFistCup1Snap.NativeHandles! with
                {
                    ActiveSkillSelectGlassClass = "GA_SkillEffect_SelectGlassTwice_Fam_C"
                }
            };
            sup.TickWithDirtyFlags(bellSnap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"),
                $"Bell of Confusion MUST drink safe Mid Water (0xA001), NEVER hijack to +18° Left! Got {bridge.Calls.Last()}");

            // 3. Heaven or Hell (GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip_C) with NO _pendingTrickTarget:
            // Player 13/15, Left=-3° Water (Revealed), Mid=+9° (Revealed), Right=+9° (Revealed) -> MUST NOT overwrite Left Water!
            now = now.AddMilliseconds(250);
            var heavenSnap = MakeSnap(
                turn: 4,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(
                    handLeft: 0, handRight: 0,
                    activeStateClass: "GA_MainGameState_SelectTrickCard_C",
                    activeStatePhase: 1,
                    activeSkillSelectGlass: "GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip_C",
                    registeredCupSlots: new[] { 0, 1, 2 })) with
            {
                PlayerDrunk = 13,
                PlayerCap = 15,
                FemmeDrunk = 4,
                FemmeCap = 20,
                CupPosteriors = new[]
                {
                    new CupPosterior(0, false, -3, -3, -3.0, 0.0, 0.0, new Dictionary<int, double> { [-3] = 1.0 }, CupKnowledgeSource.Revealed),
                    new CupPosterior(1, false, 9, 9, 9.0, 1.0, 0.0, new Dictionary<int, double> { [9] = 1.0 }, CupKnowledgeSource.Revealed),
                    new CupPosterior(2, false, 9, 9, 9.0, 1.0, 0.0, new Dictionary<int, double> { [9] = 1.0 }, CupKnowledgeSource.Revealed),
                },
                RemainingPool = new[] { new BottleSpec("water", "水", -3), new BottleSpec("hellspirytus", "地狱生命之水", 9), new BottleSpec("hellspirytus", "地狱生命之水", 9) }
            };
            sup.TickWithDirtyFlags(heavenSnap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last().Op == "SelectAndConfirmActor" && bridge.Calls.Last().Detail != "0x1000->0xA000",
                $"Heaven or Hell without pending target MUST NOT blindly pick Left Water (0xA000)! Got {bridge.Calls.Last()}");

            // 4. Demon's Blessing (GA_SkillEffect_SelectGlass_MultiplyAlcohol_C) without pending target:
            // Near-bust 14/16 vs Femme 2/40 with Left=+9°, Mid=-3° Water, Right=+9° -> MUST pick Mid Water (0xA001) to self-heal!
            now = now.AddMilliseconds(250);
            var blessSnap = heavenSnap with
            {
                Turn = 5,
                PlayerDrunk = 14,
                PlayerCap = 16,
                FemmeDrunk = 2,
                FemmeCap = 40,
                CupPosteriors = new[]
                {
                    new CupPosterior(0, false, 9, 9, 9.0, 1.0, 0.0, new Dictionary<int, double> { [9] = 1.0 }, CupKnowledgeSource.Revealed),
                    new CupPosterior(1, false, -3, -3, -3.0, 0.0, 0.0, new Dictionary<int, double> { [-3] = 1.0 }, CupKnowledgeSource.Revealed),
                    new CupPosterior(2, false, 9, 9, 9.0, 1.0, 0.0, new Dictionary<int, double> { [9] = 1.0 }, CupKnowledgeSource.Deduced),
                },
                NativeHandles = heavenSnap.NativeHandles! with
                {
                    ActiveSkillSelectGlassClass = "GA_SkillEffect_SelectGlass_MultiplyAlcohol_C"
                }
            };
            sup.TickWithDirtyFlags(blessSnap, 0, NativeDirtyFlags.ActorSel);
            Assert(bridge.Calls.Last() == ("SelectAndConfirmActor", "0x1000->0xA001"),
                $"Near-bust Demon's Blessing without pending target MUST pick Mid Water (0xA001) for self-heal! Got {bridge.Calls.Last()}");

            // 5. Same-action rapid-fire anti-spam: 4 dirty=0x20 frames in 40ms with fluctuating DialogueRequestId
            // on the SAME actionKey MUST only click ONCE (never 4x in 40ms)!
            now = now.AddMilliseconds(600);
            int clicksBefore = bridge.Calls.Count(c => c.Op == "ClickUINavComponent");
            for (int f = 0; f < 4; f++)
            {
                now = now.AddMilliseconds(12);
                var spamSnap = MakeSnap(
                    turn: 6,
                    topActionId: "rack:confirm",
                    phase: "bottle_rack_setup",
                    rack: new BottleRackPreview(new[] { new BottleSpec("water", "水", -3) }, 10, 5, true),
                    focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_Choise_C", dialogueVisible: true, dialogueReqId: 50 + f),
                    handles: MakeHandles(handLeft: 0x2110, handRight: 0x2120));
                sup.TickWithDirtyFlags(spamSnap, 0, NativeDirtyFlags.Dialogue);
            }
            int clicksAfter = bridge.Calls.Count(c => c.Op == "ClickUINavComponent");
            Assert(clicksAfter - clicksBefore == 1,
                $"Same actionKey across 4 dirty dialogue flickers in 48ms must fire ONLY ONCE, got {clicksAfter - clicksBefore}");
        }

        public static void Test_Stage3_CoinFlip_TargetsDirectorAsc_Clamps1xTimeDilation_And_SyncsFiredState()
        {
            DateTime now = new(2026, 12, 11, 9, 15, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig
            {
                BridgeMode = "solver_autopilot",
                AllowAutopilotInput = true,
                TimeDilation = 5.0
            });

            // 1. Running outside QTE -> applies 5.0x time dilation
            var normalSnap = MakeSnap(
                turn: 1,
                topActionId: "drink:cup_0",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(playerActor: 0x7000, directorAsc: 0xD100, handLeft: 0, handRight: 0));
            sup.TickWithDirtyFlags(normalSnap, 0, 0);
            Assert(Math.Abs(bridge.LastTimeDilation - 5.0f) < 0.01f,
                $"Outside QTE must run at 5.0x, got {bridge.LastTimeDilation}");

            // 2. Heaven-or-Hell QTE with DirectorAscPtr (and OwnerAscPtr == 0):
            //    MUST target DirectorAscPtr (0xD100, isActor=false) — NEVER PlayerActorPtr (0x7000, isActor=true)!
            //    MUST clamp TimeDilation to 1.0x for frame-accurate 60fps sniping!
            now = now.AddMilliseconds(250);
            var qteDirector = new CoinFlipQteHandle(0xC101, 0xF101, 0x3A4, 8, IsHeavenOrHellQte: true, OwnerAscPtr: 0);
            var qteSnap = MakeSnap(
                turn: 2,
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(playerActor: 0x7000, directorAsc: 0xD100, coinFlipQte: qteDirector),
                waitingAnim: true) with { PlayerDrunk = 13, PlayerCap = 15 };
            sup.TickWithDirtyFlags(qteSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue, "QTE must arm sniper");
            Assert(bridge.LastArmedSnipe!.Value is { Target: 0xD100, IsActor: false, Min: 0, Max: 5, WrapMin: 15, WrapMax: 17 },
                $"QTE must target DirectorAscPtr (0xD100, isActor=false), NEVER PlayerActorPtr! Got {bridge.LastArmedSnipe}");
            Assert(Math.Abs(bridge.LastTimeDilation - 1.0f) < 0.01f && Math.Abs(sup.AppliedTimeDilation - 1.0f) < 0.01f,
                $"Active QTE must clamp TimeDilation to 1.0x, got bridge={bridge.LastTimeDilation}, sup={sup.AppliedTimeDilation}");

            // 3. Explicit OwnerAscPtr takes highest priority over DirectorAscPtr & PlayerActorPtr
            now = now.AddMilliseconds(50);
            var qteOwner = new CoinFlipQteHandle(0xC102, 0xF102, 0x3A8, 4, IsHeavenOrHellQte: false, OwnerAscPtr: 0xD200);
            var qteOwnerSnap = MakeSnap(
                turn: 2,
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(playerActor: 0x7000, directorAsc: 0xD100, coinFlipQte: qteOwner));
            sup.TickWithDirtyFlags(qteOwnerSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Target: 0xD200, IsActor: false },
                $"Explicit OwnerAscPtr (0xD200, isActor=false) must take top priority, got {bridge.LastArmedSnipe}");

            // 4. Synchronous C++ snipe completion detected via GetRuntimeStats (CoinFlipSnipeState == 2, LastSnipedFrame == 3)
            //    even without DirtyFlags.Sniped -> locks _firedCoinFlipSig without double-arming and reports hit frame!
            int armCallsBefore = bridge.Calls.Count(c => c.Op == "ArmCoinFlipSnipe");
            bridge.OverrideSnipeState = 2;
            bridge.OverrideLastSnipedFrame = 3;
            var firedOut = sup.TickWithDirtyFlags(qteOwnerSnap, 0, dirtyFlags: 0);
            Assert(bridge.Calls.Count(c => c.Op == "ArmCoinFlipSnipe") == armCallsBefore,
                "Fired QTE (CoinFlipSnipeState==2) must NEVER double-arm");
            Assert(firedOut.DetailZh.Contains("命中第 3 帧", StringComparison.Ordinal),
                $"Fired status should include sniped frame telemetry, got '{firedOut.DetailZh}'");

            // 5. Once CoinFlipQte disappears (ability ended / result banner appeared) -> disarms & restores 5.0x speed!
            now = now.AddMilliseconds(250);
            bridge.OverrideSnipeState = null;
            bridge.OverrideLastSnipedFrame = -1;
            int disarmsBefore = bridge.DisarmCount;
            var postSnap = MakeSnap(
                turn: 3,
                topActionId: "drink:cup_1",
                focus: MakeFocus(actorSelEnabled: true),
                handles: MakeHandles(playerActor: 0x7000, directorAsc: 0xD100, coinFlipQte: null, handLeft: 0, handRight: 0));
            sup.TickWithDirtyFlags(postSnap, 0, 0);
            Assert(bridge.DisarmCount > disarmsBefore && !bridge.LastArmedSnipe.HasValue,
                "Post-QTE tick must disarm sniper cleanly");
            Assert(Math.Abs(bridge.LastTimeDilation - 5.0f) < 0.01f && Math.Abs(sup.AppliedTimeDilation - 5.0f) < 0.01f,
                $"Post-QTE tick must restore 5.0x TimeDilation, got bridge={bridge.LastTimeDilation}, sup={sup.AppliedTimeDilation}");
        }

        public static void Test_InProcess_DiscardMode_ExactDataAssetPtrAlignment_NoLastCardBias_And_UINavFallback()
        {
            DateTime now = new(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            // 7 cards over HandLimit=5 (required=2) under Brain Fog (+20 temp req):
            // [0]=check(0xD001), [1]=check(0xD002), [2]=double_fist(0xD003), [3]=demons_liver(0xD004, 3t),
            // [4]=bell_of_confusion(0xD005), [5]=demons_blessing(0xD006), [6]=cool_off(0xD007) at LAST slot!
            // Widgets intentionally ordered differently from PlayerTricks to verify exact DataAssetPtr pointer-identity binding!
            var tricks = new[]
            {
                new TrickCardInstance("sk_0", "check", "查验 Lv.1", 1, 1, 0, 1, DataAssetPtr: 0xD001),
                new TrickCardInstance("sk_1", "check", "查验 Lv.1", 1, 1, 0, 1, DataAssetPtr: 0xD002),
                new TrickCardInstance("sk_2", "double_fist", "双杯双饮 Lv.1", 1, 6, 0, 1, DataAssetPtr: 0xD003),
                new TrickCardInstance("sk_3", "demons_liver", "恶魔之肝 Lv.1", 1, IsPassive: true, AutoRemoveRemainTurn: 3, DataAssetPtr: 0xD004),
                new TrickCardInstance("sk_4", "bell_of_confusion", "错乱之钟 Lv.1", 1, 4, 0, 1, DataAssetPtr: 0xD005),
                new TrickCardInstance("sk_5", "demons_blessing", "恶魔的祝福 Lv.1", 1, 3, 0, 1, DataAssetPtr: 0xD006),
                new TrickCardInstance("sk_6", "cool_off", "冷静 Lv.1", 1, 2, 0, 1, DataAssetPtr: 0xD007),
            };

            HandCardWidgetHandle[] MakeAlignedWidgets(bool selChk0, bool selChk1) => new[]
            {
                new HandCardWidgetHandle(0x8106, 0x8106, 0xD007, 4,   "cool_off",          CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x8100, 0x8100, 0xD001, 1,   "check",             CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: selChk0),
                new HandCardWidgetHandle(0x8102, 0x8102, 0xD003, 9,   "double_fist",       CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x8101, 0x8101, 0xD002, 1,   "check",             CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: selChk1),
                new HandCardWidgetHandle(0x8103, 0x8103, 0xD004, 101, "demons_liver",      CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x8104, 0x8104, 0xD005, 8,   "bell_of_confusion", CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
                new HandCardWidgetHandle(0x8105, 0x8105, 0xD006, 2,   "demons_blessing",   CanSelect: true, IsFaceDown: false, IsSelectedForDiscard: false),
            };

            var snap1 = MakeSnap(
                turn: 4,
                focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_MainGame_BeforeStart_V2_C"),
                handles: MakeHandles(
                    handLeft: 0, handRight: 0, topWidget: 0x7000,
                    activeStateClass: "GA_MainGameState_DrawCard_C",
                    handCardsWidget: 0x7000,
                    handCardsDiscard: true,
                    duelButton: 0x7200,
                    handCardWidgets: MakeAlignedWidgets(selChk0: false, selChk1: false),
                    discardSelectorPtr: 0x7500,
                    discardRequired: 2,
                    discardSelected: 0,
                    discardCanConfirm: false),
                tricks: tricks) with
            {
                PlayerDrunk = 10,
                PlayerCap = 24,
                ActiveRule = new ActiveFemmeRule("brain_fog", "头脑昏沉"),
                RequiredAlcoholAddition = 20,
                PlayerHandLimit = 5,
                PlayerBaseHandLimit = 5,
                PlayerHandOverflowCount = 2,
                IsDiscardMode = true,
                DiscardRequiredCount = 2,
                DiscardSelectedCount = 0
            };

            // Step 1: Must pick check#0 (0x8100 via exact DataAssetPtr 0xD001), NEVER last card cool_off (0x8106) or double_fist (0x8102)!
            sup.TickWithDirtyFlags(snap1, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ToggleDiscardCard", "0x7000->0x8100"),
                $"Brain Fog + exact DataAssetPtr alignment must discard check#0 (0x8100) first (left-to-right, no last-card bias), got {bridge.Calls.Last()}");

            // Step 2: With check#0 selected -> must pick check#1 (0x8101 via DataAssetPtr 0xD002)!
            now = now.AddMilliseconds(60);
            var snap2 = snap1 with
            {
                DiscardSelectedCount = 1,
                NativeHandles = snap1.NativeHandles! with
                {
                    HandCardWidgets = MakeAlignedWidgets(selChk0: true, selChk1: false),
                    DiscardSelectedCount = 1
                }
            };
            sup.TickWithDirtyFlags(snap2, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ToggleDiscardCard", "0x7000->0x8101"),
                $"Second discard pick must be check#1 (0x8101), never double_fist/cool_off/last card, got {bridge.Calls.Last()}");

            // Step 3: Confirm via native ConfirmDiscard(0x7000) with zero UINav clicks
            now = now.AddMilliseconds(60);
            var snap3 = snap1 with
            {
                DiscardSelectedCount = 2,
                NativeHandles = snap1.NativeHandles! with
                {
                    HandCardWidgets = MakeAlignedWidgets(selChk0: true, selChk1: true),
                    DiscardSelectedCount = 2,
                    DiscardCanConfirm = true
                }
            };
            sup.TickWithDirtyFlags(snap3, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ConfirmDiscard", "0x7000"),
                $"Confirm must call direct native ConfirmDiscard(0x7000), got {bridge.Calls.Last()}");
            Assert(!bridge.Calls.Any(c => c.Op == "ClickUINavComponent"),
                "Direct native discard flow must emit 0 ClickUINavComponent calls");

            // Step 4: Graceful fallback when HandCardsWidgetPtr == 0 -> uses ClickUINavComponent on DuelButtonCompPtr
            now = now.AddMilliseconds(250);
            var fallbackSnap = snap3 with
            {
                Turn = 5,
                NativeHandles = snap3.NativeHandles! with { HandCardsWidgetPtr = 0 }
            };
            sup.TickWithDirtyFlags(fallbackSnap, 0, NativeDirtyFlags.Widget);
            Assert(bridge.Calls.Last() == ("ClickUINavComponent", "0x2000:0x7000->0x7200"),
                $"Fallback when HandCardsWidgetPtr==0 must use ClickUINavComponent, got {bridge.Calls.Last()}");

            // Step 5: Verify EvaluateDiscardPlan deterministic left-to-right duplicate ordering (no last-card bias)
            // and RemainingTurns valuation on Demon's Liver (3 turns > 1 turn)!
            var dupState = new TableState(
                RoundIndex: 4, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 30, HandTricks: new[]
                {
                    new TrickCardInstance("c_0", "check", "查验 Lv.1", 1, 1, 0, 1),
                    new TrickCardInstance("c_1", "check", "查验 Lv.1", 1, 1, 0, 1),
                    new TrickCardInstance("c_2", "check", "查验 Lv.1", 1, 1, 0, 1),
                    new TrickCardInstance("lv_1", "demons_liver", "恶魔之肝 Lv.1", 1, IsPassive: true, AutoRemoveRemainTurn: 1),
                    new TrickCardInstance("lv_3", "demons_liver", "恶魔之肝 Lv.1", 1, IsPassive: true, AutoRemoveRemainTurn: 3),
                    new TrickCardInstance("df_last", "double_fist", "双杯双饮 Lv.1", 1, 5, 0, 1),
                }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 30),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                PlayerHandLimit: 5);
            DiscardPlan dupPlan = ExpectiminimaxSolver.EvaluateDiscardPlan(dupState, requiredDiscardCount: 1);
            Assert(dupPlan.RankedDiscardFirst[0].HandIndex == 0 && dupPlan.RankedDiscardFirst[0].RuleId == "check",
                $"Exact duplicate Checks must pick lowest index (0) first instead of last-card bias, got idx={dupPlan.RankedDiscardFirst[0].HandIndex} ({dupPlan.RankedDiscardFirst[0].RuleId})");
            double lv1Keep = dupPlan.RankedDiscardFirst.First(x => x.InstanceId == "lv_1").KeepValue;
            double lv3Keep = dupPlan.RankedDiscardFirst.First(x => x.InstanceId == "lv_3").KeepValue;
            Assert(lv3Keep > lv1Keep + 10.0,
                $"3-turn Demon's Liver must outrank 1-turn Demon's Liver: 3t={lv3Keep}, 1t={lv1Keep}");
        }

        public static void Test_Stage3_CoinFlip_WinOverkill_WinFirstSafety_And_DemonsDecree()
        {
            DateTime now = new(2026, 12, 11, 10, 20, 0, DateTimeKind.Utc);
            var bridge = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(bridge, () => now);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });

            var overkillPlan = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 3))
                with { Objective = TacticalObjective.WinOverkill };

            // 1. Safe Player (10/30, margin=20) vs Femme 30/40 (overkillGap=20 <= 28) -> snipes Back (Hell +9°) [6..14]!
            var safeSnap = MakeSnap(
                turn: 1,
                focus: MakeFocus(actorSelEnabled: false),
                handles: MakeHandles(
                    directorAsc: 0xD100,
                    coinFlipQte: new CoinFlipQteHandle(0xC201, 0xF201, 0x3A4, 2, IsHeavenOrHellQte: true)),
                waitingAnim: true) with
            {
                PlayerDrunk = 10,
                PlayerCap = 30,
                FemmeDrunk = 30,
                FemmeCap = 40,
                OverkillMargin = 10,
                EndingPlan = overkillPlan
            };
            sup.TickWithDirtyFlags(safeSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Min: 6, Max: 14, WrapMin: -1 },
                $"Safe WinOverkill Heaven-or-Hell must snipe Back Hell (+9°) [6..14], got {bridge.LastArmedSnipe}");

            // 2. Near-bust Player (29/30!) vs Femme 39/40 under WinOverkill -> Win-First safety MUST snipe Front Water (-3°)!
            now = now.AddMilliseconds(200);
            var nearBustSnap = safeSnap with
            {
                Turn = 2,
                PlayerDrunk = 29,
                PlayerCap = 30,
                FemmeDrunk = 39,
                FemmeCap = 40,
                NativeHandles = MakeHandles(
                    directorAsc: 0xD100,
                    coinFlipQte: new CoinFlipQteHandle(0xC202, 0xF202, 0x3A4, 8, IsHeavenOrHellQte: true))
            };
            sup.TickWithDirtyFlags(nearBustSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Min: 0, Max: 5, WrapMin: 15, WrapMax: 17 },
                $"Near-bust 29/30 under WinOverkill must prioritize survival & snipe Front Water (-3°), got {bridge.LastArmedSnipe}");

            // 3. Safe Player (10/30) under Demon's Decree + WinOverkill -> Water inverts to +3° on Femme while Hell heals her -9°,
            //    so MUST snipe Front Water (-3°), NEVER Back Hell (+9°)!
            now = now.AddMilliseconds(200);
            var decreeSnap = safeSnap with
            {
                Turn = 3,
                ActiveRule = new ActiveFemmeRule("demons_decree", "恶魔法令"),
                NativeHandles = MakeHandles(
                    directorAsc: 0xD100,
                    coinFlipQte: new CoinFlipQteHandle(0xC203, 0xF203, 0x3A4, 8, IsHeavenOrHellQte: true))
            };
            sup.TickWithDirtyFlags(decreeSnap, 0, NativeDirtyFlags.CoinFlip);
            Assert(bridge.LastArmedSnipe.HasValue && bridge.LastArmedSnipe.Value is { Min: 0, Max: 5, WrapMin: 15, WrapMax: 17 },
                $"Demon's Decree under WinOverkill must snipe Front Water (+3° to Femme), got {bridge.LastArmedSnipe}");
        }
    }
}

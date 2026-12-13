using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;

namespace Dgr.Solver.Tests
{
    internal static partial class Program
    {
        private static int _passed;
        private static int _failed;

        public static int Main(string[] args)
        {
            if (args is ["--stage-loopback", var discovery, var version])
                return InProcessNativeTests.RunStageLoopback(discovery, version);
            Run("1. Multi-degree posterior under Triple rule (ss_cn_2/4 exact scenario)", Test_Posterior_MultiDegreeAndTripleRule);
            Run("2. Perspective isolation & exact Bayesian deduction (no cheating)", Test_Posterior_ExactBayesianDeductionAndNoCheating);
            Run("3. Shuffle/Epoch bump invalidates stale private cup memory", Test_Posterior_ShuffleInvalidatesStaleMemory);
            Run("4. Inspect Lv.1 VOI strictly beats blind drink + SpendsOnly check", Test_InspectTrick_ValueOfInformationBeatsBlindDrink);
            Run("5. Drunkenness gate blocks Inspect Lv.1 when drunk < MinDrunkReq", Test_InspectTrick_DrunkennessGateEnforced);
            Run("6. Stab-hand (-3) turns 0% bust board into 100% exact win", Test_StabHandTrick_SavesFromGuaranteedBust);
            Run("7. LethalCondition (>= Cap vs > Cap) toggle works cleanly", Test_LethalCondition_SwitchableForDec8);
            Run("8. Unmodeled new trick degrades safely without crashing", Test_UnknownTrickFallback_DoesNotCrash);
            Run("9. BottleRackSetup phase prefers free reroll on fatal lineup", Test_BottleRackPhase_PrefersRerollWhenFatal);
            Run("10. 5-cup + 2-trick search respects budget guardrail swiftly", Test_FiveCupPerformance_UnderBudget);
            Run("11. DecisionValidator enforces 5-layer anti-hallucination guardrail", Test_DecisionValidator_FiveLayerAntiHallucination);
            Run("12. OfflineActionPicker never chooses guaranteed suicide over survival", Test_OfflineActionPicker_NeverPicksGuaranteedSuicide);
            Run("13. Transposition key distinguishes seat Coins for coin-gated tricks", Test_Solver_TranspositionKeyRespectsCoins);
            Run("14. Tight node budget activates honest Monte Carlo fallback", Test_Solver_MonteCarloFallbackOnNodeBudget);
            Run("15. Full v1.0.0 catalog registers 12 drinks, 10+2 tricks, 18 Femme rules", Test_Catalog_CompleteLaunchDayCoverage);
            Run("16. Water (-3) reduces intoxication and clamps at 0 floor", Test_WaterNegativeProof_AndZeroFloorClamp);
            Run("17. Cool Off (-8 drunk, -3 permanent Cap) saves from bust", Test_CoolOff_DrunkAndPermanentCapPenalty);
            Run("18. Demon's Blessing (2x-5x) multiplies target cup ABV", Test_DemonsBlessing_MultipliesTargetCup);
            Run("19. Pukey Kiss (OffsetFromAlcoholMax -4) redirects gain onto Femme", Test_PukeyKiss_DynamicOffsetThresholdAndRedirect);
            Run("20. Breakthrough smashes lethal cup and skips player drink", Test_Breakthrough_SmashesFatalCup);
            Run("21. Brain Fog (+20 req) and Trick Tax gate trick legality", Test_BrainFog_And_TrickTax_Gates);
            Run("22. Demon's Decree (invert Femme alcohol) and Last Call (Overkill-only + Cap-6 reset)", Test_DemonsDecree_And_LastCall);
            Run("23. 3-cup pick-1-each discards 3rd glass (live 16/19 + 2x Check board)", Test_ThreeCupTray_DiscardThirdGlass_LiveBoardCalibration);
            Run("24. Half-played tray (FemmeActedThisTray=true) ends after Player picks", Test_HalfPlayedTray_EndsAfterSecondSeatPicks);
            Run("25. Dynamic GetEffectiveTrickRank (SkillItemRanks + Blessed Soul -3 + Brain Fog +20)", Test_Ghidra_DynamicEffectiveTrickRank);
            Run("26. Exact CanUseTrick 8-state EBCS_TrickUseDenyReason verification", Test_Ghidra_CanUseTrickEightStates);
            Run("27. Exact 0x144DA7430 Demon's Liver & Bad Buzz rules on positive drinks vs Water", Test_Ghidra_PassiveModifiersOnPositiveAndWater);
            Run("28. All 8 passive asset IDs (101..104, 201..204) & verified Cool Off Lv.1..MAX text", Test_Ghidra_PassiveAssetIdsAndEffectDescriptions);
            Run("29. Dynamic Cool Off Lv.2 (-8/-2) vs Lv.1 (-8/-3) inside Expectiminimax", Test_Ghidra_DynamicCoolOffRankInSearch);
            Run("30. Trick Tax coin cost never double-charged across card & table state", Test_Ghidra_TrickTaxNoDoubleCharge);
            Run("31. Heaven or Hell transforms 1 cup without forcing drink + branches exact prior", Test_HeavenOrHell_OptionalDrinkAndExactPrior);
            Run("32. Diverse-First Top-3 shows distinct strategies instead of 3 symmetric cup copies", Test_DiverseTopK_NoSymmetryFlooding);
            Run("33. Smooth card retention saves upgraded Check on safe 0%-bust Round 1 tray", Test_SafeOpening_SavesUpgradedCheckWhenNoBustRisk);
            Run("34. Bell of Confusion keeps Player's own 1-cup pick then forces Femme to drink 2", Test_BellOfConfusion_PlayerPicksOneThenFemmeDrinksTwo);
            Run("35. Doping scales strictly by GlassesDrunkThisMatch (0=waste, 4=massive 2-turn shield)", Test_Doping_ExactDrinkCountScalingAndLeafCarryover);
            Run("36. Resetting Shot replaces other active tricks while preserving passives", Test_ResettingShot_OverwritesOtherActiveTricks);
            Run("37. Pukey Kiss Lv.MAX retains 3 future Checks and applies Player Liver before transfer", Test_PukeyKiss_RetainsLevelChecksAndAppliesOwnLiver);
            Run("38. Double-Fist drinks two safe 1-proof cups to force Femme onto lethal 5-proof cup", Test_DoubleFist_ForcesLethalThirdCupOntoFemme);
            Run("39. Demon's Blessing boosts Water (-3->-15) and traps CanonicalScripted Femme on 3-cup tray", Test_DemonsBlessing_WaterBoostAndCanonicalFemmeTrap);
            Run("40. Reverse Glass Select (+0x2C9) picks lethal 5-proof cup to hand to Femme", Test_FemmeRule_ReverseGlassSelectHandsLethalCupToFemme);
            Run("41. Femme's Blessing (-10 Cap unless Player drinks stronger than Femme) guides cup choice", Test_FemmeRule_FemmesBlessingCapPenalty);
            Run("42. Demon's Decree inverts Femme's glass (Water hurts Femme) without inverting Pukey Kiss", Test_FemmeRule_DemonsDecreeWaterAndPukeyKiss);
            Run("43. Last Call requires Overkill (+10) to defeat Femme and resets non-Overkill to Cap-6", Test_FemmeRule_LastCallOverkillAndCapMinus6Reset);
            Run("44. All 18 official Femme rules have verified Chinese mechanics text", Test_FemmeRule_All18DescriptionsVerified);
            Run("45. Bottle rack fatal lineup recommends free or affordable reroll over guaranteed bust", Test_BottleRack_FatalLineupPrefersReroll);
            Run("46. Bottle rack favorable Water/kill lineup recommends Lock In over spending coins", Test_BottleRack_FavorableLineupPrefersConfirm);
            Run("47. Bottle rack unaffordable reroll omits rack:reroll and notes coin shortage", Test_BottleRack_UnaffordableRerollOmitted);
            Run("48. Femme rule suggestion recommends rerolling lethal/punitive rules when affordable", Test_FemmeRuleSuggestion_DangerousRulesPreferReroll);
            Run("49. Femme rule suggestion recommends accepting benign/favorable rules and checks coin affordability", Test_FemmeRuleSuggestion_FavorableAcceptAndCoinGate);
            Run("50. Full 54-soul catalog & 34 bar interact spot labels resolve across asset/FName prefixes", Test_SoulCatalog_All54AndSpotsVerified);
            Run("51. Soul choice recommends free Special Key Soul & core Permanent Soul, blocks when broke", Test_SoulChoice_KeyAndPermanentAndCoinGate);
            Run("52. Single-round Common Soul protects coin reserve when bankroll is tight", Test_SoulChoice_SingleRoundCoinReserveProtection);
            Run("53. Cursed Soul 3-soul exact rule (first 2 free permanent buffs safe; 3rd locks Cocytus on Key route)", Test_SoulChoice_CursedEndingWarningAndKeyRoute);
            Run("54. Optional Search Radar ranks Key > Black Rabbit > Permanent > 3rd Cursed > Unaffordable", Test_SearchRadar_PriorityRanking);
            Run("55. Cool Off Cap<=0 guardrail flags END_050 self-destruct as 100% bust and avoids it", Test_CoolOff_CapZeroSelfDestructGuardrail);
            Run("56. Bar exploration advisories cover FamRoom, 3rd night, 3rd painting, keys, BarDrink, TripDeath, Challenge", Test_BarExploration_AdvisoriesMatrix);
            Run("57. EndingRoutePlanner covers all 11 official endings, aliases, and auto_next_unowned cruise", Test_EndingRoutePlanner_All11AndAutoCruise);
            Run("58. EndingRoutePlanner END_080/090 5-stage true chain & END_060 strict 3-painting sequence", Test_EndingRoutePlanner_TrueChainAndPandoraStages);
            Run("59. TacticalObjective.WinOverkill prefers Overkill lethal finish over ordinary win", Test_TacticalObjective_WinOverkillPrefersOverkill);
            Run("60. TacticalObjective.WinWithPukeyKiss prioritizes Pukey Kiss win & Asmoretto rack lineup", Test_TacticalObjective_WinWithPukeyKissAndRack);
            Run("61. TacticalObjective.LoseHeavyBust prefers heavy alcohol bust over safe cup or winning", Test_TacticalObjective_LoseHeavyBust);
            Run("62. TacticalObjective.SelfDestructCoolOff selects Cool Off Cap<=0 suicide as 100% optimal", Test_TacticalObjective_SelfDestructCoolOff);
            Run("63. EndingRoutePlan overrides soul choice, search radar, and advisories (END_030/020/080)", Test_EndingRoutePlan_ExplorationOverrides);
            Run("64. Revealed vs Deduced knowledgeSource, Check blocks opened cup & SpendsOnly drops out of Top-3", Test_Posterior_RevealedVsDeduced_AndCheckFiltering);
            Run("65. Cool Off Bellman valuation saves card at safe 7/27 & 8/27 while firing at near-bust 19/27 & lethal 20/27", Test_CoolOff_SafeSavesCard_DangerFiresCard);
            Run("66. Last Call Chinese rule text unambiguously clarifies Player must Overkill Femme", Test_LastCall_UnambiguousChineseDesc);
            Run("67. M2 Guardrails #1/#2/#3: hardware lock, foreground PID lock, human takeover, F8 toggle", M2ActuatorTests.Test_M2_Guardrails_HardwareLock_ForegroundPid_HumanTakeover_And_F8Toggle);
            Run("68. M2 Guardrail #5: SettingConfirmDialog hard block (incl. L2) & ending-route redlines", M2ActuatorTests.Test_M2_Guardrail5_SaveResetHardBlock_And_EndingRedlines);
            Run("69. M2 Discrete W/A/S/D + Enter + Tab stepping (no arrow keys) & cooldown/anim suppression", M2ActuatorTests.Test_M2_DiscreteKeyboardStepping_WASD_Enter_Tab_NoArrowKeys);
            Run("70. M2 pet_play default wait_forever never overrides pet vs solver_fallback deadline", M2ActuatorTests.Test_M2_PetPlay_WaitForeverDefault_Vs_SolverFallback);
            Run("71. M2 L0->L1->L2 Visual Rescue recovery, step-budget L4 stop, and L3 degrade", M2ActuatorTests.Test_M2_ResilienceStateMachine_L0_L1_L2_Recovery_L3_L4);
            Run("72. M2 GDI+ privacy capture: black-frame reject, 1280px downscale, 0.1..0.9 grid & JPEG stream", M2ActuatorTests.Test_M2_GdiPlusCapture_BlackFrameRejection_Resize_GridOverlay_JpegBytes);
            Run("73. Scheme A In-Process: background execution, guardrails #1/#3/#5, SettingConfirmDialog & TimeDilation restore", InProcessNativeTests.Test_InProcess_BackgroundExec_Guardrails_TimeDilation_And_MenuReturn);
            Run("74. Scheme A In-Process: exact ABCS_SkillItem card activation, two-step target cup & Blind Shuffle facedown", InProcessNativeTests.Test_InProcess_ExactSkillCard_TwoStepTargetCup_And_FaceDownBlindShuffle);
            Run("75. Scheme A In-Process: direct UINav clicks (Rack/Rule/Choice/Soul), dialogue reveal+Next & comic skip", InProcessNativeTests.Test_InProcess_UINavDirectClick_Rack_Rule_Choice_Soul_And_DialogueSkip);
            Run("76. Scheme A In-Process: 3D bar exploration zero-walking InteractSearchSpot & painting/overnight redlines", InProcessNativeTests.Test_InProcess_3DBarExploration_ZeroWalkInteract_And_Redlines);
            Run("77. Scheme A In-Process: pet_play wait_forever & L0->L1->L2 visual rescue escalation/recovery", InProcessNativeTests.Test_InProcess_PetPlay_WaitForever_Vs_SolverFallback_And_L0L1L2_Rescue);
            Run("78. Scheme A In-Process: IMemoryAccessor zero-OpenProcess abstraction on Ue5MemoryReader", InProcessNativeTests.Test_InProcess_MemoryAccessorAbstraction_And_Ue5MemoryReader);
            Run("79. Stage 3 Dynamic Reflection: UE 5.8 UStruct::SuperStruct + ChildProperties + FField::Next/Name + Offset_Internal", InProcessNativeTests.Test_Stage3_DynamicUe58Reflection_FindPropertyOffsetByName);
            Run("80. Stage 3 Event-Driven: ProcessEvent O(1) watchlist sync & 0ms dirty-edge wakeup", InProcessNativeTests.Test_Stage3_ProcessEventWatchlist_And_ZeroMsDirtyWakeup);
            Run("81. Stage 3 60fps QTE Sniper: Opening CoinFlip, Heaven-or-Hell Water/Hell, pet_play & auto-disarm guardrails", InProcessNativeTests.Test_Stage3_CoinFlip_And_HeavenOrHell_60fpsSnipe_And_Guardrails);
            Run("82. Two-Stage Turn Flow: SelectTrickCard -> Duel button -> SelectGlassPlayer, SkillCard widget & dialogue dedup", InProcessNativeTests.Test_TwoStageTurnFlow_SelectTrickCard_DuelButton_SelectGlassPlayer_And_DialogueDedup);
            Run("83. Stage 3 UE 5.8 FBoolProperty Bitfield Reflection: Offset_Internal (+0x44) + ByteOffset (+0x71) + FieldMask (+0x73)", InProcessNativeTests.Test_Stage3_BoolPropertyBitfieldReflection);
            Run("84. Dynamic HandLimit (Base+Soul): slot congestion & duplicate pressure while preserving safe upgrades", Test_DynamicHandLimit_SlotCongestionAndDuplicatePressure);
            Run("85. EvaluateDiscardPlan: BadBuzz first, redundant dupes, EndingRoute protection & Blind Shuffle fog", Test_EvaluateDiscardPlan_PassivesDuplicatesEndingRoutesAndBlindShuffle);
            Run("86. In-Process Discard Mode: DrawCard override, wrong-card deselect, anti-oscillation & confirm click", InProcessNativeTests.Test_InProcess_HandLimitDiscardMode_DrawCardOverride_And_Confirm);
            Run("87. Active Skill Target Solver: Check/DemonsBlessing/Breakthrough/HeavenOrHell + PukeyKiss Redirect", Test_ActiveSkill_PickBestTargetCup_All4TargetedSkillsAndPukeyKiss);
            Run("88. In-Process Double-Fist (+18/-3/-3 exact live bug), BellOfConfusion, 4 Targeted Skills & Anti-Spam", InProcessNativeTests.Test_InProcess_DoubleFist_ExactLiveBug_BellOfConfusion_All4Skills_And_AntiSpam);
            Run("89. Stage 3 60fps QTE Sniper Fix: DirectorAsc target, 1.0x TimeDilation clamp/restore & runtime fired sync", InProcessNativeTests.Test_Stage3_CoinFlip_TargetsDirectorAsc_Clamps1xTimeDilation_And_SyncsFiredState);
            Run("90. Native ABI v3 Discard: exact DataAssetPtr alignment, Brain Fog immunity, no last-card bias & UINav fallback", InProcessNativeTests.Test_InProcess_DiscardMode_ExactDataAssetPtrAlignment_NoLastCardBias_And_UINavFallback);
            Run("91. WinOverkill Win-First Calibration: 29/30 safety gate, Blessing Overkill upgrade, safe setup & Demon's Decree", Test_WinOverkill_WinFirstSafety_SetupWindow_And_ImmediateUpgrade);
            Run("92. Stage 3 CoinFlip WinOverkill: safe Hell +9° snipe, 29/30 near-bust Water guard & Demon's Decree guard", InProcessNativeTests.Test_Stage3_CoinFlip_WinOverkill_WinFirstSafety_And_DemonsDecree);
            Run("93. Persistent capacity, temporary bonuses, ceiling and match penalty", Test_CapacityLedger);
            Run("94. Cool Off: preserve, rescue and END_050", Test_CoolOffCost);
            Run("95. Aimed coin: no repeat, deliberate reversal, reset multiplier and knowledge", Test_CoinIntent);
            Run("96. Blessing compounds and privately observes exact multiset", Test_BlessingReveal);
            Run("97. Same private/public settlement, independent opponent observations", Test_PrivateSettlement);
            Run("98. Tray-end ranking, relabeling, depth-four target recovery", Test_TrayEnd);
            Run("99. Double selection: pending pick, floor, combined modifiers and bust", Test_PendingGlass);
            Run("100. Blind pending glass: no peek and exact draws without replacement", Test_BlindPair);
            Run("101. Six skills in one plan vs explicit rule limit", Test_SixCards);
            Run("102. Budget: last complete iteration, fair sampling and cancellation", Test_BudgetFairness);
            Run("103. Native intent survives target selection and expires after QTE", InProcessNativeTests.Test_CoinIntentThroughSelection);
            Run("104. Shipping profiles: select the live object array and name pool after reattach", InProcessNativeTests.Test_ShippingBuildReattach);
            Run("105. Shipping profiles: reject missing and mismatched builds before sampling", InProcessNativeTests.Test_UnsupportedShippingBuild);
            Run("106. Shipping profiles: partial JSON overrides inherit the detected game build", InProcessNativeTests.Test_ShippingBuildOverride);
            Run("107. Duel: one click across moving cups and UI refreshes, then immediate cup selection", InProcessNativeTests.Test_DuelTransition);
            Run("108. Duel: failed dispatch, stalled transition and new turn recover independently", InProcessNativeTests.Test_DuelRecovery);
            Run("109. Subtitle queue: wait, visibility, cooldown, preemption and lease ownership", InProcessNativeTests.SubtitleLifecycle);
            Run("110. Subtitle expiry, scene change, authorization and disconnect", InProcessNativeTests.SubtitleCleanup);
            Run("111. Femme: two independent activations, unranked slots and confirmation", InProcessNativeTests.DoubleGlass);
            Run("112. Femme: deadline, board drift, disarm, rejection and uncertain commit", InProcessNativeTests.GlassFallback);
            Run("113. Femme: both shipping profiles, hidden proofs and witnessed pour", InProcessNativeTests.FemmeReader);
            Run("114. Fragment: safe setup beats water and an early ordinary win", Test_FragmentSetup);
            Run("115. Fragment: legal Kiss beats Cool Off, Doping and hoarding before lethal", Test_FragmentUse);
            Run("116. Fragment: dynamic cap, modifiers, hidden risk and denied cards", Test_FragmentGates);
            Run("117. Fragment: settled effect counts even when a glass adds zero", Test_FragmentSettlement);
            Run("118. Fragment: seek visible Asmoretto without guessing hidden identities", Test_FragmentDraw);
            Run("119. Fragment: reject blocking Brain Fog when affordable", Test_FragmentRule);
            Run("120. Native: solver reroll and legacy change select the left button only when legal", InProcessNativeTests.RuleReroll);
            Run("121. Native: both profiles recognize the pending one-shot and its removal", InProcessNativeTests.KissEffect);
            Run("122. Native: round history drives route, solver, and reset on both profiles", InProcessNativeTests.KissHistory);
            Run("123. Fragment: normal rankings, rack, discard and Lv.4 after confirmation", Test_FragmentComplete);
            Run("124. Native: canonical player rule whitelist and stale offer rejection", InProcessNativeTests.RuleDecision);
            Run("125. Native: skill 9 advice reaches only an enabled card widget", InProcessNativeTests.KissButton);
            Run("126. Native: live rule button flags, combo price and missing metadata", InProcessNativeTests.RuleOffer);
            Run("127. Native: visible Kiss and three-key dialogue steps in both routes", InProcessNativeTests.FragmentExploration);
            Run("128. Discrete: refresh stale paid offers and match the current Lv.4 choice", M2ActuatorTests.FragmentDecisions);
            Run("129. Native: carry the visible Kiss decision through the Lust V popup", InProcessNativeTests.LustSoulOffer);

            Console.WriteLine();
            Console.WriteLine($"================ Dgr.Solver Tests: {_passed} passed, {_failed} failed ================");
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"[FAIL] {name}\n       {ex.Message}");
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void AssertNear(double actual, double expected, double tol, string msg)
        {
            if (Math.Abs(actual - expected) > tol)
                throw new Exception($"{msg} (expected {expected}, got {actual})");
        }

        private static BottleSpec B(int proof) => new($"std_{proof}", $"{proof}度酒", proof);

        private static List<CupSlot> MakeCups(int count) =>
            Enumerable.Range(0, count).Select(i => new CupSlot(i, Consumed: false)).ToList();

        // Test 1: Exact board from official screenshots ss_cn_2 & ss_cn_4
        private static void Test_Posterior_MultiDegreeAndTripleRule()
        {
            var state = new TableState(
                RoundIndex: 4,
                TurnIndex: 6,
                CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Femme,
                Player: new SeatState(Seat.Player, Drunk: 32, Cap: 33, Coins: 210),
                Femme: new SeatState(Seat.Femme, Drunk: 41, Cap: 45, Coins: -1),
                ActiveRule: new ActiveFemmeRule("triple", "三倍", ProofMultiplier: 3, CoinMultiplier: 3),
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: MakeCups(3)
            );

            PosteriorAnalysis post = PosteriorCalculator.Compute(state, Seat.Femme, proofMultiplier: 3, RuleConfig.Default);
            Assert(post.Warnings.Count == 0, "Expected zero warnings");
            Assert(post.CupPosteriors.Count == 3, "Expected 3 cups");

            CupPosterior c0 = post.CupPosteriors[0];
            AssertNear(c0.ExpectedEffectiveProof, 7.0, 1e-4, "Expected effective proof should be (15+3+3)/3 = 7.0");
            AssertNear(c0.ProofDistribution[15], 1.0 / 3.0, 1e-4, "P(15) should be 1/3");
            AssertNear(c0.ProofDistribution[3], 2.0 / 3.0, 1e-4, "P(3) should be 2/3");
            AssertNear(c0.BustProbIfSelfDrinks, 1.0 / 3.0, 1e-4, "Femme 41/45 busts only on 15 (1/3)");
            AssertNear(c0.BustProbIfOppDrinks, 1.0, 1e-4, "Player 32/33 busts on both 3 and 15 (100%)");
        }

        // Test 2: Bayesian deduction + strict seat isolation
        private static void Test_Posterior_ExactBayesianDeductionAndNoCheating()
        {
            var cups = MakeCups(3);
            cups[0] = cups[0].WithPrivateKnowledge(Seat.Player, baseProof: 5, epoch: 1);

            var state = new TableState(
                RoundIndex: 1, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 14),
                Femme: new SeatState(Seat.Femme, Drunk: 5, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: cups
            );

            // Player sees cup 0 = 5, therefore deduces cups 1 and 2 MUST both be 1!
            PosteriorAnalysis pPost = PosteriorCalculator.Compute(state, Seat.Player, 1, RuleConfig.Default);
            Assert(pPost.CupPosteriors[0].KnownEffectiveProof == 5, "Player knows cup 0 is 5");
            Assert(pPost.CupPosteriors[1].KnownEffectiveProof == 1, "Player must deduce cup 1 is 1");
            Assert(pPost.CupPosteriors[2].KnownEffectiveProof == 1, "Player must deduce cup 2 is 1");

            // Femme must NOT see Player's private knowledge!
            PosteriorAnalysis fPost = PosteriorCalculator.Compute(state, Seat.Femme, 1, RuleConfig.Default);
            Assert(fPost.CupPosteriors[0].KnownEffectiveProof == null, "Femme must not peek at Player's private cup knowledge");
            AssertNear(fPost.CupPosteriors[0].ExpectedEffectiveProof, 7.0 / 3.0, 1e-3, "Femme expected proof remains 7/3");
        }

        // Test 3: Shuffle invalidates private knowledge
        private static void Test_Posterior_ShuffleInvalidatesStaleMemory()
        {
            var cups = MakeCups(3);
            cups[0] = cups[0].WithPrivateKnowledge(Seat.Player, baseProof: 5, epoch: 1);

            var state = new TableState(
                RoundIndex: 1, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 14),
                Femme: new SeatState(Seat.Femme, Drunk: 5, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: cups
            );

            TableState shuffled = state.WithShuffledCups();
            Assert(shuffled.CupOrderEpoch == 2, "Epoch should increment");
            PosteriorAnalysis post = PosteriorCalculator.Compute(shuffled, Seat.Player, 1, RuleConfig.Default);
            Assert(post.CupPosteriors[0].KnownEffectiveProof == null, "Old private knowledge must be cleared after shuffle");
        }

        // Test 4: Inspect Lv.1 VOI beats blind drink
        private static void Test_InspectTrick_ValueOfInformationBeatsBlindDrink()
        {
            var inspectCard = new TrickCardInstance("t_insp", "inspect", "查验 Lv.1", Level: 1, MinDrunkReq: 1);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 14, Coins: 50, HandTricks: new[] { inspectCard }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 14, Coins: -1),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: MakeCups(3)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);

            ActionEvaluation? best = report.BestCandidate;
            Assert(best != null, "Expected best candidate");
            Assert(best!.Action.Kind == ActionKind.UseTrick && best.Action.ActionId.StartsWith("trick:inspect#t_insp@cup_"),
                $"Expected Inspect Lv.1 to rank #1, got {best.Action.ActionId} (win={best.WinProb})");

            ActionEvaluation? blindDrink = report.RankedCandidates.FirstOrDefault(c => c.Action.Kind == ActionKind.DrinkCup);
            Assert(blindDrink != null, "Expected blind drink evaluation");
            Assert(best.WinProb > blindDrink!.WinProb + 0.15,
                $"Inspect winProb ({best.WinProb}) should substantially beat blind drink ({blindDrink.WinProb})");

            // Also verify SpendsOnly when target cup is already known
            var rule = new InspectTrickRule();
            var knownCups = MakeCups(3);
            knownCups[0] = knownCups[0].WithPrivateKnowledge(Seat.Player, 5, 1);
            var knownState = state with { Cups = knownCups };
            Assert(rule.IsSpendsOnly(knownState, Seat.Player, inspectCard, 0, RuleConfig.Default),
                "Inspecting an already known cup must be marked SpendsOnly");
        }

        // Test 5: Drunkenness threshold blocks Inspect Lv.1 at 0 drunk
        private static void Test_InspectTrick_DrunkennessGateEnforced()
        {
            var inspectCard = new TrickCardInstance("t_insp", "inspect", "查验 Lv.1", Level: 1, MinDrunkReq: 1);
            var state = new TableState(
                RoundIndex: 1, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 0, Cap: 14, Coins: 50, HandTricks: new[] { inspectCard }),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: MakeCups(3)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(!report.AllLegalActions.Any(a => a.Kind == ActionKind.UseTrick),
                "Inspect Lv.1 must be illegal when Drunk (0) < MinDrunkReq (1)");
        }

        // Test 6: Stab-hand (-3) turns guaranteed loss into guaranteed 100% win!
        private static void Test_StabHandTrick_SavesFromGuaranteedBust()
        {
            var stabCard = new TrickCardInstance("t_stab", "stab_hand", "扎手醒酒", Level: 1, MinDrunkReq: 0);
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 11, Cap: 14, Coins: 20, HandTricks: new[] { stabCard }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5) },
                Cups: MakeCups(2)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);

            ActionEvaluation best = report.BestCandidate!;
            Assert(best.Action.ActionId == "trick:stab_hand#t_stab", $"Expected stab_hand #1, got {best.Action.ActionId}");
            AssertNear(best.WinProb, 1.0, 1e-6, "Stab-hand (-3 -> 8/14, +5=13 safe, then Femme 10+5=15 busts) must yield 1.0 winProb");

            ActionEvaluation drink = report.RankedCandidates.First(c => c.Action.Kind == ActionKind.DrinkCup);
            AssertNear(drink.WinProb, 0.0, 1e-6, "Blind drink at 11/14 with [5,5] must have 0.0 winProb");
        }

        // Test 7: LethalCondition switch (>= Cap vs > Cap)
        private static void Test_LethalCondition_SwitchableForDec8()
        {
            Assert(TableMath.IsBust(10, 10, LethalCondition.GreaterOrEqualCap), "10/10 busts under >= Cap");
            Assert(!TableMath.IsBust(10, 10, LethalCondition.StrictlyGreaterThanCap), "10/10 survives under > Cap");
            Assert(TableMath.IsBust(11, 10, LethalCondition.StrictlyGreaterThanCap), "11/10 busts under > Cap");
        }

        // Test 8: Unknown trick degrades gracefully
        private static void Test_UnknownTrickFallback_DoesNotCrash()
        {
            var mystery = new TrickCardInstance("t_unk", "pink_syringe_v1", "神秘注射器", Level: 1, MinDrunkReq: 1, RawDescZh: "待实测效果");
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 3, Cap: 14, HandTricks: new[] { mystery }),
                Femme: new SeatState(Seat.Femme, Drunk: 3, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: MakeCups(3)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(report.AllLegalActions.Any(a => a.ActionId == "trick:pink_syringe_v1#t_unk"), "Unknown trick stays in legal whitelist");
            Assert(report.Assumptions.Contains("unmodeled_trick:pink_syringe_v1"), "Assumptions must transparently flag unmodeled trick");
        }

        // Test 9: BottleRackSetup reroll recommendation
        private static void Test_BottleRackPhase_PrefersRerollWhenFatal()
        {
            var rack = new BottleRackPreview(new[] { B(5), B(5), B(5) }, RerollCoinCost: 0, ProjectedCoinReward: 22, CanReroll: true);
            var state = new TableState(
                RoundIndex: 4, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.BottleRackSetup, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 14, Coins: 100),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RackPreview: rack
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(report.BestCandidate!.Action.ActionId == "rack:reroll",
                $"Expected rack:reroll on 100% fatal bottle rack, got {report.BestCandidate.Action.ActionId}");
        }

        // Test 10: 5-cup performance & budget guardrail
        private static void Test_FiveCupPerformance_UnderBudget()
        {
            var tricks = new[]
            {
                new TrickCardInstance("t1", "inspect", "查验 Lv.1", 1, 1),
                new TrickCardInstance("t2", "stab_hand", "扎手醒酒", 1, 0)
            };
            var state = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 8, Cap: 16, Coins: 90, HandTricks: tricks),
                Femme: new SeatState(Seat.Femme, Drunk: 7, Cap: 16),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5), B(1), B(1), B(0) },
                Cups: MakeCups(5)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(MaxTimeMs: 40));
            Assert(report.RankedCandidates.Count > 0, "Expected ranked candidates");
            Assert(report.ElapsedMs < 250, $"Expected fast solve (<250ms), took {report.ElapsedMs}ms");
            Console.WriteLine($"       (5-cup solve: {report.NodesVisited} nodes in {report.ElapsedMs}ms, best={report.BestCandidate!.Action.ActionId} win={report.BestCandidate.WinProb:P1})");
        }

        // Test 11: 5-layer anti-hallucination DecisionValidator
        private static void Test_DecisionValidator_FiveLayerAntiHallucination()
        {
            var legal = new[] { "drink:cup_0", "drink:cup_1", "trick:stab_hand#t1" };

            // Valid
            ValidatedDecision ok = DecisionValidator.ValidateAndResolve("r4_t6", "r4_t6", "drink:cup_1", legal, "smug", "这杯归我咯", "drink:cup_0");
            Assert(!ok.FallbackUsed && !ok.RejectedStaleTurn && ok.ExecutedActionId == "drink:cup_1" && ok.Emotion == EmotionTag.Smug, "Valid decision must pass");

            // Stale token
            ValidatedDecision stale = DecisionValidator.ValidateAndResolve("r4_t5", "r4_t6", "drink:cup_1", legal, "smug", "迟到了", "drink:cup_0");
            Assert(stale.RejectedStaleTurn && stale.FallbackReason == FallbackReason.StaleTurnToken, "Stale token must be rejected");

            // Hallucinated action -> fallback to solver optimal + drop hallucinated line
            ValidatedDecision hallu = DecisionValidator.ValidateAndResolve("r4_t6", "r4_t6", "shoot_dealer_with_shotgun", legal, "super_yandere_invalid", "我拿霰弹枪崩了你！", "trick:stab_hand#t1");
            Assert(hallu.FallbackUsed && hallu.FallbackReason == FallbackReason.IllegalAction, "Illegal action must trigger fallback");
            Assert(hallu.ExecutedActionId == "trick:stab_hand#t1", "Fallback must pick fallbackActionId");
            Assert(hallu.Emotion == EmotionTag.Neutral, "Unknown emotionTag must sanitize to Neutral");
            Assert(hallu.SanitizedLine == string.Empty, "Hallucinated banter must be dropped on illegal action fallback");

            // Control chars & length clamp
            string dirtyLine = "你好\r\n世界\t" + new string('酒', 100);
            string clean = DecisionValidator.SanitizeLine(dirtyLine);
            Assert(!clean.Contains('\n') && !clean.Contains('\r') && clean.Length <= DecisionValidator.MaxLineLength, "Line sanitization must strip controls and clamp <= 80 chars");
        }

        // Test 12: OfflineActionPicker never picks guaranteed bust when survival exists
        private static void Test_OfflineActionPicker_NeverPicksGuaranteedSuicide()
        {
            var survive = new ActionEvaluation(new SolverAction("trick:stab_hand#t1", ActionKind.UseTrick, "扎手"), 0.80, 0.0, -3, 0, false, RiskTag.Safe, "安全");
            var suicide = new ActionEvaluation(new SolverAction("drink:cup_0", ActionKind.DrinkCup, "喝0号杯"), 0.78, 1.0, 5, 0, false, RiskTag.LethalRisk, "必吐");
            var fakeReport = new SolveReport(
                Seat.Femme, 0.80, new[] { survive, suicide },
                new[] { survive.Action, suicide.Action },
                Array.Empty<CupPosterior>(), 1, 0, false, false, Array.Empty<string>()
            );

            var rng = new Random(42);
            for (int i = 0; i < 50; i++)
            {
                ActionEvaluation? picked = ExpectiminimaxSolver.PickOfflineAction(fakeReport, riskAppetite: 1.0, rng);
                Assert(picked != null && picked.Action.ActionId == "trick:stab_hand#t1", "Offline picker must never select 100% immediate bust");
            }
        }

        // Test 13: Transposition key distinguishes Coins for coin-cost tricks
        private static void Test_Solver_TranspositionKeyRespectsCoins()
        {
            var coinStab = new TrickCardInstance("t_cstab", "stab_hand", "付费扎手", Level: 1, MinDrunkReq: 0, CoinCost: 30);
            var poorState = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 11, Cap: 14, Coins: 10, HandTricks: new[] { coinStab }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 14),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5) },
                Cups: MakeCups(2)
            );
            var richState = poorState with { Player = poorState.Player with { Coins = 50 } };

            var solver = new ExpectiminimaxSolver();
            SolveReport poorRep = solver.Solve(poorState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            SolveReport richRep = solver.Solve(richState, Seat.Player, RuleConfig.Default, SolveBudget.Default);

            AssertNear(poorRep.BaselineWinProb, 0.0, 1e-6, "Player without enough coins cannot use stab_hand and loses (0.0)");
            AssertNear(richRep.BaselineWinProb, 1.0, 1e-6, "Player with enough coins uses stab_hand and wins (1.0)");
        }

        // Test 14: Tiny MaxNodes budget activates honest Monte Carlo fallback
        private static void Test_Solver_MonteCarloFallbackOnNodeBudget()
        {
            var tricks = new[]
            {
                new TrickCardInstance("t1", "inspect", "查验 Lv.1", 1, 1),
                new TrickCardInstance("t2", "stab_hand", "扎手醒酒", 1, 0)
            };
            var state = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 8, Cap: 16, Coins: 90, HandTricks: tricks),
                Femme: new SeatState(Seat.Femme, Drunk: 7, Cap: 16),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5), B(1), B(1), B(0) },
                Cups: MakeCups(5)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport report = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(MaxNodes: 4, MaxTimeMs: 50));
            Assert(report.Truncated, "Expected truncation at MaxNodes=4");
            Assert(report.UsedMonteCarloFallback, "Expected UsedMonteCarloFallback=true on truncated search");
            Assert(report.Assumptions.Contains("monte_carlo_fallback_used"), "Expected transparent fallback assumption tag");
            Assert(report.RankedCandidates.Count > 0, "Expected valid fallback candidates");
        }

        // Test 15: Full verified v1.0.0 catalog coverage
        private static void Test_Catalog_CompleteLaunchDayCoverage()
        {
            Assert(GameCatalog.Drinks.Count == 12, $"Expected 12 drinks, got {GameCatalog.Drinks.Count}");
            Assert(GameCatalog.Tricks.Count == 12, $"Expected 10 active + 2 passive tricks (12), got {GameCatalog.Tricks.Count}");
            Assert(GameCatalog.FemmeRules.Count == 18, $"Expected 18 Femme rules, got {GameCatalog.FemmeRules.Count}");

            var reg = RulePluginRegistry.CreateDefault();
            foreach (TrickDefinition td in GameCatalog.Tricks.Where(t => !t.IsPassiveStatus))
            {
                reg.ResolveTrick(td.RuleId, out bool isFallback);
                Assert(!isFallback, $"Trick '{td.RuleId}' must be registered in RulePluginRegistry");
            }
            foreach (FemmeRuleDefinition fr in GameCatalog.FemmeRules)
            {
                Assert(reg.RegisteredFemmeRuleIds.Contains(fr.RuleId), $"Femme rule '{fr.RuleId}' must be registered");
            }
            // Verify dynamic Astaquila bottle = half of Femme's drunk
            BottleSpec asta = GameCatalog.FindDrink(120)!.ToBottleSpec(currentFemmeDrunk: 30);
            Assert(asta.BaseProof == 15, $"Astaquila ABV should be 15 when Femme is at 30, got {asta.BaseProof}");
        }

        // Test 16: Water (-3) negative proof and 0 floor clamp
        private static void Test_WaterNegativeProof_AndZeroFloorClamp()
        {
            BottleSpec water = GameCatalog.FindDrink(30)!.ToBottleSpec();
            Assert(water.BaseProof == -3, "Water must be -3 ABV");
            var state = new TableState(
                RoundIndex: 1, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 1, Cap: 15),
                Femme: new SeatState(Seat.Femme, Drunk: 5, Cap: 12),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { water, GameCatalog.FindDrink(40)!.ToBottleSpec() },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: -3),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 9)
                }
            );

            int clamped = TableMath.ApplyDrinkDelta(state.Player, -3, false, false, 10, state.LethalCondition, out bool busted, out _);
            Assert(!busted && clamped == 0, $"Drinking Water (-3) at Drunk=1 must clamp to 0, got {clamped}");

            PosteriorAnalysis post = PosteriorCalculator.Compute(state, Seat.Player, 1, RuleConfig.Default);
            Assert(post.CupPosteriors[0].KnownEffectiveProof == -3, $"Water effective proof must stay -3, got {post.CupPosteriors[0].KnownEffectiveProof}");
            AssertNear(post.CupPosteriors[0].BustProbIfSelfDrinks, 0.0, 1e-6, "Water cannot bust player");
        }

        // Test 17: Cool Off (-8 drunk, -3 permanent Cap)
        private static void Test_CoolOff_DrunkAndPermanentCapPenalty()
        {
            var coolOff = new TrickCardInstance("t_cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 13, Cap: 16, HandTricks: new[] { coolOff }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 16),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5) },
                Cups: MakeCups(2)
            );
            // Blind drink: 13+5=18 >= 16 (bust!). Cool Off Lv1: 13-8=5, Cap 16-3=13 -> drink +5 = 10 < 13 (survive!) -> Femme 12+5=17 >= 16 (Femme busts -> 100% win!)
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:cool_off#t_cool", $"Expected cool_off #1, got {rep.BestCandidate.Action.ActionId}");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Cool Off should turn guaranteed bust into 100% win");
        }

        // Test 18: Demon's Blessing (2x-5x)
        private static void Test_DemonsBlessing_MultipliesTargetCup()
        {
            var bless = new TrickCardInstance("t_bless", "demons_blessing", "恶魔的祝福 Lv.1", Level: 1, MinDrunkReq: 10);
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 20, HandTricks: new[] { bless }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            // Without Blessing: Player drinks cup 0 (+1 -> 11/20), Femme drinks cup 1 (+5 -> 15/18, survives!).
            // With Blessing Lv1 (2x) on cup 1: Player drinks cup 0 (+1 -> 11/20), Femme drinks cup 1 (+10 -> 20/18 BUST -> 100% win!)
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:demons_blessing#t_bless@cup_1",
                $"Expected Demon's Blessing on cup 1, got {rep.BestCandidate.Action.ActionId}");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Blessing cup 1 (5 -> 10) then drinking cup 0 must guarantee Femme bust");
        }

        // Test 19: Pukey Kiss (OffsetFromAlcoholMax = -4) redirects gain onto Femme
        private static void Test_PukeyKiss_DynamicOffsetThresholdAndRedirect()
        {
            var pk = new TrickCardInstance("t_pk", "pukey_kiss", "呕吐之吻 Lv.1", Level: 1, MinDrunkReq: -4, UsesOffsetFromCap: true);
            // Cap = 20 -> MinDrunkReq effective = 20 - 4 = 16!
            Assert(pk.GetEffectiveMinDrunkReq(seatCap: 20) == 16, "Pukey Kiss Lv1 at Cap 20 must require 16 alcohol");

            // At Drunk=15 (<16): blocked!
            var blockedState = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 15, Cap: 20, HandTricks: new[] { pk }),
                Femme: new SeatState(Seat.Femme, Drunk: 14, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(9) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 9),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 9)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport blockedRep = solver.Solve(blockedState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(!blockedRep.AllLegalActions.Any(a => a.ActionId.Contains("pukey_kiss")), "Pukey Kiss must be locked at 15/20 (<16)");

            // At Drunk=16 (>=16): unlocked! Redirecting +9 onto Femme (14+9=23 >= 20) gives instant 100% win!
            TableState unlockedState = blockedState with { Player = blockedState.Player with { Drunk = 16 } };
            SolveReport unlockedRep = solver.Solve(unlockedState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(unlockedRep.BestCandidate!.Action.ActionId == "trick:pukey_kiss#t_pk",
                $"Expected Pukey Kiss #1 at 16/20, got {unlockedRep.BestCandidate.Action.ActionId}");
            AssertNear(unlockedRep.BestCandidate.WinProb, 1.0, 1e-6, "Pukey Kiss + 9-proof cup must redirect +9 to Femme for 100% win");
        }

        // Test 20: Breakthrough smashes fatal cup and skips player drink
        private static void Test_Breakthrough_SmashesFatalCup()
        {
            var bt = new TrickCardInstance("t_bt", "breakthrough", "碎杯破局 Lv.1", Level: 1, MinDrunkReq: 2);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 15, HandTricks: new[] { bt }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 15),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5) },
                Cups: MakeCups(2)
            );
            // Drinking either cup busts player (12+5=17 >= 15); Breakthrough smashes 1 cup & forces Femme to drink the remaining 5 -> 100% win!
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId.StartsWith("trick:breakthrough#t_bt@cup_"),
                $"Expected Breakthrough #1, got {rep.BestCandidate.Action.ActionId}");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Breakthrough must save player and force Femme to bust");
        }

        // Test 21: Brain Fog (+20) and Trick Tax coin gates
        private static void Test_BrainFog_And_TrickTax_Gates()
        {
            var chk = new TrickCardInstance("t_chk", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1);
            var baseState = new TableState(
                RoundIndex: 2, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 25, Coins: 5, HandTricks: new[] { chk }),
                Femme: new SeatState(Seat.Femme, Drunk: 5, Cap: 36),
                ActiveRule: new ActiveFemmeRule("brain_fog", "脑雾", 1, 1),
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: MakeCups(3)
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport fogRep = solver.Solve(baseState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(!fogRep.AllLegalActions.Any(a => a.Kind == ActionKind.UseTrick), "Brain Fog (+20 -> req 21) must block Check at Drunk=10");

            TableState taxState = baseState with
            {
                ActiveRule = new ActiveFemmeRule("trick_tax", "诡计税", 1, 1),
                TrickTaxCoinCost = 10
            };
            SolveReport taxRep = solver.Solve(taxState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(!taxRep.AllLegalActions.Any(a => a.Kind == ActionKind.UseTrick), "Trick Tax (10 coins) must block Check when player has 5 coins");
        }

        // Test 22: Demon's Decree (invert Femme alcohol) & Last Call (Overkill-only + Cap-6 reset)
        private static void Test_DemonsDecree_And_LastCall()
        {
            var femme = new SeatState(Seat.Femme, Drunk: 30, Cap: 40);
            // Demon's Decree: drinking +9 reduces Femme's alcohol by 9 (30 -> 21)
            int decreeDrunk = TableMath.ApplyDrinkDelta(femme, +9, invertForDemonsDecree: true, lastCallActive: false, overkillMargin: 10, LethalCondition.GreaterOrEqualCap, out bool dBust, out _);
            Assert(!dBust && decreeDrunk == 21, $"Demon's Decree must reduce Femme drunk 30 -> 21 on +9, got {decreeDrunk}");

            // Last Call: drinking +15 at 30/40 reaches 45 (exceeds Cap 40, but < Overkill 50) -> resets to Cap-6 = 34, NOT busted!
            int lcNonOverkill = TableMath.ApplyDrinkDelta(femme, +15, invertForDemonsDecree: false, lastCallActive: true, overkillMargin: 10, LethalCondition.GreaterOrEqualCap, out bool lcBust1, out bool lcReset1);
            Assert(!lcBust1 && lcReset1 && lcNonOverkill == 34, $"Last Call non-Overkill (45 vs 40+10) must reset to 34, got {lcNonOverkill}");

            // Last Call: drinking +20 at 30/40 reaches 50 (>= 40+10 Overkill!) -> BUSTED!
            int lcOverkill = TableMath.ApplyDrinkDelta(femme, +20, invertForDemonsDecree: false, lastCallActive: true, overkillMargin: 10, LethalCondition.GreaterOrEqualCap, out bool lcBust2, out _);
            Assert(lcBust2 && lcOverkill == 50, $"Last Call Overkill (50 >= 40+10) must bust Femme, got bust={lcBust2}, drunk={lcOverkill}");
        }

        // Test 23: Live v1.0.0 board calibration — 3-cup tray discards the unpicked 3rd glass after both sides pick 1
        private static void Test_ThreeCupTray_DiscardThirdGlass_LiveBoardCalibration()
        {
            var chk1 = new TrickCardInstance("sk_0_1", "check", "查验", Level: 1, MinDrunkReq: 1);
            var chk2 = new TrickCardInstance("sk_1_1", "check", "查验", Level: 1, MinDrunkReq: 1);
            var state = new TableState(
                RoundIndex: 4,
                TurnIndex: 7,
                CupOrderEpoch: 2,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 16, Cap: 19, Coins: 683, HandTricks: new[] { chk1, chk2 }),
                Femme: new SeatState(Seat.Femme, Drunk: 24, Cap: 36, Coins: -1),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5), B(5) },
                Cups: MakeCups(3)
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);

            ActionEvaluation best = rep.BestCandidate!;
            Assert(best.Action.ActionId.StartsWith("trick:check#sk_"), $"Expected Check #1, got {best.Action.ActionId}");
            Assert(best.RiskTag == RiskTag.InfoGain, $"Check should be classified InfoGain, got {best.RiskTag}");
            AssertNear(best.ImmediateBustProb, 0.0, 1e-6, "Check has 0% immediate bust");
            Assert(best.WinProb > 0.30,
                $"With 3rd glass discarded after both pick 1, 2x Check survival winProb must be realistic (>30%), got {best.WinProb:P1}");

            // Blind drink has 2/3 immediate bust, so Check must strictly beat blind drink by >20% winProb
            SolveReport blindOnly = solver.Solve(
                state with { Player = state.Player with { HandTricks = Array.Empty<TrickCardInstance>() } },
                Seat.Player,
                RuleConfig.Default,
                SolveBudget.Default);
            ActionEvaluation blind = blindOnly.BestCandidate!;
            AssertNear(blind.ImmediateBustProb, 2.0 / 3.0, 1e-3, "Blind drink busts 2/3 of the time on [1,5,5]");
            Assert(best.WinProb > blind.WinProb + 0.20,
                $"2x Check ({best.WinProb:P1}) must vastly outperform blind drink ({blind.WinProb:P1})");
        }

        // Test 24: Half-played tray where Femme already picked her glass -> Player picks 1 and remaining glass is discarded
        private static void Test_HalfPlayedTray_EndsAfterSecondSeatPicks()
        {
            var cups = new[]
            {
                new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5),
                new CupSlot(2, Consumed: true, PublicKnownBaseProof: 5)
            };
            var state = new TableState(
                RoundIndex: 2,
                TurnIndex: 3,
                CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 16, Cap: 19, Coins: 100),
                Femme: new SeatState(Seat.Femme, Drunk: 29, Cap: 36, Coins: -1),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5) },
                Cups: cups,
                PlayerActedThisTray: false,
                FemmeActedThisTray: true
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            ActionEvaluation best = rep.BestCandidate!;
            Assert(best.Action.ActionId == "drink:cup_0", $"Expected safe 1° cup_0, got {best.Action.ActionId}");
            Assert(best.WinProb > 0.25 && best.WinProb < 0.80,
                $"After Femme already acted, Player drinking cup_0 completes tray and evaluates leaf (got {best.WinProb:P1})");
        }

        // Test 25: Exact BCS_GetEffectiveTrickRank (0x144DCB900) step-down with Soul -3 and BrainFog +20
        private static void Test_Ghidra_DynamicEffectiveTrickRank()
        {
            TrickDefinition coolOff = GameCatalog.FindTrick(3)!; // reqs [2, 14, 26, 38]
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 38, seatCap: 45) == 4, "38 drunk -> Lv.MAX");
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 26, seatCap: 45) == 3, "26 drunk -> Lv.3");
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 14, seatCap: 45) == 2, "14 drunk -> Lv.2");
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 13, seatCap: 45) == 1, "13 drunk -> Lv.1");
            // Blessed Soul (-3): Lv.2 drops from 14 -> 11!
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 11, seatCap: 45, soulOffset: -3) == 2, "Blessed Soul (-3) unlocks Lv.2 at 11 drunk");
            // Brain Fog (+20): Lv.2 jumps from 14 -> 34!
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 30, seatCap: 45, reqAddition: 20) == 1, "Brain Fog (+20) pushes Lv.2 to 34");
            Assert(coolOff.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 34, seatCap: 45, reqAddition: 20) == 2, "Brain Fog (+20) unlocks Lv.2 at 34");
            // Pukey Kiss OffsetFromAlcoholMax [-4, -3, -2, -1] at Cap=22 -> [18, 19, 20, 21]
            TrickDefinition pk = GameCatalog.FindTrick(9)!;
            Assert(pk.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 21, seatCap: 22) == 4, "Pukey Kiss at 21/22 -> Lv.MAX");
            Assert(pk.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 19, seatCap: 22) == 2, "Pukey Kiss at 19/22 -> Lv.2");
            Assert(pk.ResolveEffectiveLevel(unlockedRankZeroBased: 3, playerAlcohol: 18, seatCap: 22) == 1, "Pukey Kiss at 18/22 -> Lv.1");
        }

        // Test 26: Exact BCS_CanUseTrick (0x144DEA6F0) 8-state EBCS_TrickUseDenyReason
        private static void Test_Ghidra_CanUseTrickEightStates()
        {
            var chk = new TrickCardInstance("c1", "check", "查验", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var passive = new TrickCardInstance("p1", "demons_liver", "恶魔之肝", Level: 2, IsPassive: true);
            var sealedCard = new TrickCardInstance("s1", "cool_off", "冷静", Level: 1, MinDrunkReq: 2, IsSealed: true);

            var baseState = new TableState(
                RoundIndex: 1, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 22, Coins: 150, HandTricks: new[] { chk, passive, sealedCard }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 36),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5), B(5) },
                Cups: MakeCups(3)
            );

            Assert(TrickStateHelpers.EvaluateDenyReason(baseState, Seat.Player, chk) == TrickUseDenyReason.None, "Check must be usable");
            Assert(TrickStateHelpers.EvaluateDenyReason(baseState, Seat.Player, passive) == TrickUseDenyReason.NotSelectable, "Passive must return NotSelectable");
            Assert(TrickStateHelpers.EvaluateDenyReason(baseState, Seat.Player, sealedCard) == TrickUseDenyReason.Sealed, "Sealed must return Sealed");

            // All cups already opened -> NoTargetGlass
            var allOpened = baseState with
            {
                Cups = new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: 1),
                    new CupSlot(1, false, PublicKnownBaseProof: 5),
                    new CupSlot(2, false, PublicKnownBaseProof: 5)
                }
            };
            Assert(TrickStateHelpers.EvaluateDenyReason(allOpened, Seat.Player, chk) == TrickUseDenyReason.NoTargetGlass, "Check with all cups open must return NoTargetGlass");

            // RequirePlayerAlcoholAtLeastFemme (5 < 10) -> FamRestriction
            Assert(TrickStateHelpers.EvaluateDenyReason(baseState with { RequirePlayerAlcoholAtLeastFemme = true }, Seat.Player, chk) == TrickUseDenyReason.FamRestriction, "5 < 10 must return FamRestriction");

            // LockedTrickRuleId ("cool_off" != "check") -> TrickTypeLocked
            Assert(TrickStateHelpers.EvaluateDenyReason(baseState with { LockedTrickRuleId = "cool_off" }, Seat.Player, chk) == TrickUseDenyReason.TrickTypeLocked, "Locked to cool_off must block check");

            // TrickTax 100 with 60 reserved coins (150 - 60 = 90 < 100) -> CoinShortage
            Assert(TrickStateHelpers.EvaluateDenyReason(baseState with { TrickTaxCoinCost = 100, ReservedTrickTaxCoins = 60 }, Seat.Player, chk) == TrickUseDenyReason.CoinShortage, "150 - 60 < 100 must return CoinShortage");
        }

        // Test 27: Exact 0x144DA7430 Demon's Liver & Bad Buzz clamping on positive drinks vs Water
        private static void Test_Ghidra_PassiveModifiersOnPositiveAndWater()
        {
            // Player has Demon's Liver Lv.4 (-4) AND Bad Buzz Lv.2 (+2)
            var seat = new SeatState(Seat.Player, Drunk: 10, Cap: 22, DemonsLiverReduction: 4, BadBuzzAddition: 2);

            // Positive +1 drink: 1 - 4 + 2 = -1 -> clamped to 0 (NOT negative!) => 10 + 0 = 10
            int posSmall = TableMath.ApplyDrinkDelta(seat, +1, false, false, 10, LethalCondition.GreaterOrEqualCap, out _, out _);
            Assert(posSmall == 10, $"Positive +1 with net -2 must clamp delta to 0 -> 10, got {posSmall}");

            // Positive +5 drink: 5 - 4 + 2 = +3 => 10 + 3 = 13
            int posBig = TableMath.ApplyDrinkDelta(seat, +5, false, false, 10, LethalCondition.GreaterOrEqualCap, out _, out _);
            Assert(posBig == 13, $"Positive +5 with net -2 must yield +3 -> 13, got {posBig}");

            // Water (-3): Demon's Liver (-4) is IGNORED, Bad Buzz (+2) APPLIES => -3 + 2 = -1 => 10 - 1 = 9!
            int waterWithBoth = TableMath.ApplyDrinkDelta(seat, -3, false, false, 10, LethalCondition.GreaterOrEqualCap, out _, out _);
            Assert(waterWithBoth == 9, $"Water (-3) with Liver(-4) + BadBuzz(+2) must ignore Liver and apply BadBuzz -> -1 (9), got {waterWithBoth}");

            // Water (-3) with ONLY Demon's Liver (-4): stays -3 (NOT -7!) => 10 - 3 = 7
            var liverOnly = new SeatState(Seat.Player, Drunk: 10, Cap: 22, DemonsLiverReduction: 4);
            int waterLiverOnly = TableMath.ApplyDrinkDelta(liverOnly, -3, false, false, 10, LethalCondition.GreaterOrEqualCap, out _, out _);
            Assert(waterLiverOnly == 7, $"Water (-3) with Liver(-4) only must remain -3 -> 7, got {waterLiverOnly}");
        }

        // Test 28: All 8 passive SkillItemIDs (101..104, 201..204) & exact Cool Off text
        private static void Test_Ghidra_PassiveAssetIdsAndEffectDescriptions()
        {
            for (int lv = 1; lv <= 4; lv++)
            {
                TrickDefinition? liver = GameCatalog.FindTrick(100 + lv);
                TrickDefinition? buzz = GameCatalog.FindTrick(200 + lv);
                Assert(liver != null && liver.IsPassiveStatus && liver.PassiveDrinkDelta == -lv, $"Demon's Liver ID {100 + lv} must map to -{lv}");
                Assert(buzz != null && buzz.IsPassiveStatus && buzz.PassiveDrinkDelta == +lv, $"Bad Buzz ID {200 + lv} must map to +{lv}");
            }
            Assert(GameCatalog.FormatEffectDescZh("cool_off", 1, 100).Contains("-8") && GameCatalog.FormatEffectDescZh("cool_off", 1, 100).Contains("-3") && GameCatalog.FormatEffectDescZh("cool_off", 1, 100).Contains("100币"),
                "Cool Off Lv.1 with 100-coin tax must report -8, -3, and 100币");
            Assert(GameCatalog.FormatEffectDescZh("cool_off", 4).Contains("-10") && GameCatalog.FormatEffectDescZh("cool_off", 4).Contains("-1"),
                "Cool Off Lv.MAX must report -10 and -1");
        }

        // Test 29: Dynamic Cool Off Lv.2 (-8/-2) vs Lv.1 (-8/-3) via UnlockedLevel
        private static void Test_Ghidra_DynamicCoolOffRankInSearch()
        {
            // Player 14/16, Cool Off unlocked to Lv.MAX: at Drunk=14 (>=14), executes at Lv.2 (-8 drunk -> 6, Cap -2 -> 14)!
            // Compare Cap outcome: Lv.1 would leave Cap 13, Lv.2 leaves Cap 14!
            var cool = new TrickCardInstance("c_dyn", "cool_off", "冷静", Level: 1, MinDrunkReq: 2, UnlockedLevel: 4);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 14, Cap: 16, HandTricks: new[] { cool }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 16),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5) },
                Cups: MakeCups(2)
            );
            var rule = new CoolOffTrickRule();
            IReadOnlyList<OutcomeBranch> branches = rule.ExpandOutcomes(state, Seat.Player, cool, null, RuleConfig.Default);
            Assert(branches.Count == 1, "Expected 1 deterministic Cool Off branch");
            Assert(branches[0].NextState.Player.Drunk == 6 && branches[0].NextState.Player.Cap == 14,
                $"Cool Off at Drunk=14 with UnlockedLevel=4 must activate Lv.2 (6/14), got {branches[0].NextState.Player.Drunk}/{branches[0].NextState.Player.Cap}");
        }

        // Test 30: Trick Tax coin cost never double-charged when populated on both card and state
        private static void Test_Ghidra_TrickTaxNoDoubleCharge()
        {
            var chk = new TrickCardInstance("c_tax", "check", "查验", Level: 1, MinDrunkReq: 1, CoinCost: 200);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 22, Coins: 200, HandTricks: new[] { chk }),
                Femme: new SeatState(Seat.Femme, Drunk: 5, Cap: 36),
                ActiveRule: new ActiveFemmeRule("double", "双倍", 2, 2),
                ComboRules: new[] { new ActiveFemmeRule("trick_tax", "诡计税", 1, 1) },
                RemainingPool: new[] { B(1), B(5), B(5) },
                Cups: MakeCups(3),
                TrickTaxCoinCost: 200
            );
            // Player has 200 coins, doubled Trick Tax is 200 (NOT 400!) -> MUST be usable and leave 0 coins!
            Assert(TrickStateHelpers.EvaluateDenyReason(state, Seat.Player, chk) == TrickUseDenyReason.None, "200 coins must pay 200-coin doubled Trick Tax without double-charging");
            TableState after = TrickStateHelpers.ConsumeTrickCard(state, Seat.Player, chk, consumesTurn: false);
            Assert(after.Player.Coins == 0, $"Consuming 200-coin Trick Tax from 200 coins must leave 0, got {after.Player.Coins}");
        }

        // Test 31: Heaven or Hell models exact prior bottle replacement + optional drink (take -3 Water, skip +9 Hell)
        private static void Test_HeavenOrHell_OptionalDrinkAndExactPrior()
        {
            var hh = new TrickCardInstance("t_hh", "heaven_or_hell", "天堂地狱 Lv.1", Level: 1, MinDrunkReq: 2);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 9, Cap: 20, Coins: 50, HandTricks: new[] { hh }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(1), B(5) },
                Cups: MakeCups(3)
            );

            // 1. ExpandOutcomes on unknown cup must branch over BOTH prior values (1 and 5) x (Water, Hell) = 4 branches
            var rule = new HeavenOrHellTrickRule();
            IReadOnlyList<OutcomeBranch> branches = rule.ExpandOutcomes(state, Seat.Player, hh, targetCup: 0, RuleConfig.Default);
            Assert(branches.Count == 4, $"Expected 4 branches (2 priors x 2 coin faces), got {branches.Count}");
            AssertNear(branches.Sum(b => b.Probability), 1.0, 1e-6, "Heaven or Hell branch probabilities must sum to 1.0");
            // Still Player's turn (does NOT force drinking cup 0!)
            Assert(branches.All(b => b.NextState.CurrentActor == Seat.Player && !b.NextState.Cups[0].Consumed),
                "Heaven or Hell must leave cup unconsumed and keep Player's turn so Player can choose whether to drink it");

            // 2. On Player=9/20 vs Femme=12/20, Heaven or Hell (-3 Water for self OR +9 mine skipped for Femme) must beat blind drink!
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(MaxNodes: 15_000, MaxDepth: 8, MaxTimeMs: 50, TopK: 3));
            Assert(rep.BestCandidate != null && rep.BestCandidate.Action.ActionId.StartsWith("trick:heaven_or_hell#t_hh@cup_"),
                $"Expected Heaven or Hell to rank #1 on 9/20 vs 12/20 board, got {rep.BestCandidate?.Action.ActionId} (win={rep.BestCandidate?.WinProb})");
            Assert(GameCatalog.FormatEffectDescZh("heaven_or_hell", 2).Contains("不强制喝该杯") &&
                   GameCatalog.FormatEffectDescZh("heaven_or_hell", 2).Contains("50%"),
                "Heaven or Hell Lv.2 description must explicitly state optional drink and 50% coin speed");
        }

        // Test 32: Diverse-First Top-3 must surface distinct strategies (Check, HeavenOrHell, Drink) instead of 3 duplicate copies of Check
        private static void Test_DiverseTopK_NoSymmetryFlooding()
        {
            var chk = new TrickCardInstance("t_chk", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1);
            var hh = new TrickCardInstance("t_hh", "heaven_or_hell", "天堂地狱 Lv.1", Level: 1, MinDrunkReq: 2);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 8, Cap: 15, Coins: 50, HandTricks: new[] { chk, hh }),
                Femme: new SeatState(Seat.Femme, Drunk: 8, Cap: 15),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(1), B(5) },
                Cups: MakeCups(3)
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(MaxNodes: 20_000, MaxDepth: 8, MaxTimeMs: 80, TopK: 3));
            Assert(rep.RankedCandidates.Count == 3, "Expected 3 candidates in Top-3");
            bool hasCheck = rep.RankedCandidates.Any(c => c.Action.ActionId.StartsWith("trick:check#"));
            bool hasHeaven = rep.RankedCandidates.Any(c => c.Action.ActionId.StartsWith("trick:heaven_or_hell#"));
            bool hasDrink = rep.RankedCandidates.Any(c => c.Action.Kind == ActionKind.DrinkCup);
            Assert(hasCheck && hasHeaven && hasDrink,
                $"Top-3 must expose Check, Heaven or Hell, and Drink instead of 3 duplicate symmetric cups; got [{string.Join(", ", rep.RankedCandidates.Select(c => c.Action.ActionId))}]");
        }

        // Test 33: Smooth card retention avoids wasting upgraded Check (Lv.3) at Lv.1 on a 0%-bust Round 1 opening tray even with 4 cards in hand
        private static void Test_SafeOpening_SavesUpgradedCheckWhenNoBustRisk()
        {
            var chk = new TrickCardInstance("t_chk", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, UnlockedLevel: 3);
            var bt1 = new TrickCardInstance("t_bt1", "breakthrough", "碎杯破局 Lv.1", Level: 1, MinDrunkReq: 2, UnlockedLevel: 3);
            var cool = new TrickCardInstance("t_cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2, UnlockedLevel: 3);
            var bless = new TrickCardInstance("t_bl", "demons_blessing", "恶魔的祝福 Lv.1", Level: 1, MinDrunkReq: 10, UnlockedLevel: 4);
            var state = new TableState(
                RoundIndex: 1, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 1, Cap: 20, Coins: 100, HandTricks: new[] { chk, bt1, cool, bless }),
                Femme: new SeatState(Seat.Femme, Drunk: 1, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(1), B(5) },
                Cups: MakeCups(3)
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(MaxNodes: 15_000, MaxDepth: 8, MaxTimeMs: 60, TopK: 3));
            Assert(rep.BestCandidate != null && rep.BestCandidate.Action.Kind == ActionKind.DrinkCup,
                $"On a 0%-bust 1/20 opening tray with upgraded Lv.3 Check, saving Check & blind drinking should rank #1, got {rep.BestCandidate?.Action.ActionId} (win={rep.BestCandidate?.WinProb}) vs Top-3: [{string.Join(", ", rep.RankedCandidates.Select(c => $"{c.Action.ActionId}:{c.WinProb:F4}"))}]");
        }

        // Test 34: Bell of Confusion does NOT skip Player's own drink; Player picks 1, then Femme MUST drink remaining 2
        private static void Test_BellOfConfusion_PlayerPicksOneThenFemmeDrinksTwo()
        {
            var bell = new TrickCardInstance("t_bell", "bell_of_confusion", "错乱之钟 Lv.MAX", Level: 4, MinDrunkReq: 10, UnlockedLevel: 4);
            // Player 14/20 (safe drinking 1°), Femme 12/20 (survives ONE 5°, BUSTS on BOTH 5°+5° = +10 -> 22/20!)
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 46, Cap: 60, HandTricks: new[] { bell }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(2, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            var rule = new BellOfConfusionTrickRule();
            IReadOnlyList<OutcomeBranch> branches = rule.ExpandOutcomes(state, Seat.Player, bell, null, RuleConfig.Default);
            Assert(branches.Count == 1, "Lv.MAX Bell of Confusion has 0% fail rate -> 1 branch");
            Assert(branches[0].NextState.CurrentActor == Seat.Player &&
                   branches[0].NextState.ForcedDrinksRemaining == 1 &&
                   branches[0].NextState.PendingOpponentForcedDrinks == 2,
                "Bell of Confusion must keep Player's 1-cup pick and queue 2 forced drinks for Femme");

            // Full Expectiminimax: Player uses Bell Lv.MAX -> picks cup 0 (1° -> 47/60) -> Femme forced to drink cup 1 & 2 (+10 -> 22/20 BUST = 100% win!)
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:bell_of_confusion#t_bell",
                $"Expected Bell of Confusion #1 for 100% kill, got {rep.BestCandidate.Action.ActionId}");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Player drinking 1° + Femme forced onto both 5° cups must guarantee 100% win");

            // Crucially, if Player has ONLY lethal cups (58/60 vs [5,5,5]), Bell CANNOT magically save Player by skipping Player's drink!
            var fatalForPlayer = state with
            {
                Player = state.Player with { Drunk = 58, Cap = 60 },
                RemainingPool = new[] { B(5), B(5), B(5) },
                Cups = MakeCups(3)
            };
            SolveReport fatalRep = solver.Solve(fatalForPlayer, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            ActionEvaluation? bellFatal = fatalRep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "trick:bell_of_confusion#t_bell");
            Assert(bellFatal == null || bellFatal.WinProb < 0.01,
                $"Bell must NOT falsely skip Player's lethal drink (got winProb={bellFatal?.WinProb})");
        }

        // Test 35: Doping scales accurately by GlassesDrunkThisMatch (0=SpendsOnly waste; 4=4 Demon's Livers + 2-turn leaf value)
        private static void Test_Doping_ExactDrinkCountScalingAndLeafCarryover()
        {
            var doping = new TrickCardInstance("t_dop", "doping", "兴奋剂 Lv.2", Level: 2, MinDrunkReq: 1, UnlockedLevel: 2);
            var zeroDrank = new TableState(
                RoundIndex: 1, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 13, Cap: 25, GlassesDrunkThisMatch: 0, HandTricks: new[] { doping }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 30),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5), B(5) },
                Cups: MakeCups(3)
            );
            var rule = new DopingTrickRule();
            Assert(rule.IsSpendsOnly(zeroDrank, Seat.Player, doping, null, RuleConfig.Default),
                "Doping with 0 glasses drunk this round must be flagged SpendsOnly");
            Assert(rule.ExpandOutcomes(zeroDrank, Seat.Player, doping, null, RuleConfig.Default)[0].NextState.Player.EffectiveLiverReduction == 0,
                "Doping with 0 glasses drunk must add 0 Demon's Liver reduction");

            // With 4 glasses drunk at Lv.2 -> 4 x (-2) = -8 reduction! Saves Player at 18/22 facing [5,5,5] (5-8 clamped to 0 -> 18/22 survives!)
            var fourDrank = zeroDrank with
            {
                Player = zeroDrank.Player with { Drunk = 18, Cap = 22, GlassesDrunkThisMatch = 4 }
            };
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(fourDrank, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:doping#t_dop",
                $"Expected Doping #1 with 4 glasses drunk to survive lethal [5,5,5], got {rep.BestCandidate.Action.ActionId}");
            Assert(rep.BestCandidate.ImmediateBustProb < 0.001 && rep.BestCandidate.WinProb > 0.35,
                $"Doping 4 stacks (-8) must convert 0% guaranteed death into 0%-bust survival (>35% winProb), got bust={rep.BestCandidate.ImmediateBustProb}, win={rep.BestCandidate.WinProb}");
            ActionEvaluation? blindDrink = rep.RankedCandidates.FirstOrDefault(c => c.Action.Kind == ActionKind.DrinkCup);
            Assert(blindDrink != null && blindDrink.WinProb < 0.001, "Blind drink without Doping must be 0% guaranteed bust");
        }

        // Test 36: Resetting Shot overwrites other active tricks (does NOT preserve Cool Off while gaining a free Check!)
        private static void Test_ResettingShot_OverwritesOtherActiveTricks()
        {
            var rst = new TrickCardInstance("t_rst", "resetting_shot", "重置一饮 Lv.MAX", Level: 4, MinDrunkReq: 2, UnlockedLevel: 4);
            var cool = new TrickCardInstance("t_cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2);
            var liver = new TrickCardInstance("t_liv", "demons_liver", "恶魔之肝 Lv.2", Level: 2, MinDrunkReq: 0, IsPassive: true);
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 38, Cap: 40, HandTricks: new[] { rst, cool, liver }),
                Femme: new SeatState(Seat.Femme, Drunk: 20, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(5), B(5) },
                Cups: MakeCups(3)
            );
            var rule = new ResettingShotTrickRule();
            TableState after = rule.ExpandOutcomes(state, Seat.Player, rst, null, RuleConfig.Default)[0].NextState;
            Assert(!after.Player.SafeHandTricks.Any(t => t.RuleId == "cool_off"),
                "Resetting Shot must overwrite existing active Cool Off instead of preserving it");
            Assert(after.Player.SafeHandTricks.Any(t => t.RuleId == "demons_liver" && t.IsPassive),
                "Resetting Shot must preserve passive Demon's Liver cards per 0x144E05170");
            Assert(after.Player.SafeHandTricks.Any(t => t.RuleId == "check"),
                "Resetting Shot Lv.MAX must still grant bonus Check");

            // At 38/40 facing [5,5,5], Cool Off saves Player while Resetting Shot wipes Cool Off and leads to bust -> Cool Off MUST rank #1!
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:cool_off#t_cool",
                $"Cool Off must strictly beat Resetting Shot when Resetting Shot would wipe Cool Off; got {rep.BestCandidate.Action.ActionId}");
        }

        // Test 37: Pukey Kiss Lv.MAX retains 3 future Checks & applies Player's own Demon's Liver before transfer
        private static void Test_PukeyKiss_RetainsLevelChecksAndAppliesOwnLiver()
        {
            var pk = new TrickCardInstance("t_pk", "pukey_kiss", "呕吐之吻 Lv.MAX", Level: 4, MinDrunkReq: -4, UsesOffsetFromCap: true, UnlockedLevel: 4);
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 19, Cap: 20, HandTricks: new[] { pk }, DemonsLiverReduction: 2),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 1)
                }
            );
            var rule = new PukeyKissTrickRule();
            TableState afterPk = rule.ExpandOutcomes(state, Seat.Player, pk, null, RuleConfig.Default)[0].NextState;
            Assert(afterPk.Player.SafeHandTricks.Count(t => t.RuleId == "check") == 3,
                $"Pukey Kiss Lv.MAX at 19/20 must retain 3 future Checks, got {afterPk.Player.SafeHandTricks.Count}");
            Assert(afterPk.ForcedDrinksRemaining == 1, "Pukey Kiss must immediately enter glass selection (ForcedDrinksRemaining=1)");

            // Player has Demon's Liver -2 and drinks 5° -> transferred positive gain to Femme is 5 - 2 = 3 (Femme 10 -> 13)
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(afterPk, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(!rep.AllLegalActions.Any(a => a.Kind == ActionKind.UseTrick),
                "Retained future Checks from Pukey Kiss must NOT be playable during the immediate ForcedDrinksRemaining=1 selection");
        }

        // Test 38: Double-Fist drinks two known 1° cups to force Femme onto the sole remaining lethal 5° cup!
        private static void Test_DoubleFist_ForcesLethalThirdCupOntoFemme()
        {
            var df = new TrickCardInstance("t_df", "double_fist", "双杯双饮 Lv.1", Level: 1, MinDrunkReq: 2);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 20, HandTricks: new[] { df }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 15),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(1), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(2, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "trick:double_fist#t_df",
                $"Expected Double-Fist #1 to clear both 1° cups and force Femme onto lethal 5°, got {rep.BestCandidate.Action.ActionId} (win={rep.BestCandidate.WinProb})");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Double-Fist forcing Femme onto 5° must achieve 100% win");
        }

        // Test 39: Demon's Blessing boosts Water (-3->-15) AND traps CanonicalScripted Femme on 3-cup tray (since 0x144D9A9E0 ignores +0x2E8)
        private static void Test_DemonsBlessing_WaterBoostAndCanonicalFemmeTrap()
        {
            var bless = new TrickCardInstance("t_bl", "demons_blessing", "恶魔的祝福 Lv.MAX", Level: 4, MinDrunkReq: 10, UnlockedLevel: 4);
            // Case A: CanonicalScripted Femme on 3-cup tray [1°, 1°, 5°] with cup_2=5° known and Femme at 20/30 (5° won't bust, 5°x3=15° busts!)
            var trapState = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 22, Cap: 40, HandTricks: new[] { bless }),
                Femme: new SeatState(Seat.Femme, Drunk: 20, Cap: 30),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(1), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(2, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            var solver = new ExpectiminimaxSolver();
            var canonicalBudget = new SolveBudget(MaxNodes: 15_000, MaxDepth: 8, MaxTimeMs: 50, TopK: 3, Opponent: OpponentModel.CanonicalScripted);
            SolveReport trapRep = solver.Solve(trapState, Seat.Player, RuleConfig.Default, canonicalBudget);
            Assert(trapRep.BestCandidate!.Action.ActionId == "trick:demons_blessing#t_bl@cup_2",
                $"Under CanonicalScripted Femme AI, blessing cup_2 (5°->15°) should rank #1 as a 50% lethal trap, got {trapRep.BestCandidate.Action.ActionId}");

            // Case B: Blessing Water (-3° -> -15° at Lv.MAX) to sober up massively from 46/50!
            var waterState = new TableState(
                RoundIndex: 4, TurnIndex: 6, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 46, Cap: 50, HandTricks: new[] { bless }),
                Femme: new SeatState(Seat.Femme, Drunk: 20, Cap: 50),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(5), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: -3),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(2, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            SolveReport waterRep = solver.Solve(waterState, Seat.Player, RuleConfig.Default, canonicalBudget);
            Assert(waterRep.BestCandidate!.Action.ActionId == "trick:demons_blessing#t_bl@cup_0",
                $"Blessing known Water cup_0 (-3°->-15°) at 46/50 must rank #1, got {waterRep.BestCandidate.Action.ActionId}");
        }

        // Test 40: Reverse Glass Select (+0x2C9) swaps drinkers -> Player picks lethal 5° cup to kill Femme!
        private static void Test_FemmeRule_ReverseGlassSelectHandsLethalCupToFemme()
        {
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 20),
                Femme: new SeatState(Seat.Femme, Drunk: 16, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5)
                },
                IsReverseGlassSelect: true
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_1",
                $"Under Reverse Glass Select, picking cup_1 (5°) hands it to Femme (16+5=21>=20 BUST!), got {rep.BestCandidate.Action.ActionId}");
            AssertNear(rep.BestCandidate.WinProb, 1.0, 1e-6, "Reverse Glass Select handing 5° to Femme at 16/20 must guarantee 100% win");
            Assert(rep.BestCandidate.ShortReasonZh.Contains("选杯互换"), "Reverse Glass Select reason must alert advisor");
        }

        // Test 41: Femme's Blessing (-10 Cap unless Player drinks strictly stronger than Femme)
        private static void Test_FemmeRule_FemmesBlessingCapPenalty()
        {
            // Player 15/25 vs Femme 10/40 on [1°, 5°]:
            // - Drinking 1° -> Player 16/25, Femme drinks 5° (15/40). Player (1) <= Femme (5) -> Cap -10 -> 16/15 INSTANT BUST!
            // - Drinking 5° -> Player 20/25, Femme drinks 1° (11/40). Player (5) > Femme (1) -> NO penalty -> 20/25 SURVIVES!
            var state = new TableState(
                RoundIndex: 4, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 15, Cap: 25),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 40),
                ActiveRule: new ActiveFemmeRule("femmes_blessing", "梵的祝福", 1, 1),
                RemainingPool: new[] { B(1), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_1",
                $"Under Femme's Blessing, drinking 5° beats Femme's 1° to avoid lethal -10 Cap penalty; got {rep.BestCandidate.Action.ActionId}");
            ActionEvaluation? drink1 = rep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "drink:cup_0");
            Assert(drink1 != null && drink1.WinProb < 0.001,
                $"Drinking 1° under Femme's Blessing at 15/25 must cause 16/15 Cap-drop bust (win=0%), got {drink1?.WinProb}");
        }

        // Test 42: Demon's Decree makes Water (-3°) HURT Femme (+3°) and leaves Pukey Kiss transfer hurting Femme
        private static void Test_FemmeRule_DemonsDecreeWaterAndPukeyKiss()
        {
            var pk = new TrickCardInstance("t_pk", "pukey_kiss", "呕吐之吻 Lv.1", Level: 1, MinDrunkReq: -4, UsesOffsetFromCap: true);
            // Case A: Femme at 18/20 under Demon's Decree, Player drinks 1° leaving Water (-3°) -> Femme takes -(-3) = +3 -> 21/20 BUST!
            var waterKill = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 20),
                Femme: new SeatState(Seat.Femme, Drunk: 18, Cap: 20),
                ActiveRule: new ActiveFemmeRule("demons_decree", "恶魔谕令", 1, 1),
                RemainingPool: new[] { B(1), B(-3) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: -3)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport waterRep = solver.Solve(waterKill, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(waterRep.BestCandidate!.Action.ActionId == "drink:cup_0" && waterRep.BestCandidate.WinProb > 0.999,
                $"Under Demon's Decree, leaving Water (-3°) for Femme at 18/20 must bust Femme (+3->21/20, 100% win), got {waterRep.BestCandidate.Action.ActionId}:{waterRep.BestCandidate.WinProb}");

            // Case B: Pukey Kiss transfers Player's +9 gain onto Femme at 15/20 under Demon's Decree -> 24/20 BUST (not healed!)
            var pkKill = new TableState(
                RoundIndex: 3, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 17, Cap: 20, HandTricks: new[] { pk }),
                Femme: new SeatState(Seat.Femme, Drunk: 15, Cap: 20),
                ActiveRule: new ActiveFemmeRule("demons_decree", "恶魔谕令", 1, 1),
                RemainingPool: new[] { B(9), B(9) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 9),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 9)
                }
            );
            SolveReport pkRep = solver.Solve(pkKill, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(pkRep.BestCandidate!.Action.ActionId == "trick:pukey_kiss#t_pk" && pkRep.BestCandidate.WinProb > 0.999,
                $"Pukey Kiss under Demon's Decree must transfer +9 to bust Femme (15+9=24/20), got {pkRep.BestCandidate.Action.ActionId}:{pkRep.BestCandidate.WinProb}");
        }

        // Test 43: Last Call requires Overkill (>= Cap + 10) to defeat Femme; non-Overkill resets Femme to Cap - 6
        private static void Test_FemmeRule_LastCallOverkillAndCapMinus6Reset()
        {
            // Femme 25/30 under Last Call (Overkill >= 40):
            // Cup 0 = +9° -> 25+9=34 (<40, NOT Overkill -> resets to 30-6=24!)
            // Cup 1 = +9° blessed x2 = +18° -> 25+18=43 (>=40 OVERKILL -> 100% WIN!)
            var state = new TableState(
                RoundIndex: 4, TurnIndex: 5, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 25),
                Femme: new SeatState(Seat.Femme, Drunk: 25, Cap: 30),
                ActiveRule: new ActiveFemmeRule("last_call", "终杯宣告", 1, 1),
                RemainingPool: new[] { B(9), B(9) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 9, CupProofMultiplier: 1),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 9, CupProofMultiplier: 2)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            // Player MUST drink cup 0 (+9 -> 14/25) to leave blessed cup 1 (+18 -> Femme 43/30 OVERKILL = 100% win!)
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_0" && rep.BestCandidate.WinProb > 0.999,
                $"Under Last Call, Player should drink normal 9° so Femme takes blessed 18° for >=40 Overkill (100% win), got {rep.BestCandidate.Action.ActionId}:{rep.BestCandidate.WinProb}");
        }

        // Test 44: All 18 official Femme rules have verified Chinese mechanics descriptions
        private static void Test_FemmeRule_All18DescriptionsVerified()
        {
            Assert(GameCatalog.FemmeRules.Count == 18, $"Expected 18 official Femme rules, got {GameCatalog.FemmeRules.Count}");
            foreach (FemmeRuleDefinition r in GameCatalog.FemmeRules)
            {
                string desc = GameCatalog.FormatFemmeRuleDescZh(r.RuleId);
                Assert(!string.IsNullOrWhiteSpace(desc), $"Missing FormatFemmeRuleDescZh text for Femme rule '{r.RuleId}'");
            }
            Assert(GameCatalog.FormatFemmeRuleDescZh("femmes_blessing").Contains("-10"), "Femme's Blessing text must state -10 Cap");
            Assert(GameCatalog.FormatFemmeRuleDescZh("last_call").Contains("+10") && GameCatalog.FormatFemmeRuleDescZh("last_call").Contains("-6"),
                "Last Call text must state +10 Overkill and Cap-6 reset");
        }

        // Test 45: Bottle rack fatal lineup ([+5,+5,+5] at Player 12/15 vs Femme 0/18) recommends rack:reroll
        private static void Test_BottleRack_FatalLineupPrefersReroll()
        {
            var fatalRack = new BottleRackPreview(
                Bottles: new[] { B(5), B(5), B(5) },
                RerollCoinCost: 10,
                ProjectedCoinReward: 30,
                CanReroll: true,
                FreeRerollsRemaining: 0);
            var paidState = new TableState(
                RoundIndex: 2, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.BottleRackSetup, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 15, Coins: 100),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RackPreview: fatalRack);

            var solver = new ExpectiminimaxSolver();
            SolveReport paidRep = solver.Solve(paidState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(paidRep.BestCandidate!.Action.ActionId == "rack:reroll",
                $"100% lethal [+5,+5,+5] rack at 12/15 with 10-coin reroll should recommend rack:reroll, got {paidRep.BestCandidate.Action.ActionId} ({paidRep.BestCandidate.WinProb:P1})");

            // Also verify free reroll (0 coins via FreeChangeCount) clearly labels 免费更改
            var freeState = paidState with { RackPreview = fatalRack with { RerollCoinCost = 0, FreeRerollsRemaining = 1 } };
            SolveReport freeRep = solver.Solve(freeState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(freeRep.BestCandidate!.Action.ActionId == "rack:reroll" && freeRep.BestCandidate.Action.LabelZh.Contains("免费更改"),
                $"Free reroll on lethal rack must be #1 and labeled 免费更改, got {freeRep.BestCandidate.Action.ActionId}:{freeRep.BestCandidate.Action.LabelZh}");
        }

        // Test 46: Bottle rack with Water (-3°) + [+1, +5] when Player is drunk (12/15) & Femme near bust (4/6) prefers Lock In
        private static void Test_BottleRack_FavorableLineupPrefersConfirm()
        {
            var goodRack = new BottleRackPreview(
                Bottles: new[]
                {
                    new BottleSpec("water", "水", -3),
                    new BottleSpec("hellmouth", "地狱味美思", 1),
                    new BottleSpec("satavodka", "撒旦伏特加", 5, IsSpecial: true)
                },
                RerollCoinCost: 20,
                ProjectedCoinReward: 15,
                CanReroll: true);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.BottleRackSetup, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 15, Coins: 100),
                Femme: new SeatState(Seat.Femme, Drunk: 4, Cap: 6),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RackPreview: goodRack);

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.BestCandidate!.Action.ActionId == "rack:confirm",
                $"Favorable [-3,+1,+5 special] rack against 4/6 Femme should recommend rack:confirm, got {rep.BestCandidate.Action.ActionId} ({rep.BestCandidate.WinProb:P1})");
            Assert(rep.BestCandidate.ShortReasonZh.Contains("含水") && rep.BestCandidate.ShortReasonZh.Contains("七宗罪"),
                $"Confirm reason should note Water & 7-sin special bottle: {rep.BestCandidate.ShortReasonZh}");
        }

        // Test 47: Bottle rack unaffordable reroll omits rack:reroll and notes coin shortage
        private static void Test_BottleRack_UnaffordableRerollOmitted()
        {
            var rack = new BottleRackPreview(
                Bottles: new[] { B(5), B(5), B(5) },
                RerollCoinCost: 20,
                ProjectedCoinReward: 30,
                CanReroll: true);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.BottleRackSetup, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 15, Coins: 5),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RackPreview: rack);

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(rep.AllLegalActions.Count == 1 && rep.BestCandidate!.Action.ActionId == "rack:confirm",
                $"Unaffordable reroll must only expose rack:confirm, got {string.Join(",", rep.AllLegalActions.Select(a => a.ActionId))}");
            Assert(rep.BestCandidate!.ShortReasonZh.Contains("硬币5<更改费20"),
                $"Reason must explain coin shortage: {rep.BestCandidate.ShortReasonZh}");
        }

        // Test 48: Femme rule suggestion recommends rerolling dangerous rules (Last Call / Demon's Decree / Brain Fog / Femme's Blessing)
        private static void Test_FemmeRuleSuggestion_DangerousRulesPreferReroll()
        {
            var solver = new ExpectiminimaxSolver();
            var tricks = new[]
            {
                new TrickCardInstance("t1", "check", "查验 Lv.1", 1, 1),
                new TrickCardInstance("t2", "breakthrough", "碎杯破局 Lv.1", 1, 2),
                new TrickCardInstance("t3", "cool_off", "冷静 Lv.1", 1, 2)
            };

            // A. Last Call when Femme is at 14/18 -> reroll!
            var lastCallState = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.FemmeRuleReveal, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 6, Cap: 20, Coins: 200, HandTricks: tricks),
                Femme: new SeatState(Seat.Femme, Drunk: 14, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RuleSuggestion: new FemmeRuleSuggestionPreview(new ActiveFemmeRule("last_call", "终杯宣告", 1, 1), null, 30, true));
            SolveReport lcRep = solver.Solve(lastCallState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(lcRep.BestCandidate!.Action.ActionId == "rule:reroll",
                $"Last Call when Femme is 14/18 must recommend rule:reroll, got {lcRep.BestCandidate.Action.ActionId}");

            // B. Demon's Decree when Femme is at 12/18 -> reroll!
            var decreeState = lastCallState with
            {
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("demons_decree", "恶魔谕令", 1, 1), null, 30, true)
            };
            SolveReport decRep = solver.Solve(decreeState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(decRep.BestCandidate!.Action.ActionId == "rule:reroll",
                $"Demon's Decree when Femme is 12+/18 must recommend rule:reroll, got {decRep.BestCandidate.Action.ActionId}");

            // C. Brain Fog with 3 active tricks at low drunk (4/20) -> reroll!
            var fogState = lastCallState with
            {
                Player = new SeatState(Seat.Player, Drunk: 4, Cap: 20, Coins: 200, HandTricks: tricks),
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("brain_fog", "脑雾", 1, 1), null, 20, true)
            };
            SolveReport fogRep = solver.Solve(fogState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(fogRep.BestCandidate!.Action.ActionId == "rule:reroll",
                $"Brain Fog locking 3 active cards at 4/20 must recommend rule:reroll, got {fogRep.BestCandidate.Action.ActionId}");

            // D. Femme's Blessing when Player has small margin (12/20) -> reroll!
            var blessState = lastCallState with
            {
                Player = new SeatState(Seat.Player, Drunk: 12, Cap: 20, Coins: 200),
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("femmes_blessing", "梵的祝福", 1, 1), null, 30, true)
            };
            SolveReport blessRep = solver.Solve(blessState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(blessRep.BestCandidate!.Action.ActionId == "rule:reroll",
                $"Femme's Blessing at 12/20 (only 8 margin vs -10 Cap) must recommend rule:reroll, got {blessRep.BestCandidate.Action.ActionId}");
        }

        // Test 49: Femme rule suggestion recommends accepting benign/favorable rules and respects coin affordability
        private static void Test_FemmeRuleSuggestion_FavorableAcceptAndCoinGate()
        {
            var solver = new ExpectiminimaxSolver();

            // A. Water Chaser when Player is drunk (10/18) -> accept!
            var waterState = new TableState(
                RoundIndex: 2, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.FemmeRuleReveal, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 18, Coins: 200),
                Femme: new SeatState(Seat.Femme, Drunk: 4, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                RuleSuggestion: new FemmeRuleSuggestionPreview(new ActiveFemmeRule("water_chaser", "酒后水", 1, 1), null, 10, true));
            SolveReport waterRep = solver.Solve(waterState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(waterRep.BestCandidate!.Action.ActionId == "rule:accept",
                $"Water Chaser when Player is 10/18 should recommend rule:accept, got {waterRep.BestCandidate.Action.ActionId}");

            // B. Inferno Seven -> accept!
            var infernoState = waterState with
            {
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("inferno_seven", "炼狱七宗罪", 1, 1), null, 10, true)
            };
            SolveReport infernoRep = solver.Solve(infernoState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(infernoRep.BestCandidate!.Action.ActionId == "rule:accept",
                $"Inferno Seven should recommend rule:accept, got {infernoRep.BestCandidate.Action.ActionId}");

            // C. Astaquila when Femme is at 0/18 -> harmless -> accept (don't waste coins)!
            var astZeroState = waterState with
            {
                Femme = new SeatState(Seat.Femme, Drunk: 0, Cap: 18),
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("astaquila", "阿斯塔龙舌兰", 1, 1), null, 30, true)
            };
            SolveReport astZeroRep = solver.Solve(astZeroState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(astZeroRep.BestCandidate!.Action.ActionId == "rule:accept",
                $"Astaquila when Femme has 0 drunk is harmless and should accept, got {astZeroRep.BestCandidate.Action.ActionId}");

            // D. Brain Fog with 0 active hand cards -> accept!
            var emptyHandFog = waterState with
            {
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("brain_fog", "脑雾", 1, 1), null, 20, true)
            };
            SolveReport emptyFogRep = solver.Solve(emptyHandFog, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(emptyFogRep.BestCandidate!.Action.ActionId == "rule:accept",
                $"Brain Fog with 0 active hand cards should accept, got {emptyFogRep.BestCandidate.Action.ActionId}");

            // E. Unaffordable reroll on Demon's Decree (coins 10 < cost 40) -> only rule:accept exposed
            var brokeState = waterState with
            {
                Player = new SeatState(Seat.Player, Drunk: 6, Cap: 20, Coins: 10),
                Femme = new SeatState(Seat.Femme, Drunk: 14, Cap: 18),
                RuleSuggestion = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("demons_decree", "恶魔谕令", 1, 1), null, 40, true)
            };
            SolveReport brokeRep = solver.Solve(brokeState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(brokeRep.AllLegalActions.Count == 1 && brokeRep.BestCandidate!.Action.ActionId == "rule:accept",
                $"Unaffordable Femme rule reroll must only expose rule:accept, got {string.Join(",", brokeRep.AllLegalActions.Select(a => a.ActionId))}");
            Assert(brokeRep.BestCandidate!.ShortReasonZh.Contains("硬币10<更改费40"),
                $"Reason must state coin shortage: {brokeRep.BestCandidate.ShortReasonZh}");
        }

        // Test 50: Full 54-soul catalog & all 34 interact spot labels
        private static void Test_SoulCatalog_All54AndSpotsVerified()
        {
            Assert(GameCatalog.Souls.Count == 54, $"Expected 54 official souls, got {GameCatalog.Souls.Count}");
            Assert(GameCatalog.FindSoul("DA_Soul_Unique_Pride01")?.NameZh == "傲慢之魂Ⅰ", "FindSoul must strip DA_Soul_ prefix");
            Assert(GameCatalog.FindSoul("SOULS_COMMON_MISER01")?.NameZh == "守财奴之魂", "FindSoul must strip SOULS_ prefix");
            Assert(GameCatalog.FindSoul("special_silver01")?.IsKeySoul == true, "Silver Soul must be marked IsKeySoul");
            Assert(GameCatalog.FindSoul("unique_ice03")?.IsCursed == true && GameCatalog.FindSoul("unique_ice03")?.BaseCoinCost == 0,
                "Cursed Soul III must be IsCursed and 0 base coins");
            for (int id = 1; id <= 33; id++)
            {
                string label = GameCatalog.FormatInteractSpotNameZh(id);
                Assert(!string.IsNullOrWhiteSpace(label) && !label.StartsWith("探索点#"),
                    $"Spot ID {id} missing explicit Chinese label: {label}");
            }
        }

        // Test 51: Free Special Key Soul & core Permanent Soul accept; broke player blocked
        private static void Test_SoulChoice_KeyAndPermanentAndCoinGate()
        {
            var solver = new ExpectiminimaxSolver();

            // A. Free Silver Soul -> strongly accept
            var silverChoice = new SoulChoicePreview("special_silver01", "白银之魂", "special", 0, "永久手牌上限+1，并引出「白银之钥」", CanAcquire: true, IsKeySoul: true);
            var silverState = new TableState(
                RoundIndex: 2, TurnIndex: 0, CupOrderEpoch: 1,
                Phase: TurnPhase.BarExploration, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 0, Cap: 20, Coins: 0),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                Exploration: new BarExplorationSnapshot(true, 2, 3, 2, Array.Empty<string>(), ActiveSoulChoice: silverChoice));
            SolveReport silverRep = solver.Solve(silverState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(silverRep.BestCandidate!.Action.ActionId == "soul:accept" && silverRep.BestCandidate.WinProb >= 0.90,
                $"Free Silver Soul must be #1 soul:accept (>=90%), got {silverRep.BestCandidate.Action.ActionId}:{silverRep.BestCandidate.WinProb:P1}");

            // B. Lost Soul I (50 coins) with 120 coins -> strongly accept
            var darekaChoice = new SoulChoicePreview("unique_dareka01", "无名之魂Ⅰ", "unique", 50, "永久强化「查验/双杯双饮/冷静」解锁 Lv.2", CanAcquire: true);
            var darekaState = silverState with
            {
                Player = new SeatState(Seat.Player, Drunk: 0, Cap: 20, Coins: 120),
                Exploration = new BarExplorationSnapshot(true, 2, 3, 2, Array.Empty<string>(), ActiveSoulChoice: darekaChoice)
            };
            SolveReport darekaRep = solver.Solve(darekaState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(darekaRep.BestCandidate!.Action.ActionId == "soul:accept",
                $"Lost Soul I (50c with 120c) should recommend soul:accept, got {darekaRep.BestCandidate.Action.ActionId}");

            // C. Broke player (20 coins < 50 coins) -> only soul:reject exposed
            var brokeState = darekaState with
            {
                Player = new SeatState(Seat.Player, Drunk: 0, Cap: 20, Coins: 20),
                Exploration = new BarExplorationSnapshot(true, 2, 3, 2, Array.Empty<string>(), ActiveSoulChoice: darekaChoice with { CanAcquire = false })
            };
            SolveReport brokeRep = solver.Solve(brokeState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(brokeRep.AllLegalActions.Count == 1 && brokeRep.BestCandidate!.Action.ActionId == "soul:reject",
                $"Unaffordable soul must only expose soul:reject, got {string.Join(",", brokeRep.AllLegalActions.Select(a => a.ActionId))}");
            Assert(brokeRep.BestCandidate!.ShortReasonZh.Contains("硬币20<所需50"),
                $"Reason must state coin shortage: {brokeRep.BestCandidate.ShortReasonZh}");
        }

        // Test 52: Single-round Common Soul protects coin reserve when bankroll is tight
        private static void Test_SoulChoice_SingleRoundCoinReserveProtection()
        {
            var solver = new ExpectiminimaxSolver();
            var blessed = new SoulChoicePreview("common_blessed01", "受祝福之魂", "common", 50, "仅限下一轮：初始手牌+1，酒诡醉酒度要求-3", CanAcquire: true, IsSingleRound: true);

            // Rich player (220 coins at Lv.2, reserve=60 -> 170 left) -> accept!
            var richState = new TableState(
                RoundIndex: 2, TurnIndex: 0, CupOrderEpoch: 1,
                Phase: TurnPhase.BarExploration, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 0, Cap: 20, Coins: 220),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 36),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                Exploration: new BarExplorationSnapshot(true, 1, 3, 2, Array.Empty<string>(), ActiveSoulChoice: blessed));
            SolveReport richRep = solver.Solve(richState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(richRep.BestCandidate!.Action.ActionId == "soul:accept",
                $"Rich player (220c) should accept Blessed Soul (50c), got {richRep.BestCandidate.Action.ActionId}");

            // Tight bankroll (60 coins at Lv.3, reserve=90 -> only 10 left, 3 searches remaining) -> reject to save coins!
            var tightState = richState with
            {
                Player = new SeatState(Seat.Player, Drunk: 0, Cap: 22, Coins: 60),
                Exploration = new BarExplorationSnapshot(true, 3, 3, 3, Array.Empty<string>(), ActiveSoulChoice: blessed)
            };
            SolveReport tightRep = solver.Solve(tightState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(tightRep.BestCandidate!.Action.ActionId == "soul:reject",
                $"Tight bankroll (60c at Lv.3) should reject single-round soul to protect coin reserve, got {tightRep.BestCandidate.Action.ActionId}");
        }

        // Test 53: Verified HasEscapeSpecialSoul (0x144D8F570): first 2 Cursed Souls are safe 0-coin permanent buffs; 3rd locks END_030 Cocytus
        private static void Test_SoulChoice_CursedEndingWarningAndKeyRoute()
        {
            var solver = new ExpectiminimaxSolver();
            var cursed1 = new SoulChoicePreview("unique_ice01", "受诅咒之魂Ⅰ", "unique", 0, "永久上限+5且每回合免费更改+1（⚠️侵蚀灵魂/诅咒分支）", CanAcquire: true, IsCursed: true);
            var cursed3 = new SoulChoicePreview("unique_ice03", "受诅咒之魂Ⅲ", "unique", 0, "永久上限+12且每回合免费更改+1（⚠️侵蚀灵魂/诅咒分支）", CanAcquire: true, IsCursed: true);

            // A. First Cursed Soul (ownedCursed=0) even with Silver Key -> safe free permanent buff (accept!)
            var firstCursedState = new TableState(
                RoundIndex: 3, TurnIndex: 0, CupOrderEpoch: 1,
                Phase: TurnPhase.BarExploration, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 0, Cap: 22, Coins: 150),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 66),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                Exploration: new BarExplorationSnapshot(true, 2, 3, 3, new[] { "KEY_SILVER" }, ActiveSoulChoice: cursed1, OwnedCursedSoulCount: 0));
            SolveReport firstRep = solver.Solve(firstCursedState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(firstRep.BestCandidate!.Action.ActionId == "soul:accept" && firstRep.BestCandidate.ShortReasonZh.Contains("全部3个"),
                $"1st Cursed Soul (0/3 owned) should recommend soul:accept and explain 3-soul rule, got {firstRep.BestCandidate.Action.ActionId}:{firstRep.BestCandidate.ShortReasonZh}");

            // B. Third Cursed Soul (ownedCursed=2) with Key Item -> advises soul:reject with LethalRisk red-card warning!
            var thirdCursedState = firstCursedState with
            {
                Exploration = new BarExplorationSnapshot(true, 2, 3, 3, new[] { "KEY_SILVER", "KEY_GOLD" }, ActiveSoulChoice: cursed3, OwnedCursedSoulCount: 2)
            };
            SolveReport thirdRep = solver.Solve(thirdCursedState, Seat.Player, RuleConfig.Default, SolveBudget.Default);
            Assert(thirdRep.BestCandidate!.Action.ActionId == "soul:reject",
                $"3rd Cursed Soul (2/3 owned) with Keys must advise soul:reject, got {thirdRep.BestCandidate.Action.ActionId}");
            ActionEvaluation? acceptEv = thirdRep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "soul:accept");
            Assert(acceptEv != null && acceptEv.RiskTag == RiskTag.LethalRisk && acceptEv.ShortReasonZh.Contains("极寒冰狱"),
                $"3rd Cursed Soul accept must be LethalRisk warning of 极寒冰狱: {acceptEv?.RiskTag}:{acceptEv?.ShortReasonZh}");
        }

        // Test 54: Optional Search Radar ranks Key > Black Rabbit > Permanent > Single-Round > 3rd Cursed > Unaffordable
        private static void Test_SearchRadar_PriorityRanking()
        {
            var targets = new[]
            {
                ExpectiminimaxSolver.ScoreRadarTarget(7,  "common_envy05",    50, playerCoins: 80, gameLevel: 2, hasOwnedKeys: true, ownedCursedSoulCount: 2),
                ExpectiminimaxSolver.ScoreRadarTarget(12, "special_silver01", 0,  playerCoins: 80, gameLevel: 2, hasOwnedKeys: true, ownedCursedSoulCount: 2),
                ExpectiminimaxSolver.ScoreRabbitRadarTarget(20, hasMemo: true, isChallengeMode: false),
                ExpectiminimaxSolver.ScoreRabbitRadarTarget(25, hasMemo: false, isChallengeMode: false),
                ExpectiminimaxSolver.ScoreRadarTarget(31, "unique_dareka01",  50, playerCoins: 80, gameLevel: 2, hasOwnedKeys: true, ownedCursedSoulCount: 2),
                ExpectiminimaxSolver.ScoreRadarTarget(9,  "unique_ice03",     0,  playerCoins: 80, gameLevel: 2, hasOwnedKeys: true, ownedCursedSoulCount: 2),
                ExpectiminimaxSolver.ScoreRadarTarget(5,  "unique_charity01", 100, playerCoins: 80, gameLevel: 2, hasOwnedKeys: true, ownedCursedSoulCount: 2)
            }.OrderByDescending(t => t.PriorityScore).ToList();

            Assert(targets[0].SoulKey == "special_silver01" && targets[0].PriorityScore == 100, $"#1 radar target should be free Silver Soul (100), got {targets[0].SoulKey}:{targets[0].PriorityScore}");
            Assert(targets[1].TargetKind == "rabbit" && targets[1].HasMemo && targets[1].PriorityScore == 98,
                $"#2 radar target should be Memo Black Rabbit (98), got {targets[1].SoulKey}:{targets[1].PriorityScore}");
            Assert(targets[2].TargetKind == "rabbit" && !targets[2].HasMemo && targets[2].PriorityScore == 97,
                $"#3 radar target should be Coin Black Rabbit (97), got {targets[2].SoulKey}:{targets[2].PriorityScore}");
            Assert(targets[^1].SoulKey == "unique_charity01" && targets[^1].RecommendReasonZh!.Contains("硬币不足"),
                $"Unaffordable soul must sink to bottom with coin warning, got {targets[^1].SoulKey}:{targets[^1].RecommendReasonZh}");
            SearchRadarTarget cursed3 = targets.First(t => t.SoulKey == "unique_ice03");
            SearchRadarTarget dareka = targets.First(t => t.SoulKey == "unique_dareka01");
            Assert(cursed3.PriorityScore < dareka.PriorityScore && cursed3.RecommendReasonZh!.Contains("极寒冰狱"),
                $"3rd Cursed Soul must be demoted below Lost Soul I when holding Keys: score={cursed3.PriorityScore}, reason={cursed3.RecommendReasonZh}");
        }

        // Test 55: Cool Off dropping Player AlcoholMax <= 0 triggers END_050 self-destruct (100% bust, LethalRisk)
        private static void Test_CoolOff_CapZeroSelfDestructGuardrail()
        {
            var coolLv1 = new TrickCardInstance("t_cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2, UnlockedLevel: 1);
            // Player at 2/3 Cap: Cool Off Lv.1 (-3 Cap) drops Cap to 0 -> instant END_050 self-destruct!
            // Meanwhile Cup 0 = Water (-3°) survives safely (0/3 Cap).
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 2, Cap: 3, HandTricks: new[] { coolLv1 }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 12),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: -3),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5)
                }
            );
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 5));
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_0" && rep.BestCandidate.WinProb > 0.99,
                $"Solver must avoid Cool Off Cap=0 suicide and pick safe Water cup (leaving 5° to bust Femme), got {rep.BestCandidate.Action.ActionId}:{rep.BestCandidate.WinProb:P1}");
            ActionEvaluation? coolEv = rep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "trick:cool_off#t_cool");
            Assert(coolEv != null && coolEv.ImmediateBustProb >= 0.999 && coolEv.WinProb <= 0.001 && coolEv.RiskTag == RiskTag.LethalRisk,
                $"Cool Off dropping Cap<=0 must evaluate to 100% bust / 0% win / LethalRisk, got bust={coolEv?.ImmediateBustProb}, win={coolEv?.WinProb}, risk={coolEv?.RiskTag}");
            Assert(coolEv!.ShortReasonZh.Contains("自我亵渎"),
                $"Cool Off Cap<=0 reason must explicitly warn of END_050 自我亵渎: {coolEv.ShortReasonZh}");
        }

        // Test 56: Bar exploration advisories cover FamRoom Lust unlock, 3rd night BAD END, 3rd painting BAD END, keys, BarDrink, TripDeath, Challenge
        private static void Test_BarExploration_AdvisoriesMatrix()
        {
            // A. First FamInRoom unlock (no LustSoul yet) + 3rd painting armed + 2 keys without fragment
            var s1 = new BarExplorationSnapshot(
                IsWinSearch: true, RemainingSearchCount: 2, MaxSearchCount: 3, GameLevel: 3,
                OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD" },
                BarDrinkUsed: false, FamInRoom: true, OneNightCount: 0, LustSoulUnlocked: false,
                SeenPaintingCount: 2, SeenFamRoomPainting: true, SeenToiletPainting: true, SeenBarPainting: false,
                PandoraEndingAchieved: false);
            IReadOnlyList<string> adv1 = ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s1, playerCoins: 150);
            Assert(adv1.Any(a => a.Contains("色欲之魂")), $"Must highlight first FamInRoom Lust Soul unlock: {string.Join(" | ", adv1)}");
            Assert(adv1.Any(a => a.Contains("潘多拉魔盒")), $"Must warn about 3rd BarPainting instant-death: {string.Join(" | ", adv1)}");
            Assert(adv1.Any(a => a.Contains("心生地狱")), $"2 keys without Goddess Fragment must warn against choosing Close Hell: {string.Join(" | ", adv1)}");
            Assert(!adv1.Any(a => a.Contains("陪我喝一杯")), "BarDrink reminder should stay quiet while Fam is resting in back room");

            // B. 3rd night warning (OneNightCount == 2) + 3 keys ready
            var s2 = new BarExplorationSnapshot(
                IsWinSearch: true, RemainingSearchCount: 1, MaxSearchCount: 3, GameLevel: 3,
                OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD", "KEY_GODDESS_FRAGMENT" },
                FamInRoom: true, OneNightCount: 2, LustSoulUnlocked: true, OneNightEndingAchieved: false);
            IReadOnlyList<string> adv2 = ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s2, playerCoins: 200);
            Assert(adv2.Any(a => a.Contains("为你沉醉")), $"Must warn 3rd night triggers END_010 为你沉醉: {string.Join(" | ", adv2)}");
            Assert(adv2.Any(a => a.Contains("三钥齐备")), $"Must guide 3 keys to Lv.4 True/Happy End: {string.Join(" | ", adv2)}");

            // C. Normal win search with BarDrink unused
            var s3 = new BarExplorationSnapshot(
                IsWinSearch: true, RemainingSearchCount: 2, MaxSearchCount: 3, GameLevel: 1,
                OwnedKeyItems: Array.Empty<string>(), BarDrinkUsed: false, FamInRoom: false);
            IReadOnlyList<string> adv3 = ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s3, playerCoins: 80);
            Assert(adv3.Any(a => a.Contains("陪我喝一杯")), $"Must remind free BarDrink when unused: {string.Join(" | ", adv3)}");

            // D. Lose search TripDeath 50% (first time) vs 5% (after achieved) + Challenge mode 800-coin jump
            var s4 = new BarExplorationSnapshot(
                IsWinSearch: false, RemainingSearchCount: 1, MaxSearchCount: 2, GameLevel: 2,
                OwnedKeyItems: Array.Empty<string>(), TripDeathArmed: true, TripDeathEndingAchieved: false);
            Assert(ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s4, 100).Any(a => a.Contains("50%")), "First TripDeath must report 50%");
            Assert(ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s4 with { TripDeathEndingAchieved = true }, 100).Any(a => a.Contains("5%")),
                "Achieved TripDeath must report 5%");

            var s5 = new BarExplorationSnapshot(
                IsWinSearch: true, RemainingSearchCount: 2, MaxSearchCount: 3, GameLevel: 5,
                OwnedKeyItems: Array.Empty<string>(), BarDrinkUsed: true, IsChallengeMode: true);
            Assert(ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(s5, 850).Any(a => a.Contains("800币")),
                "Challenge mode with >=800 coins should mention +10 round jump");
        }

        // Test 57: EndingRoutePlanner covers all 11 official endings, aliases, and auto_next_unowned topological cruise
        private static void Test_EndingRoutePlanner_All11AndAutoCruise()
        {
            Assert(EndingRoutePlanner.Endings.Count == 11, $"Expected 11 official endings, got {EndingRoutePlanner.Endings.Count}");
            Assert(EndingRoutePlanner.NormalizeTargetEnding("end_080") == "END_080", "Normalize must upper-case END_080");
            Assert(EndingRoutePlanner.NormalizeTargetEnding("女神重临") == "END_080", "Normalize must accept Chinese name alias");
            Assert(EndingRoutePlanner.NormalizeTargetEnding("auto") == "auto_next_unowned", "Normalize must map auto -> auto_next_unowned");
            Assert(EndingRoutePlanner.NormalizeTargetEnding("invalid_xyz") == "none", "Unknown ending must degrade cleanly to none");

            // Every single one of the 11 endings produces an active plan with non-empty Chinese summary/action
            var baseProg = new EndingProgressState(GameLevel: 2, Round: 3, RemainLp: 3, PlayerCoins: 150);
            foreach (EndingDefinition def in EndingRoutePlanner.Endings)
            {
                EndingRoutePlan plan = EndingRoutePlanner.ComputePlan(def.EndingKey, baseProg);
                Assert(plan.IsActive && plan.ResolvedEndingKey == def.EndingKey, $"Expected active plan for {def.EndingKey}");
                Assert(!string.IsNullOrWhiteSpace(plan.StageSummaryZh) && !string.IsNullOrWhiteSpace(plan.NextActionZh),
                    $"Plan for {def.EndingKey} must have non-empty Chinese stage & action");
            }

            // auto_next_unowned picks END_050 first when empty, skips achieved, locks END_100 during challenge run, and completes cleanly at 11/11
            EndingRoutePlan firstAuto = EndingRoutePlanner.ComputePlan("auto_next_unowned", baseProg);
            Assert(firstAuto.ResolvedEndingKey == "END_050" && firstAuto.Objective == TacticalObjective.SelfDestructCoolOff,
                $"Fresh auto cruise should start with END_050, got {firstAuto.ResolvedEndingKey}");

            EndingRoutePlan chalAuto = EndingRoutePlanner.ComputePlan("auto_next_unowned", baseProg with { IsChallengeMode = true, GameLevel = 5 });
            Assert(chalAuto.ResolvedEndingKey == "END_100",
                $"Active challenge run should opportunistically target END_100, got {chalAuto.ResolvedEndingKey}");

            EndingRoutePlan threeKeysAuto = EndingRoutePlanner.ComputePlan("auto_next_unowned", baseProg with
            {
                OwnedKeyItems = new[] { "KEY_SILVER", "KEY_GOLD", "KEY_GODDESS_FRAGMENT" },
                AchievedEndingIds = new[] { 9 }
            });
            Assert(threeKeysAuto.ResolvedEndingKey == "END_090",
                $"3-key run with END_080 already achieved should opportunistically finish END_090, got {threeKeysAuto.ResolvedEndingKey}");

            EndingRoutePlan allDone = EndingRoutePlanner.ComputePlan("auto_next_unowned", baseProg with
            {
                AchievedEndingIds = Enumerable.Range(1, 11).ToArray()
            });
            Assert(!allDone.IsActive && allDone.AlreadyAchieved,
                $"11/11 achieved must cleanly return completed neutral plan, got {allDone.ResolvedEndingKey}");
        }

        // Test 58: END_080/090 5-stage true-ending state machine, END_020 cursed-lock guard, and END_060 3-painting order
        private static void Test_EndingRoutePlanner_TrueChainAndPandoraStages()
        {
            // END_080 Stage 1: Lust Soul not yet unlocked at Lv.3 -> WinOverkill; when FamInRoom -> Spot 2
            EndingRoutePlan s1 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 3, LustSoulUnlocked: false, FamInRoom: false));
            Assert(s1.Objective == TacticalObjective.WinOverkill, $"Stage 1 Lv.3 needs WinOverkill, got {s1.Objective}");
            EndingRoutePlan s1Door = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 3, LustSoulUnlocked: false, FamInRoom: true));
            Assert(s1Door.PrioritySpotId == 2, $"Stage 1 FamInRoom must prioritize Spot 2 BackRoomDoor, got {s1Door.PrioritySpotId}");

            // END_080 Stage 2: Lust Soul unlocked, not yet owned in run -> prioritize unique_lust01
            EndingRoutePlan s2 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 2, LustSoulUnlocked: true, OwnsLustSoul1: false));
            Assert(s2.PrioritySoulKey == "unique_lust01", $"Stage 2 must prioritize unique_lust01, got {s2.PrioritySoulKey}");

            // END_080 Stage 3: Owns Lust Soul I, no fragment yet -> WinWithPukeyKiss
            EndingRoutePlan s3 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 2, LustSoulUnlocked: true, OwnsLustSoul1: true));
            Assert(s3.Objective == TacticalObjective.WinWithPukeyKiss && s3.PreferPukeyKissCombo,
                $"Stage 3 must use WinWithPukeyKiss, got {s3.Objective}");

            // END_080 vs END_090 Stage 5: All 3 keys at Lv.4 -> final choice diverges
            var threeKeysLv4 = new EndingProgressState(GameLevel: 4, LustSoulUnlocked: true, OwnsLustSoul1: true,
                OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD", "KEY_GODDESS_FRAGMENT" });
            Assert(EndingRoutePlanner.ComputePlan("END_080", threeKeysLv4).PreferredDialogueChoiceZh == "封闭地狱", "END_080 Lv.4 final choice must be 封闭地狱");
            Assert(EndingRoutePlanner.ComputePlan("END_090", threeKeysLv4).PreferredDialogueChoiceZh == "继续干杯", "END_090 Lv.4 final choice must be 继续干杯");

            // END_020 with 3/3 Cursed Souls -> RouteBlocked!
            EndingRoutePlan blocked020 = EndingRoutePlanner.ComputePlan("END_020", new EndingProgressState(
                GameLevel: 3, OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD" }, OwnedCursedSoulCount: 3));
            Assert(blocked020.RouteBlocked, "END_020 must mark RouteBlocked when 3 Cursed Souls are already owned");

            // END_060 strict painting order: Spot 32 (FamRoom) -> Spot 19 (Toilet via LoseHeavyBust) -> Spot 31 (Bar)
            EndingRoutePlan p1 = EndingRoutePlanner.ComputePlan("END_060", new EndingProgressState(GameLevel: 3, FamInRoom: true));
            Assert(p1.PrioritySpotId == 32, $"END_060 step 1 must target Spot 32, got {p1.PrioritySpotId}");
            EndingRoutePlan p2 = EndingRoutePlanner.ComputePlan("END_060", new EndingProgressState(GameLevel: 3, RemainLp: 3, IsWinSearch: true, SeenFamRoomPainting: true));
            Assert(p2.PrioritySpotId == 19 && p2.Objective == TacticalObjective.LoseHeavyBust,
                $"END_060 step 2 must target Spot 19 via LoseHeavyBust, got spot={p2.PrioritySpotId}, obj={p2.Objective}");
            EndingRoutePlan p3 = EndingRoutePlanner.ComputePlan("END_060", new EndingProgressState(GameLevel: 3, SeenFamRoomPainting: true, SeenToiletPainting: true));
            Assert(p3.PrioritySpotId == 31, $"END_060 step 3 must target Spot 31, got {p3.PrioritySpotId}");
        }

        // Test 59: TacticalObjective.WinOverkill prefers Overkill lethal finish over ordinary win
        private static void Test_TacticalObjective_WinOverkillPrefersOverkill()
        {
            // Reverse Glass Select (+0x2C9): Player chooses which cup Femme drinks!
            // Femme is 10/12 (OverkillMargin=10 -> needs >=22 to Overkill).
            // Cup 0 = +5° (normal win: Femme -> 15/12, NOT Overkill); Cup 1 = +15° (Overkill win: Femme -> 25/12!).
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 2, Cap: 20),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 12),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(15) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 15)
                },
                OverkillMargin: 10,
                IsReverseGlassSelect: true
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Objective: TacticalObjective.WinOverkill));
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_1" && rep.BestCandidate.WinProb >= 0.99,
                $"WinOverkill must pick +15° Overkill cup (cup_1) at 1.0 over ordinary win cup_0 (0.88), got {rep.BestCandidate.Action.ActionId}:{rep.BestCandidate.WinProb}");
            ActionEvaluation? normalWinEv = rep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "drink:cup_0");
            Assert(normalWinEv != null && normalWinEv.WinProb < rep.BestCandidate.WinProb - 0.10,
                $"Ordinary non-Overkill win (0.88) should score strictly below Overkill win (1.00): cup_0={normalWinEv?.WinProb}, cup_1={rep.BestCandidate.WinProb}");
        }

        // Test 60: TacticalObjective.WinWithPukeyKiss prioritizes Pukey Kiss win & Asmoretto rack lineup
        private static void Test_TacticalObjective_WinWithPukeyKissAndRack()
        {
            var solver = new ExpectiminimaxSolver();

            // A. In-match: Player holds Pukey Kiss Lv.1 (req = Cap - 4 = 16, Drunk = 17 unlocked!).
            // Cup 0 = +5° (known), Cup 1 = +1° (known); Femme is 14/18 (Player drinks Cup 0 with Pukey Kiss -> Femme 19/18 bust with PukeyKiss!).
            // Without Pukey Kiss: Player drinks Cup 1 (+1 -> 18/20), Femme drinks Cup 0 (+5 -> 19/18 ordinary win without PukeyKiss).
            var pKiss = new TrickCardInstance("pk_1", "pukey_kiss", "呕吐之吻 Lv.1", Level: 1, MinDrunkReq: -4, UsesOffsetFromCap: true, UnlockedLevel: 1);
            var matchState = new TableState(
                RoundIndex: 3, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 17, Cap: 20, HandTricks: new[] { pKiss }),
                Femme: new SeatState(Seat.Femme, Drunk: 14, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(5), B(1) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 1)
                }
            );
            SolveReport pkRep = solver.Solve(matchState, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 4, Objective: TacticalObjective.WinWithPukeyKiss));
            Assert(pkRep.BestCandidate!.Action.ActionId == "trick:pukey_kiss#pk_1" && pkRep.BestCandidate.WinProb >= 0.99,
                $"WinWithPukeyKiss must prefer Pukey Kiss finish (1.0) over ordinary drink win (0.76), got {pkRep.BestCandidate.Action.ActionId}:{pkRep.BestCandidate.WinProb}");

            // B. Bottle rack containing Asmoretto (DrinkId=70) receives explicit route bonus & note
            BottleSpec asmoretto = GameCatalog.FindDrink(70)!.ToBottleSpec();
            var rackState = new TableState(
                RoundIndex: 2, TurnIndex: 1, CupOrderEpoch: 1,
                Phase: TurnPhase.BottleRackSetup, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 2, Cap: 20, Coins: 150),
                Femme: new SeatState(Seat.Femme, Drunk: 2, Cap: 18),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { asmoretto, B(1), B(5) },
                Cups: Array.Empty<CupSlot>(),
                RackPreview: new BottleRackPreview(new[] { asmoretto, B(1), B(5) }, RerollCoinCost: 0, ProjectedCoinReward: 12, CanReroll: true, FreeRerollsRemaining: 1)
            );
            SolveReport rackRep = solver.Solve(rackState, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 2, Objective: TacticalObjective.WinWithPukeyKiss));
            Assert(rackRep.BestCandidate!.Action.ActionId == "rack:confirm" && rackRep.BestCandidate.ShortReasonZh.Contains("阿斯莫德杏仁酒"),
                $"WinWithPukeyKiss rack with Asmoretto must lock in and call out Asmoretto: {rackRep.BestCandidate.Action.ActionId}:{rackRep.BestCandidate.ShortReasonZh}");
        }

        // Test 61: TacticalObjective.LoseHeavyBust prefers heavy alcohol bust over surviving or normal bust
        private static void Test_TacticalObjective_LoseHeavyBust()
        {
            // Player is 14/15 (OverkillMargin=10 -> needs >=25 for heavy bust).
            // Cup 0 = Water (-3° safe), Cup 1 = +5° (normal bust -> 19/15), Cup 2 = +15° (heavy bust -> 29/15!).
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 14, Cap: 15),
                Femme: new SeatState(Seat.Femme, Drunk: 2, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(5), B(15) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: -3),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5),
                    new CupSlot(2, Consumed: false, PublicKnownBaseProof: 15)
                },
                OverkillMargin: 10
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Objective: TacticalObjective.LoseHeavyBust));
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_2" && rep.BestCandidate.WinProb >= 0.99,
                $"LoseHeavyBust must pick +15° heavy bust (cup_2, 1.0) over normal bust (cup_1, 0.82) and safe Water (cup_0), got {rep.BestCandidate.Action.ActionId}:{rep.BestCandidate.WinProb}");
            ActionEvaluation? normalBust = rep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "drink:cup_1");
            ActionEvaluation? safeWater = rep.RankedCandidates.FirstOrDefault(c => c.Action.ActionId == "drink:cup_0");
            Assert(normalBust != null && safeWater != null && normalBust.WinProb > safeWater.WinProb,
                $"Normal bust must outrank safe Water under LoseHeavyBust: normalBust={normalBust?.WinProb}, water={safeWater?.WinProb}");
        }

        // Test 62: TacticalObjective.SelfDestructCoolOff flips Cool Off Cap<=0 suicide to 100% optimal (#1)
        private static void Test_TacticalObjective_SelfDestructCoolOff()
        {
            var coolLv1 = new TrickCardInstance("t_cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2, UnlockedLevel: 1);
            var state = new TableState(
                RoundIndex: 2, TurnIndex: 4, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 2, Cap: 3, HandTricks: new[] { coolLv1 }),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 12),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, Consumed: false, PublicKnownBaseProof: -3),
                    new CupSlot(1, Consumed: false, PublicKnownBaseProof: 5)
                }
            );

            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 5, Objective: TacticalObjective.SelfDestructCoolOff));
            Assert(rep.BestCandidate!.Action.ActionId == "trick:cool_off#t_cool" && rep.BestCandidate.WinProb >= 0.99,
                $"SelfDestructCoolOff must pick Cool Off Cap<=0 as #1 (1.0), got {rep.BestCandidate.Action.ActionId}:{rep.BestCandidate.WinProb}");
            Assert(rep.BestCandidate.ShortReasonZh.Contains("目标「自我亵渎」达成"),
                $"SelfDestructCoolOff reason must confirm END_050 goal completion: {rep.BestCandidate.ShortReasonZh}");
        }

        // Test 63: EndingRoutePlan overrides soul choice, search radar, and exploration advisories (END_030 vs END_020 vs END_080)
        private static void Test_EndingRoutePlan_ExplorationOverrides()
        {
            var solver = new ExpectiminimaxSolver();
            var cursed3 = new SoulChoicePreview("unique_ice03", "受诅咒之魂Ⅲ", "unique", 0, "永久上限+12且每回合免费更改+1", CanAcquire: true, IsCursed: true);
            var baseExp = new BarExplorationSnapshot(true, 2, 3, 3, new[] { "KEY_SILVER", "KEY_GOLD" }, ActiveSoulChoice: cursed3, OwnedCursedSoulCount: 2);
            var state = new TableState(
                RoundIndex: 3, TurnIndex: 0, CupOrderEpoch: 1,
                Phase: TurnPhase.BarExploration, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 0, Cap: 22, Coins: 150),
                Femme: new SeatState(Seat.Femme, Drunk: 0, Cap: 66),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                Exploration: baseExp
            );

            // A. END_030 flips 3rd Cursed Soul to #1 soul:accept (0.98) and radar priority 100!
            EndingRoutePlan plan030 = EndingRoutePlanner.ComputePlan("END_030", new EndingProgressState(GameLevel: 3, OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD" }, OwnedCursedSoulCount: 2));
            SolveReport rep030 = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(ActiveEndingPlan: plan030));
            Assert(rep030.BestCandidate!.Action.ActionId == "soul:accept" && rep030.BestCandidate.WinProb >= 0.95,
                $"END_030 must flip 3rd Cursed Soul to #1 accept (>=95%), got {rep030.BestCandidate.Action.ActionId}:{rep030.BestCandidate.WinProb}");
            SearchRadarTarget radar030 = ExpectiminimaxSolver.ScoreRadarTarget(9, "unique_ice03", 0, 150, 3, true, 2, plan030);
            Assert(radar030.PriorityScore == 100, $"END_030 radar must pin 3rd Cursed Soul to 100, got {radar030.PriorityScore}");

            // B. END_020 hard-blocks 3rd Cursed Soul (accept 0.08, reject 0.96, radar priority 5)
            EndingRoutePlan plan020 = EndingRoutePlanner.ComputePlan("END_020", new EndingProgressState(GameLevel: 3, OwnedKeyItems: new[] { "KEY_SILVER", "KEY_GOLD" }, OwnedCursedSoulCount: 2));
            SolveReport rep020 = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(ActiveEndingPlan: plan020));
            Assert(rep020.BestCandidate!.Action.ActionId == "soul:reject" && rep020.BestCandidate.WinProb >= 0.95,
                $"END_020 must hard-reject 3rd Cursed Soul, got {rep020.BestCandidate.Action.ActionId}:{rep020.BestCandidate.WinProb}");
            SearchRadarTarget radar020 = ExpectiminimaxSolver.ScoreRadarTarget(9, "unique_ice03", 0, 150, 3, true, 2, plan020);
            Assert(radar020.PriorityScore <= 10, $"END_020 radar must demote 3rd Cursed Soul to <=10, got {radar020.PriorityScore}");

            // C. END_080 Stage 2 pins Lust Soul I to priority 100 & prepends route line in advisories
            EndingRoutePlan plan080 = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 2, LustSoulUnlocked: true, OwnsLustSoul1: false));
            SearchRadarTarget lustRadar = ExpectiminimaxSolver.ScoreRadarTarget(10, "unique_lust01", 50, 150, 2, false, 0, plan080);
            Assert(lustRadar.PriorityScore == 100 && lustRadar.RecommendReasonZh!.Contains("女神重临"),
                $"END_080 Stage 2 must pin Lust Soul I to 100: score={lustRadar.PriorityScore}, reason={lustRadar.RecommendReasonZh}");
            IReadOnlyList<string> adv = ExpectiminimaxSolver.BuildExplorationAdvisoriesZh(baseExp, 150, plan080);
            Assert(adv.Count > 0 && adv[0].Contains("结局路线[END_080 女神重临]"),
                $"Advisories must prepend active ending route directive: {string.Join(" | ", adv)}");
        }

        // Test 64: Exact Revealed vs Deduced distinction + no Check on opened cup + no SpendsOnly Check in Top-3
        private static void Test_Posterior_RevealedVsDeduced_AndCheckFiltering()
        {
            var check1 = new TrickCardInstance("sk_0_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var check2 = new TrickCardInstance("sk_1_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var pool155 = new[]
            {
                new BottleSpec("hellmouth", "地狱味美思", 1),
                new BottleSpec("hellquila", "地狱龙舌兰", 5),
                new BottleSpec("hellquila", "地狱龙舌兰", 5)
            };
            var cupsAfterOneCheck = new[]
            {
                new CupSlot(0, Consumed: false).WithPrivateKnowledge(Seat.Player, 1, 1),
                new CupSlot(1, Consumed: false),
                new CupSlot(2, Consumed: false)
            };
            var state = new TableState(
                RoundIndex: 7, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 7, Cap: 27, Coins: 999, HandTricks: new[] { check1, check2 }),
                Femme: new SeatState(Seat.Femme, Drunk: 15, Cap: 66),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: pool155,
                Cups: cupsAfterOneCheck
            );

            PosteriorAnalysis post = PosteriorCalculator.Compute(state, Seat.Player, 1, RuleConfig.Default);
            Assert(post.CupPosteriors[0].KnownEffectiveProof == 1 && post.CupPosteriors[0].KnowledgeSource == CupKnowledgeSource.Revealed,
                $"Slot 0 checked cup must be Revealed, got {post.CupPosteriors[0].KnowledgeSource}");
            Assert(post.CupPosteriors[1].KnownEffectiveProof == 5 && post.CupPosteriors[1].KnowledgeSource == CupKnowledgeSource.Deduced,
                $"Slot 1 deduced cup must be Deduced, got {post.CupPosteriors[1].KnowledgeSource}");
            Assert(post.CupPosteriors[2].KnownEffectiveProof == 5 && post.CupPosteriors[2].KnowledgeSource == CupKnowledgeSource.Deduced,
                $"Slot 2 deduced cup must be Deduced, got {post.CupPosteriors[2].KnowledgeSource}");

            // Uniform [5,5,5] pool with 0 opened cups -> ALL 3 must be Deduced (never Revealed!)
            var uniformState = state with
            {
                RemainingPool = new[] { new BottleSpec("hellquila", "地狱龙舌兰", 5), new BottleSpec("hellquila", "地狱龙舌兰", 5), new BottleSpec("hellquila", "地狱龙舌兰", 5) },
                Cups = new[] { new CupSlot(0, false), new CupSlot(1, false), new CupSlot(2, false) }
            };
            PosteriorAnalysis uPost = PosteriorCalculator.Compute(uniformState, Seat.Player, 1, RuleConfig.Default);
            Assert(uPost.CupPosteriors.All(c => c.KnownEffectiveProof == 5 && c.KnowledgeSource == CupKnowledgeSource.Deduced),
                "Uniform unopened [5,5,5] pool must mark all 3 cups as Deduced, not Revealed");

            // CheckTrickRule must refuse targeting an already-revealed glass (slot 0)
            var checkRule = new CheckTrickRule("check");
            Assert(!checkRule.CanExecute(state, Seat.Player, check1, 0, RuleConfig.Default),
                "CheckTrickRule.CanExecute must return false for already-opened slot 0");
            Assert(checkRule.CanExecute(state, Seat.Player, check1, 1, RuleConfig.Default),
                "CheckTrickRule.CanExecute may still allow unopened slot 1 as game-legal (marked SpendsOnly)");
            Assert(checkRule.IsSpendsOnly(state, Seat.Player, check1, 1, RuleConfig.Default),
                "Checking a 100%-deduced unopened cup must be marked SpendsOnly");

            // Solver Top-3 must exclude SpendsOnly Checks and recommend drink:cup_0 #1
            var solver = new ExpectiminimaxSolver();
            SolveReport rep = solver.Solve(state, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(rep.BestCandidate!.Action.ActionId == "drink:cup_0",
                $"Expected drink:cup_0 (1°) #1, got {rep.BestCandidate.Action.ActionId}");
            Assert(!rep.RankedCandidates.Any(c => c.Action.ActionId.StartsWith("trick:check#", StringComparison.Ordinal)),
                $"SpendsOnly Check must not occupy Top-3 when 3 productive drink actions exist: {string.Join(", ", rep.RankedCandidates.Select(c => c.Action.ActionId))}");
        }

        // Test 65: Cool Off Bellman valuation — never wastes Cool Off at safe 7/27 or 8/27, but fires when near-bust or lethal
        private static void Test_CoolOff_SafeSavesCard_DangerFiresCard()
        {
            var solver = new ExpectiminimaxSolver();
            var check1 = new TrickCardInstance("sk_0_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var check2 = new TrickCardInstance("sk_1_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var check3 = new TrickCardInstance("sk_2_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true);
            var coolOff = new TrickCardInstance("sk_3_3", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2);
            var pool155 = new[]
            {
                new BottleSpec("hellmouth", "地狱味美思", 1),
                new BottleSpec("hellquila", "地狱龙舌兰", 5),
                new BottleSpec("hellquila", "地狱龙舌兰", 5)
            };
            var lastCallRule = new ActiveFemmeRule("last_call", "终杯宣告", 1, 1);

            // A. Exact live scenario 1: 7/27 vs 15/66 (Last Call), unknown [1,5,5] -> must NOT burn Cool Off #1 (wastes 1 pt & -3 Cap!)
            var safe7Unknown = new TableState(
                RoundIndex: 7, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 7, Cap: 27, Coins: 999, HandTricks: new[] { check1, check2, check3, coolOff }),
                Femme: new SeatState(Seat.Femme, Drunk: 15, Cap: 66),
                ActiveRule: lastCallRule,
                RemainingPool: pool155,
                Cups: new[] { new CupSlot(0, false), new CupSlot(1, false), new CupSlot(2, false) }
            );
            SolveReport rep7Unk = solver.Solve(safe7Unknown, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(!rep7Unk.BestCandidate!.Action.ActionId.StartsWith("trick:cool_off#", StringComparison.Ordinal),
                $"At safe 7/27 vs 15/66 (Last Call, unknown [1,5,5]), solver must NOT waste Cool Off #1; got {rep7Unk.BestCandidate.Action.ActionId} ({rep7Unk.BestCandidate.WinProb:P1})");

            // B. Exact live scenario 1b: 7/27 after revealing cup_0 = 1° -> drink:cup_0 must strictly beat Cool Off
            var safe7Known = safe7Unknown with
            {
                Player = safe7Unknown.Player with { HandTricks = new[] { check1, check2, coolOff } },
                Cups = new[] { new CupSlot(0, false).WithPrivateKnowledge(Seat.Player, 1, 1), new CupSlot(1, false), new CupSlot(2, false) }
            };
            SolveReport rep7Known = solver.Solve(safe7Known, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(rep7Known.BestCandidate!.Action.ActionId == "drink:cup_0",
                $"At safe 7/27 with known 1° left cup, drink:cup_0 must rank #1 over Cool Off; got {rep7Known.BestCandidate.Action.ActionId} ({rep7Known.BestCandidate.WinProb:P1})");

            // C. Exact live scenario 2: 8/27 vs 20/66 (Standard, 0 waste but 19° headroom & 0% bust) -> must still hold Cool Off
            var safe8 = safe7Unknown with
            {
                TurnIndex = 4,
                Player = safe7Unknown.Player with { Drunk = 8 },
                Femme = new SeatState(Seat.Femme, Drunk: 20, Cap: 66),
                ActiveRule = ActiveFemmeRule.None
            };
            SolveReport rep8 = solver.Solve(safe8, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(!rep8.BestCandidate!.Action.ActionId.StartsWith("trick:cool_off#", StringComparison.Ordinal),
                $"At safe 8/27 vs 20/66 (0% bust, 19° headroom), solver must hold Cool Off instead of burning -3 Cap early; got {rep8.BestCandidate.Action.ActionId} ({rep8.BestCandidate.WinProb:P1})");

            // D. Near-bust emergency: 19/27 vs 20/66 on [5,5,5] (drinking leaves lethal-edge 24/27) -> Cool Off MUST rank #1!
            var danger19 = new TableState(
                RoundIndex: 7, TurnIndex: 6, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 19, Cap: 27, Coins: 500, HandTricks: new[] { coolOff }),
                Femme: new SeatState(Seat.Femme, Drunk: 20, Cap: 66),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { new BottleSpec("hellquila", "地狱龙舌兰", 5), new BottleSpec("hellquila", "地狱龙舌兰", 5), new BottleSpec("hellquila", "地狱龙舌兰", 5) },
                Cups: new[] { new CupSlot(0, false), new CupSlot(1, false), new CupSlot(2, false) }
            );
            SolveReport rep19 = solver.Solve(danger19, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(rep19.BestCandidate!.Action.ActionId == "trick:cool_off#sk_3_3",
                $"At near-bust 19/27 on [5,5,5], Cool Off must rank #1; got {rep19.BestCandidate.Action.ActionId} ({rep19.BestCandidate.WinProb:P1})");

            // E. Immediate lethal rescue: 20/27 on [9,9,9] (20+9>=27 bust; Cool Off -> 12/24, 12+9=21<24 survives!) -> Cool Off #1 with 0% bust
            var lethal20 = danger19 with
            {
                Player = danger19.Player with { Drunk = 20 },
                RemainingPool = new[] { new BottleSpec("hellspirytus", "地狱生命之水", 9), new BottleSpec("hellspirytus", "地狱生命之水", 9), new BottleSpec("hellspirytus", "地狱生命之水", 9) }
            };
            SolveReport rep20 = solver.Solve(lethal20, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 3, Opponent: OpponentModel.CanonicalScripted));
            Assert(rep20.BestCandidate!.Action.ActionId == "trick:cool_off#sk_3_3" && rep20.BestCandidate.ImmediateBustProb < 0.001,
                $"At lethal 20/27 on [9,9,9], Cool Off must rescue #1 with 0% bust; got {rep20.BestCandidate.Action.ActionId} (bust={rep20.BestCandidate.ImmediateBustProb:P1})");
        }

        // Test 66: Unambiguous Last Call description prevents reversing who needs Overkill
        private static void Test_LastCall_UnambiguousChineseDesc()
        {
            string desc = GameCatalog.FormatFemmeRuleDescZh("last_call");
            Assert(desc.Contains("须把梵灌超醉", StringComparison.Ordinal) && desc.Contains("梵满上限回弹", StringComparison.Ordinal),
                $"Last Call description must explicitly clarify Player must Overkill Femme: '{desc}'");
        }

        // Test 84: Dynamic HandLimit (Base + Soul) slot-congestion & duplicate diminishing pressure
        private static void Test_DynamicHandLimit_SlotCongestionAndDuplicatePressure()
        {
            var solver = new ExpectiminimaxSolver();
            var check1 = new TrickCardInstance("chk_1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true, UnlockedLevel: 1);
            var check2 = new TrickCardInstance("chk_2", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true, UnlockedLevel: 1);
            var check3 = new TrickCardInstance("chk_3", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, RequiresUnopenedGlass: true, UnlockedLevel: 1);
            var coolOff = new TrickCardInstance("cool_1", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 6, UnlockedLevel: 1);
            var liver = new TrickCardInstance("pas_liver", "demons_liver", "恶魔之肝 Lv.1", Level: 1, IsPassive: true);

            // A. Dynamic HandLimit properties: Base 5 + Silver Soul (+1) = 6; passives count toward TotalHandCount!
            var dynState = new TableState(
                RoundIndex: 3, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 5, Cap: 25, Coins: 100, HandTricks: new[] { check1, check2, check3, coolOff, liver }),
                Femme: new SeatState(Seat.Femme, Drunk: 6, Cap: 30),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(5), B(5) },
                Cups: MakeCups(3),
                PlayerHandLimit: 6,
                PlayerBaseHandLimit: 5,
                PlayerSoulHandLimitBonus: 1);
            Assert(dynState.EffectivePlayerHandLimit == 6, $"Expected EffectivePlayerHandLimit=6, got {dynState.EffectivePlayerHandLimit}");
            Assert(dynState.PlayerTotalHandCount == 5, $"Passives must count toward PlayerTotalHandCount=5, got {dynState.PlayerTotalHandCount}");
            Assert(dynState.PlayerRemainingHandCapacity == 1 && dynState.PlayerHandOverflowCount == 0,
                $"5/6 hand must have 1 slot remaining and 0 overflow, got rem={dynState.PlayerRemainingHandCapacity}, ovf={dynState.PlayerHandOverflowCount}");

            var ovfState = dynState with { PlayerHandLimit = 4, PlayerBaseHandLimit = 4, PlayerSoulHandLimitBonus = 0 };
            Assert(ovfState.PlayerHandOverflowCount == 1 && ovfState.PlayerRemainingHandCapacity == 0,
                $"5/4 hand must report overflow=1, rem=0, got ovf={ovfState.PlayerHandOverflowCount}, rem={ovfState.PlayerRemainingHandCapacity}");

            // B. On a full 5/5 hand clogged with 3 Checks + Cool Off + Liver (0 remaining capacity!),
            // spending one redundant Check on unknown [1, 5, 5] must rank #1 instead of hoarding all 3 Checks!
            var full5State = dynState with
            {
                PlayerHandLimit = 5,
                PlayerBaseHandLimit = 5,
                PlayerSoulHandLimitBonus = 0
            };
            SolveReport fullRep = solver.Solve(full5State, Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 4, Opponent: OpponentModel.CanonicalScripted));
            Assert(fullRep.BestCandidate!.Action.ActionId.StartsWith("trick:check#", StringComparison.Ordinal),
                $"Full 5/5 hand with 3 redundant Checks on unknown [1,5,5] must spend Check #1, got {fullRep.BestCandidate.Action.ActionId} ({fullRep.BestCandidate.WinProb:P2})");

            // C. Compare marginal Check advantage on full 5/5 hand vs enlarged 7/7 dynamic HandLimit (+2 Souls):
            // tight 5/5 hand MUST yield a strictly higher Check-over-Drink advantage than roomy 7-cap hand!
            SolveReport roomyRep = solver.Solve(
                full5State with { PlayerHandLimit = 7, PlayerBaseHandLimit = 5, PlayerSoulHandLimitBonus = 2 },
                Seat.Player, RuleConfig.Default, new SolveBudget(TopK: 4, Opponent: OpponentModel.CanonicalScripted));
            double fullCheckWin = fullRep.RankedCandidates.First(c => c.Action.ActionId.StartsWith("trick:check#", StringComparison.Ordinal)).WinProb;
            double fullDrinkWin = fullRep.RankedCandidates.First(c => c.Action.ActionId.StartsWith("drink:cup_", StringComparison.Ordinal)).WinProb;
            double roomyCheckWin = roomyRep.RankedCandidates.First(c => c.Action.ActionId.StartsWith("trick:check#", StringComparison.Ordinal)).WinProb;
            double roomyDrinkWin = roomyRep.RankedCandidates.First(c => c.Action.ActionId.StartsWith("drink:cup_", StringComparison.Ordinal)).WinProb;
            Assert((fullCheckWin - fullDrinkWin) > (roomyCheckWin - roomyDrinkWin) + 0.002,
                $"Tight 5/5 hand must exert stronger Check-spending pressure than roomy 5/7 hand: tightGap={fullCheckWin - fullDrinkWin:F4}, roomyGap={roomyCheckWin - roomyDrinkWin:F4}");
        }

        // Test 85: EvaluateDiscardPlan — BadBuzz first, redundant Checks before core cards, EndingRoute hard protection, Blind Shuffle fog
        private static void Test_EvaluateDiscardPlan_PassivesDuplicatesEndingRoutesAndBlindShuffle()
        {
            var liver = new TrickCardInstance("p_liver", "demons_liver", "恶魔之肝 Lv.1", Level: 1, IsPassive: true);
            var badBuzz = new TrickCardInstance("p_buzz", "bad_buzz", "烂醉 Lv.1", Level: 1, IsPassive: true);
            var check1 = new TrickCardInstance("c1", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, UnlockedLevel: 1);
            var check2 = new TrickCardInstance("c2", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, UnlockedLevel: 1);
            var check3 = new TrickCardInstance("c3", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, UnlockedLevel: 1);
            var check4 = new TrickCardInstance("c4", "check", "查验 Lv.1", Level: 1, MinDrunkReq: 1, UnlockedLevel: 1);
            var coolOff = new TrickCardInstance("cool", "cool_off", "冷静 Lv.1", Level: 1, MinDrunkReq: 2, UnlockedLevel: 1);
            var breakthrough = new TrickCardInstance("brk", "breakthrough", "打破僵局 Lv.1", Level: 1, MinDrunkReq: 4, UnlockedLevel: 1);
            var pukeyKiss = new TrickCardInstance("pk", "pukey_kiss", "呕吐之吻 Lv.1", Level: 1, MinDrunkReq: -4, UsesOffsetFromCap: true, UnlockedLevel: 1);

            // A. 6/5 overflow with Bad Buzz + Demon's Liver -> Bad Buzz MUST be #1 discard; coins = 1 * 20 = 20
            var stateA = new TableState(
                RoundIndex: 4, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 25, Coins: 80, HandTricks: new[] { liver, badBuzz, check1, check2, check3, coolOff }),
                Femme: new SeatState(Seat.Femme, Drunk: 12, Cap: 30),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: Array.Empty<BottleSpec>(),
                Cups: Array.Empty<CupSlot>(),
                PlayerHandLimit: 5,
                DiscardRewardCoinsPerCard: 20);
            DiscardPlan planA = ExpectiminimaxSolver.EvaluateDiscardPlan(stateA);
            Assert(planA.RequiredDiscardCount == 1 && planA.ProjectedCoinReward == 20,
                $"Expected req=1 & coinReward=20, got req={planA.RequiredDiscardCount}, coins={planA.ProjectedCoinReward}");
            Assert(planA.RankedDiscardFirst[0].RuleId == "bad_buzz" && planA.RankedDiscardFirst[0].RecommendDiscard,
                $"Bad Buzz passive must be discarded #1, got {planA.RankedDiscardFirst[0].RuleId}:{planA.RankedDiscardFirst[0].KeepValue}");
            Assert(planA.RankedDiscardFirst.Last(x => x.RuleId == "demons_liver").KeepValue > 80.0,
                "Demon's Liver passive must retain high keep value");

            // B. 7/5 overflow with 4 duplicate Checks + Cool Off + Breakthrough + Liver -> MUST discard 2 redundant Checks!
            var stateB = stateA with
            {
                Player = stateA.Player with { HandTricks = new[] { check1, check2, check3, check4, coolOff, breakthrough, liver } }
            };
            DiscardPlan planB = ExpectiminimaxSolver.EvaluateDiscardPlan(stateB, requiredDiscardCount: 2);
            var recommendedB = planB.RankedDiscardFirst.Where(x => x.RecommendDiscard).ToList();
            Assert(recommendedB.Count == 2 && recommendedB.All(x => x.RuleId == "check"),
                $"7/5 hand with 4 Checks must discard 2 redundant Checks first, got: {string.Join(", ", recommendedB.Select(x => $"{x.RuleId}({x.KeepValue})"))}");

            // C. Ending route WinWithPukeyKiss protects Pukey Kiss (+500); LoseHeavyBust keeps Bad Buzz & discards Demon's Liver!
            EndingRoutePlan pkRoute = EndingRoutePlanner.ComputePlan("END_080", new EndingProgressState(GameLevel: 2, LustSoulUnlocked: true, OwnsLustSoul1: true));
            var statePk = stateA with { Player = stateA.Player with { HandTricks = new[] { pukeyKiss, check1, check2, coolOff, breakthrough, liver } } };
            DiscardPlan planPk = ExpectiminimaxSolver.EvaluateDiscardPlan(statePk, requiredDiscardCount: 1, endingPlan: pkRoute);
            DiscardCardCandidate pkCand = planPk.RankedDiscardFirst.First(x => x.RuleId == "pukey_kiss");
            Assert(!pkCand.RecommendDiscard && pkCand.KeepValue >= 500.0,
                $"WinWithPukeyKiss must hard-protect Pukey Kiss (>=500), got rec={pkCand.RecommendDiscard}, keep={pkCand.KeepValue}");

            EndingRoutePlan loseRoute = EndingRoutePlanner.ComputePlan("END_000", new EndingProgressState(GameLevel: 1, RemainLp: 2));
            Assert(loseRoute.Objective == TacticalObjective.LoseHeavyBust, $"END_000 must use LoseHeavyBust, got {loseRoute.Objective}");
            DiscardPlan planLose = ExpectiminimaxSolver.EvaluateDiscardPlan(stateA, requiredDiscardCount: 1, endingPlan: loseRoute);
            Assert(planLose.RankedDiscardFirst[0].RuleId == "demons_liver",
                $"LoseHeavyBust must discard Demon's Liver first (not Bad Buzz!), got {planLose.RankedDiscardFirst[0].RuleId}");

            // D. Blind Shuffle (IsFaceDown = true) must evaluate two hidden cards identically (zero cheating!)
            var hiddenA = new TrickCardInstance("fd_1", "cool_off", "背面酒诡卡", Level: 4, UnlockedLevel: 4, IsFaceDown: true);
            var hiddenB = new TrickCardInstance("fd_2", "resetting_shot", "背面酒诡卡", Level: 1, UnlockedLevel: 1, IsFaceDown: true);
            var blindState = stateA with { Player = stateA.Player with { HandTricks = new[] { hiddenA, hiddenB, check1, check2, coolOff, breakthrough } } };
            DiscardPlan blindPlan = ExpectiminimaxSolver.EvaluateDiscardPlan(blindState, requiredDiscardCount: 1);
            double kvA = blindPlan.RankedDiscardFirst.First(x => x.InstanceId == "fd_1").KeepValue;
            double kvB = blindPlan.RankedDiscardFirst.First(x => x.InstanceId == "fd_2").KeepValue;
            Assert(Math.Abs(kvA - kvB) < 0.001,
                $"Blind Shuffle face-down cards must receive identical neutral KeepValue (zero peeking), got fd_1={kvA}, fd_2={kvB}");
        }

        // Test 87: ExpectiminimaxSolver.PickBestTargetCupForActiveSkill covers all 4 targeted skills + Pukey Kiss live redirect
        private static void Test_ActiveSkill_PickBestTargetCup_All4TargetedSkillsAndPukeyKiss()
        {
            var solver = new ExpectiminimaxSolver();
            var budget = new SolveBudget(MaxDepth: 4, MaxNodes: 8000, MaxTimeMs: 200, TopK: 3, Opponent: OpponentModel.CanonicalScripted);

            // 1. Check: slot 0 Revealed (+9°), slot 1 Unknown, slot 2 Unknown on [9, -3, 5] -> must pick Unknown slot (1 or 2), never Revealed slot 0
            var checkState = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 12, Cap: 20),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(-3), B(5) },
                Cups: new[]
                {
                    new CupSlot(0, false).WithPrivateKnowledge(Seat.Player, 9, 1),
                    new CupSlot(1, false),
                    new CupSlot(2, false)
                });
            ActionEvaluation? bestCheck = solver.PickBestTargetCupForActiveSkill(checkState, "check", new[] { 0, 1, 2 }, RuleConfig.Default, budget);
            Assert(bestCheck != null && bestCheck.Action.TargetCupIndex is 1 or 2,
                $"Check must target an unopened Unknown cup (1 or 2), got {bestCheck?.Action.ActionId}");

            // 2. Demon's Blessing: Player near bust (14/16 vs Femme 2/40), Left=+9° (Revealed), Mid=-3° Water (Revealed), Right=+9°
            // MUST pick Mid (-3° Water -> -6° self-heal), NOT blindly pick Left (+9°)!
            var healBlessState = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 14, Cap: 16),
                Femme: new SeatState(Seat.Femme, Drunk: 2, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(-3), B(9) },
                Cups: new[]
                {
                    new CupSlot(0, false).WithPrivateKnowledge(Seat.Player, 9, 1),
                    new CupSlot(1, false).WithPrivateKnowledge(Seat.Player, -3, 1),
                    new CupSlot(2, false)
                });
            ActionEvaluation? bestBless = solver.PickBestTargetCupForActiveSkill(healBlessState, "demons_blessing", new[] { 0, 1, 2 }, RuleConfig.Default, budget);
            Assert(bestBless != null && bestBless.Action.TargetCupIndex == 1,
                $"Near-bust Demon's Blessing must boost Water (-3° -> -6° at slot 1) instead of blind +9° Left, got {bestBless?.Action.ActionId}");

            // 3. Breakthrough: Left=+18° (+9°×2 Revealed), Mid=-3° Water (Revealed), 2 cups left, Femme 10/20 hasn't acted!
            // Smashing Mid (-3° Water) skips player drink and forces Femme onto Left (+18° -> 28/20 instant win!).
            var btTrapState = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 4, Cap: 25),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(-3) },
                Cups: new[]
                {
                    new CupSlot(0, false, CupProofMultiplier: 2).WithPrivateKnowledge(Seat.Player, 9, 1),
                    new CupSlot(1, false).WithPrivateKnowledge(Seat.Player, -3, 1)
                });
            ActionEvaluation? bestBt = solver.PickBestTargetCupForActiveSkill(btTrapState, "breakthrough", new[] { 0, 1 }, RuleConfig.Default, budget);
            Assert(bestBt != null && bestBt.Action.TargetCupIndex == 1 && bestBt.WinProb >= 0.99,
                $"Breakthrough must smash Water (slot 1) to force Femme onto +18° Left, got {bestBt?.Action.ActionId} (win={bestBt?.WinProb:P1})");

            // 4. Heaven or Hell: Player 13/15, Left=-3° Water (Revealed lifesaver!), Mid=+9°, Right=+9° -> MUST NOT overwrite Left Water!
            var heavenState = new TableState(
                RoundIndex: 5, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 13, Cap: 15),
                Femme: new SeatState(Seat.Femme, Drunk: 4, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(9), B(9) },
                Cups: new[]
                {
                    new CupSlot(0, false).WithPrivateKnowledge(Seat.Player, -3, 1),
                    new CupSlot(1, false).WithPrivateKnowledge(Seat.Player, 9, 1),
                    new CupSlot(2, false).WithPrivateKnowledge(Seat.Player, 9, 1)
                });
            ActionEvaluation? bestHeaven = solver.PickBestTargetCupForActiveSkill(heavenState, "heaven_or_hell", new[] { 0, 1, 2 }, RuleConfig.Default, budget);
            Assert(bestHeaven != null && bestHeaven.Action.TargetCupIndex is 1 or 2,
                $"Heaven or Hell must protect known Water (slot 0) and transform +9° (slot 1 or 2), got {bestHeaven?.Action.ActionId}");

            // 5. Pukey Kiss already active (RedirectGainToOpponentThisTurn = true): Left=+18° (+9°×2), Mid=-3° Water
            // Solver MUST pick Left (+18°) to transfer +18° onto Femme (10+18=28/20 instant win) instead of drinking Water!
            var pukeyActiveState = new TableState(
                RoundIndex: 6, TurnIndex: 3, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 16, Cap: 20, RedirectGainToOpponentThisTurn: true),
                Femme: new SeatState(Seat.Femme, Drunk: 10, Cap: 20),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(-3), B(-3) },
                Cups: new[]
                {
                    new CupSlot(0, false, CupProofMultiplier: 2).WithPrivateKnowledge(Seat.Player, 9, 1),
                    new CupSlot(1, false).WithPrivateKnowledge(Seat.Player, -3, 1),
                    new CupSlot(2, false).WithPrivateKnowledge(Seat.Player, -3, 1)
                },
                ForcedDrinksRemaining: 1);
            SolveReport pkRep = solver.Solve(pukeyActiveState, Seat.Player, RuleConfig.Default, budget);
            Assert(pkRep.BestCandidate != null && pkRep.BestCandidate.Action.ActionId == "drink:cup_0" && pkRep.BestCandidate.WinProb >= 0.99,
                $"With active Pukey Kiss redirect, solver must drink +18° Left (cup_0) to kill Femme, got {pkRep.BestCandidate?.Action.ActionId} ({pkRep.BestCandidate?.WinProb:P1})");
        }

        // Test 91: WinOverkill Win-First Calibration — 29/30 safety gate, immediate Blessing Overkill upgrade, safe setup & Demon's Decree
        private static void Test_WinOverkill_WinFirstSafety_SetupWindow_And_ImmediateUpgrade()
        {
            var solver = new ExpectiminimaxSolver();
            var budget = new SolveBudget(MaxDepth: 4, MaxNodes: 8000, MaxTimeMs: 250, TopK: 4, Opponent: OpponentModel.CanonicalScripted, Objective: TacticalObjective.WinOverkill);
            var blessing = new TrickCardInstance("bl_1", "demons_blessing", "恶魔的祝福 Lv.1", Level: 1, MinDrunkReq: 3, RequiresUnopenedGlass: false, UnlockedLevel: 1);

            // A1. Near-bust Player 29/30 vs Femme 38/40 on known [+1°, +3°] with Demon's Blessing in hand:
            //     Drinking +1° gives Player 30/30 (BUST!), while Drinking +1°? Wait: Player 28/30 vs Femme 38/40!
            //     With Player 29/30 on [-3° Water (cup_0), +3° (cup_1)]: drinking Water (-3° -> 26/30) leaves +3° to Femme -> 41/40 GUARANTEED bare-bust win (0.88)!
            //     With Player 29/30 on [-3° Water (cup_0), +1° (cup_1), +3° (cup_2)]: if cup_0=-3° and cup_1=+1°, cup_2=+3° (2-cup tray: cup_0=-3°, cup_1=+3°):
            //     Even better: test 29/30 vs Femme 39/40 with unknown risk vs guaranteed bare-bust:
            //     ReverseGlassSelect=false, 2 cups left: cup_0 = -3° (Revealed Water -> Player 26/30, Femme drinks cup_1=+3° -> 42/40 guaranteed win 0.88),
            //     vs cup_1 = Unknown from [+3°, +9°] (50% instant death for 29/30 Player!).
            var nearBustState = new TableState(
                RoundIndex: 6, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 29, Cap: 30, HandTricks: new[] { blessing }),
                Femme: new SeatState(Seat.Femme, Drunk: 39, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(-3), B(3) },
                Cups: new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: -3),
                    new CupSlot(1, false, PublicKnownBaseProof: 3)
                },
                OverkillMargin: 10);
            SolveReport nearBustRep = solver.Solve(nearBustState, Seat.Player, RuleConfig.Default, budget);
            // At 29/30, blessing cup_1 (+3° -> +6°) STILL only makes Femme 45/40 (bare bust, 0.88) unless we get >=50,
            // AND player MUST NEVER touch cup_1 (+3° = instant death) — must secure 0%-bust guaranteed win!
            Assert(nearBustRep.BestCandidate != null && nearBustRep.BestCandidate.ImmediateBustProb < 0.001 && nearBustRep.BestCandidate.WinProb >= 0.87,
                $"Near-bust 29/30 under WinOverkill must secure 0%-bust guaranteed win (>=0.88), got {nearBustRep.BestCandidate?.Action.ActionId} (win={nearBustRep.BestCandidate?.WinProb:F3}, bust={nearBustRep.BestCandidate?.ImmediateBustProb:F3})");

            // A2. Near-bust Player 28/30 vs Femme 38/40 on known [+1° (cup_0), +3° (cup_1)] with Blessing in hand:
            //     cup_0 (+1° -> Player 29/30 alive, Femme +3° -> 41/40 bare-bust = 0.88) vs cup_1 (+3° -> Player 31/30 BUST = 0.00)!
            //     Even if player had 27/30 vs Femme 38/40 (selfMargin = 3 < 10 -> safetyGate = 0!), must take immediate bare-bust (0.88) instead of stalling!
            var tightMarginState = new TableState(
                RoundIndex: 6, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 26, Cap: 30, HandTricks: new[] { blessing }),
                Femme: new SeatState(Seat.Femme, Drunk: 38, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(3) },
                Cups: new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: 1),
                    new CupSlot(1, false, PublicKnownBaseProof: 3)
                },
                OverkillMargin: 10);
            SolveReport tightRep = solver.Solve(tightMarginState, Seat.Player, RuleConfig.Default, budget);
            Assert(tightRep.BestCandidate != null && tightRep.BestCandidate.Action.ActionId == "drink:cup_0" && tightRep.BestCandidate.ImmediateBustProb < 0.001,
                $"Tight-margin 26/30 (margin=4 < 10) must NOT stall by drinking +3° (29/30); must take guaranteed bare-bust win (cup_0), got {tightRep.BestCandidate?.Action.ActionId} ({tightRep.BestCandidate?.WinProb:F3})");

            // B. Safe Player 10/30 vs Femme 38/40 holding Demon's Blessing Lv.1 on known [+9° (cup_0), +3° (cup_1)]:
            //    Immediate drink cup_1 (+3° -> 13/30) leaves +9° to Femme -> 47/40 (bare-bust, 0.88).
            //    Activating Demon's Blessing on cup_0 (+9° -> +18°) then drinking cup_1 forces Femme to 56/40 >= 50 (TRUE OVERKILL = 1.00)!
            var upgradeState = new TableState(
                RoundIndex: 6, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 10, Cap: 30, HandTricks: new[] { blessing }),
                Femme: new SeatState(Seat.Femme, Drunk: 38, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(9), B(3) },
                Cups: new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: 9),
                    new CupSlot(1, false, PublicKnownBaseProof: 3)
                },
                OverkillMargin: 10);
            SolveReport upgradeRep = solver.Solve(upgradeState, Seat.Player, RuleConfig.Default, budget);
            Assert(upgradeRep.BestCandidate != null
                   && upgradeRep.BestCandidate.Action.ActionId == "trick:demons_blessing#bl_1@cup_0"
                   && upgradeRep.BestCandidate.WinProb >= 0.99,
                $"Safe 10/30 with Blessing on [+9°,+3°] must upgrade +9° to +18° for 1.00 Overkill instead of 0.88 bare-bust, got {upgradeRep.BestCandidate?.Action.ActionId} ({upgradeRep.BestCandidate?.WinProb:F3})");

            // C. Safe Player 8/30 vs Femme 38/40 holding Demon's Blessing Lv.1 on known [+1° (cup_0), +3° (cup_1)]:
            //    Drinking +1° hands +3° to Femme -> 41/40 bare-bust (0.88).
            //    Drinking +3° (Player 11/30, selfEffMargin=19 >= 10!) leaves +1° to Femme -> primed at 39/40 (oppEffMargin=1) with Blessing ready for next tray Overkill (> 0.88)!
            var setupState = new TableState(
                RoundIndex: 6, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 8, Cap: 30, HandTricks: new[] { blessing }),
                Femme: new SeatState(Seat.Femme, Drunk: 38, Cap: 40),
                ActiveRule: ActiveFemmeRule.None,
                RemainingPool: new[] { B(1), B(3) },
                Cups: new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: 1),
                    new CupSlot(1, false, PublicKnownBaseProof: 3)
                },
                OverkillMargin: 10);
            SolveReport setupRep = solver.Solve(setupState, Seat.Player, RuleConfig.Default, budget);
            Assert(setupRep.BestCandidate != null
                   && setupRep.BestCandidate.Action.ActionId == "drink:cup_1"
                   && setupRep.BestCandidate.WinProb > 0.88
                   && setupRep.BestCandidate.WinProb < 0.99,
                $"Safe 8/30 with Blessing on [+1°,+3°] should prime Femme at 39/40 (drink:cup_1 > 0.88) instead of bare-busting 41/40, got {setupRep.BestCandidate?.Action.ActionId} ({setupRep.BestCandidate?.WinProb:F3})");

            // D. Same Safe Player 8/30 vs Femme 38/40 under Demon's Decree on [-3° Water (cup_0), +1° (cup_1)]:
            //    Under Demon's Decree, setup window is DISABLED -> takes guaranteed win (drink:cup_1 -> Femme drinks Water = +3° -> 41/40 at 0.88)!
            var decreeState = new TableState(
                RoundIndex: 6, TurnIndex: 2, CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink, CurrentActor: Seat.Player,
                Player: new SeatState(Seat.Player, Drunk: 8, Cap: 30, HandTricks: new[] { blessing }),
                Femme: new SeatState(Seat.Femme, Drunk: 38, Cap: 40),
                ActiveRule: new ActiveFemmeRule("demons_decree", "恶魔法令"),
                RemainingPool: new[] { B(-3), B(1) },
                Cups: new[]
                {
                    new CupSlot(0, false, PublicKnownBaseProof: -3),
                    new CupSlot(1, false, PublicKnownBaseProof: 1)
                },
                OverkillMargin: 10);
            SolveReport decreeRep = solver.Solve(decreeState, Seat.Player, RuleConfig.Default, budget);
            Assert(decreeRep.BestCandidate != null
                   && decreeRep.BestCandidate.Action.ActionId == "drink:cup_1"
                   && decreeRep.BestCandidate.WinProb >= 0.87,
                $"Under Demon's Decree, solver must NOT stall for Overkill and must take guaranteed win (drink:cup_1), got {decreeRep.BestCandidate?.Action.ActionId} ({decreeRep.BestCandidate?.WinProb:F3})");
        }
    }
}

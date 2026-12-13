using System;
using System.Linq;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Rules;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.Solver.Tests;

internal static partial class Program
{
    private static readonly TrickCardInstance Kiss = new("sk_0_9", "pukey_kiss", "呕吐之吻",
        MinDrunkReq: -4, UsesOffsetFromCap: true, UnlockedLevel: 1);
    private static SolveBudget FragmentBudget => TrayBudget with { Objective = TacticalObjective.WinWithPukeyKiss };

    private static TableState FragmentTray(int drunk, int[] proofs, params TrickCardInstance[] hand) =>
        Tray(proofs, hand) with
        {
            Player = new SeatState(Seat.Player, drunk, 35, 999, hand, GlassesDrunkThisMatch: 4),
            Femme = new SeatState(Seat.Femme, 60, 78)
        };

    private static void Test_FragmentSetup()
    {
        var coin = FragmentTray(26, [5, 5, 5], Kiss, Coin);
        var plain = FragmentTray(28, [1, 5, 5], Kiss);
        foreach (var table in new[] { coin, plain, plain with { Femme = plain.Femme with { Drunk = 73 } } })
        {
            foreach (var budget in new[] { FragmentBudget, FragmentBudget with { MaxTimeMs = 0 } })
            {
                var report = Rank(table, budget);
                var best = report.BestCandidate!;
                Assert(best.Action.Kind == ActionKind.DrinkCup && best.ExpectedSelfDrunkDelta == 5 &&
                    best.ImmediateBustProb == 0, $"Setup {table.Player.Drunk}/{table.Femme.Drunk}: {best.Action.ActionId}, Δ={best.ExpectedSelfDrunkDelta}");
                if (table == coin)
                    Assert(report.AllLegalActions.Any(a => a.Coin is { WantFront: true, AimSuccess: > 0.96 }),
                        "Keep the controlled water option and its actual probability");
            }
        }
        var early = Rank(FragmentTray(12, [-3, 1, 5], Kiss), FragmentBudget);
        Assert(early.BestCandidate!.ExpectedSelfDrunkDelta == 5, "Work toward the gate before it is a single drink away");
        Assert(Rank(plain).BestCandidate!.ExpectedSelfDrunkDelta == 1, "Normal play should still conserve margin");

        var near = FragmentTray(29, [1, 5, 9], Kiss, Cool with { UnlockedLevel = 4 });
        foreach (int femme in new[] { 60, 73 })
        {
            var pick = Rank(near with { Femme = near.Femme with { Drunk = femme } }, FragmentBudget).BestCandidate!;
            Assert(pick.ExpectedSelfDrunkDelta == 5, $"Don't lower the permanent cap to get closer to the gate: {pick.Action.ActionId}");
        }
        var twoSteps = FragmentTray(25, [1, 5, 5], Kiss) with { Femme = new SeatState(Seat.Femme, 73, 78) };
        Assert(Rank(twoSteps, FragmentBudget).BestCandidate!.ExpectedSelfDrunkDelta == 5,
            "Keep a safe path to next tray instead of forcing an ordinary win before the gate");
        var save = FragmentTray(30, [1, 5, 9], Kiss, Cool with { UnlockedLevel = 4 },
            Cool with { InstanceId = "cool2", UnlockedLevel = 4 }, Kiss with { InstanceId = "kiss2" },
            new("bell", "bell_of_confusion", "错乱之钟", MinDrunkReq: 2, UnlockedLevel: 4));
        Assert(Rank(save, FragmentBudget).BestCandidate!.Action.ActionId == "drink:cup_0",
            "Conserve a card when a direct drink sets up the same safe activation");
        Assert(Rank(save with { Femme = save.Femme with { Drunk = 73 } }, FragmentBudget)
            .BestCandidate!.Action.ActionId.StartsWith("trick:cool_off#"),
            "When the only safe drink ends the round before Kiss, allow Cool Off to keep the round alive");
    }

    private static void Test_FragmentUse()
    {
        var second = Kiss with { InstanceId = "sk_3_9" };
        var bell = new TrickCardInstance("bell", "bell_of_confusion", "错乱之钟", MinDrunkReq: 2);
        var doping = new TrickCardInstance("dop", "doping", "兴奋剂", MinDrunkReq: 1);
        foreach (var table in new[]
        {
            FragmentTray(31, [1, 5, 5], Kiss, Cool, Cool with { InstanceId = "cool2" }, second, bell),
            FragmentTray(31, [1, 5, 5], Kiss, doping),
            FragmentTray(31, [1, 5, 9], Kiss, Coin),
            FragmentTray(31, [-3, -3, -3], Kiss)
        })
        {
            foreach (var budget in new[] { FragmentBudget, FragmentBudget with { MaxTimeMs = 0 },
                FragmentBudget with { MaxNodes = 1, MaxTimeMs = 35 } })
            {
                var best = Rank(table, budget).BestCandidate!;
                Assert(best.Action.ActionId.StartsWith("trick:pukey_kiss#"), $"Ready before lethal: {best.Action.ActionId}");
            }
        }
    }

    private static void Test_FragmentGates()
    {
        var ready = FragmentTray(31, [1, 5, 9], Kiss);
        var p = ready.Player;
        foreach (var denied in new[]
        {
            ready with { Player = p with { HandTricks = [Kiss with { IsSealed = true }] } },
            ready with { Player = p with { HandTricks = [Kiss with { RuleId = "facedown_hidden", IsFaceDown = true }] } },
            ready with { LockedTrickRuleId = "check" }, ready with { RequirePlayerAlcoholAtLeastFemme = true },
            ready with { ActiveRule = new("brain_fog", "脑雾"), RequiredAlcoholAddition = 20 },
            ready with { TrickTaxCoinCost = 10, ReservedTrickTaxCoins = 990 },
            ready with { RequiredAlcoholMultiplier = 2 }, ready with { ForcedDrinksRemaining = 1 }
        })
        {
            var report = Rank(denied, FragmentBudget);
            Assert(report.AllLegalActions.All(a => a.TrickInstanceId != Kiss.InstanceId) &&
                report.BestCandidate!.ImmediateBustProb == 0, "Blocked Kiss must not bypass restrictions or encourage bust");
        }
        var dynamic = ready with { Player = p with { Drunk = 23, Cap = 30 }, RequiredAlcoholMultiplier = 0.5f,
            RequiredAlcoholAddition = 12, SoulRequiredAlcoholOffset = -1 };
        Assert(Rank(dynamic, FragmentBudget).BestCandidate!.ExpectedSelfDrunkDelta == 1, "Reach 24/30 with maximum margin");
        Assert(Rank(dynamic with { Player = dynamic.Player with { Drunk = 24 } }, FragmentBudget)
            .BestCandidate!.Action.TrickInstanceId == Kiss.InstanceId, "Modified gate is 24");
        var hidden = ready with { Player = p with { Drunk = 28 }, Cups = [ready.Cups[0], new(1, false), new(2, false)] };
        Assert(Rank(hidden, FragmentBudget).BestCandidate!.Action.TargetCupIndex == 0, "Avoid 50% lethal blind setup");
        var rescue = FragmentTray(30, [5, 5, 9], Kiss, Cool);
        Assert(Rank(rescue, FragmentBudget).BestCandidate!.Action.TrickInstanceId == Cool.InstanceId,
            "At-cap is lethal: pay for Cool Off when all glasses bust");
    }

    private static void Test_FragmentSettlement()
    {
        var table = FragmentTray(31, [1, 5, 9], Kiss);
        var pending = new PukeyKissTrickRule().ExpandOutcomes(table, Seat.Player, Kiss, null, RuleConfig.Default).Single().NextState;
        var pick = Rank(pending, FragmentBudget).BestCandidate!;
        Assert(pick.Action.TargetCupIndex == 2 && pick.ExpectedOppDrunkDelta == 9 && pick.ExpectedSelfDrunkDelta == 0,
            "Transfer the +9 even before it can finish the round");
        var liver = pending with { Player = pending.Player with { DemonsLiverReduction = 2 } };
        Assert(At(Rank(liver, FragmentBudget), 2).ExpectedOppDrunkDelta == 7, "Use the actual drinker's modified gain");
        foreach (int proof in new[] { 1, 0, -3 })
        {
            var zero = liver with { Cups = [new(0, false, proof), new(1, false, 5)], RemainingPool = [B(proof), B(5)],
                Femme = new SeatState(Seat.Femme, 73, 78) };
            var cup = At(Rank(zero, FragmentBudget), 0);
            Assert(cup.ExpectedSelfDrunkDelta == 0 && cup.ExpectedOppDrunkDelta == 0 && cup.WinProb == 1,
                $"PostApply with {proof} must count before Femme's own lethal +5");
        }
        var swapped = pending with { IsReverseGlassSelect = true, Cups = [new(0, false, 1), new(1, false, 9)],
            RemainingPool = [B(1), B(9)], Femme = new SeatState(Seat.Femme, 68, 78) };
        Assert(At(Rank(swapped, FragmentBudget), 0).WinProb == 1,
            "When reversed the next glass chosen by Femme is drunk by the player and redirects");
    }

    private static void Test_FragmentDraw()
    {
        var tray = FragmentTray(12, [1, 1, 1]);
        var visible = tray with { Cups = [tray.Cups[0], tray.Cups[1], tray.Cups[2] with { DrinkId = 70 }] };
        Assert(Rank(visible, FragmentBudget).BestCandidate!.Action.TargetCupIndex == 2, "Prefer a revealed Asmoretto over equal proof");
        var hidden = tray with { Cups = [new(0, false), new(1, false), new(2, false)],
            RemainingPool = [B(1), B(1), GameCatalog.FindDrink(70)!.ToBottleSpec()] };
        var report = Rank(hidden, FragmentBudget);
        Assert(report.RankedCandidates.Select(x => x.WinProb).Distinct().Count() == 1, "Proof alone cannot reveal a drink identity");
        var lethal = visible with { Player = tray.Player with { Drunk = 33 },
            Cups = [tray.Cups[0], tray.Cups[1], visible.Cups[2] with { CupProofMultiplier = 2 }] };
        Assert(Rank(lethal, FragmentBudget).BestCandidate!.ImmediateBustProb == 0, "Never bust for a future card");
    }

    private static void Test_FragmentRule()
    {
        var fog = new ActiveFemmeRule("brain_fog", "脑雾");
        var tray = FragmentTray(31, [1, 5, 5], Kiss) with { Phase = TurnPhase.FemmeRuleReveal,
            RuleSuggestion = new(fog, null, 10, true) };
        foreach (var suggestion in new[] { tray.RuleSuggestion!, new(ActiveFemmeRule.None, [fog], 10, true) })
        {
            var rule = tray with { RuleSuggestion = suggestion };
            Assert(Rank(rule, FragmentBudget).BestCandidate!.Action.ActionId == "rule:reroll", "Brain Fog makes the gate lethal");
            foreach (var blocked in new[] { rule with { Player = rule.Player with { Coins = 9 } },
                rule with { RuleSuggestion = suggestion with { CanChange = false } } })
                Assert(Rank(blocked, FragmentBudget).AllLegalActions.Single().ActionId == "rule:accept", "Cannot buy a blocked change");
        }
    }

    private static void Test_FragmentComplete()
    {
        var progress = new EndingProgressState(GameLevel: 3, LustSoulUnlocked: true, OwnsLustSoul1: true,
            OwnedKeyItems: ["KEY_SILVER", "KEY_GOLD"]);
        var before = FragmentTray(28, [1, 5, 5], Kiss, Cool with { UnlockedLevel = 4 });
        var after = before with { PukeyKissUsedThisRound = true };
        var rack = after with { Phase = TurnPhase.BottleRackSetup, Player = after.Player with { HandTricks = [] },
            RackPreview = new([GameCatalog.FindDrink(70)!.ToBottleSpec(), B(1), B(5)], 0, 12, true, 1) };
        foreach (string target in new[] { "END_080", "END_090" })
        {
            var hunt = EndingRoutePlanner.ComputePlan(target, progress);
            Assert(hunt.PrioritySoulKey == "common_lust05", "Seek the next-round Asmoretto boost only when missing the card");
            foreach (var p in new[] { progress with { HasPukeyKissInHand = true }, progress with { PukeyKissPending = true } })
                Assert(EndingRoutePlanner.ComputePlan(target, p) is { PrioritySoulKey: null, Objective: TacticalObjective.WinWithPukeyKiss },
                    "Stop seeking, without treating a pending selection as settlement");
            var used = EndingRoutePlanner.ComputePlan(target, progress with { PukeyKissUsedThisRound = true });
            Assert(used is { PrioritySoulKey: null, PreferPukeyKissCombo: false, Objective: TacticalObjective.WinNormal } &&
                used.PreferredDialogueChoiceZh == null, "Wait for actual ownership before routing to Lv.4");
            var ready = EndingRoutePlanner.ComputePlan(target, progress with
                { OwnedKeyItems = ["KEY_SILVER", "KEY_GOLD", "KEY_GODDESS_FRAGMENT"] });
            Assert(ready.Objective == TacticalObjective.WinNormal && ready.PreferredDialogueChoiceZh!.Contains("吞下现实的痛苦"),
                "Three confirmed keys unlock the Lv.4 dialogue");

            foreach (var state in new[] { after, rack })
            {
                var expected = Rank(state).RankedCandidates;
                var actual = Rank(state, FragmentBudget with { ActiveEndingPlan = hunt }).RankedCandidates;
                Assert(actual.SequenceEqual(expected), "Native history overrides even a stale fragment budget and plan");
            }
            Assert(!Rank(rack with { PukeyKissUsedThisRound = false, Player = before.Player }, FragmentBudget)
                .RankedCandidates.Any(c => c.ShortReasonZh.Contains("杏仁酒")), "No extra rack bonus while holding Kiss");
            var keep = ExpectiminimaxSolver.EvaluateDiscardPlan(before, 1, hunt);
            var released = ExpectiminimaxSolver.EvaluateDiscardPlan(after, 1, hunt);
            Assert(!keep.RankedDiscardFirst.Single(c => c.RuleId == Kiss.RuleId).RecommendDiscard &&
                released.RankedDiscardFirst.SequenceEqual(ExpectiminimaxSolver.EvaluateDiscardPlan(after, 1).RankedDiscardFirst) &&
                released.RankedDiscardFirst[0].RuleId == Kiss.RuleId, "Release the protected card after native confirmation");
        }
    }
}

internal static partial class InProcessNativeTests
{
    public static void RuleReroll()
    {
        foreach (var id in new[] { "rule:reroll", "rule:change" })
        foreach (var (canChange, coins, left) in new[] { (true, 10, true), (true, 9, false), (false, 100, false) })
        {
            var native = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(native);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            var snap = MakeSnap(topActionId: id, phase: "femme_rule_reveal",
                focus: MakeFocus(activeWidget: "WB_Choise_C", handChoiceSide: "right"), handles: MakeHandles(),
                ruleSuggestion: new(new ActiveFemmeRule("brain_fog", "脑雾"), null, 10, canChange)) with { PlayerCoins = coins };
            sup.Tick(snap, 0);
            Assert(native.Calls.Single() == ("ClickUINavComponent", left ? "0x2000:0x2100->0x2110" : "0x2000:0x2100->0x2120"),
                $"{id}, canChange={canChange}, coins={coins} selected the wrong button");
        }
    }

    public static void RuleDecision()
    {
        var native = new RecordingNativeGameBridge();
        var sup = new InProcessNativeSupervisor(native);
        sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "pet_play", AllowAutopilotInput = true });
        var rule = new FemmeRuleSuggestionPreview(new ActiveFemmeRule("brain_fog", "脑雾"), null, 10, true);
        var snap = MakeSnap(topActionId: "rule:change", phase: "femme_rule_reveal",
            focus: MakeFocus(actorSelEnabled: false, activeWidget: "WB_Choise_C", handChoiceSide: "right"),
            handles: MakeHandles(), ruleSuggestion: rule);
        var request = sup.Tick(snap, 0).NewDecisionRequest!;
        Assert(request.FallbackActionId == "rule:reroll" && request.LegalActions.Select(x => x.ActionId).Order()
            .SequenceEqual(["rule:accept", "rule:reroll"]), "Only advertise the canonical legal actions");
        foreach (var stale in new[] { snap with { PlayerCoins = 9 }, snap with { RuleSuggestion = null },
            snap with { RuleSuggestion = rule with { ChangeCoinCost = 20 } },
            snap with { RuleSuggestion = rule with { ComboRules = [new("triple", "三倍")] } },
            snap with { NativeHandles = MakeHandles(handLeft: 0) } })
            Assert(!sup.SubmitPetDecision(request.TurnToken, "rule:change", stale).Ok, "Reject a stale offer before acknowledging a purchase");
        Assert(sup.SubmitPetDecision(request.TurnToken, "rule:change", snap).Ok, "Accept the old spelling on a current offer");
        var blocked = sup.Tick(snap with { RuleSuggestion = rule with { CanChange = false } }, 0).NewDecisionRequest!;
        Assert(native.Calls.Count == 0 && blocked.LegalActions.Single().ActionId == "rule:accept",
            "Recheck the offer between approval and execution");
        var missing = sup.Tick(snap with { RuleSuggestion = null }, 0).NewDecisionRequest!;
        Assert(missing.LegalActions.Single().ActionId == "rule:accept", "Unknown cost must not advertise a paid action");
        Assert(!sup.SubmitPetDecision(request.TurnToken, "rule:reroll", snap).Ok, "An expired offer cannot be replayed");
    }

    public static void RuleOffer()
    {
        foreach (bool patch in new[] { false, true })
        {
            var image = FragmentImage(patch);
            image.Memory.WriteSegment(image.Memory.ModuleBase + (patch ? 0x891DB08UL : 0x8916988UL), BitConverter.GetBytes(9));
            image.Name(660, "GA_MainGameState_SuggestChangeRules_C");
            image.Name(720, "DA_FamSkillItem_0009");
            image.Name(780, "UINavPCComponent");
            image.Name(840, "BCS_HandChoiceWidget");
            image.Name(900, "NavButton");
            image.Name(960, "bIsEnabled");
            image.Name(1020, "DA_FamSkillItem_0002");
            image.Name(1080, "BCS_GameLevelDataAsset");
            image.Put(0x151018, 660);
            image.Put(0x123318, 0);
            image.Put(0x110674, 2);
            image.Put(0x110680, 0x173000);
            image.Put(0x173018, 720);
            image.Put(0x11039C, BitConverter.SingleToUInt32Bits(1));
            image.Put(0x1112D0, 0x174000);
            image.Put(0x1740F8, 0x175000);
            image.Put(0x174100, 5);
            image.Put(0x175050, 6);  // Level 3 soft reference
            image.Put(0x176050, 30);
            image.Put(0x176818, 1080);
            image.Put(0x177018, 1020);
            foreach (var (index, ptr) in new (ulong, ulong)[] { (5, 0x170000), (6, 0x176000), (7, 0x173000), (8, 0x177000) })
            {
                image.Put(0x103008 + 24 * index, ptr);
                image.Put(ptr + 0x0C, index);
                image.Put(ptr + 0x10, ptr + 0x800);
            }
            image.Put(0x170818, 780);
            image.Put(0x1700C0, 0x171000);
            image.Put(0x171010, 0x171800);
            image.Put(0x171818, 840);
            image.Put(0x171568, 0x172000);
            image.Put(0x171570, 0x172800);
            image.Put(0x172010, 0x178000);
            image.Put(0x172328, 0x179000);
            image.Put(0x179010, 0x178800);
            image.Put(0x178040, 0x178800); // bIsEnabled inherited from Widget
            image.Put(0x178050, 0x17A000);
            image.Put(0x17A020, 900);
            image.Put(0x17A044, 0x328);
            image.Put(0x178850, 0x17B000);
            image.Put(0x17B020, 960);
            image.Put(0x17B044, 0xD9);
            image.Byte(0x17B073, 4);
            image.Byte(0x1720D9, 4);
            image.Byte(0x1790D9, 4);
            using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = "END_090" };
            var offer = reader.TryReadSnapshot()!;
            Assert(offer.RuleSuggestion is { CanChange: true, ChangeCoinCost: 30 } &&
                offer.SolverTopK![0].ActionId == "rule:reroll", $"Expected enabled Brain Fog reroll: {offer.Phase} {offer.RuleSuggestion}");
            foreach (ulong addr in new ulong[] { 0x1720D9, 0x1790D9 })
            {
                image.Byte(addr, 2);
                var disabled = reader.TryReadSnapshot()!;
                Assert(disabled.RuleSuggestion is { CanChange: false } && disabled.SolverTopK!.Single().ActionId == "rule:accept",
                    "The disabled component or nested button invalidates cached reroll advice");
                image.Byte(addr, 4);
            }
            image.Put(0x172328, 0);
            Assert(reader.TryReadSnapshot()!.SolverTopK!.Single().ActionId == "rule:accept", "Missing nested button");
            image.Put(0x172328, 0x179000);
            image.Put(0x171568, 0);
            Assert(reader.TryReadSnapshot()!.SolverTopK!.Single().ActionId == "rule:accept", "Missing left component");
            image.Put(0x171568, 0x172000);
            image.Put(0x110678, 1);
            image.Put(0x111238, 59);
            var expensive = reader.TryReadSnapshot()!;
            Assert(expensive.RuleSuggestion is { ChangeCoinCost: 60 } && expensive.SolverTopK!.Single().ActionId == "rule:accept",
                "Default changes scale with count and must respect remaining coins");
            image.Put(0x176030, 0x17D000);
            image.Put(0x176038, 1);
            image.Put(0x17D00C, 7);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion?.ChangeCoinCost == 14, "Use the current round's price override");
            image.Put(0x176030, 0x300000);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion is { CanChange: false, ChangeCoinCost: -1 },
                "Unreadable round data cannot be treated as no override");
            image.Put(0x176030, 0x17D000);
            image.Put(0x110688, 0x177000);
            image.Put(0x110694, 15);
            image.Put(0x176138, 0x17D100);
            image.Put(0x176140, 1);
            image.Put(0x17D100, 7);
            image.Put(0x17D130, 13);
            image.Byte(0x111254, 1);
            image.Put(0x174058, BitConverter.SingleToUInt32Bits(1.5f));
            Assert(reader.TryReadSnapshot()!.RuleSuggestion?.ChangeCoinCost == 19,
                "Without a combo table use the single price and floor after multiplying by difficulty");
            image.Put(0x11039C, 0);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion is { CanChange: true, ChangeCoinCost: 0 },
                "A verified zero multiplier makes the offer free");
            image.Byte(0x111254, 0);
            image.Put(0x176150, 0x17C000);
            image.Put(0x176158, 1);
            image.Put(0x11039C, BitConverter.SingleToUInt32Bits(2));
            Assert(reader.TryReadSnapshot()!.RuleSuggestion is { ChangeCoinCost: 30, ComboRules.Count: 1 },
                "Use the explicit combo price with coin multiplier, without per-change scaling");
            image.Put(0x110694, uint.MaxValue);
            image.Put(0x17C008, 7);
            image.Put(0x17C030, 8);
            image.Put(0x17C060, 11);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion?.ChangeCoinCost == 22, "Match both members of a table-priced pair");
            image.Put(0x17C030, 0);
            image.Put(0x17C038, 1140);
            image.Put(0x17C040, 1020);
            image.Put(0x177020, 0x17D200);
            image.Put(0x17D218, 1140);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion?.ChangeCoinCost == 22,
                "A soft reference can match by package and asset before its weak index is set");
            image.Put(0x110694, 0);
            image.Put(0x111238, 0);
            Assert(reader.TryReadSnapshot()!.SolverTopK![0].ActionId == "rule:reroll", "A verified zero cost remains free");
            image.Put(0x11119C, 5);
            image.Put(0x1750A0, 6);
            image.Put(0x17D004, 4);
            image.Put(0x175078, 0);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion is { CanChange: false, ChangeCoinCost: -1 },
                "A challenge with an unloaded alternate rule pool cannot quote the current level's combo");
            image.Put(0x175078, 6);
            Assert(reader.TryReadSnapshot()!.RuleSuggestion?.ChangeCoinCost == 0, "The challenge pool is loaded");
            image.Put(0x11119C, 3);
            image.Put(0x175050, 0);
            var unknown = reader.TryReadSnapshot()!;
            Assert(unknown.RuleSuggestion is { CanChange: false, ChangeCoinCost: < 0 } &&
                unknown.SolverTopK!.Single().ActionId == "rule:accept", "An unloaded price table must not authorize a purchase");
        }
    }

    public static void FragmentExploration()
    {
        foreach (string target in new[] { "END_080", "END_090" })
        {
            var image = FragmentImage(true);
            image.Memory.WriteSegment(image.Memory.ModuleBase + 0x891DB08UL, BitConverter.GetBytes(6));
            image.Name(660, "BCS_SearchModeSubsystem");
            image.Name(720, "KEY_SILVER");
            image.Name(780, "KEY_GOLD");
            image.Put(0x103080, 0x170000);
            image.Put(0x17000C, 5);
            image.Put(0x170010, 0x170800);
            image.Put(0x170818, 660);
            image.Put(0x170060, 0x171000);
            image.Byte(0x170070, 1);
            image.Byte(0x110458, 1);
            image.Put(0x1140C8, 0x11B000);
            image.Put(0x1140D0, 2);
            image.Put(0x11B000, 720);
            image.Put(0x11B008, 780);
            image.Put(0x11B010, 600);
            using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = target };
            var explore = reader.TryReadSnapshot()!;
            Assert(explore is { InMatch: false, Exploration: not null, EndingPlan.PrioritySoulKey: null } &&
                explore.EndingPlan.Objective == TacticalObjective.WinWithPukeyKiss, "A visible carried Kiss ends the soul hunt in the bar");
            CheckChoice(explore.EndingPlan!, ["想封闭地狱", "想开门", "想继续"], 2);
            CheckChoice(explore.EndingPlan!, ["想开门", "想封闭地狱"], null);
            image.Byte(0x118131, 1);
            Assert(reader.TryReadSnapshot()!.EndingPlan?.PrioritySoulKey == "common_lust05", "A face-down card cannot reveal its identity");
            image.Put(0x1140D0, 3);
            var plan = reader.TryReadSnapshot()!.EndingPlan!;
            Assert(plan.Objective == TacticalObjective.WinNormal && plan.PrioritySoulKey == null, "Only actual possession switches the route");
            CheckChoice(plan, ["想继续", "想开门", "想封闭地狱"], 2);
            CheckChoice(plan, ["畏惧现实的痛苦", "吞下现实的痛苦"], 1);
            image.Put(0x11119C, 4);
            var final = reader.TryReadSnapshot()!.EndingPlan!;
            CheckChoice(final, ["封闭地狱", "继续干杯"], target == "END_080" ? 0 : 1);
            CheckChoice(final, ["重新考虑", "没问题"], 1);

            void CheckChoice(EndingRoutePlan current, string[] labels, int? expected)
            {
                var native = new RecordingNativeGameBridge();
                var sup = new InProcessNativeSupervisor(native);
                sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true, TargetEnding = target });
                var snap = MakeSnap(focus: MakeFocus(activeWidget: "BCS_ChoiceListWidget", choiceCount: labels.Length, choiceTexts: labels),
                    handles: MakeHandles(choiceBtns: [0x2201, 0x2202, 0x2203]), plan: current);
                sup.Tick(snap, 0);
                Assert(expected == null ? native.Calls.Count == 0 :
                    native.Calls.Single() == ("ClickUINavComponent", $"0x2000:0x2100->0x{0x2201 + expected:X}"),
                    $"{target}: match the visible step of the three-key chain ({string.Join("/", labels)})");
            }
        }
    }

    public static void LustSoulOffer()
    {
        var image = FragmentImage(true);
        image.Memory.WriteSegment(image.Memory.ModuleBase + 0x891DB08UL, BitConverter.GetBytes(6));
        image.Name(660, "BCS_SearchModeSubsystem");
        image.Name(720, "SOULS_COMMON_LUST05");
        image.Put(0x103080, 0x170000);
        image.Put(0x17000C, 5);
        image.Put(0x170010, 0x170800);
        image.Put(0x170818, 660);
        image.Put(0x170060, 0x171000);
        image.Byte(0x170070, 1);
        image.Byte(0x110458, 1);
        image.Put(0x111238, 110);
        image.Put(0x1700C0, 0x172000);
        image.Put(0x17200C, 12);
        image.Put(0x1700D0, 0x173000);
        image.Put(0x1700D8, 1);
        image.Put(0x173000, 12);
        image.Put(0x173008, 720);
        using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = "END_080" };
        foreach (bool hasKiss in new[] { true, false, true })
        {
            image.Put(0x111308, hasKiss ? 1UL : 0UL);
            var offer = reader.TryReadSnapshot()!;
            Assert(offer.Exploration?.ActiveSoulChoice is { SoulKey: "common_lust05", CanAcquire: true } &&
                offer.SolverTopK![0].ActionId == (hasKiss ? "soul:reject" : "soul:accept"),
                "Re-evaluate the same affordable Lust V offer when the visible hand changes");
            foreach (bool list in new[] { true, false })
            {
                var native = new RecordingNativeGameBridge();
                var sup = new InProcessNativeSupervisor(native);
                sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
                sup.Tick(offer with
                {
                    UiFocus = list ? MakeFocus(activeWidget: "BCS_ChoiceListWidget", choiceCount: 2, choiceTexts: ["喝下", "不喝"])
                        : MakeFocus(activeWidget: "BCS_HandChoiceWidget", handChoiceSide: "right"),
                    NativeHandles = MakeHandles(choiceBtns: list ? [0x2110, 0x2120] : null)
                }, 0);
                Assert(native.Calls.Single() == ("ClickUINavComponent", hasKiss ? "0x2000:0x2100->0x2120" : "0x2000:0x2100->0x2110"),
                    $"Follow the actual soul solver ID instead of defaulting to a purchase: list={list}, hasKiss={hasKiss}");
            }
        }
    }

    public static void KissButton()
    {
        foreach (bool canSelect in new[] { true, false })
        {
            var native = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(native);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            var image = FragmentImage(true);
            image.Put(0x131124, 31);
            using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = "END_080" };
            var snap = reader.TryReadSnapshot()! with
            {
                UiFocus = MakeFocus(actorSelEnabled: false, activeWidget: "WB_MainGame_BeforeStart_V2_C"),
                NativeHandles = MakeHandles(handLeft: 0, handRight: 0, topWidget: 0x7000,
                    activeStateClass: "GA_MainGameState_SelectTrickCard_C", activeStatePhase: 1,
                    handCardsWidget: 0x7000, duelButton: 0x7200,
                    handCardWidgets: [new(0x7109, 0x7109, 0x118000, 9, "pukey_kiss", canSelect, false)])
            };
            Assert(snap.SolverTopK![0].ActionId.StartsWith("trick:pukey_kiss#"), "Reader must rank the live card first");
            sup.Tick(snap, 0);
            Assert(native.Calls.Single() == ("ClickUINavComponent", canSelect ? "0x2000:0x7000->0x7109" : "0x2000:0x7000->0x7200"),
                "Only an enabled hand button may execute skill 9");
        }
    }

    private static TableImage FragmentImage(bool patch)
    {
        var image = new TableImage(patch);
        image.Memory.WriteSegment(image.Memory.ModuleBase + (patch ? 0x891DB08UL : 0x8916988UL), BitConverter.GetBytes(5));
        image.Name(360, "GA_MainGameState_SelectTrickCard_C");
        image.Name(420, "BCS_DrinkResultEffect_GiveDeltaAlcohol");
        image.Name(480, "BCS_SoulSubsystem");
        image.Name(540, "SOULS_UNIQUE_LUST01");
        image.Name(600, "KEY_GODDESS_FRAGMENT");
        image.Put(0x151018, 360);
        image.Put(0x103050, 0x113000); // live effect, index 3
        image.Put(0x11300C, 3);
        image.Put(0x113010, 0x113800);
        image.Put(0x113818, 420);
        image.Byte(0x113060, 1);
        image.Put(0x103068, 0x114000); // soul subsystem
        image.Put(0x11400C, 4);
        image.Put(0x114010, 0x114800);
        image.Put(0x114818, 480);
        image.Put(0x114078, 0x115000);
        image.Put(0x114080, 1);
        image.Put(0x1140C0, 1);
        image.Put(0x115000, 540);
        image.Put(0x115008, 1);
        image.Put(0x11119C, 3);
        image.Put(0x111238, 999);
        image.Put(0x11123C, 35);
        image.Put(0x1113D8, 0x116000);
        image.Put(0x1161B4, 2);
        image.Put(0x111300, 0x117000);
        image.Put(0x111308, 1);
        image.Put(0x117000, 0x118000);
        image.Put(0x118034, 9);
        image.Byte(0x1180A1, 1);
        image.Put(0x131124, 28);
        image.Put(0x13112C, 35);
        image.Put(0x132124, 60);
        image.Put(0x13212C, 78);
        image.Put(Middle + 0x2F0, 0);
        foreach (var cup in new[] { Left, Middle, Right })
        {
            image.Byte(cup + 0x2ED, cup == Left ? (byte)1 : (byte)0); // only one reveal; two +5s deduced from the pool
            image.Put(cup + 0x7B0, cup == Left ? 1UL : 5UL);
        }
        return image;
    }

    public static void KissEffect()
    {
        foreach (bool patch in new[] { false, true })
        {
            var image = FragmentImage(patch);
            image.Put(0x131124, 31);
            image.Put(Right + 0x7B0, 9);
            image.Byte(Left + 0x2ED, 0);
            image.Byte(Right + 0x2ED, 1);
            image.Put(0x1311A8, 0x119000);
            image.Put(0x1311B0, 1);
            image.Put(0x119000, 0x113000);
            using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = "END_080" };
            var pending = reader.TryReadSnapshot()!;
            Assert(pending.PlayerRedirectGainToOpponent && pending.SolverTable?.ForcedDrinksRemaining == 1 &&
                pending.SolverTopK![0] is { ActionId: "drink:cup_2", ExpectedSelfDrunkDelta: 0 } &&
                pending.EndingPlan?.Objective == TacticalObjective.WinWithPukeyKiss,
                $"Pending bDoOnce must force glass selection, not imply prior use: {pending.Phase} {pending.EndingPlan?.StageSummaryZh}");
            var native = new RecordingNativeGameBridge();
            var sup = new InProcessNativeSupervisor(native);
            sup.UpdateConfig(new AutopilotRuntimeConfig { BridgeMode = "solver_autopilot", AllowAutopilotInput = true });
            sup.Tick(pending with
            {
                UiFocus = MakeFocus(actorSelEnabled: true),
                NativeHandles = MakeHandles(activeStateClass: "GA_MainGameState_SelectGlassPlayer_C",
                    activeStatePhase: 2, registeredCupSlots: [0, 1, 2])
            }, 0);
            Assert(native.Calls.Single() == ("SelectAndConfirmActor", "0x1000->0xA002"),
                "Pass the actual post-Kiss ranking to the registered glass selector");
            image.Put(0x1311B0, 0);
            var removed = reader.TryReadSnapshot()!;
            Assert(!removed.PlayerRedirectGainToOpponent && removed.SolverTable?.ForcedDrinksRemaining == 0 &&
                removed.SolverTopK![0].ActionId.StartsWith("trick:pukey_kiss#"), "Removed effect must not linger");
        }
    }

    public static void KissHistory()
    {
        foreach (bool patch in new[] { false, true })
        foreach (string target in new[] { "END_080", "END_090" })
        {
            var image = FragmentImage(patch);
            image.Put(0x1102E0, 0x11A000);
            image.Put(0x11A000, (9UL << 32) | 3);
            image.Put(0x1102E8, (2UL << 32) | 1);
            using var reader = new Ue5MemoryReader(image.Memory) { TargetEnding = target };
            var before = reader.TryReadSnapshot()!;
            Assert(before.EndingPlan?.Objective == TacticalObjective.WinWithPukeyKiss && before.SolverTopK![0].ExpectedSelfDrunkDelta == 5,
                $"{target}: only live entries count, {before.EndingPlan?.StageSummaryZh} {before.SolverTopK?.FirstOrDefault()}");
            image.Put(0x1102E8, (2UL << 32) | 2);
            var used = reader.TryReadSnapshot()!;
            Assert(used.EndingPlan is { Objective: TacticalObjective.WinNormal, PreferPukeyKissCombo: false } &&
                used.SolverTopK![0].ExpectedSelfDrunkDelta == 1, "Same board must immediately re-rank after skill 9 is recorded");
            reader.FemmeView = true;
            var other = reader.TryReadSnapshot()!;
            Assert(other.SolverTable == null && other.EndingPlan == null && other.PlayerTricks.Count == 0 &&
                other.ActiveRestrictions is not { Count: > 0 }, "Femme view never receives the player's route or skill history");
            reader.FemmeView = false;
            image.Put(0x11037C, 3);
            Assert(reader.TryReadSnapshot()!.EndingPlan?.Objective == TacticalObjective.WinNormal, "Round history survives another tray");
            image.Put(0x1102E8, 2UL << 32);
            Assert(reader.TryReadSnapshot()!.EndingPlan?.Objective == TacticalObjective.WinWithPukeyKiss, "Native reset invalidates progress");
            image.Put(0x1140C8, 0x11B000);
            image.Put(0x1140D0, 1);
            image.Put(0x11B000, 600);
            Assert(reader.TryReadSnapshot()!.EndingPlan?.Objective == TacticalObjective.WinNormal, "Owned fragment ends the hunt");
        }
    }
}

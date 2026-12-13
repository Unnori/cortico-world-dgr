using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dgr.Solver.Catalog;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Planning;
using Dgr.Solver.Probability;
using Dgr.Solver.Rules;

namespace Dgr.Solver.Cli
{
    internal static class Program
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private static readonly JsonSerializerOptions PrettyJsonOpts = new(JsonOpts)
        {
            WriteIndented = true
        };

        public static int Main(string[] args)
        {
            Console.InputEncoding = Encoding.UTF8;
            Console.OutputEncoding = Encoding.UTF8;

            bool stdioMode = false;
            bool demoMode = false;
            bool listRules = false;
            bool pretty = false;
            string? inputFile = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "--stdio":
                        stdioMode = true;
                        break;
                    case "--demo":
                        demoMode = true;
                        break;
                    case "--rules":
                        listRules = true;
                        break;
                    case "--pretty":
                        pretty = true;
                        break;
                    case "--input":
                    case "-i":
                        if (i + 1 < args.Length) inputFile = args[++i];
                        break;
                    case "--help":
                    case "-h":
                        PrintHelp();
                        return 0;
                    default:
                        if (!a.StartsWith("-") && inputFile == null)
                        {
                            inputFile = a;
                        }
                        break;
                }
            }

            var registry = RulePluginRegistry.CreateDefault();
            var solver = new ExpectiminimaxSolver(registry);

            if (listRules)
            {
                WriteJson(BuildRulesInfo(registry), pretty: true);
                return 0;
            }

            if (demoMode)
            {
                TableState demo = BuildDemoState();
                SolveReport report = solver.Solve(demo, demo.CurrentActor, RuleConfig.Default, SolveBudget.Default);
                WriteJson(new { ok = true, mode = "demo_r4_t6", report = ToWireReport(report) }, pretty: true);
                return 0;
            }

            if (stdioMode)
            {
                string? line;
                while ((line = Console.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    object resp = HandleSingleJson(line, registry, solver);
                    Console.Out.WriteLine(JsonSerializer.Serialize(resp, JsonOpts));
                    Console.Out.Flush();
                }
                return 0;
            }

            string rawJson;
            if (!string.IsNullOrWhiteSpace(inputFile))
            {
                if (!File.Exists(inputFile))
                {
                    Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, error = $"Input file not found: {inputFile}" }, JsonOpts));
                    return 2;
                }
                rawJson = File.ReadAllText(inputFile, Encoding.UTF8);
            }
            else if (!Console.IsInputRedirected)
            {
                PrintHelp();
                return 2;
            }
            else
            {
                rawJson = Console.In.ReadToEnd();
            }

            if (string.IsNullOrWhiteSpace(rawJson))
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "Empty JSON input" }, JsonOpts));
                return 2;
            }

            object result = HandleSingleJson(rawJson, registry, solver);
            WriteJson(result, pretty);
            return 0;
        }

        private static void PrintHelp()
        {
            Console.WriteLine(
                "Dgr.Solver.Cli - Standalone Expectiminimax & Posterior CLI for Drunken Goddess Reflux\n" +
                "Usage:\n" +
                "  Dgr.Solver.Cli --demo                      Run Round 4 Turn 6 demo solve\n" +
                "  Dgr.Solver.Cli --rules                     List registered ITrickRule & IFemmeRule IDs\n" +
                "  Dgr.Solver.Cli --input <req.json> [--pretty] Solve single JSON request file\n" +
                "  Dgr.Solver.Cli --stdio                     NDJSON line-by-line persistent worker mode\n" +
                "  type req.json | Dgr.Solver.Cli [--pretty]  Read one JSON request from stdin"
            );
        }

        private static object HandleSingleJson(string rawJson, RulePluginRegistry registry, ExpectiminimaxSolver solver)
        {
            string? id = null;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(rawJson.TrimStart('\uFEFF'));
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return new { ok = false, error = "Root JSON must be an object" };
                }

                id = TryGetString(root, "id");
                string cmd = (TryGetString(root, "cmd") ?? (root.TryGetProperty("state", out _) ? "solve" : "ping"))
                    .Trim()
                    .ToLowerInvariant();

                switch (cmd)
                {
                    case "ping":
                        return new
                        {
                            ok = true,
                            id,
                            version = "0.1.0",
                            tricks = registry.RegisteredTrickIds.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                            femmeRules = registry.RegisteredFemmeRuleIds.OrderBy(x => x, StringComparer.Ordinal).ToArray()
                        };

                    case "list_rules":
                        return new { ok = true, id, rules = BuildRulesInfo(registry) };

                    case "catalog":
                        return new
                        {
                            ok = true,
                            id,
                            drinks = GameCatalog.Drinks,
                            tricks = GameCatalog.Tricks,
                            femmeRules = GameCatalog.FemmeRules,
                            endings = EndingRoutePlanner.Endings
                        };

                    case "plan_ending":
                    {
                        string target = TryGetString(root, "targetEnding") ?? EndingRoutePlanner.TargetNone;
                        EndingProgressState progress = ParseEndingProgress(root);
                        EndingRoutePlan plan = EndingRoutePlanner.ComputePlan(target, progress);
                        return new { ok = true, id, endingPlan = plan };
                    }

                    case "posterior":
                    {
                        TableState state = ParseTableState(GetRequiredObject(root, "state"));
                        Seat observer = ParseSeat(TryGetString(root, "actingSeat") ?? TryGetString(root, "observer"), state.CurrentActor);
                        RuleConfig rules = ParseRuleConfig(root);
                        int mult = registry.ResolveProofMultiplier(state);
                        PosteriorAnalysis post = PosteriorCalculator.Compute(state, observer, mult, rules);
                        return new
                        {
                            ok = true,
                            id,
                            actingSeat = observer.ToProtocolId(),
                            proofMultiplier = mult,
                            unobservedBaseProofs = post.UnobservedBaseProofs,
                            cupPosteriors = post.CupPosteriors.Select(cp => ToWireCup(cp, observer)).ToArray(),
                            warnings = post.Warnings
                        };
                    }

                    case "solve":
                    {
                        TableState state = ParseTableState(GetRequiredObject(root, "state"));
                        Seat actor = ParseSeat(TryGetString(root, "actingSeat"), state.CurrentActor);
                        RuleConfig rules = ParseRuleConfig(root);
                        SolveBudget budget = ParseBudget(root);
                        SolveReport report = solver.Solve(state, actor, rules, budget);
                        return new { ok = true, id, report = ToWireReport(report) };
                    }

                    case "validate":
                    {
                        string? incomingToken = TryGetString(root, "turnToken");
                        string expectedToken = TryGetString(root, "expectedTurnToken") ?? string.Empty;
                        string? actionId = TryGetString(root, "actionId");
                        string? emotionTag = TryGetString(root, "emotionTag");
                        string? line = TryGetString(root, "line");
                        string fallback = TryGetString(root, "fallbackActionId") ?? string.Empty;
                        var legal = new List<string>();
                        if (root.TryGetProperty("legalActionIds", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in arr.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String && item.GetString() is string s)
                                {
                                    legal.Add(s);
                                }
                            }
                        }
                        ValidatedDecision res = DecisionValidator.ValidateAndResolve(
                            incomingToken, expectedToken, actionId, legal, emotionTag, line, fallback);
                        return new
                        {
                            ok = true,
                            id,
                            decision = new
                            {
                                executedActionId = res.ExecutedActionId,
                                emotionTag = DecisionValidator.ToProtocolString(res.Emotion),
                                line = res.SanitizedLine,
                                fallbackUsed = res.FallbackUsed,
                                fallbackReason = res.FallbackReason.ToString(),
                                rejectedStaleTurn = res.RejectedStaleTurn
                            }
                        };
                    }

                    case "pick_offline":
                    {
                        TableState state = ParseTableState(GetRequiredObject(root, "state"));
                        Seat actor = ParseSeat(TryGetString(root, "actingSeat"), state.CurrentActor);
                        RuleConfig rules = ParseRuleConfig(root);
                        SolveBudget budget = ParseBudget(root);
                        double appetite = TryGetDouble(root, "riskAppetite") ?? budget.RiskAppetite;
                        int seed = TryGetInt(root, "seed") ?? 42;
                        SolveReport report = solver.Solve(state, actor, rules, budget);
                        ActionEvaluation? picked = ExpectiminimaxSolver.PickOfflineAction(report, appetite, new Random(seed));
                        return new
                        {
                            ok = true,
                            id,
                            picked = picked != null ? ToWireCandidate(picked, 1) : null,
                            report = ToWireReport(report)
                        };
                    }

                    default:
                        return new { ok = false, id, error = $"Unknown cmd: {cmd}" };
                }
            }
            catch (Exception ex)
            {
                return new { ok = false, id, error = ex.Message };
            }
        }

        private static object BuildRulesInfo(RulePluginRegistry registry)
        {
            return new
            {
                tricks = registry.RegisteredTrickIds
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .Select(id =>
                    {
                        ITrickRule r = registry.ResolveTrick(id, out _);
                        return new { ruleId = r.RuleId, targetKind = r.TargetKind.ToString(), consumesTurn = r.ConsumesTurn };
                    })
                    .ToArray(),
                femmeRules = registry.RegisteredFemmeRuleIds
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .ToArray()
            };
        }

        private static TableState BuildDemoState()
        {
            static BottleSpec B(int proof) => new($"std_{proof}", $"{proof}度酒", proof);
            var cups = Enumerable.Range(0, 3).Select(i => new CupSlot(i, Consumed: false)).ToList();
            return new TableState(
                RoundIndex: 4,
                TurnIndex: 6,
                CupOrderEpoch: 1,
                Phase: TurnPhase.TrickAndDrink,
                CurrentActor: Seat.Femme,
                Player: new SeatState(Seat.Player, Drunk: 32, Cap: 33, Coins: 210),
                Femme: new SeatState(Seat.Femme, Drunk: 41, Cap: 45, Coins: -1),
                ActiveRule: new ActiveFemmeRule("triple", "三倍", ProofMultiplier: 3, CoinMultiplier: 3),
                RemainingPool: new[] { B(5), B(1), B(1) },
                Cups: cups
            );
        }

        private static TableState ParseTableState(JsonElement el)
        {
            int round = TryGetInt(el, "round") ?? TryGetInt(el, "roundIndex") ?? 1;
            int turn = TryGetInt(el, "turn") ?? TryGetInt(el, "turnIndex") ?? 1;
            int epoch = TryGetInt(el, "cupOrderEpoch") ?? 1;
            TurnPhase phase = ParsePhase(TryGetString(el, "phase"));
            Seat currentActor = ParseSeat(TryGetString(el, "currentActor"), Seat.Player);
            LethalCondition lethal = ParseLethal(TryGetString(el, "lethalCondition"));

            SeatState player = ParseSeatState(el, "player", Seat.Player);
            SeatState femme = ParseSeatState(el, "femme", Seat.Femme);
            ActiveFemmeRule activeRule = ParseActiveRule(el);
            List<BottleSpec> pool = ParsePool(el);
            List<CupSlot> cups = ParseCups(el, pool.Count);
            BottleRackPreview? rack = ParseRackPreview(el);
            FemmeRuleSuggestionPreview? ruleSuggestion = ParseRuleSuggestion(el);
            BarExplorationSnapshot? exploration = ParseExploration(el);

            int skullsP = TryGetInt(el, "skullsRemainingPlayer") ?? -1;
            int skullsF = TryGetInt(el, "skullsRemainingFemme") ?? -1;
            int tricksUsed = TryGetInt(el, "tricksUsedThisTurn") ?? 0;
            int famGauge = TryGetInt(el, "famRuleGauge") ?? 0;
            int famGaugeMax = TryGetInt(el, "famRuleGaugeMax") ?? 3;
            int overkillMargin = TryGetInt(el, "overkillMargin") ?? 10;
            int trickTaxCost = TryGetInt(el, "trickTaxCoinCost") ?? 0;
            int reqAlcAdd = TryGetInt(el, "requiredAlcoholAddition") ?? 0;
            bool wonFlip = TryGetBool(el, "playerWonCoinFlip") ?? true;
            int forcedDrinks = TryGetInt(el, "forcedDrinksRemaining") ?? 0;
            int? pendingSlot = TryGetInt(el, "pendingGlassSlot");
            if (pendingSlot is int first)
            {
                int index = cups.FindIndex(c => c.SlotIndex == first);
                if (index < 0) throw new ArgumentException("pendingGlassSlot must identify the first selected cup");
                cups[index] = cups[index] with { Consumed = true };
                forcedDrinks = 1;
            }
            string? lockedTrick = TryGetString(el, "lockedTrickRuleId");
            bool playerActedThisTray = TryGetBool(el, "playerActedThisTray") ?? false;
            bool femmeActedThisTray = TryGetBool(el, "femmeActedThisTray") ?? false;
            bool reqPlayerGeFemme = TryGetBool(el, "requirePlayerAlcoholAtLeastFemme") ?? false;
            float reqAlcMult = (float)(TryGetDouble(el, "requiredAlcoholMultiplier") ?? 1.0);
            int soulReqOffset = TryGetInt(el, "soulRequiredAlcoholOffset") ?? 0;
            int reservedTaxCoins = TryGetInt(el, "reservedTrickTaxCoins") ?? 0;
            bool isReverseGlass = TryGetBool(el, "isReverseGlassSelect") ?? false;
            int coolOffOverride = TryGetInt(el, "coolOffAlcoholOverride") ?? 0;

            var comboRules = new List<ActiveFemmeRule>();
            if (el.TryGetProperty("comboRules", out JsonElement crArr) && crArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement cr in crArr.EnumerateArray())
                {
                    if (cr.ValueKind == JsonValueKind.String && cr.GetString() is string crId)
                    {
                        FemmeRuleDefinition? def = GameCatalog.FindFemmeRule(crId);
                        comboRules.Add(def != null
                            ? new ActiveFemmeRule(def.RuleId, def.NameZh, def.ProofMultiplier, def.CoinMultiplier)
                            : new ActiveFemmeRule(crId, crId, 1, 1));
                    }
                    else if (cr.ValueKind == JsonValueKind.Object)
                    {
                        string cid = TryGetString(cr, "ruleId") ?? "none";
                        FemmeRuleDefinition? def = GameCatalog.FindFemmeRule(cid);
                        string cname = TryGetString(cr, "displayNameZh") ?? TryGetString(cr, "name") ?? def?.NameZh ?? cid;
                        int pm = TryGetInt(cr, "proofMultiplier") ?? def?.ProofMultiplier ?? 1;
                        int cm = TryGetInt(cr, "coinMultiplier") ?? def?.CoinMultiplier ?? 1;
                        comboRules.Add(new ActiveFemmeRule(cid, cname, pm, cm, TryGetString(cr, "rawDescZh")));
                    }
                }
            }

            return new TableState(
                RoundIndex: round,
                TurnIndex: turn,
                CupOrderEpoch: epoch,
                Phase: phase,
                CurrentActor: currentActor,
                Player: player,
                Femme: femme,
                ActiveRule: activeRule,
                RemainingPool: pool,
                Cups: cups,
                LethalCondition: lethal,
                RackPreview: rack,
                SkullsRemainingPlayer: skullsP,
                SkullsRemainingFemme: skullsF,
                TricksUsedThisTurn: tricksUsed,
                ComboRules: comboRules.Count > 0 ? comboRules : null,
                FamRuleGauge: famGauge,
                FamRuleGaugeMax: famGaugeMax,
                OverkillMargin: overkillMargin,
                TrickTaxCoinCost: trickTaxCost,
                RequiredAlcoholAddition: reqAlcAdd,
                PlayerWonCoinFlip: wonFlip,
                ForcedDrinksRemaining: forcedDrinks,
                PendingGlassSlot: pendingSlot,
                PendingOpponentForcedDrinks: TryGetInt(el, "pendingOpponentForcedDrinks") ?? 0,
                LockedTrickRuleId: lockedTrick,
                PlayerActedThisTray: playerActedThisTray,
                FemmeActedThisTray: femmeActedThisTray,
                RequirePlayerAlcoholAtLeastFemme: reqPlayerGeFemme,
                RequiredAlcoholMultiplier: reqAlcMult,
                SoulRequiredAlcoholOffset: soulReqOffset,
                ReservedTrickTaxCoins: reservedTaxCoins,
                IsReverseGlassSelect: isReverseGlass,
                CoolOffAlcoholOverride: coolOffOverride,
                PukeyKissUsedThisRound: TryGetBool(el, "pukeyKissUsedThisRound") ?? false,
                RuleSuggestion: ruleSuggestion,
                Exploration: exploration
            );
        }

        private static SeatState ParseSeatState(JsonElement root, string prop, Seat seat)
        {
            if (!root.TryGetProperty(prop, out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return new SeatState(seat, Drunk: 0, Cap: 10);
            }
            int drunk = TryGetInt(el, "drunk") ?? 0;
            AlcoholCapacity? capacity = null;
            if (el.TryGetProperty("capacity", out var details) && details.ValueKind == JsonValueKind.Object &&
                TryGetInt(details, "levelBase") is int levelBase)
            {
                capacity = new AlcoholCapacity(levelBase, TryGetInt(details, "persistentDelta") ?? 0,
                    TryGetInt(details, "persistentSoul") ?? 0, TryGetInt(details, "roundSoul") ?? 0,
                    TryGetInt(details, "matchPenalty") ?? 0, TryGetInt(details, "ceiling") ?? int.MaxValue);
            }
            int cap = TryGetInt(el, "cap") ?? capacity?.Effective ?? 10;
            int coins = TryGetInt(el, "coins") ?? -1;
            var tricks = new List<TrickCardInstance>();

            string trickProp = el.TryGetProperty("handTricks", out _) ? "handTricks" : "tricks";
            if (el.TryGetProperty(trickProp, out JsonElement tArr) && tArr.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (JsonElement t in tArr.EnumerateArray())
                {
                    idx++;
                    if (t.ValueKind == JsonValueKind.String)
                    {
                        string rid = t.GetString() ?? "unknown";
                        TrickDefinition? shDef = GameCatalog.FindTrick(rid);
                        int shMin = shDef != null ? shDef.RankRequiredAlcohol[0] : 0;
                        tricks.Add(new TrickCardInstance(
                            $"t{idx}",
                            shDef?.RuleId ?? rid,
                            shDef?.NameZh ?? rid,
                            Level: 1,
                            MinDrunkReq: shMin,
                            CoinCost: 0,
                            UsesLeft: 1,
                            RawDescZh: null,
                            UsesOffsetFromCap: shDef?.UsesOffsetFromCap ?? false));
                        continue;
                    }
                    if (t.ValueKind != JsonValueKind.Object) continue;
                    string instId = TryGetString(t, "instanceId") ?? $"t{idx}";
                    string ruleId = TryGetString(t, "ruleId") ?? "unknown";
                    TrickDefinition? catDef = GameCatalog.FindTrick(ruleId);
                    int level = TryGetInt(t, "level") ?? 1;
                    string name = TryGetString(t, "displayNameZh") ?? TryGetString(t, "name") ?? catDef?.NameZh ?? ruleId;
                    int? explicitMinDrunk = TryGetInt(t, "minDrunkReq");
                    bool? explicitUsesOffset = TryGetBool(t, "usesOffsetFromCap");
                    int minDrunk = explicitMinDrunk
                        ?? (catDef != null ? catDef.RankRequiredAlcohol[Math.Clamp(level - 1, 0, catDef.RankRequiredAlcohol.Length - 1)] : 0);
                    bool usesOffset = explicitUsesOffset
                        ?? (explicitMinDrunk.HasValue ? explicitMinDrunk.Value < 0 : (catDef?.UsesOffsetFromCap ?? false));
                    int coinCost = TryGetInt(t, "coinCost") ?? 0;
                    int usesLeft = TryGetInt(t, "usesLeft") ?? 1;
                    bool isSealed = TryGetBool(t, "isSealed") ?? false;
                    bool isFaceDown = TryGetBool(t, "isFaceDown") ?? false;
                    int unlockedLevel = TryGetInt(t, "unlockedLevel") ?? 0;
                    bool isPassive = TryGetBool(t, "isPassive") ?? (catDef?.IsPassiveStatus ?? false);
                    bool requiresUnopened = TryGetBool(t, "requiresUnopenedGlass") ?? (catDef?.RequiresUnopenedGlass ?? false);
                    int remainTurns = TryGetInt(t, "autoRemoveRemainTurn") ?? 0;
                    string? rawDesc = TryGetString(t, "rawDescZh") ?? TryGetString(t, "rawDesc");
                    tricks.Add(new TrickCardInstance(instId, ruleId, name, level, minDrunk, coinCost, usesLeft, rawDesc, usesOffset, isSealed, isFaceDown, unlockedLevel, isPassive, requiresUnopened, remainTurns));
                }
            }
            int deltaMod = TryGetInt(el, "drinkDeltaModifier") ?? 0;
            bool redirect = TryGetBool(el, "redirectGainToOpponentThisTurn") ?? false;
            bool halve = TryGetBool(el, "halvePositiveGainThisTurn") ?? false;
            int drunkCnt = TryGetInt(el, "glassesDrunkThisMatch") ?? 0;
            int liverRed = TryGetInt(el, "demonsLiverReduction") ?? 0;
            int badBuzzAdd = TryGetInt(el, "badBuzzAddition") ?? 0;
            return new SeatState(seat, drunk, cap, coins, tricks, null, deltaMod, redirect, halve, drunkCnt, liverRed, badBuzzAdd, capacity);
        }

        private static ActiveFemmeRule ParseActiveRule(JsonElement root)
        {
            if (!root.TryGetProperty("activeRule", out JsonElement el) || el.ValueKind == JsonValueKind.Null)
            {
                return ActiveFemmeRule.None;
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                string rid = el.GetString() ?? "none";
                FemmeRuleDefinition? cat = GameCatalog.FindFemmeRule(rid);
                if (cat != null)
                {
                    return new ActiveFemmeRule(cat.RuleId, cat.NameZh, cat.ProofMultiplier, cat.CoinMultiplier);
                }
                return new ActiveFemmeRule(rid, rid, 1, 1);
            }
            if (el.ValueKind != JsonValueKind.Object) return ActiveFemmeRule.None;

            string id = TryGetString(el, "ruleId") ?? "none";
            FemmeRuleDefinition? found = GameCatalog.FindFemmeRule(id);
            string name = TryGetString(el, "displayNameZh") ?? TryGetString(el, "name") ?? found?.NameZh ?? id;
            int pMult = TryGetInt(el, "proofMultiplier") ?? found?.ProofMultiplier ?? 1;
            int cMult = TryGetInt(el, "coinMultiplier") ?? found?.CoinMultiplier ?? 1;
            return new ActiveFemmeRule(id, name, pMult, cMult, TryGetString(el, "rawDescZh"));
        }

        private static List<BottleSpec> ParsePool(JsonElement root)
        {
            var pool = new List<BottleSpec>();
            if (!root.TryGetProperty("remainingPool", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return pool;
            }
            foreach (JsonElement b in arr.EnumerateArray())
            {
                if (b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out int proof))
                {
                    pool.Add(new BottleSpec($"std_{proof}", $"{proof}度酒", proof));
                }
                else if (b.ValueKind == JsonValueKind.Object)
                {
                    int bp = TryGetInt(b, "baseProof") ?? 1;
                    string bid = TryGetString(b, "bottleId") ?? $"std_{bp}";
                    string label = TryGetString(b, "labelZh") ?? $"{bp}度酒";
                    bool special = TryGetBool(b, "isSpecial") ?? false;
                    pool.Add(new BottleSpec(bid, label, bp, special, DrinkId: TryGetInt(b, "drinkId")));
                }
            }
            return pool;
        }

        private static List<CupSlot> ParseCups(JsonElement root, int defaultCount)
        {
            var cups = new List<CupSlot>();
            if (!root.TryGetProperty("cups", out JsonElement el))
            {
                return Enumerable.Range(0, defaultCount).Select(i => new CupSlot(i, Consumed: false)).ToList();
            }
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int count))
            {
                return Enumerable.Range(0, Math.Max(0, count)).Select(i => new CupSlot(i, Consumed: false)).ToList();
            }
            if (el.ValueKind != JsonValueKind.Array) return cups;

            int autoIdx = 0;
            foreach (JsonElement c in el.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) continue;
                int slot = TryGetInt(c, "slotIndex") ?? TryGetInt(c, "slot") ?? autoIdx;
                autoIdx++;
                bool consumed = TryGetBool(c, "consumed") ?? false;
                int? pubKnown = TryGetInt(c, "publicKnownBaseProof");
                int offset = TryGetInt(c, "cupProofOffset") ?? 0;
                int cupMult = TryGetInt(c, "cupProofMultiplier") ?? 1;
                int? drinkId = TryGetInt(c, "drinkId");

                var priv = new List<CupKnowledge>();
                if (c.TryGetProperty("privateKnowledge", out JsonElement pkArr) && pkArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement pk in pkArr.EnumerateArray())
                    {
                        if (pk.ValueKind != JsonValueKind.Object) continue;
                        Seat obs = ParseSeat(TryGetString(pk, "observer"), Seat.Player);
                        int obsProof = TryGetInt(pk, "observedBaseProof") ?? 0;
                        int obsEpoch = TryGetInt(pk, "observedAtEpoch") ?? 1;
                        priv.Add(new CupKnowledge(obs, obsProof, obsEpoch));
                    }
                }
                cups.Add(new CupSlot(slot, consumed, pubKnown, offset, priv, cupMult, drinkId));
            }
            return cups;
        }

        private static BottleRackPreview? ParseRackPreview(JsonElement root)
        {
            if (!root.TryGetProperty("rackPreview", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var bottles = new List<BottleSpec>();
            if (el.TryGetProperty("bottles", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement b in arr.EnumerateArray())
                {
                    if (b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out int proof))
                    {
                        bottles.Add(new BottleSpec($"std_{proof}", $"{proof}度酒", proof));
                    }
                    else if (b.ValueKind == JsonValueKind.Object)
                    {
                        int bp = TryGetInt(b, "baseProof") ?? 1;
                        bottles.Add(new BottleSpec(TryGetString(b, "bottleId") ?? $"std_{bp}", TryGetString(b, "labelZh") ?? $"{bp}度酒",
                            bp, TryGetBool(b, "isSpecial") ?? false, DrinkId: TryGetInt(b, "drinkId")));
                    }
                }
            }
            return new BottleRackPreview(
                Bottles: bottles,
                RerollCoinCost: TryGetInt(el, "rerollCoinCost") ?? 0,
                ProjectedCoinReward: TryGetInt(el, "projectedCoinReward") ?? 0,
                CanReroll: TryGetBool(el, "canReroll") ?? false,
                FreeRerollsRemaining: TryGetInt(el, "freeRerollsRemaining") ?? 0,
                RerollsUsedThisTurn: TryGetInt(el, "rerollsUsedThisTurn") ?? 0
            );
        }

        private static FemmeRuleSuggestionPreview? ParseRuleSuggestion(JsonElement root)
        {
            if (!root.TryGetProperty("ruleSuggestion", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            string rid = TryGetString(el, "ruleId") ?? "none";
            FemmeRuleDefinition? def = GameCatalog.FindFemmeRule(rid);
            string name = TryGetString(el, "displayNameZh") ?? TryGetString(el, "name") ?? def?.NameZh ?? rid;
            int pm = TryGetInt(el, "proofMultiplier") ?? def?.ProofMultiplier ?? 1;
            int cm = TryGetInt(el, "coinMultiplier") ?? def?.CoinMultiplier ?? 1;
            var primary = new ActiveFemmeRule(rid, name, pm, cm, TryGetString(el, "rawDescZh") ?? TryGetString(el, "rawDesc"));
            var combo = new List<ActiveFemmeRule>();
            if (el.TryGetProperty("comboRules", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement cr in arr.EnumerateArray())
                {
                    if (cr.ValueKind == JsonValueKind.String && cr.GetString() is string crId)
                    {
                        FemmeRuleDefinition? cdef = GameCatalog.FindFemmeRule(crId);
                        combo.Add(cdef != null
                            ? new ActiveFemmeRule(cdef.RuleId, cdef.NameZh, cdef.ProofMultiplier, cdef.CoinMultiplier)
                            : new ActiveFemmeRule(crId, crId, 1, 1));
                    }
                    else if (cr.ValueKind == JsonValueKind.Object)
                    {
                        string cid = TryGetString(cr, "ruleId") ?? "none";
                        FemmeRuleDefinition? cdef = GameCatalog.FindFemmeRule(cid);
                        string cname = TryGetString(cr, "displayNameZh") ?? TryGetString(cr, "name") ?? cdef?.NameZh ?? cid;
                        combo.Add(new ActiveFemmeRule(
                            cid,
                            cname,
                            TryGetInt(cr, "proofMultiplier") ?? cdef?.ProofMultiplier ?? 1,
                            TryGetInt(cr, "coinMultiplier") ?? cdef?.CoinMultiplier ?? 1,
                            TryGetString(cr, "rawDescZh") ?? TryGetString(cr, "rawDesc")));
                    }
                }
            }
            return new FemmeRuleSuggestionPreview(
                PrimaryRule: primary,
                ComboRules: combo.Count > 0 ? combo : null,
                ChangeCoinCost: TryGetInt(el, "changeCoinCost") ?? -1,
                CanChange: TryGetBool(el, "canChange") ?? false,
                ChangesUsedThisTurn: TryGetInt(el, "changesUsedThisTurn") ?? 0
            );
        }

        private static BarExplorationSnapshot? ParseExploration(JsonElement root)
        {
            if (!root.TryGetProperty("exploration", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var keys = new List<string>();
            if (el.TryGetProperty("ownedKeyItems", out JsonElement kArr) && kArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement k in kArr.EnumerateArray())
                {
                    if (k.ValueKind == JsonValueKind.String && k.GetString() is string ks) keys.Add(ks);
                }
            }
            SoulChoicePreview? activeSoul = null;
            if (el.TryGetProperty("activeSoulChoice", out JsonElement sc) && sc.ValueKind == JsonValueKind.Object)
            {
                string key = TryGetString(sc, "soulKey") ?? TryGetString(sc, "soulId") ?? "unknown";
                SoulDefinition? cat = GameCatalog.FindSoul(key);
                int spotId = TryGetInt(sc, "spotId") ?? 0;
                activeSoul = new SoulChoicePreview(
                    SoulKey: cat?.Key ?? key,
                    NameZh: TryGetString(sc, "nameZh") ?? TryGetString(sc, "name") ?? cat?.NameZh ?? key,
                    Category: TryGetString(sc, "category") ?? cat?.Category.ToString().ToLowerInvariant() ?? "common",
                    EffectiveCoinCost: TryGetInt(sc, "effectiveCoinCost") ?? TryGetInt(sc, "coinCost") ?? cat?.BaseCoinCost ?? 50,
                    EffectDescZh: TryGetString(sc, "effectDescZh") ?? TryGetString(sc, "effect") ?? cat?.EffectDescZh ?? key,
                    CanAcquire: TryGetBool(sc, "canAcquire") ?? true,
                    IsCursed: TryGetBool(sc, "isCursed") ?? cat?.IsCursed ?? false,
                    IsKeySoul: TryGetBool(sc, "isKeySoul") ?? cat?.IsKeySoul ?? false,
                    IsSingleRound: TryGetBool(sc, "isSingleRound") ?? cat?.IsSingleRound ?? false,
                    AlreadyOwned: TryGetBool(sc, "alreadyOwned") ?? false,
                    SpotId: spotId,
                    SpotLabelZh: TryGetString(sc, "spotLabelZh") ?? (spotId > 0 ? GameCatalog.FormatInteractSpotNameZh(spotId) : null)
                );
            }
            return new BarExplorationSnapshot(
                IsWinSearch: TryGetBool(el, "isWinSearch") ?? true,
                RemainingSearchCount: TryGetInt(el, "remainingSearchCount") ?? 1,
                MaxSearchCount: TryGetInt(el, "maxSearchCount") ?? 3,
                GameLevel: TryGetInt(el, "gameLevel") ?? 1,
                OwnedKeyItems: keys,
                OwnedUniqueSoulCount: TryGetInt(el, "ownedUniqueSoulCount") ?? 0,
                PendingNextRoundSoulCount: TryGetInt(el, "pendingNextRoundSoulCount") ?? 0,
                ActiveSoulChoice: activeSoul,
                RadarEnabled: TryGetBool(el, "radarEnabled") ?? false,
                RadarTargets: null,
                OwnedCursedSoulCount: TryGetInt(el, "ownedCursedSoulCount") ?? 0,
                BarDrinkUsed: TryGetBool(el, "barDrinkUsed") ?? false,
                FamInRoom: TryGetBool(el, "famInRoom") ?? false,
                OneNightCount: TryGetInt(el, "oneNightCount") ?? 0,
                LustSoulUnlocked: TryGetBool(el, "lustSoulUnlocked") ?? false,
                SeenPaintingCount: TryGetInt(el, "seenPaintingCount") ?? 0,
                SeenFamRoomPainting: TryGetBool(el, "seenFamRoomPainting") ?? false,
                SeenToiletPainting: TryGetBool(el, "seenToiletPainting") ?? false,
                SeenBarPainting: TryGetBool(el, "seenBarPainting") ?? false,
                PandoraEndingAchieved: TryGetBool(el, "pandoraEndingAchieved") ?? false,
                OneNightEndingAchieved: TryGetBool(el, "oneNightEndingAchieved") ?? false,
                TripDeathEndingAchieved: TryGetBool(el, "tripDeathEndingAchieved") ?? false,
                TripDeathArmed: TryGetBool(el, "tripDeathArmed") ?? false,
                IsChallengeMode: TryGetBool(el, "isChallengeMode") ?? false,
                ActiveUnfoundRabbitCount: TryGetInt(el, "activeUnfoundRabbitCount") ?? 0
            );
        }

        private static RuleConfig ParseRuleConfig(JsonElement root)
        {
            if (!root.TryGetProperty("rules", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return RuleConfig.Default;
            }
            return new RuleConfig(
                AllowNegativeCupDelta: TryGetBool(el, "allowNegativeCupDelta") ?? true,
                AllowSelfTargetChoice: TryGetBool(el, "allowSelfTargetChoice") ?? false,
                MaxTricksPerTurn: TryGetInt(el, "maxTricksPerTurn") ?? RuleConfig.Default.MaxTricksPerTurn,
                CoinAimSuccess: Math.Clamp(TryGetDouble(el, "coinAimSuccess") ?? 0.5, 0.5, 1),
                DiscardUnpickedCupsAfterBothAct: TryGetBool(el, "discardUnpickedCupsAfterBothAct") ?? true
            );
        }

        private static SolveBudget ParseBudget(JsonElement root)
        {
            if (!root.TryGetProperty("budget", out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                return SolveBudget.Default;
            }
            OpponentModel opp = (TryGetString(el, "opponent") ?? "optimal").Trim().ToLowerInvariant() switch
            {
                "heuristic" => OpponentModel.Heuristic,
                "canonical_scripted" or "canonicalscripted" => OpponentModel.CanonicalScripted,
                "uniform_random" or "uniformrandom" => OpponentModel.UniformRandom,
                _ => OpponentModel.Optimal
            };
            TacticalObjective objective = TacticalObjectiveExtensions.ParseOrDefault(
                TryGetString(el, "objective") ?? TryGetString(root, "objective"));
            return new SolveBudget(
                MaxNodes: TryGetInt(el, "maxNodes") ?? SolveBudget.Default.MaxNodes,
                MaxDepth: TryGetInt(el, "maxDepth") ?? SolveBudget.Default.MaxDepth,
                MaxTimeMs: TryGetInt(el, "maxTimeMs") ?? SolveBudget.Default.MaxTimeMs,
                TopK: TryGetInt(el, "topK") ?? SolveBudget.Default.TopK,
                Opponent: opp,
                RiskAppetite: TryGetDouble(el, "riskAppetite") ?? 0.0,
                Objective: objective
            );
        }

        private static EndingProgressState ParseEndingProgress(JsonElement root)
        {
            JsonElement el = root.TryGetProperty("progress", out JsonElement p) && p.ValueKind == JsonValueKind.Object ? p : root;
            var achieved = new List<int>();
            if (el.TryGetProperty("achievedEndingIds", out JsonElement aArr) && aArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in aArr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int num)) achieved.Add(num);
                }
            }
            var keys = new List<string>();
            if (el.TryGetProperty("ownedKeyItems", out JsonElement kArr) && kArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in kArr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is string s) keys.Add(s);
                }
            }
            return new EndingProgressState(
                GameLevel: TryGetInt(el, "gameLevel") ?? 1,
                Round: TryGetInt(el, "round") ?? 1,
                RemainLp: TryGetInt(el, "remainLp") ?? -1,
                PlayerCoins: TryGetInt(el, "playerCoins") ?? 0,
                IsChallengeMode: TryGetBool(el, "isChallengeMode") ?? false,
                IsWinSearch: TryGetBool(el, "isWinSearch") ?? true,
                AchievedEndingIds: achieved,
                OwnedKeyItems: keys,
                OwnedCursedSoulCount: TryGetInt(el, "ownedCursedSoulCount") ?? 0,
                OwnsLustSoul1: TryGetBool(el, "ownsLustSoul1") ?? false,
                LustSoulUnlocked: TryGetBool(el, "lustSoulUnlocked") ?? false,
                FamInRoom: TryGetBool(el, "famInRoom") ?? false,
                OneNightCount: TryGetInt(el, "oneNightCount") ?? 0,
                SeenFamRoomPainting: TryGetBool(el, "seenFamRoomPainting") ?? false,
                SeenToiletPainting: TryGetBool(el, "seenToiletPainting") ?? false,
                SeenBarPainting: TryGetBool(el, "seenBarPainting") ?? false,
                TripDeathArmed: TryGetBool(el, "tripDeathArmed") ?? false,
                HasPukeyKissInHand: TryGetBool(el, "hasPukeyKissInHand") ?? false,
                HasCoolOffInHand: TryGetBool(el, "hasCoolOffInHand") ?? false,
                PukeyKissUsedThisRound: TryGetBool(el, "pukeyKissUsedThisRound") ?? false,
                PukeyKissPending: TryGetBool(el, "pukeyKissPending") ?? false
            );
        }

        private static Seat ParseSeat(string? raw, Seat fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            return raw.Trim().Equals("femme", StringComparison.OrdinalIgnoreCase) ? Seat.Femme : Seat.Player;
        }

        private static TurnPhase ParsePhase(string? raw)
        {
            return (raw ?? "trick_and_drink").Trim().ToLowerInvariant() switch
            {
                "bottle_rack_setup" or "bottleracksetup" => TurnPhase.BottleRackSetup,
                "femme_rule_reveal" or "femmerulereveal" => TurnPhase.FemmeRuleReveal,
                "round_settling" or "roundsettling" => TurnPhase.RoundSettling,
                "bar_exploration" or "barexploration" => TurnPhase.BarExploration,
                "unknown" => TurnPhase.Unknown,
                _ => TurnPhase.TrickAndDrink
            };
        }

        private static LethalCondition ParseLethal(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return LethalCondition.GreaterOrEqualCap;
            string norm = raw.Trim().ToLowerInvariant();
            return norm is "strictly_greater_than_cap" or "strictlygreaterthancap" or ">"
                ? LethalCondition.StrictlyGreaterThanCap
                : LethalCondition.GreaterOrEqualCap;
        }

        private static object ToWireReport(SolveReport r)
        {
            return new
            {
                actingSeat = r.ActingSeat.ToProtocolId(),
                baselineWinProb = r.BaselineWinProb,
                rankedCandidates = r.RankedCandidates.Select((c, i) => ToWireCandidate(c, i + 1)).ToArray(),
                allLegalActions = r.AllLegalActions.Select(a => new { actionId = a.ActionId, labelZh = a.LabelZh }).ToArray(),
                cupPosteriors = r.CupPosteriors.Select(cp => ToWireCup(cp, r.ActingSeat)).ToArray(),
                nodesVisited = r.NodesVisited,
                elapsedMs = r.ElapsedMs,
                truncated = r.Truncated,
                usedMonteCarloFallback = r.UsedMonteCarloFallback,
                assumptions = r.Assumptions
            };
        }

        private static object ToWireCandidate(ActionEvaluation c, int rank)
        {
            string riskTag = c.RiskTag switch
            {
                RiskTag.Safe => "safe",
                RiskTag.InfoGain => "info_gain",
                RiskTag.Gamble => "gamble",
                RiskTag.LethalRisk => "lethal_risk",
                _ => "balanced"
            };
            return new
            {
                rank,
                actionId = c.Action.ActionId,
                coinWantFront = c.Action.Coin?.WantFront,
                coinAimSuccess = c.Action.Coin?.AimSuccess,
                labelZh = c.Action.LabelZh,
                winProb = c.WinProb,
                immediateBustProb = c.ImmediateBustProb,
                expectedSelfDrunkDelta = c.ExpectedSelfDrunkDelta,
                expectedOppDrunkDelta = c.ExpectedOppDrunkDelta,
                spendsOnly = c.SpendsOnly,
                riskTag,
                reasonZh = c.ShortReasonZh
            };
        }

        private static object ToWireCup(CupPosterior cp, Seat observer)
        {
            double playerBust = observer == Seat.Player ? cp.BustProbIfSelfDrinks : cp.BustProbIfOppDrinks;
            double femmeBust = observer == Seat.Femme ? cp.BustProbIfSelfDrinks : cp.BustProbIfOppDrinks;
            return new
            {
                slot = cp.SlotIndex,
                consumed = cp.Consumed,
                knownBaseProof = cp.KnownBaseProof,
                knownEffectiveProof = cp.KnownEffectiveProof,
                knowledgeSource = cp.KnowledgeSource.ToProtocolId(),
                expectedProof = cp.ExpectedEffectiveProof,
                playerBustProb = playerBust,
                femmeBustProb = femmeBust,
                proofDistribution = cp.ProofDistribution
            };
        }

        private static JsonElement GetRequiredObject(JsonElement root, string prop)
        {
            if (!root.TryGetProperty(prop, out JsonElement el) || el.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException($"Missing required object property '{prop}'");
            }
            return el;
        }

        private static string? TryGetString(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out JsonElement val)) return null;
            return val.ValueKind == JsonValueKind.String ? val.GetString() : null;
        }

        private static int? TryGetInt(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out JsonElement val)) return null;
            return val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int n) ? n : null;
        }

        private static double? TryGetDouble(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out JsonElement val)) return null;
            return val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out double d) ? d : null;
        }

        private static bool? TryGetBool(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out JsonElement val)) return null;
            return val.ValueKind == JsonValueKind.True ? true : val.ValueKind == JsonValueKind.False ? false : null;
        }

        private static void WriteJson(object payload, bool pretty)
        {
            Console.Out.WriteLine(JsonSerializer.Serialize(payload, pretty ? PrettyJsonOpts : JsonOpts));
        }
    }
}

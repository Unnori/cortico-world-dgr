using System;
using System.Collections.Generic;
using System.Linq;

namespace Dgr.Solver.Planning
{
    /// <summary>
    /// Parameterized tactical optimization target consumed by ExpectiminimaxSolver.
    /// Defaults to WinNormal (100% identical to Phase 1 behavior).
    /// </summary>
    public enum TacticalObjective : byte
    {
        WinNormal = 0,
        WinOverkill = 1,
        WinWithPukeyKiss = 2,
        LoseHeavyBust = 3,
        SelfDestructCoolOff = 4
    }

    public static class TacticalObjectiveExtensions
    {
        public static string ToProtocolId(this TacticalObjective objective) => objective switch
        {
            TacticalObjective.WinOverkill => "win_overkill",
            TacticalObjective.WinWithPukeyKiss => "win_with_pukey_kiss",
            TacticalObjective.LoseHeavyBust => "lose_heavy_bust",
            TacticalObjective.SelfDestructCoolOff => "self_destruct_cool_off",
            _ => "win_normal"
        };

        public static string ToLabelZh(this TacticalObjective objective) => objective switch
        {
            TacticalObjective.WinOverkill => "超量溢杀求胜",
            TacticalObjective.WinWithPukeyKiss => "呕吐之吻取碎片",
            TacticalObjective.LoseHeavyBust => "控大爆输局",
            TacticalObjective.SelfDestructCoolOff => "冷静降上限自爆",
            _ => "常规求胜"
        };

        public static TacticalObjective ParseOrDefault(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return TacticalObjective.WinNormal;
            return raw.Trim().ToLowerInvariant() switch
            {
                "win_overkill" or "winoverkill" => TacticalObjective.WinOverkill,
                "win_with_pukey_kiss" or "winwithpukeykiss" => TacticalObjective.WinWithPukeyKiss,
                "lose_heavy_bust" or "loseheavybust" => TacticalObjective.LoseHeavyBust,
                "self_destruct_cool_off" or "selfdestructcooloff" => TacticalObjective.SelfDestructCoolOff,
                _ => TacticalObjective.WinNormal
            };
        }
    }

    public enum CursedSoulDirective : byte
    {
        Default = 0,
        CollectAllThree = 1,
        AvoidThird = 2
    }

    public sealed record EndingDefinition(
        int NumericId,
        string EndingKey,
        string NameZh,
        string NameEn,
        string Category
    );

    public sealed record EndingProgressState(
        int GameLevel = 1,
        int Round = 1,
        int RemainLp = -1,
        int PlayerCoins = 0,
        bool IsChallengeMode = false,
        bool IsWinSearch = true,
        IReadOnlyList<int>? AchievedEndingIds = null,
        IReadOnlyList<string>? OwnedKeyItems = null,
        int OwnedCursedSoulCount = 0,
        bool OwnsLustSoul1 = false,
        bool LustSoulUnlocked = false,
        bool FamInRoom = false,
        int OneNightCount = 0,
        bool SeenFamRoomPainting = false,
        bool SeenToiletPainting = false,
        bool SeenBarPainting = false,
        bool TripDeathArmed = false,
        bool HasPukeyKissInHand = false,
        bool HasCoolOffInHand = false,
        bool PukeyKissUsedThisRound = false,
        bool PukeyKissPending = false
    )
    {
        public IReadOnlyList<int> SafeAchievedEndingIds => AchievedEndingIds ?? Array.Empty<int>();
        public IReadOnlyList<string> SafeOwnedKeyItems => OwnedKeyItems ?? Array.Empty<string>();

        public bool HasKey(string token) =>
            SafeOwnedKeyItems.Any(k => k.Contains(token, StringComparison.OrdinalIgnoreCase));

        public bool HasSilverKey => HasKey("SILVER");
        public bool HasGoldKey => HasKey("GOLD");
        public bool HasGoddessFragment => HasKey("FRAGMENT");
        public bool IsEndingAchieved(int numericId) => SafeAchievedEndingIds.Contains(numericId);
    }

    public sealed record EndingRoutePlan(
        string RequestedTarget,
        string ResolvedEndingKey,
        string ResolvedEndingNameZh,
        bool AlreadyAchieved,
        bool RouteBlocked,
        TacticalObjective Objective,
        string ObjectiveProtocolId,
        string StageSummaryZh,
        string NextActionZh,
        string? PreferredDialogueChoiceZh = null,
        int? PrioritySpotId = null,
        string? PrioritySoulKey = null,
        CursedSoulDirective CursedDirective = CursedSoulDirective.Default,
        bool PreferPukeyKissCombo = false,
        bool PreferCoolOffFarming = false,
        bool AllowChallengeSkip = false,
        IReadOnlyList<string>? GuardrailsZh = null
    )
    {
        public bool IsActive => !string.Equals(ResolvedEndingKey, "none", StringComparison.OrdinalIgnoreCase);
        public IReadOnlyList<string> SafeGuardrailsZh => GuardrailsZh ?? Array.Empty<string>();
        public IReadOnlyList<string>? FinalBattleStepsZh { get; init; }
    }

    /// <summary>
    /// Upper-layer deterministic 11-ending state machine verified against v1.0.0 decompiled ChobiScripts
    /// and UBCS_SaveGame / UBCS_SearchModeSubsystem / UBCS_SoulSubsystem flags (docs/DGR_INTERNALS.md).
    /// </summary>
    public static class EndingRoutePlanner
    {
        public const string TargetNone = "none";
        public const string TargetAutoNextUnowned = "auto_next_unowned";

        public static readonly IReadOnlyList<EndingDefinition> Endings = new EndingDefinition[]
        {
            new(1,  "END_000", "永劫沉沦", "PERDITION",                "bad"),
            new(2,  "END_010", "为你沉醉", "LUSSURIA",                 "bad"),
            new(3,  "END_020", "重见繁星", "RIVEDER LE STELLE",        "normal"),
            new(4,  "END_030", "极寒冰狱", "COCYTUS",                  "bad"),
            new(5,  "END_040", "甜心已死", "DARLING DIED",             "bad"),
            new(6,  "END_050", "自我亵渎", "SELF-POLLUTION",           "bad"),
            new(7,  "END_060", "潘多拉魔盒", "PANDORA'S BOX",          "bad"),
            new(8,  "END_070", "心生地狱", "BEHOLD, HELL IS WITHIN YOU", "bad"),
            new(9,  "END_080", "女神重临", "GODDESS REGAINED",         "true"),
            new(10, "END_090", "失乐园",   "PARADISE LOST",            "happy"),
            new(11, "END_100", "为地狱干杯", "A TOAST TO HELL",        "happy")
        };

        /// <summary>
        /// Default lowest-cost topological cruise order for auto_next_unowned:
        /// fast single-match bad endings -> standard 2-key branches -> backroom/triptych -> true/happy -> 99-round challenge.
        /// </summary>
        public static readonly IReadOnlyList<string> AutoCruiseOrder = new[]
        {
            "END_050", "END_040", "END_000",
            "END_020", "END_070", "END_030",
            "END_060", "END_010",
            "END_080", "END_090", "END_100"
        };

        private static readonly Dictionary<string, EndingDefinition> ByKey =
            Endings.ToDictionary(e => e.EndingKey, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<int, EndingDefinition> ById =
            Endings.ToDictionary(e => e.NumericId);

        public static EndingDefinition? FindEnding(string? keyOrAlias)
        {
            if (string.IsNullOrWhiteSpace(keyOrAlias)) return null;
            string s = keyOrAlias.Trim();
            if (ByKey.TryGetValue(s, out EndingDefinition? exact)) return exact;
            if (int.TryParse(s, out int id) && ById.TryGetValue(id, out EndingDefinition? byNum)) return byNum;

            // Match Chinese or English name convenience aliases
            foreach (EndingDefinition def in Endings)
            {
                if (string.Equals(def.NameZh, s, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(def.NameEn, s, StringComparison.OrdinalIgnoreCase))
                {
                    return def;
                }
            }
            return null;
        }

        public static string NormalizeTargetEnding(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return TargetNone;
            string trimmed = raw.Trim();
            if (trimmed.Equals(TargetNone, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                return TargetNone;
            }
            if (trimmed.Equals(TargetAutoNextUnowned, StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("next", StringComparison.OrdinalIgnoreCase))
            {
                return TargetAutoNextUnowned;
            }
            EndingDefinition? def = FindEnding(trimmed);
            return def != null ? def.EndingKey : TargetNone;
        }

        public static EndingRoutePlan ComputePlan(string? requestedTarget, EndingProgressState progress)
        {
            string norm = NormalizeTargetEnding(requestedTarget);
            if (norm == TargetNone)
            {
                return new EndingRoutePlan(
                    RequestedTarget: TargetNone,
                    ResolvedEndingKey: TargetNone,
                    ResolvedEndingNameZh: "未指定目标结局",
                    AlreadyAchieved: false,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "自由对局",
                    NextActionZh: "按常规最高胜率与稳健收益推进"
                );
            }

            string resolvedKey = norm == TargetAutoNextUnowned
                ? ResolveNextAutoEndingKey(progress)
                : norm;

            if (resolvedKey == TargetNone)
            {
                return new EndingRoutePlan(
                    RequestedTarget: norm,
                    ResolvedEndingKey: TargetNone,
                    ResolvedEndingNameZh: "全11结局已达成",
                    AlreadyAchieved: true,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "11/11 全结局已解锁",
                    NextActionZh: "全部11个官方结局均已达成，已切回自由常规最高胜率模式"
                );
            }

            EndingDefinition def = ByKey[resolvedKey];
            bool achieved = progress.IsEndingAchieved(def.NumericId);

            return resolvedKey switch
            {
                "END_000" => PlanEnd000Perdition(norm, def, achieved, progress),
                "END_010" => PlanEnd010Lussuria(norm, def, achieved, progress),
                "END_020" => PlanEnd020RivederLeStelle(norm, def, achieved, progress),
                "END_030" => PlanEnd030Cocytus(norm, def, achieved, progress),
                "END_040" => PlanEnd040DarlingDied(norm, def, achieved, progress),
                "END_050" => PlanEnd050SelfPollution(norm, def, achieved, progress),
                "END_060" => PlanEnd060PandorasBox(norm, def, achieved, progress),
                "END_070" => PlanEnd070HellWithinYou(norm, def, achieved, progress),
                "END_080" => PlanEnd080Or090TrueChain(norm, def, achieved, progress, isTrueEnd080: true),
                "END_090" => PlanEnd080Or090TrueChain(norm, def, achieved, progress, isTrueEnd080: false),
                "END_100" => PlanEnd100ToastToHell(norm, def, achieved, progress),
                _ => ComputePlan(TargetNone, progress)
            };
        }

        private static string ResolveNextAutoEndingKey(EndingProgressState progress)
        {
            // Opportunistic lock-in: never waste an active challenge run or an already-assembled 3-key true-ending run
            if (progress.IsChallengeMode && !progress.IsEndingAchieved(11))
            {
                return "END_100";
            }
            if (!progress.IsChallengeMode && progress.HasSilverKey && progress.HasGoldKey && progress.HasGoddessFragment)
            {
                if (!progress.IsEndingAchieved(9)) return "END_080";
                if (!progress.IsEndingAchieved(10)) return "END_090";
            }

            foreach (string key in AutoCruiseOrder)
            {
                EndingDefinition def = ByKey[key];
                if (!progress.IsEndingAchieved(def.NumericId))
                {
                    return key;
                }
            }
            return TargetNone;
        }

        private static EndingRoutePlan PlanEnd000Perdition(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            string lpText = p.RemainLp >= 0 ? $"当前余{p.RemainLp}点LP" : "推进至LP归零";
            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.LoseHeavyBust,
                ObjectiveProtocolId: TacticalObjective.LoseHeavyBust.ToProtocolId(),
                StageSummaryZh: $"送死耗尽LP（{lpText}）",
                NextActionZh: "主动喝高烈度杯爆杯落败，直到 RemainLife(LP) 归零触发「永劫沉沦」",
                GuardrailsZh: new[] { "不买保命/降醉灵魂，不主动使用冷静醒酒" }
            );
        }

        private static EndingRoutePlan PlanEnd010Lussuria(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发里屋过夜结局，请切回常规模式");
            }

            int nextNight = p.OneNightCount + 1;
            var guards = new List<string>();
            if (p.SeenFamRoomPainting && p.SeenToiletPainting && !p.SeenBarPainting)
            {
                guards.Add("禁止点酒吧挂画(Spot 31)，避免被潘多拉魔盒即死打断");
            }

            if (p.FamInRoom)
            {
                string stepDesc = nextNight >= 3
                    ? $"最终阶段：已过夜{p.OneNightCount}次，本次进里屋即触发第3次过夜结局「为你沉醉」"
                    : $"累计过夜推进中（当前{p.OneNightCount}/3，本次为第{nextNight}次）";
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinOverkill,
                    ObjectiveProtocolId: TacticalObjective.WinOverkill.ToProtocolId(),
                    StageSummaryZh: stepDesc,
                    NextActionZh: $"走后屋门(Spot 2)进员工里屋过夜（第{nextNight}/3次）",
                    PreferredDialogueChoiceZh: "进员工里屋过夜",
                    PrioritySpotId: 2,
                    GuardrailsZh: guards
                );
            }

            if (p.GameLevel >= 3)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinOverkill,
                    ObjectiveProtocolId: TacticalObjective.WinOverkill.ToProtocolId(),
                    StageSummaryZh: $"Lv.{p.GameLevel} 刷超量溢杀开里屋门（已过夜{p.OneNightCount}/3）",
                    NextActionZh: "本局以超量溢杀(Overkill)击败梵，逼其退回员工里屋解锁后屋门(Spot 2)",
                    GuardrailsZh: guards
                );
            }

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"Lv.{p.GameLevel}/3 推进阶段（已过夜{p.OneNightCount}/3）",
                NextActionZh: "先常规求胜升至 Lv.3，再控超量溢杀解锁后屋门过夜",
                GuardrailsZh: guards
            );
        }

        private static EndingRoutePlan PlanEnd020RivederLeStelle(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发双钥匙逃离结局，请切回常规模式");
            }

            var guards = new List<string> { "红线：严禁集齐第3个受诅咒之魂(否则会被劫持进极寒冰狱 END_030)" };
            if (p.OneNightCount >= 2) guards.Add("红线：禁止触发第3次里屋过夜");
            if (p.SeenFamRoomPainting && p.SeenToiletPainting && !p.SeenBarPainting) guards.Add("红线：禁止点酒吧第3幅挂画");

            if (p.OwnedCursedSoulCount >= 3)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: true,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "路线已锁死（已集齐3/3受诅咒之魂）",
                    NextActionZh: "本周目已集齐3个受诅咒之魂，双钥匙开门会被强制劫持为「极寒冰狱(END_030)」；建议先顺手收 END_030 或重开周目冲 END_020",
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    GuardrailsZh: guards
                );
            }

            if (p.HasSilverKey && p.HasGoldKey)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: $"双钥匙齐备且诅咒魂仅{p.OwnedCursedSoulCount}/3，可直通逃离",
                    NextActionZh: "回吧台对话选择「想开门」，切勿选「想封闭地狱」，直接达成「重见繁星」",
                    PreferredDialogueChoiceZh: "想开门",
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    GuardrailsZh: guards
                );
            }

            string missing = BuildMissingKeysText(p.HasSilverKey, p.HasGoldKey, includeFragment: false);
            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"收集双钥匙中（缺：{missing}；诅咒魂{p.OwnedCursedSoulCount}/3安全）",
                NextActionZh: $"常规求胜并在酒吧拿齐{missing}（前2个受诅咒魂可白嫖，第3个严禁拿）",
                CursedDirective: CursedSoulDirective.AvoidThird,
                GuardrailsZh: guards
            );
        }

        private static EndingRoutePlan PlanEnd030Cocytus(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发极寒冰狱结局，请切回常规模式");
            }

            var guards = new List<string> { "目标翻转：必须搜齐全部3个受诅咒之魂，切勿在未满3个前提前选「想开门」" };
            if (p.OneNightCount >= 2) guards.Add("红线：禁止触发第3次里屋过夜");
            if (p.SeenFamRoomPainting && p.SeenToiletPainting && !p.SeenBarPainting) guards.Add("红线：禁止点酒吧第3幅挂画");

            if (p.HasSilverKey && p.HasGoldKey && p.OwnedCursedSoulCount >= 3)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "双钥匙 + 3/3受诅咒之魂齐备，直通冰狱",
                    NextActionZh: "回吧台对话选择「想开门」，触发 3 诅咒魂劫持进入「极寒冰狱」",
                    PreferredDialogueChoiceZh: "想开门",
                    CursedDirective: CursedSoulDirective.CollectAllThree,
                    GuardrailsZh: guards
                );
            }

            string missingKeys = BuildMissingKeysText(p.HasSilverKey, p.HasGoldKey, includeFragment: false);
            string needPart = p.OwnedCursedSoulCount < 3
                ? $"还差{3 - p.OwnedCursedSoulCount}个受诅咒之魂" + (string.IsNullOrEmpty(missingKeys) ? "" : $"与{missingKeys}")
                : $"受诅咒之魂已满3/3，还缺{missingKeys}";

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"集魂与双钥匙中（诅咒魂{p.OwnedCursedSoulCount}/3）",
                NextActionZh: $"常规推进并优先收齐受诅咒之魂（{needPart}），齐备后再于吧台选「想开门」",
                CursedDirective: CursedSoulDirective.CollectAllThree,
                GuardrailsZh: guards
            );
        }

        private static EndingRoutePlan PlanEnd040DarlingDied(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发厕所摔死结局，请切回常规模式");
            }

            if (!p.IsWinSearch && p.TripDeathArmed)
            {
                int pct = achieved ? 5 : 50;
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.LoseHeavyBust,
                    ObjectiveProtocolId: TacticalObjective.LoseHeavyBust.ToProtocolId(),
                    StageSummaryZh: $"厕所摔死检定就绪（触发率{pct}%）",
                    NextActionZh: $"直接走厕所回酒吧门/楼梯(Spot 15)触发{pct}%踩空摔死检定；未触发则下一局继续大爆输局",
                    PrioritySpotId: 15
                );
            }

            if (p.RemainLp == 1)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "⚠️LP仅剩1点，直接输局会进永劫沉沦(END_000)而非厕所",
                    NextActionZh: "LP 仅剩 1 点无法进败局厕所，建议先重开新周目(满LP)再控大爆输局刷「甜心已死」",
                    GuardrailsZh: new[] { "LP==1 时输局会直接进 END_000 而非厕所" }
                );
            }

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.LoseHeavyBust,
                ObjectiveProtocolId: TacticalObjective.LoseHeavyBust.ToProtocolId(),
                StageSummaryZh: "局内控大爆输局以武装厕所摔死标记(+0x66B)",
                NextActionZh: "在 LP≥2 条件下主动喝高烈度杯大幅爆杯输局，进入厕所后直接走 Spot 15 楼梯回酒吧检定",
                PrioritySpotId: 15
            );
        }

        private static EndingRoutePlan PlanEnd050SelfPollution(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            string handNote = p.HasCoolOffInHand
                ? "手牌已有「冷静」，优先凑够门槛反复打出把酒量上限压到≤0"
                : "保命拖回合、尽量选低危酒池抽「冷静」卡，到手后连续使用把冷静上限压到≤0";

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.SelfDestructCoolOff,
                ObjectiveProtocolId: TacticalObjective.SelfDestructCoolOff.ToProtocolId(),
                StageSummaryZh: "专刷「冷静」降酒量上限至 ≤0",
                NextActionZh: handNote,
                PreferCoolOffFarming: true,
                GuardrailsZh: new[] { "避免过早灌爆梵结束对局，也避免自身普通醉酒爆杯" }
            );
        }

        private static EndingRoutePlan PlanEnd060PandorasBox(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发三联画结局，请切回常规模式");
            }
            if (achieved)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: true,
                    RouteBlocked: true,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "「潘多拉魔盒」已达成（存档已记录结局7，三联画即死不再重复触发）",
                    NextActionZh: "该结局已永久解锁，建议切换至其他未解锁目标结局"
                );
            }

            // Strict order: Step 1 Spot 32 (FamRoomPainting) -> Step 2 Spot 19 (ToiletPainting) -> Step 3 Spot 31 (BarPainting)
            if (!p.SeenFamRoomPainting)
            {
                if (p.FamInRoom)
                {
                    return new EndingRoutePlan(
                        RequestedTarget: req,
                        ResolvedEndingKey: def.EndingKey,
                        ResolvedEndingNameZh: def.NameZh,
                        AlreadyAchieved: false,
                        RouteBlocked: false,
                        Objective: TacticalObjective.WinOverkill,
                        ObjectiveProtocolId: TacticalObjective.WinOverkill.ToProtocolId(),
                        StageSummaryZh: "三联画 0/3：里屋门已开，先看第1幅画",
                        NextActionZh: "进员工里屋(Spot 2)并点击「里屋挂画」(Spot 32)完成第1幅",
                        PrioritySpotId: 32,
                        GuardrailsZh: p.OneNightCount >= 2 ? new[] { "已过夜2次，看完画即可退出，防第3次过夜打断" } : null
                    );
                }

                bool atLv3 = p.GameLevel >= 3;
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: false,
                    RouteBlocked: false,
                    Objective: atLv3 ? TacticalObjective.WinOverkill : TacticalObjective.WinNormal,
                    ObjectiveProtocolId: (atLv3 ? TacticalObjective.WinOverkill : TacticalObjective.WinNormal).ToProtocolId(),
                    StageSummaryZh: $"三联画 0/3：需先开门进员工里屋看第1幅画(当前Lv.{p.GameLevel})",
                    NextActionZh: atLv3
                        ? "Lv.3 控超量溢杀逼梵退回里屋，进屋看「里屋挂画」(Spot 32)"
                        : "先常规推进升至 Lv.3，再打超量溢杀进员工里屋看第1幅画(Spot 32)",
                    PrioritySpotId: 32
                );
            }

            if (!p.SeenToiletPainting)
            {
                if (!p.IsWinSearch)
                {
                    return new EndingRoutePlan(
                        RequestedTarget: req,
                        ResolvedEndingKey: def.EndingKey,
                        ResolvedEndingNameZh: def.NameZh,
                        AlreadyAchieved: false,
                        RouteBlocked: false,
                        Objective: TacticalObjective.LoseHeavyBust,
                        ObjectiveProtocolId: TacticalObjective.LoseHeavyBust.ToProtocolId(),
                        StageSummaryZh: "三联画 1/3：已在厕所，立即看第2幅画",
                        NextActionZh: "点击「厕所挂画」(Spot 19)完成第2幅，随后回酒吧看第3幅",
                        PrioritySpotId: 19
                    );
                }

                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: false,
                    RouteBlocked: false,
                    Objective: p.RemainLp == 1 ? TacticalObjective.WinNormal : TacticalObjective.LoseHeavyBust,
                    ObjectiveProtocolId: (p.RemainLp == 1 ? TacticalObjective.WinNormal : TacticalObjective.LoseHeavyBust).ToProtocolId(),
                    StageSummaryZh: "三联画 1/3（已看里屋画）：需输局进厕所看第2幅画",
                    NextActionZh: p.RemainLp == 1
                        ? "⚠️LP仅剩1点输局会进永劫沉沦，请先保持LP≥2再主动爆杯输局进厕所看「厕所挂画」(Spot 19)"
                        : "本局主动爆杯输局进入败局厕所，查看「厕所挂画」(Spot 19)",
                    PrioritySpotId: 19
                );
            }

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: false,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: "三联画 2/3（已看里屋+厕所画）：即死临门一脚",
                NextActionZh: "在酒吧主厅直接点击「酒吧挂画」(Spot 31)立刻触发「潘多拉魔盒」",
                PrioritySpotId: 31
            );
        }

        private static EndingRoutePlan PlanEnd070HellWithinYou(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发心生地狱结局，请切回常规模式");
            }

            var guards = new List<string>();
            if (p.OneNightCount >= 2) guards.Add("红线：禁止触发第3次里屋过夜");
            if (p.SeenFamRoomPainting && p.SeenToiletPainting && !p.SeenBarPainting) guards.Add("红线：禁止点酒吧第3幅挂画");

            if (p.HasSilverKey && p.HasGoldKey)
            {
                string choice = p.HasGoddessFragment ? "想封闭地狱 → 畏惧现实的痛苦" : "想封闭地狱";
                string next = p.HasGoddessFragment
                    ? "已持女神碎片：去吧台选「想封闭地狱」，下一段选「畏惧现实的痛苦」即可达成「心生地狱」"
                    : "已持双钥匙且无女神碎片：去吧台选「想封闭地狱」直通「心生地狱」";
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "双钥匙齐备，直通心生地狱分支",
                    NextActionZh: next,
                    PreferredDialogueChoiceZh: choice,
                    GuardrailsZh: guards
                );
            }

            string missing = BuildMissingKeysText(p.HasSilverKey, p.HasGoldKey, includeFragment: false);
            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"收集双钥匙中（缺：{missing}，无需刷碎片）",
                NextActionZh: $"常规求胜拿齐{missing}，随后去吧台选「想封闭地狱」达成「心生地狱」",
                PreferredDialogueChoiceZh: "想封闭地狱",
                GuardrailsZh: guards
            );
        }

        private static EndingRoutePlan PlanEnd080Or090TrueChain(
            string req,
            EndingDefinition def,
            bool achieved,
            EndingProgressState p,
            bool isTrueEnd080)
        {
            if (p.IsChallengeMode)
            {
                return BlockedChallengePlan(req, def, achieved, "地狱挑战模式不触发主线真/好结局，请切回常规模式");
            }

            string finalChoice = isTrueEnd080 ? "封闭地狱" : "继续干杯";
            var guards = new List<string>
            {
                "红线：严禁集齐第3个受诅咒之魂(防止意外走开门进冰狱)"
            };
            if (p.OneNightCount >= 2) guards.Add("红线：已过夜2次，严禁再次进里屋触发第3次过夜 BAD END");
            if (p.SeenFamRoomPainting && p.SeenToiletPainting && !p.SeenBarPainting) guards.Add("红线：严禁点酒吧第3幅挂画(潘多拉即死)");

            // Stage 5: All 3 keys owned -> Lv.4 final fight & final choice
            if (p.HasSilverKey && p.HasGoldKey && p.HasGoddessFragment)
            {
                bool atLv4 = p.GameLevel >= 4;
                string[] steps = atLv4 ? [finalChoice] : ["想封闭地狱", "吞下现实的痛苦", finalChoice];
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: atLv4 ? $"终战阶段(Lv.4)：赢下后选「{finalChoice}」" : "三钥齐备：准备开启 Lv.4 终战",
                    NextActionZh: atLv4
                        ? $"全力赢下 Lv.4 终战，终局对话选择「{finalChoice}」达成「{def.NameZh}」"
                        : $"去吧台选「想封闭地狱」→「吞下现实的痛苦」进 Lv.4 终战，通关后选「{finalChoice}」",
                    PreferredDialogueChoiceZh: string.Join(" → ", steps),
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    GuardrailsZh: guards
                ) { FinalBattleStepsZh = steps };
            }

            // Stage 1: Lust Soul not permanently unlocked yet -> need 1st night in FamRoom via Lv.3 Overkill
            if (!p.LustSoulUnlocked && !p.HasGoddessFragment)
            {
                if (p.FamInRoom)
                {
                    return new EndingRoutePlan(
                        RequestedTarget: req,
                        ResolvedEndingKey: def.EndingKey,
                        ResolvedEndingNameZh: def.NameZh,
                        AlreadyAchieved: achieved,
                        RouteBlocked: false,
                        Objective: TacticalObjective.WinOverkill,
                        ObjectiveProtocolId: TacticalObjective.WinOverkill.ToProtocolId(),
                        StageSummaryZh: "前置1/4：里屋门已解锁，首次过夜解锁「色欲之魂」",
                        NextActionZh: "立即走后屋门(Spot 2)进员工里屋首次过夜，永久解锁「色欲之魂」",
                        PreferredDialogueChoiceZh: "进员工里屋过夜",
                        PrioritySpotId: 2,
                        CursedDirective: CursedSoulDirective.AvoidThird,
                        GuardrailsZh: guards
                    );
                }

                bool atLv3 = p.GameLevel >= 3;
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: atLv3 ? TacticalObjective.WinOverkill : TacticalObjective.WinNormal,
                    ObjectiveProtocolId: (atLv3 ? TacticalObjective.WinOverkill : TacticalObjective.WinNormal).ToProtocolId(),
                    StageSummaryZh: $"前置1/4：尚未解锁「色欲之魂」(当前Lv.{p.GameLevel})",
                    NextActionZh: atLv3
                        ? "Lv.3 控超量溢杀逼梵退回里屋，进后屋门(Spot 2)首次过夜解锁「色欲之魂」"
                        : "常规求胜升至 Lv.3，再打超量溢杀进员工里屋首次过夜以解锁「色欲之魂」",
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    GuardrailsZh: guards
                );
            }

            // Stage 2: Lust Soul permanently unlocked, but haven't bought Lust Soul I in this run yet
            if (!p.OwnsLustSoul1 && !p.HasGoddessFragment)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "前置2/4：酒吧探索优先购买「色欲之魂Ⅰ」",
                    NextActionZh: "探索置顶购买「色欲之魂Ⅰ」(50币，解锁阿斯莫德杏仁酒与呕吐之吻)，同时收集白银/黄金之钥",
                    PrioritySoulKey: "unique_lust01",
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    GuardrailsZh: guards
                );
            }

            // Stage 3: Owns Lust Soul I, still need KEY_GODDESS_FRAGMENT via Asmoretto + Pukey Kiss!
            if (!p.HasGoddessFragment)
            {
                bool used = p.PukeyKissUsedThisRound;
                bool seeking = !used && !p.PukeyKissPending && !p.HasPukeyKissInHand;
                var objective = used ? TacticalObjective.WinNormal : TacticalObjective.WinWithPukeyKiss;
                string hint = used ? "本轮已记录「呕吐之吻」，全力求胜，胜后确认女神碎片是否入手"
                    : p.PukeyKissPending ? "「呕吐之吻」转嫁待结算，按实际饮用者选杯，等本轮技能记录确认"
                    : seeking ? "优先找「阿斯莫德杏仁酒(+1°)」取得「呕吐之吻」，保留到可发动时"
                    : "保留「呕吐之吻」，安全接近当前发动门槛，满足使用条件后优先发动";
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: objective,
                    ObjectiveProtocolId: objective.ToProtocolId(),
                    StageSummaryZh: used ? "前置3/4：本轮已用呕吐之吻，待获胜取得女神碎片" : "前置3/4：本轮使用呕吐之吻后获胜，取得女神碎片",
                    NextActionZh: hint,
                    PrioritySoulKey: seeking ? "common_lust05" : null,
                    CursedDirective: CursedSoulDirective.AvoidThird,
                    PreferPukeyKissCombo: !used,
                    GuardrailsZh: guards
                );
            }

            // Stage 4: Already has Fragment, missing Silver or Gold key
            string missingKeys = BuildMissingKeysText(p.HasSilverKey, p.HasGoldKey, includeFragment: false);
            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"前置4/4：已持女神碎片，补齐剩余钥匙（缺：{missingKeys}）",
                NextActionZh: $"常规求胜拿齐{missingKeys}，三钥齐备后去吧台选「想封闭地狱」→「吞下现实的痛苦」",
                CursedDirective: CursedSoulDirective.AvoidThird,
                GuardrailsZh: guards
            );
        }

        private static EndingRoutePlan PlanEnd100ToastToHell(string req, EndingDefinition def, bool achieved, EndingProgressState p)
        {
            if (!p.IsChallengeMode)
            {
                return new EndingRoutePlan(
                    RequestedTarget: req,
                    ResolvedEndingKey: def.EndingKey,
                    ResolvedEndingNameZh: def.NameZh,
                    AlreadyAchieved: achieved,
                    RouteBlocked: false,
                    Objective: TacticalObjective.WinNormal,
                    ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                    StageSummaryZh: "尚未进入地狱挑战模式(Lv.5)",
                    NextActionZh: "请先在标题/模式选择进入「地狱挑战模式」(99轮)，再按稳健最高胜率直冲第99轮",
                    AllowChallengeSkip: true
                );
            }

            string skipHint = p.PlayerCoins >= 800
                ? "，当前硬币充裕可在吧台花800币跳+10轮加速"
                : (p.PlayerCoins >= 400 ? "，当前硬币充裕可在吧台花400币跳+5轮加速" : "，优先攒币与永久强化魂稳健推进");

            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: false,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: $"地狱挑战模式冲关中（第 {Math.Max(1, p.Round)}/99 轮）",
                NextActionZh: $"以最高胜率稳健推关至第99轮通关达成「为地狱干杯」{skipHint}",
                AllowChallengeSkip: true
            );
        }

        private static EndingRoutePlan BlockedChallengePlan(string req, EndingDefinition def, bool achieved, string reasonZh)
        {
            return new EndingRoutePlan(
                RequestedTarget: req,
                ResolvedEndingKey: def.EndingKey,
                ResolvedEndingNameZh: def.NameZh,
                AlreadyAchieved: achieved,
                RouteBlocked: true,
                Objective: TacticalObjective.WinNormal,
                ObjectiveProtocolId: TacticalObjective.WinNormal.ToProtocolId(),
                StageSummaryZh: "当前处于挑战模式，与该主线结局不兼容",
                NextActionZh: reasonZh
            );
        }

        private static string BuildMissingKeysText(bool hasSilver, bool hasGold, bool includeFragment, bool hasFragment = false)
        {
            var missing = new List<string>(3);
            if (!hasSilver) missing.Add("白银之钥");
            if (!hasGold) missing.Add("黄金之钥");
            if (includeFragment && !hasFragment) missing.Add("女神碎片");
            return string.Join("+", missing);
        }
    }
}

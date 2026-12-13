using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Model;

namespace Dgr.Solver.Catalog
{
    public sealed record DrinkDefinition(
        int DrinkId,
        string AssetId,
        string Slug,
        string NameZh,
        string NameEn,
        int BaseAlcohol,
        int RewardCoins,
        bool IsSpecial,
        string? GrantsTrickRuleId = null,
        bool DynamicMatchesHalfFemmeDrunk = false,
        bool IgnoresPerGlassAlcoholEffects = false
    )
    {
        public BottleSpec ToBottleSpec(int currentFemmeDrunk = 0)
        {
            int abv = DynamicMatchesHalfFemmeDrunk
                ? Math.Max(1, currentFemmeDrunk / 2)
                : BaseAlcohol;
            return new BottleSpec(
                BottleId: Slug,
                LabelZh: NameZh,
                BaseProof: abv,
                IsSpecial: IsSpecial,
                Tags: GrantsTrickRuleId != null ? new[] { $"grants:{GrantsTrickRuleId}" } : Array.Empty<string>(),
                DrinkId: DrinkId,
                RewardCoins: RewardCoins
            );
        }
    }

    public sealed record TrickDefinition(
        int SkillItemId,
        string AssetId,
        string RuleId,
        string NameZh,
        string NameEn,
        int[] RankRequiredAlcohol,
        bool UsesOffsetFromCap,
        bool ImmediatelyEntersGlassSelect,
        bool IsPassiveStatus = false,
        bool RequiresUnopenedGlass = false,
        int PassiveFixedLevel = 0,
        int PassiveDrinkDelta = 0
    )
    {
        /// <summary>
        /// Exact C++ port of BCS_GetRankRequiredAlcoholTable (0x144DCCF20) +
        /// BCS_GetEffectiveTrickRequiredAlcohol (0x144DCBB70).
        /// </summary>
        public int[] ComputeRankThresholdTable(int seatCap)
        {
            var table = new int[4];
            if (RankRequiredAlcohol.Length == 0) return table;

            int runningMax = 0;
            for (int r = 0; r < 4; r++)
            {
                int idx = Math.Min(r, RankRequiredAlcohol.Length - 1);
                int raw = RankRequiredAlcohol[idx];
                int val = UsesOffsetFromCap
                    ? (seatCap > 0 ? Math.Max(0, seatCap + raw) : 0)
                    : Math.Max(0, raw);
                if (val > runningMax) runningMax = val;
                table[r] = runningMax;
            }
            return table;
        }

        public static int ApplyThresholdModifiers(int baseReq, float reqMult = 1.0f, int reqAddition = 0, int soulOffset = 0)
        {
            float safeMult = float.IsFinite(reqMult) && reqMult >= 0f ? reqMult : 1.0f;
            int scaled = (int)Math.Round(baseReq * safeMult, MidpointRounding.AwayFromZero);
            int total = reqAddition + scaled;
            if (soulOffset != 0)
            {
                total = Math.Max(0, total + soulOffset);
            }
            return Math.Max(0, total);
        }

        public int GetRequiredAlcohol(int level, int seatCap, int addition = 0, float reqMult = 1.0f, int soulOffset = 0)
        {
            int[] table = ComputeRankThresholdTable(seatCap);
            int idx = Math.Clamp(level - 1, 0, 3);
            return ApplyThresholdModifiers(table[idx], reqMult, addition, soulOffset);
        }

        /// <summary>
        /// Exact C++ port of BCS_GetEffectiveTrickRank (0x144DCB900):
        /// steps down from unlockedRankZeroBased (0..3) until playerAlcohol >= effectiveReq[r].
        /// Returns 1..4 (Lv.1..Lv.MAX).
        /// </summary>
        public int ResolveEffectiveLevel(
            int unlockedRankZeroBased,
            int playerAlcohol,
            int seatCap,
            float reqMult = 1.0f,
            int reqAddition = 0,
            int soulOffset = 0)
        {
            if (IsPassiveStatus)
            {
                return Math.Clamp(PassiveFixedLevel > 0 ? PassiveFixedLevel : unlockedRankZeroBased + 1, 1, 4);
            }
            int[] table = ComputeRankThresholdTable(seatCap);
            int rank = Math.Clamp(unlockedRankZeroBased, 0, 3);
            while (rank > 0)
            {
                int effReq = ApplyThresholdModifiers(table[rank], reqMult, reqAddition, soulOffset);
                if (playerAlcohol >= effReq)
                {
                    break;
                }
                rank--;
            }
            return rank + 1;
        }
    }

    public enum SoulCategory : byte
    {
        Common = 0,
        Unique = 1,
        Special = 2
    }

    public sealed record SoulDefinition(
        string Key,
        string AssetId,
        string NameZh,
        string NameEn,
        SoulCategory Category,
        int BaseCoinCost,
        string EffectDescZh,
        int StrategicValue,
        bool IsCursed = false,
        bool IsKeySoul = false,
        bool IsSingleRound = false,
        string? RelatedTrickRuleId = null
    );

    public sealed record FemmeRuleDefinition(
        int FamSkillId,
        string AssetId,
        string RuleId,
        string NameZh,
        string NameEn,
        string Category,
        int ProofMultiplier = 1,
        int CoinMultiplier = 1,
        int RequiredAlcoholAddition = 0,
        bool InvertsFemmeAlcohol = false,
        bool RequiresOverkillToFinishFemme = false,
        bool AppliesFemmesBlessingPenalty = false
    );

    /// <summary>
    /// 2026-12-08 v1.0.0 Ghidra 12.1.4 C-pseudocode & unpacked DataAsset verified catalog:
    /// 12 drinks, 10 active tricks (Lv.1~Lv.MAX) + 8 passive status card variants (Demon's Liver 101..104, Bad Buzz 201..204),
    /// and 18 official Femme rules. Strictly aligned with docs/DGR_INTERNALS.md.
    /// </summary>
    public static class GameCatalog
    {
        public static readonly IReadOnlyList<DrinkDefinition> Drinks = new DrinkDefinition[]
        {
            new(10,  "DA_Drink_0010", "hellmouth",      "地狱味美思",     "Hellmouth",      +1, 1, false),
            new(20,  "DA_Drink_0020", "hellquila",      "地狱龙舌兰",     "Hellquila",      +5, 1, false),
            new(30,  "DA_Drink_0030", "water",          "水",             "Water",          -3, 1, false, IgnoresPerGlassAlcoholEffects: true),
            new(40,  "DA_Drink_0040", "hellspirytus",   "地狱生命之水",   "Hellspirytus",   +9, 2, false),
            new(50,  "DA_Drink_0050", "lucifabsinthe",  "路西法苦艾酒",   "Lucifabsinthe",  +1, 2, true, "heaven_or_hell"),
            new(60,  "DA_Drink_0060", "belphemead",     "贝尔芬格蜂蜜酒", "Belphemead",     +1, 2, true, "bell_of_confusion"),
            new(70,  "DA_Drink_0070", "asmoretto",      "阿斯莫德杏仁酒", "Asmoretto",      +1, 3, true, "pukey_kiss"),
            new(80,  "DA_Drink_0080", "satavodka",      "撒旦伏特加",     "Satavodka",      +5, 1, true, "breakthrough"),
            new(90,  "DA_Drink_0090", "mammotreau",     "玛门君度",       "Mammotreau",     +5, 2, true, "demons_blessing"),
            new(100, "DA_Drink_0100", "leviavit",       "利维坦阿夸维特", "Leviavit",       +5, 3, true, "resetting_shot"),
            new(110, "DA_Drink_0110", "beelzebourbon",  "别西卜波本",     "Beelzebourbon",  +5, 3, true, "doping"),
            new(120, "DA_Drink_0120", "astaquila",      "阿斯塔龙舌兰",   "Astaquila",      +1, 3, true, null, DynamicMatchesHalfFemmeDrunk: true)
        };

        /// <summary>10 active tricks + 2 canonical passive families (12 logical trick types).</summary>
        public static readonly IReadOnlyList<TrickDefinition> Tricks = new TrickDefinition[]
        {
            new(1,   "DA_SkillItemV2_0001", "check",             "查验",       "Check",             new[] { 1, 13, 25, 37 }, false, false, RequiresUnopenedGlass: true),
            new(2,   "DA_SkillItemV2_0002", "double_fist",       "双杯双饮",   "Double-Fist",       new[] { 2, 14, 26, 38 }, false, true),
            new(3,   "DA_SkillItemV2_0003", "cool_off",          "冷静",       "Cool Off",          new[] { 2, 14, 26, 38 }, false, false),
            new(4,   "DA_SkillItemV2_0004", "demons_blessing",   "恶魔的祝福", "Demon's Blessing",  new[] { 10, 22, 34, 46 }, false, false),
            new(5,   "DA_SkillItemV2_0005", "bell_of_confusion", "错乱之钟",   "Bell of Confusion", new[] { 10, 22, 34, 46 }, false, true),
            new(6,   "DA_SkillItemV2_0006", "breakthrough",      "碎杯破局",   "Breakthrough",      new[] { 2, 14, 26, 38 }, false, true),
            new(7,   "DA_SkillItemV2_0007", "doping",            "兴奋剂",     "Doping",            new[] { 1, 13, 25, 37 }, false, false),
            new(8,   "DA_SkillItemV2_0008", "heaven_or_hell",    "天堂地狱",   "Heaven or Hell",    new[] { 2, 14, 26, 38 }, false, false),
            new(9,   "DA_SkillItemV2_0009", "pukey_kiss",        "呕吐之吻",   "Pukey Kiss",        new[] { -4, -3, -2, -1 }, true, true),
            new(10,  "DA_SkillItemV2_0010", "resetting_shot",    "重置一饮",   "Resetting Shot",    new[] { 2, 14, 26, 38 }, false, false),
            new(101, "DA_SkillItemV2_0101", "demons_liver",      "恶魔之肝",   "Demon's Liver",     new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 1, PassiveDrinkDelta: -1),
            new(201, "DA_SkillItemV2_0201", "bad_buzz",          "烂醉",       "Bad Buzz",          new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 1, PassiveDrinkDelta: +1)
        };

        /// <summary>
        /// Verified separate SkillItemIDs for Lv.2/3/MAX passive cards (DA_SkillItemV2_0102..0104 and 0202..0204).
        /// </summary>
        public static readonly IReadOnlyList<TrickDefinition> PassiveRankVariants = new TrickDefinition[]
        {
            new(102, "DA_SkillItemV2_0102", "demons_liver", "恶魔之肝", "Demon's Liver", new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 2, PassiveDrinkDelta: -2),
            new(103, "DA_SkillItemV2_0103", "demons_liver", "恶魔之肝", "Demon's Liver", new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 3, PassiveDrinkDelta: -3),
            new(104, "DA_SkillItemV2_0104", "demons_liver", "恶魔之肝", "Demon's Liver", new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 4, PassiveDrinkDelta: -4),
            new(202, "DA_SkillItemV2_0202", "bad_buzz",     "烂醉",     "Bad Buzz",      new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 2, PassiveDrinkDelta: +2),
            new(203, "DA_SkillItemV2_0203", "bad_buzz",     "烂醉",     "Bad Buzz",      new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 3, PassiveDrinkDelta: +3),
            new(204, "DA_SkillItemV2_0204", "bad_buzz",     "烂醉",     "Bad Buzz",      new[] { 0, 0, 0, 0 }, false, false, IsPassiveStatus: true, PassiveFixedLevel: 4, PassiveDrinkDelta: +4)
        };

        public static readonly IReadOnlyList<TrickDefinition> AllTrickAssets =
            Tricks.Concat(PassiveRankVariants).ToArray();

        public static readonly IReadOnlyList<FemmeRuleDefinition> FemmeRules = new FemmeRuleDefinition[]
        {
            new(1,  "DA_FamSkillItem_0001", "double",          "双倍",         "Double",           "Rule",   ProofMultiplier: 2, CoinMultiplier: 2),
            new(2,  "DA_FamSkillItem_0002", "triple",          "三倍",         "Triple",           "Rule",   ProofMultiplier: 3, CoinMultiplier: 3),
            new(3,  "DA_FamSkillItem_0003", "water_chaser",    "酒后水",       "Water Chaser",     "Bottle"),
            new(4,  "DA_FamSkillItem_0004", "hellspirytus",    "地狱生命之水", "Hellspirytus",     "Bottle"),
            new(5,  "DA_FamSkillItem_0005", "inferno_seven",   "炼狱七宗罪",   "Inferno Seven",    "Bottle"),
            new(6,  "DA_FamSkillItem_0006", "astaquila",       "阿斯塔龙舌兰", "Astaquila",        "Bottle"),
            new(7,  "DA_FamSkillItem_0007", "chaos_trick",     "混沌诡计",     "Chaos Trick",      "Card"),
            new(8,  "DA_FamSkillItem_0008", "sudden_death",    "殊死一搏",     "Sudden Death",     "Bottle"),
            new(9,  "DA_FamSkillItem_0009", "brain_fog",       "脑雾",         "Brain Fog",        "Card",   RequiredAlcoholAddition: 20),
            new(11, "DA_FamSkillItem_0011", "armageddon",      "末日决战",     "Armageddon",       "Bottle"),
            new(12, "DA_FamSkillItem_0012", "limit",           "限制",         "Limit",            "Card"),
            new(13, "DA_FamSkillItem_0013", "demons_decree",   "恶魔谕令",     "Demon's Decree",   "Rule",   InvertsFemmeAlcohol: true),
            new(14, "DA_FamSkillItem_0014", "last_call",       "终杯宣告",     "Last Call",        "Rule",   RequiresOverkillToFinishFemme: true),
            new(15, "DA_FamSkillItem_0015", "hangover",        "宿醉",         "Hangover",         "Card"),
            new(16, "DA_FamSkillItem_0016", "blind_shuffle",   "障眼洗牌",     "Blind Shuffle",    "Card"),
            new(17, "DA_FamSkillItem_0017", "femmes_blessing", "梵的祝福",     "Femme's Blessing", "Rule",   AppliesFemmesBlessingPenalty: true),
            new(18, "DA_FamSkillItem_0018", "prohibition",     "禁止",         "Prohibition",      "Card"),
            new(19, "DA_FamSkillItem_0019", "trick_tax",       "诡计税",       "Trick Tax",        "Card")
        };

        public static readonly IReadOnlyList<SoulDefinition> Souls = new SoulDefinition[]
        {
            // Special Key Souls (2, free 0 coins, permanent +1 HandLimit + ending key)
            new("special_silver01",   "DA_Soul_Special_Silver01",   "白银之魂",     "Silver Soul",        SoulCategory.Special, 0,  "永久手牌上限+1，并引出「白银之钥」",                   96, IsKeySoul: true),
            new("special_gold01",     "DA_Soul_Special_Gold01",     "黄金之魂",     "Golden Soul",        SoulCategory.Special, 0,  "永久手牌上限+1，并引出「黄金之钥」",                   96, IsKeySoul: true),

            // Unique — Lost Soul I~III (upgrades Check, Double-Fist, Cool Off permanently)
            new("unique_dareka01",    "DA_Soul_Unique_Dareka01",    "无名之魂Ⅰ",   "Lost Soul I",        SoulCategory.Unique,  50, "永久强化「查验/双杯双饮/冷静」解锁 Lv.2",              95, RelatedTrickRuleId: "check"),
            new("unique_dareka02",    "DA_Soul_Unique_Dareka02",    "无名之魂Ⅱ",   "Lost Soul II",       SoulCategory.Unique,  50, "永久强化「查验/双杯双饮/冷静」解锁 Lv.3",              92, RelatedTrickRuleId: "check"),
            new("unique_dareka03",    "DA_Soul_Unique_Dareka03",    "无名之魂Ⅲ",   "Lost Soul III",      SoulCategory.Unique,  50, "永久强化「查验/双杯双饮/冷静」解锁 Lv.MAX",            90, RelatedTrickRuleId: "check"),

            // Unique — Cursed Soul I~III (free 0 coins, huge permanent buffs, advances Cursed ending branch!)
            new("unique_ice01",       "DA_Soul_Unique_Ice01",       "受诅咒之魂Ⅰ", "Cursed Soul I",      SoulCategory.Unique,  0,  "永久上限+5且每回合免费更改+1（⚠️侵蚀灵魂/诅咒分支）",  86, IsCursed: true),
            new("unique_ice02",       "DA_Soul_Unique_Ice02",       "受诅咒之魂Ⅱ", "Cursed Soul II",     SoulCategory.Unique,  0,  "永久上限+8且每回合免费更改+1（⚠️侵蚀灵魂/诅咒分支）",  88, IsCursed: true),
            new("unique_ice03",       "DA_Soul_Unique_Ice03",       "受诅咒之魂Ⅲ", "Cursed Soul III",    SoulCategory.Unique,  0,  "永久上限+12且每回合免费更改+1（⚠️侵蚀灵魂/诅咒分支）", 90, IsCursed: true),

            // Unique — 7 Virtues (permanent +5 AlcoholMax each)
            new("unique_charity01",   "DA_Soul_Unique_Charity01",   "慈爱之魂",     "Benevolent Soul",    SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_hope01",      "DA_Soul_Unique_Hope01",      "希望之魂",     "Hopeful Soul",       SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_faith01",     "DA_Soul_Unique_Faith01",     "信仰之魂",     "Faithful Soul",      SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_prudence01",  "DA_Soul_Unique_Prudence01",  "深思之魂",     "Prudent Soul",       SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_justice01",   "DA_Soul_Unique_Justice01",   "正义之魂",     "Just Soul",          SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_courage01",   "DA_Soul_Unique_Courage01",   "勇气之魂",     "Courageous Soul",    SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),
            new("unique_order01",     "DA_Soul_Unique_Order01",     "秩序之魂",     "Disciplined Soul",   SoulCategory.Unique,  50, "永久醉酒度上限 +5",                                    82),

            // Unique — 7 Sins I~IV (28 permanent unlocks & rank-ups)
            new("unique_wrath01",     "DA_Soul_Unique_Wrath01",     "愤怒之魂Ⅰ",   "Wrathful Soul I",    SoulCategory.Unique,  50, "解锁撒旦伏特加(+5°)与酒诡「碎杯破局」",                90, RelatedTrickRuleId: "breakthrough"),
            new("unique_wrath02",     "DA_Soul_Unique_Wrath02",     "愤怒之魂Ⅱ",   "Wrathful Soul II",   SoulCategory.Unique,  50, "强化「碎杯破局」解锁 Lv.2(+50%得查验)",                78, RelatedTrickRuleId: "breakthrough"),
            new("unique_wrath03",     "DA_Soul_Unique_Wrath03",     "愤怒之魂Ⅲ",   "Wrathful Soul III",  SoulCategory.Unique,  50, "强化「碎杯破局」解锁 Lv.3(必得1查验)",                 80, RelatedTrickRuleId: "breakthrough"),
            new("unique_wrath04",     "DA_Soul_Unique_Wrath04",     "愤怒之魂Ⅳ",   "Wrathful Soul IV",   SoulCategory.Unique,  50, "强化「碎杯破局」解锁 Lv.MAX(必得2查验)",               82, RelatedTrickRuleId: "breakthrough"),

            new("unique_lust01",      "DA_Soul_Unique_Lust01",      "色欲之魂Ⅰ",   "Lustful Soul I",     SoulCategory.Unique,  50, "解锁阿斯莫德杏仁酒(+1°,3币)与酒诡「呕吐之吻」",        91, RelatedTrickRuleId: "pukey_kiss"),
            new("unique_lust02",      "DA_Soul_Unique_Lust02",      "色欲之魂Ⅱ",   "Lustful Soul II",    SoulCategory.Unique,  50, "强化「呕吐之吻」解锁 Lv.2(下抽留1查验)",               78, RelatedTrickRuleId: "pukey_kiss"),
            new("unique_lust03",      "DA_Soul_Unique_Lust03",      "色欲之魂Ⅲ",   "Lustful Soul III",   SoulCategory.Unique,  50, "强化「呕吐之吻」解锁 Lv.3(下抽留2查验)",               80, RelatedTrickRuleId: "pukey_kiss"),
            new("unique_lust04",      "DA_Soul_Unique_Lust04",      "色欲之魂Ⅳ",   "Lustful Soul IV",    SoulCategory.Unique,  50, "强化「呕吐之吻」解锁 Lv.MAX(下抽留3查验)",             82, RelatedTrickRuleId: "pukey_kiss"),

            new("unique_sloth01",     "DA_Soul_Unique_Sloth01",     "怠惰之魂Ⅰ",   "Slothful Soul I",    SoulCategory.Unique,  50, "解锁贝尔芬格蜂蜜酒(+1°,2币)与酒诡「错乱之钟」",        85, RelatedTrickRuleId: "bell_of_confusion"),
            new("unique_sloth02",     "DA_Soul_Unique_Sloth02",     "怠惰之魂Ⅱ",   "Slothful Soul II",   SoulCategory.Unique,  50, "强化「错乱之钟」解锁 Lv.2(失败率降至30%)",             76, RelatedTrickRuleId: "bell_of_confusion"),
            new("unique_sloth03",     "DA_Soul_Unique_Sloth03",     "怠惰之魂Ⅲ",   "Slothful Soul III",  SoulCategory.Unique,  50, "强化「错乱之钟」解锁 Lv.3(失败率降至10%)",             79, RelatedTrickRuleId: "bell_of_confusion"),
            new("unique_sloth04",     "DA_Soul_Unique_Sloth04",     "怠惰之魂Ⅳ",   "Slothful Soul IV",   SoulCategory.Unique,  50, "强化「错乱之钟」解锁 Lv.MAX(0%失败必让梵喝2杯)",       82, RelatedTrickRuleId: "bell_of_confusion"),

            new("unique_pride01",     "DA_Soul_Unique_Pride01",     "傲慢之魂Ⅰ",   "Prideful Soul I",    SoulCategory.Unique,  50, "解锁路西法苦艾酒(+1°,2币)与酒诡「天堂地狱」",          84, RelatedTrickRuleId: "heaven_or_hell"),
            new("unique_pride02",     "DA_Soul_Unique_Pride02",     "傲慢之魂Ⅱ",   "Prideful Soul II",   SoulCategory.Unique,  50, "强化「天堂地狱」解锁 Lv.2(转速50%易控面)",             75, RelatedTrickRuleId: "heaven_or_hell"),
            new("unique_pride03",     "DA_Soul_Unique_Pride03",     "傲慢之魂Ⅲ",   "Prideful Soul III",  SoulCategory.Unique,  50, "强化「天堂地狱」解锁 Lv.3(转速25%易控面)",             78, RelatedTrickRuleId: "heaven_or_hell"),
            new("unique_pride04",     "DA_Soul_Unique_Pride04",     "傲慢之魂Ⅳ",   "Prideful Soul IV",   SoulCategory.Unique,  50, "强化「天堂地狱」解锁 Lv.MAX(转速10%极易控面)",         80, RelatedTrickRuleId: "heaven_or_hell"),

            new("unique_greed01",     "DA_Soul_Unique_Greed01",     "贪婪之魂Ⅰ",   "Greedy Soul I",      SoulCategory.Unique,  50, "解锁玛门君度(+5°,2币)与酒诡「恶魔的祝福」",            82, RelatedTrickRuleId: "demons_blessing"),
            new("unique_greed02",     "DA_Soul_Unique_Greed02",     "贪婪之魂Ⅱ",   "Greedy Soul II",     SoulCategory.Unique,  50, "强化「恶魔的祝福」解锁 Lv.2(目标杯3倍)",               73, RelatedTrickRuleId: "demons_blessing"),
            new("unique_greed03",     "DA_Soul_Unique_Greed03",     "贪婪之魂Ⅲ",   "Greedy Soul III",    SoulCategory.Unique,  50, "强化「恶魔的祝福」解锁 Lv.3(目标杯4倍)",               75, RelatedTrickRuleId: "demons_blessing"),
            new("unique_greed04",     "DA_Soul_Unique_Greed04",     "贪婪之魂Ⅳ",   "Greedy Soul IV",     SoulCategory.Unique,  50, "强化「恶魔的祝福」解锁 Lv.MAX(目标杯5倍)",             78, RelatedTrickRuleId: "demons_blessing"),

            new("unique_gluttony01",  "DA_Soul_Unique_Gluttony01",  "暴食之魂Ⅰ",   "Gluttonous Soul I",  SoulCategory.Unique,  50, "解锁别西卜波本(+5°,3币)与酒诡「兴奋剂」",              80, RelatedTrickRuleId: "doping"),
            new("unique_gluttony02",  "DA_Soul_Unique_Gluttony02",  "暴食之魂Ⅱ",   "Gluttonous Soul II", SoulCategory.Unique,  50, "强化「兴奋剂」解锁 Lv.2(恶魔之肝-2)",                  72, RelatedTrickRuleId: "doping"),
            new("unique_gluttony03",  "DA_Soul_Unique_Gluttony03",  "暴食之魂Ⅲ",   "Gluttonous Soul III",SoulCategory.Unique,  50, "强化「兴奋剂」解锁 Lv.3(恶魔之肝-3)",                  74, RelatedTrickRuleId: "doping"),
            new("unique_gluttony04",  "DA_Soul_Unique_Gluttony04",  "暴食之魂Ⅳ",   "Gluttonous Soul IV", SoulCategory.Unique,  50, "强化「兴奋剂」解锁 Lv.MAX(恶魔之肝-4)",                76, RelatedTrickRuleId: "doping"),

            new("unique_envy01",      "DA_Soul_Unique_Envy01",      "嫉妒之魂Ⅰ",   "Envious Soul I",     SoulCategory.Unique,  50, "解锁利维坦阿夸维特(+5°,3币)与酒诡「重置一饮」",        72, RelatedTrickRuleId: "resetting_shot"),
            new("unique_envy02",      "DA_Soul_Unique_Envy02",      "嫉妒之魂Ⅱ",   "Envious Soul II",    SoulCategory.Unique,  50, "强化「重置一饮」解锁 Lv.2(+25%得查验)",                64, RelatedTrickRuleId: "resetting_shot"),
            new("unique_envy03",      "DA_Soul_Unique_Envy03",      "嫉妒之魂Ⅲ",   "Envious Soul III",   SoulCategory.Unique,  50, "强化「重置一饮」解锁 Lv.3(+50%得查验)",                66, RelatedTrickRuleId: "resetting_shot"),
            new("unique_envy04",      "DA_Soul_Unique_Envy04",      "嫉妒之魂Ⅳ",   "Envious Soul IV",    SoulCategory.Unique,  50, "强化「重置一饮」解锁 Lv.MAX(必得1查验)",               68, RelatedTrickRuleId: "resetting_shot"),

            // Common — 4 General Single-Round Souls (repeatable, next round only, 50 coins)
            new("common_blessed01",   "DA_Soul_Common_Blessed01",   "受祝福之魂",   "Blessed Soul",       SoulCategory.Common,  50, "仅限下一轮：初始手牌+1，酒诡醉酒度要求-3",             68, IsSingleRound: true),
            new("common_rejection01", "DA_Soul_Common_Rejection01", "拒绝之魂",     "Intolerant Soul",    SoulCategory.Common,  50, "仅限下一轮：每回合免费更改+1次",                       66, IsSingleRound: true),
            new("common_drunkard01",  "DA_Soul_Common_Drunkard01",  "醉鬼之魂",     "Drunkard's Soul",    SoulCategory.Common,  50, "仅限下一轮：醉酒度上限 +6",                            64, IsSingleRound: true),
            new("common_miser01",     "DA_Soul_Common_Miser01",     "守财奴之魂",   "Miser's Soul",       SoulCategory.Common,  50, "仅限下一轮：硬币获得量 ×2",                            60, IsSingleRound: true),

            // Common — 7 Sins V (next-round special bottle rate boost, 50 coins)
            new("common_lust05",      "DA_Soul_Common_Lust05",      "色欲之魂Ⅴ",   "Lustful Soul V",     SoulCategory.Common,  50, "仅限下一轮：阿斯莫德杏仁酒(+1°,呕吐之吻)出现率提升",   54, IsSingleRound: true, RelatedTrickRuleId: "pukey_kiss"),
            new("common_wrath05",     "DA_Soul_Common_Wrath05",     "愤怒之魂Ⅴ",   "Wrathful Soul V",    SoulCategory.Common,  50, "仅限下一轮：撒旦伏特加(+5°,碎杯破局)出现率提升",       52, IsSingleRound: true, RelatedTrickRuleId: "breakthrough"),
            new("common_sloth05",     "DA_Soul_Common_Sloth05",     "怠惰之魂Ⅴ",   "Slothful Soul V",    SoulCategory.Common,  50, "仅限下一轮：贝尔芬格蜂蜜酒(+1°,错乱之钟)出现率提升",   52, IsSingleRound: true, RelatedTrickRuleId: "bell_of_confusion"),
            new("common_pride05",     "DA_Soul_Common_Pride05",     "傲慢之魂Ⅴ",   "Prideful Soul V",    SoulCategory.Common,  50, "仅限下一轮：路西法苦艾酒(+1°,天堂地狱)出现率提升",     51, IsSingleRound: true, RelatedTrickRuleId: "heaven_or_hell"),
            new("common_greed05",     "DA_Soul_Common_Greed05",     "贪婪之魂Ⅴ",   "Greedy Soul V",      SoulCategory.Common,  50, "仅限下一轮：玛门君度(+5°,恶魔的祝福)出现率提升",       50, IsSingleRound: true, RelatedTrickRuleId: "demons_blessing"),
            new("common_gluttony05",  "DA_Soul_Common_Gluttony05",  "暴食之魂Ⅴ",   "Gluttonous Soul V",  SoulCategory.Common,  50, "仅限下一轮：别西卜波本(+5°,兴奋剂)出现率提升",         49, IsSingleRound: true, RelatedTrickRuleId: "doping"),
            new("common_envy05",      "DA_Soul_Common_Envy05",      "嫉妒之魂Ⅴ",   "Envious Soul V",     SoulCategory.Common,  50, "仅限下一轮：利维坦阿夸维特(+5°,重置一饮)出现率提升",   48, IsSingleRound: true, RelatedTrickRuleId: "resetting_shot")
        };

        private static readonly Dictionary<int, DrinkDefinition> DrinksById = Drinks.ToDictionary(d => d.DrinkId);
        private static readonly Dictionary<string, DrinkDefinition> DrinksBySlug = Drinks.ToDictionary(d => d.Slug, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, TrickDefinition> TricksById = AllTrickAssets.ToDictionary(t => t.SkillItemId);
        private static readonly Dictionary<string, TrickDefinition> TricksByRuleId = Tricks.ToDictionary(t => t.RuleId, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, FemmeRuleDefinition> FemmeRulesById = FemmeRules.ToDictionary(r => r.FamSkillId);
        private static readonly Dictionary<string, FemmeRuleDefinition> FemmeRulesByRuleId = FemmeRules.ToDictionary(r => r.RuleId, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SoulDefinition> SoulsByKey = Souls.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

        public static DrinkDefinition? FindDrink(int drinkId) => DrinksById.TryGetValue(drinkId, out var d) ? d : null;
        public static DrinkDefinition? FindDrink(string slugOrAsset)
        {
            if (string.IsNullOrWhiteSpace(slugOrAsset)) return null;
            if (DrinksBySlug.TryGetValue(slugOrAsset.Trim(), out var d)) return d;
            return Drinks.FirstOrDefault(x => string.Equals(x.AssetId, slugOrAsset.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public static TrickDefinition? FindTrick(int skillItemId) => TricksById.TryGetValue(skillItemId, out var t) ? t : null;
        public static TrickDefinition? FindTrickByAssetName(string assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName)) return null;
            return AllTrickAssets.FirstOrDefault(t => assetName.Contains(t.AssetId, StringComparison.OrdinalIgnoreCase));
        }

        public static TrickDefinition? FindTrick(string ruleId)
        {
            if (string.IsNullOrWhiteSpace(ruleId)) return null;
            string norm = ruleId.Trim().ToLowerInvariant();
            if (norm == "inspect") norm = "check";
            return TricksByRuleId.TryGetValue(norm, out var t) ? t : null;
        }

        public static FemmeRuleDefinition? FindFemmeRule(int famSkillId) => FemmeRulesById.TryGetValue(famSkillId, out var r) ? r : null;
        public static FemmeRuleDefinition? FindFemmeRule(string ruleIdOrAsset)
        {
            if (string.IsNullOrWhiteSpace(ruleIdOrAsset)) return null;
            string norm = ruleIdOrAsset.Trim();
            if (FemmeRulesByRuleId.TryGetValue(norm, out var r)) return r;
            return FemmeRules.FirstOrDefault(x => string.Equals(x.AssetId, norm, StringComparison.OrdinalIgnoreCase));
        }

        public static SoulDefinition? FindSoul(string? soulIdOrAsset)
        {
            if (string.IsNullOrWhiteSpace(soulIdOrAsset)) return null;
            string norm = soulIdOrAsset.Trim();
            if (norm.StartsWith("DA_Soul_", StringComparison.OrdinalIgnoreCase)) norm = norm.Substring(8);
            else if (norm.StartsWith("SOULS_", StringComparison.OrdinalIgnoreCase)) norm = norm.Substring(6);
            if (SoulsByKey.TryGetValue(norm, out SoulDefinition? direct)) return direct;
            return Souls.FirstOrDefault(s =>
                norm.IndexOf(s.Key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.AssetId.IndexOf(norm, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Exact Chinese display labels for all 34 EBCS_SearchModeInteractPointID values (0..33).
        /// </summary>
        public static string FormatInteractSpotNameZh(int spotId) => spotId switch
        {
            1 => "酒吧入口门",
            2 => "后屋门",
            3 => "留声机",
            4 => "留声机旁的盒子",
            5 => "书堆",
            6 => "墙面镜",
            7 => "右侧挂画",
            8 => "左侧挂画",
            9 => "盔甲",
            10 => "吧台酒架",
            11 => "梵的钱包",
            12 => "厕所镜子",
            13 => "吧台高脚凳",
            14 => "通往厕所的门",
            15 => "返回酒吧的门",
            16 => "钥匙点位A",
            17 => "钥匙点位B",
            18 => "特殊交互点",
            19 => "厕所挂画",
            20 => "吧台桌(黑兔点)",
            21 => "储物箱(黑兔点)",
            22 => "里屋侧边(黑兔点)",
            23 => "梵桌下(黑兔点)",
            24 => "厕所(黑兔点)",
            25 => "宝箱(黑兔点)",
            26 => "里屋内侧门",
            27 => "梵的过去资料",
            28 => "里屋椅子(黑兔点)",
            29 => "里屋笔记",
            30 => "盔甲凳(黑兔点)",
            31 => "酒吧挂画",
            32 => "里屋挂画",
            33 => "厕所门侧挂画",
            _ => $"探索点#{spotId}"
        };

        public static string FormatLevelLabel(int level) => Math.Clamp(level, 1, 4) >= 4 ? "Lv.MAX" : $"Lv.{Math.Clamp(level, 1, 3)}";

        /// <summary>
        /// Exact verified Chinese effect text per trick & level (matches DA_LocalizeTextData_Trick & DA_SkillItemV2_*).
        /// Always included in telemetry so advisor LLMs never guess card numbers.
        /// </summary>
        public static string FormatEffectDescZh(string ruleId, int level, int coinCost = 0, int? remainTurns = null)
        {
            int lv = Math.Clamp(level, 1, 4);
            string core = ruleId.Trim().ToLowerInvariant() switch
            {
                "check" or "inspect" => lv switch
                {
                    2 => "验1杯酒种,+30%额外随机验1杯",
                    3 => "验1杯酒种,+60%额外随机验1杯",
                    4 => "验1杯酒种,+90%额外随机验1杯",
                    _ => "验1杯酒种"
                },
                "double_fist" => lv switch
                {
                    2 => "自己连喝2杯(10%增醉减半,可双饮水回血或把最后1杯逼给梵),立进选杯",
                    3 => "自己连喝2杯(25%增醉减半,可双饮水回血或把最后1杯逼给梵),立进选杯",
                    4 => "自己连喝2杯(50%增醉减半,可双饮水回血或把最后1杯逼给梵),立进选杯",
                    _ => "自己连喝2杯(可双饮水回血或把最后1杯逼给梵),立进选杯"
                },
                "cool_off" => lv switch
                {
                    2 => "自身醉酒度-8,上限永久-2",
                    3 => "自身醉酒度-8,上限永久-1",
                    4 => "自身醉酒度-10,上限永久-1",
                    _ => "自身醉酒度-8,上限永久-3"
                },
                "stab_hand" => $"自身醉酒度-{3 * lv}",
                "demons_blessing" => $"使目标1杯度数变为{lv + 1}倍,不强制喝该杯(可乘大水自饮回血或乘大烈酒避开坑梵)",
                "bell_of_confusion" => lv switch
                {
                    2 => "自己照常选1杯后让梵连喝2杯(30%失败),立进选杯",
                    3 => "自己照常选1杯后让梵连喝2杯(10%失败),立进选杯",
                    4 => "自己照常选1杯后让梵必连喝2杯,立进选杯",
                    _ => "自己照常选1杯后让梵连喝2杯(50%失败),立进选杯"
                },
                "breakthrough" => lv switch
                {
                    2 => "砸碎1杯跳过自己选杯,+50%下抽得1查验",
                    3 => "砸碎1杯跳过自己选杯,+下抽得1查验",
                    4 => "砸碎1杯跳过自己选杯,+下抽得2查验",
                    _ => "砸碎1杯跳过自己选杯"
                },
                "doping" => $"按本轮已喝杯数抽等量恶魔之肝{FormatLevelLabel(lv)}(每张正度数酒增醉-{lv},持续2回合)",
                "heaven_or_hell" => lv switch
                {
                    2 => "抛币把目标1杯变为水(-3°)或+9°(转速50%易控面),不强制喝该杯(变水可喝,变+9°可改喝别杯)",
                    3 => "抛币把目标1杯变为水(-3°)或+9°(转速25%易控面),不强制喝该杯(变水可喝,变+9°可改喝别杯)",
                    4 => "抛币把目标1杯变为水(-3°)或+9°(转速10%极易控面),不强制喝该杯(变水可喝,变+9°可改喝别杯)",
                    _ => "抛币把目标1杯变为水(-3°)或+9°,不强制喝该杯(变水可喝,变+9°可改喝别杯)"
                },
                "pukey_kiss" => lv <= 1
                    ? "本回合自己喝到的增醉全转嫁给梵,立进选杯(下抽手牌清空)"
                    : $"本回合自己喝到的增醉全转嫁给梵,立进选杯(下抽仅剩{lv - 1}张查验)",
                "resetting_shot" => lv switch
                {
                    2 => "其余主动手牌全变随机卡(被动不变),+25%额外得1查验",
                    3 => "其余主动手牌全变随机卡(被动不变),+50%额外得1查验",
                    4 => "其余主动手牌全变随机卡(被动不变),+必得1查验",
                    _ => "其余主动手牌全变随机卡(被动不变)"
                },
                "demons_liver" => remainTurns.HasValue && remainTurns.Value > 0
                    ? $"被动:饮酒增醉-{lv}(正度数最低降到0,剩{remainTurns.Value}回合)"
                    : $"被动:饮酒增醉-{lv}(正度数最低降到0,2回合消失)",
                "bad_buzz" => remainTurns.HasValue && remainTurns.Value > 0
                    ? $"被动:饮酒增醉+{lv}(含削弱水,剩{remainTurns.Value}回合)"
                    : $"被动:饮酒增醉+{lv}(含削弱水,2回合消失)",
                _ => ruleId
            };
            return coinCost > 0 ? $"{core}(诡计税耗{coinCost}币)" : core;
        }

        /// <summary>
        /// Concise verified Chinese mechanics text for all 18 official Femme rules (aligned with FamRule.json & DGR_INTERNALS.md).
        /// Streamed via activeRule.rawDesc so advisor LLMs never guess rule effects.
        /// </summary>
        public static string FormatFemmeRuleDescZh(string ruleId) => ruleId.Trim().ToLowerInvariant() switch
        {
            "double" => "酒度数/获币/耗币/梵诡槽均×2",
            "triple" => "酒度数/获币/耗币均×3,下回合必发梵诡",
            "water_chaser" => "酒池混入水(-3°)",
            "hellspirytus" => "酒池混入地狱生命之水(+9°)",
            "inferno_seven" => "七宗罪特殊酒出现率×2",
            "astaquila" => "梵醉酒度减半,酒池混入等度阿斯塔龙舌兰",
            "chaos_trick" => "主动手牌全变随机酒诡卡(被动不变)",
            "sudden_death" => "酒池仅剩度数≥5°烈酒",
            "brain_fog" => "酒诡卡所需醉酒度+20",
            "armageddon" => "酒池仅剩水(-3°)与地狱生命之水(+9°)",
            "limit" => "本回合仅限使用1种酒诡卡",
            "demons_decree" => "梵喝酒改为按酒度数降低醉酒度(正度数醒酒/负度数水反增醉)",
            "last_call" => "须把梵灌超醉(≥梵上限+10)才能击败她,否则梵满上限回弹至上限-6",
            "hangover" => "随机手牌变为烂醉(饮酒增醉+N)",
            "blind_shuffle" => "可用手牌背面朝上随机重排(不透露卡面)",
            "femmes_blessing" => "本盘若不喝严格高于梵度数的酒,玩家上限永久-10",
            "prohibition" => "本回合随机手牌被封印禁用",
            "trick_tax" => "使用酒诡卡须额外消耗硬币(双/三倍可叠乘)",
            _ => string.Empty
        };
    }
}

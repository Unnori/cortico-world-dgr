# 《酒鬼女神的酒诡》Mod × Coopanion 架构与求解器设计草稿

> **文档状态**：赛前设计草稿（`v0.1-prelaunch`，2026-12-06）  
> **目标游戏**：《酒鬼女神的酒诡》（*Drunken Goddess Reflux* / *PUKEY GODDESS SHOT TRICK*，Steam AppID `4150720`，2026-12-08 20:30 发售）  
> **配套协议文档**：[PROTOCOL.md](../PROTOCOL.md)（双端回环桥接、LLM 单轮决策 JSON 协议、五重防幻觉兜底与情绪词表）  
> **待发售实证文件**：`docs/DGR_INTERNALS.md`（12-08 20:30 下载游戏后由引擎指纹与 `Mono.Cecil` 扫描填充，禁止赛前臆造游戏内部符号）

---

## 0. Step 0 存量盘点、哲学核对与合规声明

### 0.1 三层可复用存量清单（严禁重复造轮子）

| 层级 | 可复用资产 / 机制 | 在本项目中的复用方式 | 为什么需新写 |
| :--- | :--- | :--- | :--- |
| **① 框架层** | `Cortico` API `6`（`World` / `WorldHost` / `ToolDef` / `pushEvent` / `pushDeferred`）、Node 22+ 原生能力 | 直接走 Cortico 会话主循环与工具调用（`dgr_act`），**不另起第二套 LLM HTTP 传输**，天然共享伴侣 Persona 与长短记忆 | 本游戏特有的多度数酒局状态机、求解器与双端桥接需作为新 World 承载 |
| **② 游戏原生层** | 原版动画状态机、原版日语短语音池（Nanahira Voice Barks）、顶部字幕槽、原版酒杯/醉酒度/酒诡/梵诡数据 | 12-08 解锁后通过运行时只读探针（`Probe`）与执行适配器（`Actuator`）直接复用原版演出与机制，**绝不平行重算游戏核心结算** | 仅替换/增强「决策大脑」，且在离线时纯本地可独立运行 |
| **③ 作坊资产层** | `_unnori-extension-scaffold/world-starter/`、`cortico-world-peak`（本地发现 + FunASR 开麦路由 + 边沿节流）、`cortico-world-casualties`（轻协议体例）、`cortico-world-dancingline`（可逆安装与 `.managed_by_cortico.json`） | 复用 `127.0.0.1:0` + `%LOCALAPPDATA%\Coopanion\dgr-bridge.json` 发现范式、PEAK 开麦语音链路与双层频控架构 | 《酒鬼女神的酒诡》是**多度数整数醉酒制 + 硬币经济 + 醉酒门槛手牌**，与 PEAK/TankTrouble 差异大，需全新抽象求解器 |

### 0.2 Cortico Philosophy 五问核对与 `I6` 豁免登记

1. **四层归属**：`cortico-world-dgr` 严格定位为 **World（外部游戏环境边界）**，只负责读盘面、跑/转发求解器算账、校验合法动作、上报客观事实与触发原版躯壳演出；**不触碰 `botDir/config.json`，不替 Persona/Memory 存人格数据，不硬编码兄弟 World 工具名**。
2. **面向未来（`fallback` 隔离）**：求解器给出的 `solverTopK` 明确标注为**数学计算参考（`fallback`）**而非强控指令；伴侣 LLM 可采纳最优解，也可在 `legalActionIds` 内为了节目效果赌一把或故意搞心态。更强模型接入后可通过 `dgr_state({ details: true })` 深挖完整概率分布与历史回合记录。
3. **最小先验干预**：唯一的硬机械边界是 **「动作必须属于本回合合法白名单 + 超时自动回退本地最优解」**，事前在协议与 `ENV_PROMPT.md` 声明，触发回退时在事件与回执中诚实明告。
4. **诚实认知论**：事件与回执全部用无歧义双字及以上中文短词并保留主语与单位（如 `玩家醉酒:32/33`、`梵醺儿醉酒:41/45`），中性指标（`恶魔硬币`、`剩余酒瓶池`）与危险状态（`爆表濒吐`、`三倍生效`）严格分栏；游戏尚未证实的规则或字段绝不伪造默认值。
5. **主动性优先与 `I6` 显式豁免登记**：
   - 默认模式 `personaMode: "companion"`（**伴侣本色魂穿**）：完全遵循 Philosophy，不在提示词或事件中强加病娇台词或语气要求，由伴侣以自身 Persona 借壳对饮。
   - 可选模式 `personaMode: "canonical_rp"`（**原版病娇女主 RP 模式**）：`// I6 Override (User-Opt-In Game RP)`: 仅当玩家在配置中显式切换时启用，允许在局内提供极简原作角色背景锚点（不覆盖硬安全边界，不影响离线独立版）。

### 0.3 合规与社区安全红线

鉴于官方在 2026-10 取消公开 Demo 及封测条款中高度警惕「AI 抄袭与素材解析」，本项目死守三条不可逾越红线：
- **零官方素材搬运**：仓库、npm 包与发布 zip 内**不包含**任何游戏贴图、立绘、音频、剧本原文或反编译产物。
- **零声优克隆 / 零模型训练**：绝不提取 Nanahira 语音做音色克隆或微调；所有游戏内语音仅通过运行时抽象 `EmotionTag` 触发游戏本地原版短语音（Voice Barks）。
- **完全免费开源社区 Mod**：独立版定位为「纯本地数学记牌与智能对手增强」，完全体定位为「个人桌宠运行时陪玩/接管桥接」。

---

## 1. 两层产品架构与两波发布节奏

### 1.1 两层解耦架构（离线过审引流 + 接宿主完全体）

```mermaid
flowchart LR
  subgraph Game["游戏进程内 Mod（引擎无关核心 + 薄适配层）"]
    Probe["DgrStateProbe\n(只读状态采集)"]
    Solver["Dgr.Solver.dll\n(纯 netstandard2.1 求解器)"]
    Act["DgrActionActuator\n(动作执行 + 情绪演出映射)"]
    Bridge["DgrBridgeClient\n(127.0.0.1 静默退避客户端)"]
    Probe --> Solver
    Probe --> Bridge
    Solver -->|离线/超时兜底| Act
    Solver -->|Top-K 算账参考| Bridge
    Bridge -->|合法校验通过| Act
  end

  subgraph Host["Coopanion / Cortico 宿主（cortico-world-dgr）"]
    WS["Local WS Server\n(127.0.0.1:0 + 发现文件)"]
    Arb["双层节流与边沿仲裁"]
    ASR["FunASR 开麦路由\n(复用 PEAK 链路)"]
    Bot["伴侣 LLM 主会话\n(Persona + Memory + dgr_act)"]
    WS <--> Arb
    ASR --> Arb
    Arb <--> Bot
  end

  Bridge <-->|JSON over WS| WS
```

### 1.2 发售抢热度两波落地策略

| 阶段 | 时间窗 | 交付形态 | 依赖的游戏侧接口 | 风险与收益 |
| :--- | :--- | :--- | :--- | :--- |
| **Wave 1** | 12-08 发售当晚 `T+2~4h` | **只读概率参谋 HUD + Coopanion 开麦陪玩解说**（`bridgeMode: "advisor_watch"`） | 仅需 `Probe`（读酒瓶、醉酒度/上限、手牌、当前梵诡） | 风险最低、不依赖女主 AI 是否变笨，当晚即可录实机视频抢第一波流量 |
| **Wave 2** | 12-09 `T+12~36h` | **离线聪明女主独立版 + 桌宠魂穿接管完全体**（`bridgeMode: "soul_takeover"`） | 补齐 `Actuator`（女主选杯/用牌 Hook + 原版动画/短语音触发器） | 形成核心差异化壁垒，独立版社区引流、完全体转化留存 |

---

## 2. 多度数酒局抽象状态模型（基于 12-06 官方实机考据）

> **与《恶魔轮盘》的本质区别**：实机截图（`ss_cn_1`~`ss_cn_5`）与两支官方预告片证实，本作**不是**二值「实弹/空弹 + 血格」，而是 **整数酒精度池 + `当前醉酒度 / 吐魂上限` + 恶魔硬币重摇经济 + 醉酒度门槛手牌（酒诡）+ 全局规则改写（梵诡）**。

### 2.1 核心数据结构（C# `netstandard2.1` 零 Unity 依赖草稿）

> **编译备注**：草稿用 C# `record` 表达值不可变语义；明日落盘 `netstandard2.1` 类库时，加一段 1 行 `IsExternalInit` internal polyfill 即可零依赖通过 Unity/BepInEx 编译（或直接转为普通不可变 `sealed class`）。

```csharp
namespace Dgr.Solver.Model
{
    public enum Seat : byte
    {
        Player = 0,
        Femme = 1
    }

    public enum TurnPhase : byte
    {
        Unknown = 0,
        BottleRackSetup,   // 阶段 1：明牌展示酒瓶池（如 5/1/1），决定「更改重摇」或「就是它了」
        TrickAndDrink,     // 阶段 2：选酒诡牌或选桌上玻璃杯饮用
        FemmeRuleReveal,   // 梵诡规则变更展示窗口（如「三倍」「末日决战」）
        RoundSettling,     // 有人达到/超过吐魂上限，本轮结算
        BarExploration     // 局间 3D 万魔殿酒吧探索（非牌桌决策阶段）
    }

    public enum LethalCondition : byte
    {
        /// <summary>12-08 待实证：从 ss_cn_5 (10/10 呕吐) 推测为 >= Cap，但保留切换开关。</summary>
        GreaterOrEqualCap = 0,
        StrictlyGreaterThanCap = 1
    }

    public sealed record SeatState(
        Seat Seat,
        int Drunk,            // 当前醉酒度（计分板大字）
        int Cap,              // 耐受/吐魂上限（计分板小字）
        int Coins,            // 恶魔硬币余额（仅对拥有经济系统的座位有效，否则 -1 表示未知/不适用）
        IReadOnlyList<TrickCardInstance> HandTricks,
        IReadOnlyList<string> ActiveStatuses // 客观状态标签（如 "turn_skipped"），严禁混入中性数值
    );

    public sealed record BottleSpec(
        string BottleId,      // 稳定标识（如 "std_1", "std_5", "water_0", "hell_spirytus"）
        string LabelZh,       // 展示名（无歧义）
        int BaseProof,        // 基础度数（乘倍率前）
        bool IsSpecial,       // 是否计入「特殊酒」硬币加成
        IReadOnlyList<string> Tags // 如 ["lethal_tier", "zero_proof"]
    );

    public sealed record CupKnowledge(
        Seat Observer,
        int ObservedBaseProof,
        int ObservedAtEpoch   // 与 TableState.CupOrderEpoch 绑定，洗杯/换位即自动失效
    );

    public sealed record CupSlot(
        int SlotIndex,             // 0..N-1（支持 3~5+ 杯动态扩展）
        bool Consumed,             // 是否已被喝空/移除
        int? PublicKnownBaseProof, // 双方皆知的基础度数（如已公开或被全局翻开），未知为 null
        int CupProofOffset,        // 作用在单杯上的增减度数修正（如预告片中出现的 -3 效果）
        IReadOnlyList<CupKnowledge> PrivateKnowledge
    );

    public sealed record TrickCardInstance(
        string InstanceId,    // 本局内唯一实例 ID（便于区分两张同名酒诡牌）
        string RuleId,        // 对应规则插件表 ID，如 "inspect", "stab_hand"
        string DisplayNameZh, // 如 "查验 Lv.1"
        int Level,            // 等级（>= 1）
        int MinDrunkReq,      // 发动所需最低醉酒度（核心「越醉越破规」门槛）
        int CoinCost,         // 发动所需硬币（无消耗为 0）
        int UsesLeft,         // 剩余可用次数（单次牌为 1）
        string? RawDescZh     // 游戏原生说明文本（未注册规则的 LLM 兜底描述）
    );

    public sealed record ActiveFemmeRule(
        string RuleId,        // 如 "triple", "armageddon", "none"
        string DisplayNameZh, // 如 "三倍", "末日决战"
        int ProofMultiplier,  // 默认 1；「三倍」为 3
        int CoinMultiplier,   // 默认 1；「三倍」为 3
        string? RawDescZh
    );

    public sealed record BottleRackPreview(
        IReadOnlyList<BottleSpec> Bottles,
        int RerollCoinCost,   // 当前「更改」消耗硬币（首次可能为 0）
        int ProjectedCoinReward, // 挑战加成预计硬币（基准点 × 同类倍率 + 特殊酒）
        bool CanReroll
    );

    public sealed record TableState(
        int RoundIndex,       // Round 1..N（结合 3 颗蜡烛骷髅头）
        int TurnIndex,        // TURN 1..N
        int CupOrderEpoch,    // 只要发生洗杯、换位、增删杯就自增，强制使旧私有记忆失效
        TurnPhase Phase,
        Seat CurrentActor,
        int SkullsRemainingPlayer, // 若游戏采用多局骷髅生命制则填实值，否则 -1
        int SkullsRemainingFemme,
        SeatState Player,
        SeatState Femme,
        ActiveFemmeRule ActiveRule,
        BottleRackPreview? RackPreview,      // 仅 BottleRackSetup 阶段非空
        IReadOnlyList<BottleSpec> RemainingPool, // 本轮尚未被饮用/消耗的酒瓶多重集（与未消费杯数一一对应）
        IReadOnlyList<CupSlot> Cups,
        LethalCondition LethalCondition
    );
}
```

### 2.2 信息不完全与防作弊铁律（零上帝视角）

参考 `CameronScarpati/buckshot-roulette-bot` 的 `opponentUsesInfoItems` 边界和 `qvanwan` 的记忆清零机制，求解器**严禁读取游戏内存里未揭示的真实杯底度数**，必须按 `ActingSeat` 的**合法观测视角**构造后验分布：

1. **可见度裁剪（Perspective Filtering）**：
   - 计算 `ActingSeat` 的决策时，仅保留 `PublicKnownBaseProof` 与 `PrivateKnowledge.Where(k => k.Observer == ActingSeat && k.ObservedAtEpoch == state.CupOrderEpoch)`。
   - 已被本方或双方确知的杯子从 `RemainingPool` 中扣除，得到**未知杯子对应的剩余酒瓶多重集** `UnobservedPool`（数量记为 $K$）。
2. **精确杯面后验概率（`CupPosterior`）**：
   - 对任意未观测杯位 $i$，抽到基础度数 $b$ 的精确概率为 $P(b) = \frac{\text{count}(b \in \text{UnobservedPool})}{K}$；
   - 实际醉酒增量 $\Delta = \max(0,\; b \times \text{ProofMultiplier} + \text{CupProofOffset})$（注：若 12-08 实测发现 `CupProofOffset` 可使单杯变为负增量回血，改为允许负值，由 `RuleConfig.AllowNegativeCupDelta` 控制）；
   - 即时吐魂概率 $P_{\text{bust}}(i, s) = \sum_{b \in \text{UnobservedPool}} P(b) \cdot \mathbb{I}[\text{IsBust}(s.\text{Drunk} + \Delta, s.\text{Cap})]$。
3. **记忆失效不变量（`CupOrderEpoch`）**：
   - 任何导致酒杯物理位置重排或新增/剔除酒杯的动作，必须递增 `CupOrderEpoch`（或在确定性双杯互换时显式迁移 `SlotIndex`），杜绝 AI 拿着过期验杯记忆自爆。

---

## 3. 可插拔规则表（`ITrickRule` & `IFemmeRule`）

预告片明确标出游戏有 **10 种以上「酒诡（酩酊トリック）」** 及多种「梵诡」。为了在 **12-08 发售当晚 30 分钟内** 把剩余未曝光规则无痛补齐，引擎核心**严禁写死卡牌 `switch`**，所有规则统一走插件表注册。

### 3.1 规则插件接口草稿

```csharp
namespace Dgr.Solver.Rules
{
    public enum ActionKind : byte
    {
        DrinkCup,      // 选定 1 杯喝下（或按游戏真实规则决定给自己/对方，12-08 实证补全目标参数）
        UseTrick,      // 发动 1 张酒诡手牌
        RackReroll,    // 摇酒阶段：花硬币重摇酒池
        RackConfirm    // 摇酒阶段：锁定当前酒池开喝
    }

    public enum TargetKind : byte
    {
        None = 0,
        UnconsumedCup,
        UnknownCup,    // 仅对当前观测者未知的杯子有意义（如「查验」）
        AnyCup,
        SelfSeat,
        OpponentSeat
    }

    public sealed record SolverAction(
        string ActionId,      // 稳定 ASCII 协议 ID，如 "drink:cup_1", "trick:inspect_lv1#inst2@cup_0"
        ActionKind Kind,
        string LabelZh,       // 人类与模型可读短标签，如 "喝1号杯"、"发动查验Lv.1→0号杯"
        int? TargetCupIndex = null,
        string? TrickInstanceId = null,
        Seat? TargetSeat = null
    );

    public sealed record OutcomeBranch(
        double Probability,   // 同一动作下所有分支概率之和恒为 1.0
        TableState NextState,
        string BranchNoteZh   // 用于解释期望构成，如 "查出5度酒"
    );

    public interface ITrickRule
    {
        string RuleId { get; }
        TargetKind TargetKind { get; }
        bool ConsumesTurn { get; } // 发动酒诡后是否仍可继续选杯（预告片显示在「一决胜负」前可先出牌，12-08 实证）

        bool CanExecute(in TableState state, Seat actor, in TrickCardInstance card, int? targetCup);

        /// <summary>借鉴 CameronScarpati：识别纯浪费道具的无效出牌（如验已公开杯、满清醒时扎手）。</summary>
        bool IsSpendsOnly(in TableState state, Seat actor, in TrickCardInstance card, int? targetCup);

        /// <summary>展开精确概率转移分支（信息类牌按剩余酒池拆分条件分支，直接算出信息价值 VOI）。</summary>
        IReadOnlyList<OutcomeBranch> ExpandOutcomes(
            in TableState state,
            Seat actor,
            in TrickCardInstance card,
            int? targetCup,
            in RuleConfig config);
    }

    public interface IFemmeRule
    {
        string RuleId { get; }
        int GetProofMultiplier(in TableState state);
        int GetCoinMultiplier(in TableState state);
        void OnRoundSetup(ref TableState state);
    }
}
```

### 3.2 首批已考据规则注册表（12-08 解锁后按表补齐剩余项）

| 类别 | `RuleId` | 游戏内中文 / 日文名 | 已知门槛 / 效果（已考据） | 求解器转移模型 | 12-08 实证核对项 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **酒诡** | `inspect` | `查验 Lv.1` / `チェック Lv.1` | 醉酒度 ≥ 1；打火机点 1 杯，确认杯内酒种/度数 | 对目标未知杯按 `UnobservedPool` 拆分条件分支，写入 `PrivateKnowledge`；对已知杯标 `IsSpendsOnly=true` | 核实高阶 `Lv.2/Lv.3` 是否可连验多杯；核实女主是否也能用酒诡 |
| **酒诡** | `stab_hand` | 扎手醒酒（冰锥/长针） | 通稿实证：扎自己手移除 **3 点醉酒度** | 确定性单分支：`actor.Drunk = max(0, Drunk - 3)`；若 `Drunk == 0` 标 `IsSpendsOnly=true` | 核实确切牌名、醉酒度要求、是否有自伤/硬币副作用 |
| **酒诡** | `true_peek` | `トゥルー……`（预告片 2） | 醉酒度 ≥ 2；疑似真值查验/透视 | 暂挂 `FallbackHeuristicTrickRule` 占位 | 12-08 读本地化表补全精确效果 |
| **酒诡** | `syringe` | 粉色注射器（预告片 2） | 疑似改变单杯度数或醉酒状态 | 暂挂占位 | 12-08 补全精确数值与对象 |
| **酒诡** | `gavel` | 木槌/法槌（预告片 2） | 疑似改判/否决/强制规则 | 暂挂占位 | 12-08 补全精确规则 |
| **梵诡** | `triple` | `三倍` | 获币、耗币、酒度数全部 **×3** | `ProofMultiplier = 3, CoinMultiplier = 3` | 核实持续 1 轮还是整局 |
| **梵诡** | `armageddon` | `末日决战` / `ハルマゲドン` | 酒池仅剩「水」与「地狱生命之水（`Spiritum`）」 | `BottlePool` 仅含 `water_0` 与 `hell_spirytus` | 核实 `Spiritum` 具体度数数值 |
| **通用兜底** | `unknown_fallback` | 任意未注册新牌 | 仅通过 `RawDescZh` 透传给 LLM；本地离线求解器赋予保守启发分，不崩溃 | 100% 防 12-08 首发遗漏新牌报错 | 发售 48h 内逐步转正为精确 `ITrickRule` |

---

## 4. `IShotTrickSolver` 抽象接口与算法设计

### 4.1 求解器接口定义（纯 C# `netstandard2.1`）

```csharp
namespace Dgr.Solver
{
    public enum OpponentModel : byte
    {
        Optimal = 0,          // 对手按最优 Expectiminimax 应答（最稳健下界）
        Heuristic = 1,        // 轻量启发对手（深层剪枝用）
        CanonicalScripted = 2,// 12-08 拆包后若需专门克制原版脚本 AI 可选此项
        UniformRandom = 3     // 用于计算对随机新手的胜率上界
    }

    public enum RiskTag : byte
    {
        Safe,        // 即时爆表概率 = 0
        InfoGain,    // 信息获取类动作（提升后续胜率）
        Balanced,    // 常规稳健博弈
        Gamble,      // 高风险高回报（如控醉跨门槛或高硬币重摇）
        LethalRisk   // 即时爆表概率 >= 0.45
    }

    public sealed record RuleConfig(
        bool AllowNegativeCupDelta = false,
        bool AllowSelfTargetChoice = false, // 12-08 实证：是否允许像恶魔轮盘那样选择喂自己还是喂对方
        int MaxTricksPerTurn = 3
    );

    public sealed record SolveBudget(
        int MaxNodes = 200_000,
        int MaxDepth = 8,
        int MaxTimeMs = 25,           // 硬时间窗，严禁拖慢游戏帧率
        int TopK = 5,
        OpponentModel Opponent = OpponentModel.Optimal,
        double RiskAppetite = 0.0     // [-1.0 极度保守 .. +1.0 极度赌狗]，供离线模式人格化调节
    );

    public sealed record CupPosterior(
        int SlotIndex,
        bool Consumed,
        int? KnownEffectiveProof,     // 对 ActingSeat 已知则有值
        double ExpectedEffectiveProof,
        double BustProbIfSelfDrinks,
        double BustProbIfOppDrinks,
        IReadOnlyDictionary<int, double> ProofDistribution // effectiveProof -> prob
    );

    public sealed record ActionEvaluation(
        SolverAction Action,
        double WinProb,               // 本局胜率 [0.0, 1.0]
        double ImmediateBustProb,     // 本动作立刻导致己方吐魂的概率
        double ExpectedSelfDrunkDelta,
        double ExpectedOppDrunkDelta,
        bool SpendsOnly,              // 纯消耗无增益标记（并列时排后）
        RiskTag RiskTag,
        string ShortReasonZh          // 10-28 字客观算账摘要，直接喂给 LLM 与 HUD
    );

    public sealed record SolveReport(
        Seat ActingSeat,
        double BaselineWinProb,
        IReadOnlyList<ActionEvaluation> RankedCandidates, // 按综合评分降序，最多 TopK 条
        IReadOnlyList<CupPosterior> CupPosteriors,
        long NodesVisited,
        int ElapsedMs,
        bool Truncated,
        bool UsedMonteCarloFallback,
        IReadOnlyList<string> Assumptions // 诚实声明本次求解所用近似假设（借鉴 CameronScarpati）
    );

    public interface IShotTrickSolver
    {
        SolveReport Solve(
            in TableState state,
            Seat actingSeat,
            in RuleConfig rules,
            in SolveBudget budget,
            CancellationToken ct = default);
    }
}
```

### 4.2 求解算法分层设计（兼顾精确度、速度与「控醉」特性）

1. **短局精确搜索（Exact Expectiminimax + 置换表 Memoization）**：
   - 本作单轮酒杯仅 `3–5` 杯，剩余酒瓶组合规模极小（$5! = 120$，按多重集去重更少）。
   - 采用与 `CameronScarpati` 一致的 **Expectiminimax**（己方取 $\max$、对手取 $\min$、未知杯与验杯分支按概率加权求和），配合 Zobrist / 结构哈希置换表，可在 **5–15ms** 内完成整轮精确求解。
2. **叶节点启发价值函数（专门建模「越醉越破规」非线性收益！）**：
   - 当搜索达到 `MaxDepth`、达到 `MaxNodes` 或跨入下一轮重摇阶段时，不能只看「己方越清醒越好」！
   - 必须把**醉酒度门槛解锁价值**纳入叶节点评分：
     $$V(s) = \sigma\!\left(\alpha \cdot (\text{margin}_{\text{self}} - \text{margin}_{\text{opp}}) + \beta \cdot (\text{UnlockScore}_{\text{self}} - \text{UnlockScore}_{\text{opp}}) + \gamma \cdot \text{CoinAdvantage}\right)$$
     其中：
     - $\text{margin} = \text{Cap} - \text{Drunk}$（剩余安全余量，越接近 0 越危险）；
     - $\text{UnlockScore}$ 衡量当前醉酒度新解锁的高价值「酒诡」手牌收益（前提是 $\text{margin}$ 仍高于安全阈值，避免为了解锁牌把自己喝吐）。
3. **重分支超时兜底（Budgeted Monte Carlo Rollout）**：
   - 若后期出现 5 杯 + 多张连锁酒诡导致分支爆炸，触发 `MaxTimeMs`（25ms）护栏时自动切到有限次启发式蒙特卡洛采样，并在 `SolveReport.UsedMonteCarloFallback = true` 与 `Assumptions` 中诚实标注。
4. **离线独立版的「活人感」调参（不接 LLM 也能打得有性格）**：
   - 通过 `RiskAppetite`（谨慎型 / 平衡型 / 疯批赌狗型）与 `Softmax` 温度在 `WinProb` 差值 `< 0.04` 的近优动作中轻度扰动，避免离线版沦为千篇一律的死板机械人；绝不因扰动去选必死蠢招（强过滤 `ImmediateBustProb == 1.0` 且存在非必死解的动作）。

---

## 5. 12-08 发售当晚（20:30）必须实证的 7 个占位开关

在 `docs/DGR_INTERNALS.md` 落地前，以下 7 项严禁拍脑袋写死，统一作为配置位在发售当晚 T+0~15 分钟内逐项勾选：

1. **引擎与注入路线**：确认是 Unity Mono（BepInEx 5）、Unity IL2CPP（BepInEx 6）还是其他引擎。
2. **爆表边界条件**：`Drunk >= Cap` 还是 `Drunk > Cap` 触发呕吐（对应 `LethalCondition`）。
3. **选杯指向机制**：每回合是否只能「自己选一杯喝」，还是能像《恶魔轮盘》一样选「自己喝 / 给对方喝」（对应 `AllowSelfTargetChoice`）。
4. **女主能力对称性**：梵·醺儿是只用「梵诡（改规则）」还是也持有「酒诡」手牌与恶魔硬币。
5. **10+ 种酒诡与全部梵诡清单**：从游戏本地化表与程序集导出完整 ID、醉酒门槛与精确数值，补进 `RulePluginRegistry`。
6. **演出触发器表**：确认女主 2D 动画控制组件（`Animator` / `Spine` / 帧序列控制器）、日语 Voice Bark 索引方式与顶部字幕组件。
7. **正式版原版 AI 实际表现**：实测确认正式版女主是否依然呆板，决定 Wave 2 宣传口径侧重「智能升级」还是「桌宠魂穿对线」。

# 《酒鬼女神的酒诡》Phase 2 架构设计：11 结局路线求解器、桌宠自主游玩与多级视觉救场体系

> **文档状态**：v1.1（M1 已验收交付；§7 已于 2026-12-09 通过 `Shipping.exe` 反射表 + x64 反汇编 + cooked Zen `.uasset` 实证补实全部 M2 偏移与键位映射）  
> **适用项目**：`cortico-world-dgr`（面向 UE 5.8 Win64 *PUKEY GODDESS SHOT TRICK* /《酒鬼女神的酒诡》v1.0.0）  
> **前置基线**：Phase 1（牌桌求解器 + 选酒架/梵诡/54 灵魂/黑兔/结局防踩坑探针 + 56 项 C# 单测与 19 项 TS 门禁全绿；内部内存结构与 11 结局反编译证据见 [DGR_INTERNALS.md](./DGR_INTERNALS.md)）。

---

## 0. 已拍板的核心设计决策

| 决策项 | 已定方案 / 默认值 | 设计依据 |
| :--- | :--- | :--- |
| **谁在玩（双轨热切）** | 同时提供 **`pet_play`（桌宠亲手玩）** 与 **`solver_autopilot`（全自动速刷）**，并保留 `advisor_watch` 与 `soul_takeover` 向前兼容 | 既满足「桌宠真的在自己玩、有情绪和临场感」，又解决「手动刷局和 99 关太麻烦、太慢」的效率诉求 |
| **桌宠超时策略** | `petTimeoutPolicy` 默认 **`wait_forever`（纯等桌宠不代打）**；支持热切为 `solver_fallback` | 尊重 `pet_play` 下桌宠的主体性，绝不越俎代庖；仅在 WebSocket 断连或熔断时挂起停机 |
| **结局终选默认行为** | `pauseBeforeEndingChoice` 默认 **`false`（全自动直接播完结局）**；支持热切为 `true` | 全自动刷结局连贯不打断；想亲眼确认/手点最终选项时可一键切回停顿 |
| **3D 酒吧探索执行形态** | **外部零注入全自动**（UE 5.8 内存 3D 遥测 + 三室静态路网 + `SendInput` 闭环转向 + 游戏原生准星命中确认） | 零进程注入、不改游戏文件，同时覆盖 3D 找灵魂、摸黑兔、看三联画与进出门 |
| **最高优先级可靠性要求** | **L0 → L4 五级异常兜底 + LLM 视觉截屏救场（Visual Recovery Fallback）** | 任何内存偏移波动、未知弹窗、卡墙或焦点失步都有确定性退路，最终可由桌宠「亲眼看截图 + 受控救场原语」把局势拉回正轨 |

---

## 1. 总体架构与四模式协同

### 1.1 核心思想：把「决策大脑」和「执行小脑」彻底拆开

把游戏过程分层后，可以天然解决「既有灵魂又高效率」的矛盾：
- **决策大脑（Brain）**：决定**战略与表达型选择**——牌桌选哪杯/打哪张酒诡、选酒架改不改、梵诡换不换、灵魂买不买、酒吧下一站去哪、结局分支怎么选。
- **执行小脑（Motor / Cerebellum）**：负责**高频肌肉记忆**——把高层意图转换成无错位的键盘导航步进、3D 路点移动、准星微调、非分叉纯剧情翻页，并持续监控安全护栏与异常状态。

```mermaid
flowchart TB
    subgraph Cortico["Cortico / Coopanion 宿主层 (TypeScript)"]
        LLM["桌宠 LLM (Cortina)"]
        Tools["工具表 (6个 / ~920 tok)<br/>dgr_state / dgr_act / dgr_say / dgr_history<br/>+ dgr_autopilot / dgr_screen_rescue"]
        World["DgrWorld 路由与节流器<br/>(模式切换 / 双锁鉴权 / BlobInput 视觉透传)"]
    end

    subgraph Bridge["Dgr.Ue5Probe 本地零注入桥接进程 (C# / .NET)"]
        Probe["UE 5.8 零注入只读探针<br/>牌桌 / 存档 / 焦点 / 3D坐标 / 准星对象"]
        Planner["上层：11 结局路线规划器<br/>(Ending Route Planner)"]
        Solver["下层：参数化 Expectiminimax 求解器<br/>(5 种 TacticalObjective)"]
        Guard["6 道安全护栏 + L0~L4 异常监督器"]
        Actuator["外部零注入执行器 (SendInput)<br/>离散键盘闭环 + 3D 静态路网闭环"]
        Capture["游戏客户区隐私截屏器<br/>(PrintWindow/DXGI + 可选网格)"]
    end

    Game["UE 5.8 游戏进程<br/>PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe"]

    Game -- "ReadProcessMemory (只读)" --> Probe
    Probe --> Planner
    Planner --> Solver
    Solver -- "solver_autopilot 直推 (10ms)" --> Guard
    Solver -- "pet_play 草稿纸 + 合法白名单" --> World
    World <--> Tools
    Tools <--> LLM
    LLM -- "dgr_act / dgr_screen_rescue" --> World
    World -- "经双锁与 Token 校验" --> Guard
    Guard -- "仅前台匹配且无真人接管" --> Actuator
    Actuator -- "硬件扫描码 / 相对鼠标" --> Game
    Guard -- "L2 异常触发或主动巡检" --> Capture
    Game -. "仅游戏客户区" .-> Capture
    Capture -- "JPEG Blob + 诊断文本" --> World
```

### 1.2 四模式矩阵（`worlds.dgr.bridgeMode`，热生效）

| 模式值 | 中文名 | 决策大脑 | 执行小脑 | 桌宠（LLM）职责 | 典型场景 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `advisor_watch` | 只读陪玩参谋 | 人类玩家 | 关闭（不动键鼠） | 读盘面 + 结局指路 + 吐槽陪玩 | 自己手动玩，需要高胜率军师与防踩坑 |
| `pet_play` | 桌宠亲手玩 | **桌宠（LLM）** | **开启（零注入）** | 收到决策节点后参考求解器草稿亲手调 `dgr_act` 拍板并吐槽；走路与翻页交给小脑 | 想看桌宠「像真人在玩一样」自主打完一局 |
| `solver_autopilot` | 全自动速刷 | **C# 双层求解器** | **开启（零注入）** | 仅在里程碑（过关/黑兔/钥匙/结局）与 L2 视觉救场时介入 | 挂机收齐 11 结局、速刷 99 关挑战模式 |
| `soul_takeover` | 魂穿梵·醺儿 | 桌宠（对手侧） | 保留原契约 | 兼容 Phase 1 既有协议 | 后续若做进程内对手接管 MOD 时复用 |

### 1.3 Cortico 预算门禁预估

严格对齐 `unnori-cortico-dev` 门禁线（`ENV_PROMPT <= 200 tok`、`Tools <= 1200 tok`）：
- **`src/ENV_PROMPT.md`**（当前 `188 / 200 tok`）：不新增硬编码段落，继续复用第 1 行 `{{dgr.mode}}` 模板变量动态注入当前模式、目标结局与救场态摘要，保持 `<= 200 tok`。
- **工具表（4 个 → 6 个）**：
  - 既有 4 工具：`dgr_state`、`dgr_act`、`dgr_say`、`dgr_history`（合计 `547 tok`）
  - 新增 `dgr_autopilot`（约 `150 tok`）：切模式、定目标结局、暂停/恢复托管。
  - 新增 `dgr_screen_rescue`（约 `220 tok`，`barrierAfter: true`）：读取游戏客户区截图（可选坐标网格）或提交单步受控救场操作。
  - **预计总计 `~920 / 1200 tok`**，留有近 `280 tok` 安全余量。

---

## 2. 11 结局目标路线求解器（双层状态机）

### 2.1 输入状态向量

路线规划器每帧只消费探针已核实的内存状态（零猜测）：
- **永久存档层（`UBCS_SaveGame`）**：`UnlockedEndings[0..10]`、`LustSoulUnlocked`、`OneNightCount`（0..3）、`SeenPaintings`（里屋 32 / 厕所 19 / 酒吧 31）、`ChallengeUnlocked`。
- **本周目进度层**：`GameLevel`（1..5）、`RemainLife (LP)`、`Coins`、`OwnedKeyItems`（`KEY_SILVER` / `KEY_GOLD` / `KEY_GODDESS_FRAGMENT`）、`OwnedCursedSouls`（0..3）、`OwnedUniqueSouls`（是否持 `色欲之魂 I`）、`TripDeathArmed`（`MainGameSubsystem +0x66B`）、`FamInRoom`（`SearchModeSubsystem +0x211`）、`BarDrinkUsed`、`IsChallengeMode`。

### 2.2 下层：5 种参数化战术目标（`TacticalObjective`）

复用 Phase 1 过完 56 项单测的 Expectiminimax 牌桌求解器，将终端与启发式评分函数参数化为 5 档（所有随机杯期望与酒诡分支逻辑 100% 复用）：

| `TacticalObjective` | 适用结局 | 选酒架策略 | 牌桌评分目标 |
| :--- | :--- | :--- | :--- |
| `WinNormal` | `END_020`、`END_030`、`END_070`、`END_080/090(Lv.1/2/4)`、`END_100` | 常规高期望胜率与金币收益 | 最大化 `P(PlayerWin)`，兼顾残余冷静安全裕度与硬币 |
| `WinOverkill` | `END_010`、`END_060(前置进里屋)`、`END_080/090(首夜解色欲)` | 偏好含高烈度酒/倍率酒的酒池，保留翻倍类酒诡 | 在 Lv.3 优先保证赢下且最大化 `P(IsFamOverkill)`（逼梵退回里屋开 `Spot 2`） |
| `WinWithPukeyKiss` | `END_080`、`END_090`（取女神碎片阶段） | 缺牌时找阿斯莫德杏仁酒，持牌时按动态门槛安全控醉 | 能安全发动时优先用吻；饮酒结算后以本轮原生技能 9 记录切回求胜，取得 `KEY_GODDESS_FRAGMENT` 才推进钥匙阶段 |
| `LoseHeavyBust` | `END_000`、`END_040`、`END_060(进厕所看挂画)` | 选高烈度/高倍率酒池便于爆杯 | 反转目标：优先最大化「玩家自己超量爆杯（触发 `+0x66B != 0`）」概率；若为 `END_040`/`END_060` 仅在 `LP > 1` 时故意输进厕所，若为 `END_000` 则持续爆杯直至 `LP == 0` |
| `SelfDestructCoolOff` | `END_050` | 尽量拖延局数、优先保命拿酒诡 | 极高权重奖励打出 `冷静(DA_SkillItemV2_0003)`，将玩家冷静上限主动压至 `<= 0` 直接触发自我亵渎 |

### 2.3 上层：11 结局完整条件机与覆盖策略表

| 目标结局 | 下层牌局目标 | 酒吧探索覆盖（覆盖 Phase 1 默认排序） | 关键对话分支指令 | 达成判定 / 失败重规划 |
| :--- | :--- | :--- | :--- | :--- |
| `END_000` 永劫沉沦 | `LoseHeavyBust`（压到 `LP == 0`） | 无需探索，直接继续下一轮送死 | 无 | `LP == 0` 战败即达成 |
| `END_010` 为你沉醉 | Lv.1~2 `WinNormal` → Lv.3 `WinOverkill` | `FamInRoom == true` 时将 **`Spot 2 BackRoomDoor` 置顶 100**，进里屋触发过夜；循环至第 3 次（`OneNightCount + 1 >= 3`） | 里屋选择「过夜」 | 若 Lv.3 未触发 Overkill，自动改重开/继续下一局补刷 |
| `END_020` 重见繁星 | `WinNormal`（收 Lv.1 银钥匙 + Lv.2 金钥匙） | **严禁买第 3 个受诅咒灵魂**（前 2 个可按收益选，第 3 个硬拦截）；收齐 2 钥匙后直奔吧台推进 | `CS_EVENT_120_00` 选「想开门」 | 若不慎已持 3 个受诅咒灵魂，自动报警无法达成 `020` 并建议改冲 `030` 或重开周目 |
| `END_030` 极寒冰狱 | `WinNormal`（收银+金钥匙） | **反转受诅咒灵魂优先级为 100**，强制搜齐 3 个（`Unique_Ice01/02/03`） | `CS_EVENT_120_00` 选「想开门」 | 3 个未凑齐前拒绝提前触发开门结局，优先继续探索搜魂 |
| `END_040` 甜心已死 | `LoseHeavyBust`（保持 `LP >= 2` 进入 `LoseSearch`） | 厕所内直接走向 **`Spot 15 DoorToBar`** 触发 50%/5% 摔死检定 | 无 | 若检定未摔死，继续下一局 `LoseHeavyBust` 循环（若 `LP` 仅剩 1 先防意外触发 `000`） |
| `END_050` 自我亵渎 | `SelfDestructCoolOff` | 优先买可给酒诡/补币的灵魂以加快抽到「冷静」卡 | 无 | 手牌无冷静卡时暂按拖回合保命打法等待抽牌 |
| `END_060` 潘多拉魔盒 | Step1：Lv.3 `WinOverkill` 进里屋；Step2：`LoseHeavyBust` 进厕所；Step3：正常回酒吧 | 严格按序置顶：`Seen == 0` → **`Spot 32 里屋挂画`**；`Seen == 1` → **`Spot 19 厕所挂画`**；`Seen == 2` → **`Spot 31 酒吧挂画`**（即死解锁） | 无 | 挑战模式或结局 7 已解锁时提示不适用 |
| `END_070` 心生地狱 | `WinNormal`（不吐碎片，收银+金钥匙） | 跳过 `呕吐之吻 + 阿斯莫德杏仁酒` 组合 | `CS_EVENT_120_00` 选「想封闭地狱」（缺碎片直通）；或 `CS_EVENT_220_00` 选「畏惧现实的痛苦」 | 只要未持有 `KEY_GODDESS_FRAGMENT` 即可稳定直通 |
| `END_080` 女神重临 | 阶段化：① 未解色欲之魂先打一次 Lv.3 `WinOverkill` 首夜；② 正常推进同时凑「色欲之魂 I」；③ `WinWithPukeyKiss` 吐碎片；④ Lv.4 `WinNormal` | ① 优先买 **`色欲之魂 I`**（置顶 100）；② 严禁第 3 次过夜、严禁第 3 个受诅咒灵魂、严禁第 3 幅挂画；③ 顺手收黑兔补硬币 | 三钥未齐选「想继续」。齐备后「想封闭地狱」→「吞下现实的痛苦」→ 终战获胜 → **「封闭地狱」** →「没问题」 | 仅缺吻时优先找杏仁酒及色欲之魂Ⅴ；资金不足时保留普通求胜路径 |
| `END_090` 失乐园 | 与 `END_080` 全流程相同 | 与 `END_080` 相同 | 仅终局改选 **「继续干杯」** →「没问题」 | 同 `END_080` |
| `END_100` 为地狱干杯 | 挑战模式 Lv.5 `WinNormal`（稳健优先防翻车） | 优先买强永久增幅/补币灵魂与黑兔；硬币充裕且当前构筑稳健时允许购买 `+5(400币)` / `+10(800币)` 跳关加速 | 进入挑战模式，冲至第 99 轮通关 | 若挑战模式未解锁，自动先插队完成前置主线结局 |

碎片阶段以每个饮酒分支的实际饮用者计算转嫁，零增醉也能登记。求解在本盘结束时评估跨手进度：模拟登记优先于待选杯、可发动和安全接近门槛。扣永久上限不获得精确到门槛的额外奖励。若直接到门槛会让梵在本手先爆表，可以保留能延续本轮的选项。此阶段 `winProb` 是目标效用，不是实际拿到碎片的概率。实盘仅以本轮原生技能记录切回普通求胜，进入终战另查三钥所有权。

### 2.4 全成就巡航模式（`targetEnding: 'auto_next_unowned'`）

按「前置成本最低 + 零互斥浪费」的拓扑顺序自动选取下一个未解锁结局：
1. **单局速收段**：`END_050`（自我亵渎）→ `END_040`（甜心已死）→ `END_000`（永劫沉沦）
2. **常规周目段**：`END_020`（重见繁星）→ `END_070`（心生地狱）→ `END_030`（极寒冰狱）
3. **里屋与彩蛋段**：首夜解色欲之魂 → 顺路完成 `END_060`（三联画）→ `END_010`（3 次过夜）
4. **真结局与终局挑战段**：`END_080`（女神重临）→ `END_090`（失乐园）→ `END_100`（挑战 99 关）

---

## 3. 外部零注入全自动执行器设计

所有输入执行封装在 C# 探针项目新增模块 `bridge/Dgr.Ue5Probe/Actuator/` 中，坚持**零 DLL 注入、零内存写入**，仅组合 `ReadProcessMemory` 闭环校验 + Win32 `SendInput`（硬件扫描码 `KEYEVENTF_SCANCODE` 与相对鼠标位移 `MOUSEEVENTF_MOVE`）。

### 3.1 离散界面闭环执行器（牌桌 / 选酒 / 梵诡 / 弹窗 / 对话）

- **设计原则**：优先使用 **键盘导航闭环（分辨率与 DPI 无关）**，绝不硬编码 1080p 屏幕像素坐标。
- **探针反馈源**（利用已反编译确认存在的 UE5 原生类）：
  - `BCS_ActorSelectionSubsystem`：读取当前高亮选中的桌面实体（左/中/右杯位、手牌槽位、桌面可点物）。
  - `BCS_ChoiceListWidget` / `UINav` 焦点组件：读取当前选项列表总数、选项文本/ID 与当前高亮索引 `CurrentFocusIndex`。
  - `BCS_DialogueTextWidget` / `BCS_ViewModel_MainGameDialogue`：读取是否处于等待翻页态（`WaitingForNext`）以及是否存在分支选择弹窗。
- **单步闭环协议**：
  1. 核对 `(phase, round, turn, seq, turnToken)` 与目标合法动作一致；
  2. 计算当前焦点到目标槽位的最短方向步进，发送单个扫描码方向键（间隔 `60~110ms` 拟人节奏，且在 `pet_play` 下略缓和以匹配观感）；
  3. 下一帧从内存验证焦点确实移动到了目标位；
  4. 发送确认键（`IA_MenuSelect` / `Enter` / `Space`），等待内存 `phase` / `turn` / `seq` / 弹窗状态产生预期跃迁；
  5. 若同一动作确认后 `1200ms` 内内存无状态跃迁，转入 L1 本地重试，重试仍无效则触发 **L2 视觉救场**（允许 LLM 改用归一化坐标点击）。
- **特殊子系统 ——「天堂地狱」转币 QTE（`DA_SkillItemV2_0008`）**：
  - M2 实施前先对 `BCS_CoinFlipAssetSubsystem` 对应执行函数做一次靶向反编译核验：
    - **情形 A（真时间窗判定）**：探针直接读取转币翻书/角度进度并在正面命中窗内精准发送确认键；
    - **情形 B（预随机动画展示）**：按常规确认流程放行；
    - **兜底**：若当前版本未能校准该子系统偏移，求解器在非必需场景自动降低该卡优先级，触发时走保守策略。

### 3.2 外部零注入 3D 酒吧自动跑点（`IMC_Search`）

本作探索场景为 **3 个完全固定的小型室内房间**（酒吧主厅、厕所、梵的里屋），35 个 `SpotId` 交互点与墙体、吧台、门框几何恒定不变。因此采用**「三室静态路网图 + 内存 30~60Hz 闭环转向 + 游戏原生准星命中确认」**：

1. **探针新增 3D 遥测结构（`SearchNavTelemetry`）**：
   - 玩家位置与朝向：`ABCS_SearchModeCharacter -> RootComponent -> RelativeLocation (X, Y, Z)`、`APlayerController -> ControlRotation (Pitch, Yaw)`、当前房间枚举（`BarMain | Restroom | FamRoom`）。
   - 交互点实体列表：`SearchModeSubsystem` 下所有激活的 `ABCS_InteractObject` / `ABCS_InteractObject_Rabbit`，提取 `SpotId`、世界坐标 `(X, Y, Z)`、是否可交互、是否已交互。
   - **原生准星命中锁**：直接读取玩家控制器/交互组件当前射线锁定的 `FocusedInteractObject` 指针（即屏幕正中已显示交互键提示的对象）——有了它就完全不需要手算复杂视锥遮挡！
2. **三室静态路网（`waypoints.json`）**：
   - 包含约 `25~40` 个校准路点（房间中心、吧台前后绕行点、厕所/里屋门框前后节点、各 `SpotId` 推荐站立点）及双向连通边（带「开门触发器」边标记）。
   - 提供独立只读采样命令 `Dgr.Ue5Probe.exe --record-waypoint <nodeId>`，实机走一圈 3 分钟即可精确录制全部坐标并落盘版本化配置。
3. **30~60Hz 闭环运动控制器**：
   - **路径规划**：由玩家当前坐标吸附最近可达路点，BFS/Dijkstra 算出到目标 `SpotId` 站立点的最短路点序列。
   - **平滑转向（P 控制器 + 死区 + 限速）**：计算目标水平偏航角误差 `ΔYaw = Wrap180(TargetYaw - CurrentYaw)`；当 `|ΔYaw| > 3°` 时按校准好的鼠标灵敏度换算系数发送小步 `MOUSEEVENTF_MOVE`（单帧限幅防镜头乱甩）；转向灵敏度在首次移动时自动做 1 次微幅标定（发 `+20px` 测真实 `ΔYaw` 即可自适应任何玩家的鼠标 DPI 与游戏内灵敏度！）。
   - **移动推进**：当 `|ΔYaw| < 25°` 时持续按住 `W`（大角差时先停步原地转身再走，避免弧线蹭墙）；进入路点半径 `< 35cm` 自动切换下一路点。
   - **精对准与交互**：到达目标站立点后停止移动，朝目标交互点 `(X, Y, Z)` 微调 `Yaw` 与 `Pitch`（必要时小幅螺旋扫视 `±12°`），**一旦内存读到 `FocusedInteractObject == TargetActor`** 立即松开移动键并轻点一次 `IA_Interact`；随后确认弹窗/对话出现即移交离散界面执行器。
   - **L1 卡墙自救**：按住 `W` 连续 `800ms` 且水平位移 `< 10cm` → 松开 `W` → 后撤 `250ms` + 向路点法线侧横移 `350ms` → 重贴最近路点重试（最多 2 次）；仍未脱困立即升级 **L2 视觉截屏救场**！

---

## 4. 多级异常兜底与 LLM 视觉截屏救场体系（核心韧性层）

为确保**任何环节出错都能安全收场、绝不死循环卡死或胡乱点击**，系统建立 **L0 → L4 五级韧性阶梯**，并把「**桌宠截屏看图 + LLM 视觉救场**」做为一等能力直接接入 Cortico 原生多模态通道。

```mermaid
stateDiagram-v2
    [*] --> L0_Normal: 探针/焦点/路网正常
    L0_Normal --> L1_LocalHeal: 焦点无变化 / 卡墙 / 切场景空指针
    L1_LocalHeal --> L0_Normal: 重试/绕障/重载成功
    L1_LocalHeal --> L2_VisualRescue: 本地重试耗尽 或 未知弹窗/未知阶段
    L0_Normal --> L2_VisualRescue: 桌宠主动巡检 / 偏移局部失配

    L2_VisualRescue --> L0_Normal: LLM看图救场后内存恢复已知态
    L2_VisualRescue --> L3_AdvisorDegrade: 救场超步数上限 / 模型无视觉 / 关键偏移失效
    L0_Normal --> L3_AdvisorDegrade: 大版本更新导致探针核心签名断链

    L3_AdvisorDegrade --> L4_CircuitBreaker: 进程退出 / 高危存档弹窗 / 连续失焦
    L2_VisualRescue --> L4_CircuitBreaker: 命中不可逆红线 / 人类急停
    L0_Normal --> L4_CircuitBreaker: 真人物理输入 / 急停热键 / 切屏失焦

    L4_CircuitBreaker --> L0_Normal: 人类排障后显式恢复
```

### 4.1 五级兜底阶梯定义

| 等级 | 名称 | 触发条件 | 处置动作 | 退出 / 升级条件 |
| :---: | :--- | :--- | :--- | :--- |
| **L0** | 零注入内存闭环主通道 | 探针、焦点、坐标、令牌全部正常 | 离散键盘闭环 / 3D 静态路网闭环全速运行 | 任一环节超时或失步 → L1 |
| **L1** | 本地确定性自愈 | ① 离散步进无响应；② 3D 卡墙（`800ms` 位移 `< 10cm`）；③ 切关 loading 瞬态空指针（`<= 6s`）；④ 鼠标灵敏度漂移 | 全松键短停重试（最多 2 次）、3D 后撤侧移绕障（最多 2 次）、切关静默重绑 Subsystem、重做 `20px` 偏航灵敏度标定 | 耗尽本地重试次数，或出现未建模 UI（如首次教程弹窗、标题页、结算卡死）→ L2 |
| **L2** | **LLM 视觉截屏救场** | ① L1 自愈失败；② `phase == unknown` 持续 `> 4s`；③ 某 UI 仅支持鼠标不支持键盘；④ 桌宠主动要求「看一眼画面」 | 立刻 `ReleaseAllHeldKeys()` 停住盲操 → **仅截取游戏客户区** → 通过 Cortico 原生 `BlobInput` 交给桌宠（LLM）看图 → LLM 调用 `dgr_screen_rescue` 下发受控单步救场动作 → 复核内存或再截 1 帧验证 | 内存恢复已知阶段/坐标即秒切回 L0；连续 `maxRescueSteps`（默认 `5` 步）未脱困或模型不支持视觉 → L3 / L4 |
| **L3** | 无痛模式降级 | 游戏大补丁导致关键内存偏移断链、模型无视觉能力且 L2 不可用、或目标结局前置不可达 | 立即关闭自动输入，**自动降级回 Phase 1 `advisor_watch` 只读参谋模式**（或仅切换路线规划目标），向桌宠汇报具体断链模块 | 用户更新偏移/手动排障后恢复，或进程异常退出 → L4 |
| **L4** | 硬熔断与人类接管 | 游戏进程退出、前台持续失焦、真人触碰键鼠、按下急停热键、命中「初始化存档」等高危界面、或 L2 超出救场步数上限 | 立即 `ReleaseAllHeldKeys()`，执行器锁定为 `Stopped`，发送一条中文事故电报（附最后 1 帧截图句柄与故障现场摘要），彻底交还控制权 | 仅允许人类手动解锁或口头指令重启 |

### 4.2 L2 视觉截屏救场的工程细节（安全、精准、贴合 Cortico 原生契约）

1. **隐私隔离的游戏窗口截屏（Game-Window-Only Capture）**：
   - C# 侧根据已绑定的游戏进程 `HWND` 只截取**游戏客户区矩形**（优先 `PrintWindow(PW_RENDERFULLCONTENT)`，对 DX12 兼容性不足时回退至窗口区域裁剪的 DXGI Desktop Duplication，并严格校验前景窗口为游戏本体，**绝不截取整块桌面或用户的其他隐私窗口**）。
   - 若窗口最小化或截出全黑帧（亮度方差为 0），直接判定截图无效并上报「游戏窗口被遮挡或最小化」，不发废图污染上下文。
   - 图片在内存中缩放至长边 `<= 1280px`、JPEG 质量 `80`（约 `80~150 KB`），通过本地回环协议传给 Cortico World，**不向工作区写入临时垃圾图片**。
2. **原生多模态透传（零造轮子）**：
   - World 侧通过 `host.modelFacts.accepts('image/jpeg')` 检查当前模型是否支持图片输入：
     - **支持视觉**：通过 `ToolOutcome.blobs`（工具调用）或 `EventEnvelope.blobs`（主动异常上报）附带 `{ bytes, mime: 'image/jpeg', name: 'dgr_rescue.jpg', fallbackText }` 原生进入模型上下文；
     - **不支持视觉（文本模型降级）**：Cortico 自动下发结构化 `fallbackText`（含最后有效阶段、坐标、最近 5 条事件、卡点原因），并直接升级 L3/L4 避免盲点。
3. **可选归一化坐标网格叠加（Set-of-Mark Grid Overlay）**：
   - 发给 LLM 的副本图（绝不改动游戏渲染）默认叠加淡色 `0.1 ~ 0.9` 十分位坐标网格线与边缘刻度，让视觉模型报出 `click_norm(nx, ny)` 时定位误差压到 `<= 2%`，显著提高点掉陌生弹窗/按钮的一次成功率。
4. **受控救场原语（`dgr_screen_rescue` 工具，`barrierAfter: true`）**：
   - **只读查看**：`action: 'capture'` — 随时可用（哪怕硬件锁未开），返回游戏窗口截图 + 内存诊断摘要（受冷却节流，默认最短间隔 `3s`，防循环刷图烧 token）。
   - **受控救场动作**（仅在硬件锁已开 + 处于救场或 `pet_play` 态时放行，每步必须绑定 `rescueToken`）：
     - `press_key`：白名单按键（`Enter` / `Escape` / `Space` / `E` / `W/A/S/D` / `Up/Down/Left/Right` / `Tab`）单次点按；
     - `hold_move`：受限短走（`W/A/S/D`，时长硬上限 `100 ~ 1200ms`，专用于 3D 帮走出卡墙死角）；
     - `turn_view`：受限视角微调（`deltaYaw: -90..90`、`deltaPitch: -45..45`，专用于 3D 寻找门框或对准物品）；
     - `click_norm`：游戏客户区归一化相对点击（`nx, ny ∈ [0.02, 0.98]`，严禁点标题栏关闭叉号与窗口外区域），执行前经过红线区域过滤；
     - `give_up_to_human`：LLM 自己看完图确认属于无法自动处理的情况（例如需要玩家输入、遇到存档重置确认、或严重 Bug），主动熔断并礼貌呼叫玩家接手。
   - **硬预算防烧钱死循环**：每次异常触发 L2 后，单轮最多允许执行 `maxRescueSteps = 5` 步（可在配置中调整 `1..10`），每次动作后自动等待 `450ms` 再核对探针内存；若内存恢复正常立即退出 L2 回归 L0，若 5 步后仍未恢复则强制熔断到 L4！

### 4.3 全链路组件级 Fallback 清单（覆盖所有非视觉故障）

| 组件 | 潜在故障 | 专属 Fallback 策略 |
| :--- | :--- | :--- |
| **UE 5.8 内存探针** | 游戏小版本更新导致固定偏移变动 | 优先按函数/结构特征码（AOB Pattern）动态重定位 `GWorld` 与 Subsystems；若单字段断链，标记该子模块降级并切入 L2 视觉或 L3 参谋，不崩溃主进程 |
| **11 结局路线器** | 目标结局本局已不可达（如没币刷阿斯莫雷托、已持 3 诅咒魂却目标 `END_020`） | 自动执行**战术子目标重规划**（改先攒币过关或提示需重开周目），绝不在原地死等不可能出现的牌 |
| **Expectiminimax 求解器** | 遇到极端未建模梵诡组合或未知新版本酒诡卡 | 安全回退到保守启发式期望估值（避开高爆杯风险）并标注 `riskTag: 'heuristic_fallback'`，同时在日志记录未知 ID |
| **WebSocket / LLM 通信** | `pet_play` 下用户设了 `wait_forever`，但网络断开或 LLM 输出非法 `actionId` | ① 非法 `actionId` / 过期 `turnToken`：拒绝执行并回传合法白名单让桌宠自纠；② WebSocket 断连超 `5s`：强制松键挂起执行器，绝不无主运行 |
| **3D 导航执行器** | 某玩家鼠标灵敏度或 FOV 与默认值差异巨大 | 首次转向自动发微幅 `+20px` 测试脉冲并测量真实 `ΔYaw` 自适应标定比例系数；单向转角持续超限自动切换小步长阻尼模式 |
| **视觉救场通道本身** | 模型为纯文本模型，或游戏被遮挡导致截黑屏 | 自动检测黑屏/无视觉能力，跳过无效图像调用，输出结构化 `fallbackText` 诊断文本并安全降级至 L3/L4 通知人类 |

---

## 5. 安全护栏体系（6 道硬防线）

1. **双锁硬件授权模型**：
   - 新增配置 `worlds.dgr.allowAutopilotInput`（`boolean`，默认 **`false`**，标 **`'x-warning': true`**，热生效）。
   - **铁律**：该开关**只能由用户在设置界面手动开启**，LLM 调 `dgr_autopilot` 绝无权修改。未授权时，桥接层直接拒收一切 `SendInput` 动作（包括视觉救场点击），仅允许只读参谋、路线规划与只读截屏。
2. **强前台窗口与进程锁**：
   - 每次调用 `SendInput` 前实时校验 `GetForegroundWindow()` 的进程 PID 严格等于已附着的 `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe`，且处于非系统设置/非初始化存档界面。
   - 一旦切屏或游戏失焦，**第一时间执行 `ReleaseAllHeldKeys()`** 并切换至 `Paused_FocusLost`，彻底防止 `W` 键或方向键粘连泄漏到浏览器/聊天窗口。
3. **毫秒级真人接管（Human Override + 急停热键）**：
   - 执行器发出的每一条 `SendInput` 事件都携带专属非零签名 `dwExtraInfo = 0x44475232`（`'DGR2'`）。
   - 通过轻量低级钩子监听系统键鼠输入：凡是 `dwExtraInfo != 0x44475232` 的真实物理鼠标移动（超防抖阈值 `> 12px`）或真实物理按键，**瞬间松开所有合成按键并将托管挂起为 `Paused_HumanTakeover`**，绝不和用户抢鼠标。
   - 提供可配全局急停热键（默认 **`F8`**，支持在配置里改键），随时一键暂停/恢复托管。
4. **状态令牌与防重放（Action Token + Epoch Guard）**：
   - 每条下发动作严格绑定 `(phase, round, turn, seq, turnToken)`；按键落地前做二次内存校验，一旦画面跃迁或动画锁未放行立刻作废，杜绝连点误选。
5. **不可逆与偏航红线硬拦截**：
   - 永久拉黑「初始化存档 / 清除进度」相关菜单节点与确认操作（包括 L2 视觉救场期间若内存检测到处于设置/重置弹窗也一并硬阻断）。
   - **目标对齐红线**：当 `targetEnding` 已设定时：
     - 目标 `!= END_030` 时禁止购买第 3 个受诅咒灵魂；
     - 目标 `!= END_010`（且色欲之魂已解锁）时禁止触发第 3 次过夜；
     - 目标 `!= END_060` 时禁止交互第 3 幅挂画；
     - 若 `pauseBeforeEndingChoice == true`（可选开启，默认 `false`），在结局最终分支对话前自动暂停等待用户确认。
6. **异常熔断与松键兜底（Finally Guarantee）**：
   - 桥接进程注册 `AppDomain.ProcessExit`、`Console.CancelKeyPress` 与全局 `try/finally` 守卫：无论正常暂停、切屏、异常抛出还是进程被杀，均确保立即释放所有曾按下的虚拟键（`W/A/S/D/Shift/Ctrl/Arrows/MouseButtons`）。

---

## 6. 配置、工具与协议变更清单

### 6.1 `src/config.ts` 新增 / 扩展配置项

| 配置键（`worlds.dgr.*`） | 类型与默认值 | 热生效 | 风险标记 | 说明 |
| :--- | :--- | :---: | :---: | :--- |
| `bridgeMode` | `'advisor_watch' \| 'pet_play' \| 'solver_autopilot' \| 'soul_takeover'`（默认维持现有兼容值或新用户推荐 `'advisor_watch'`） | 是 | — | 四模式热切换 |
| `allowAutopilotInput` | `boolean`，默认 **`false`** | 是 | **`x-warning`** | 硬件级零注入键鼠输入总授权锁（仅用户可改） |
| `targetEnding` | `'none' \| 'auto_next_unowned' \| 'END_000' .. 'END_100'`，默认 `'none'` | 是 | — | 11 结局路线规划目标 |
| `petTimeoutPolicy` | `'wait_forever' \| 'solver_fallback'`，默认 **`'wait_forever'`** | 是 | — | `pet_play` 下桌宠超时策略（默认纯等桌宠不代打） |
| `pauseBeforeEndingChoice` | `boolean`，默认 **`false`** | 是 | — | 结局最终分支前是否暂停确认（默认全自动直接播完） |
| `enableVisualRescue` | `boolean`，默认 **`true`** | 是 | — | 是否允许异常时自动截游戏窗口交由 LLM 视觉救场 |
| `maxRescueSteps` | `integer (1..10)`，默认 **`5`** | 是 | — | 单次异常窗口内视觉救场最大连续步数 |
| `emergencyStopHotkey` | `string`，默认 `'F8'` | 是 | — | 全局一键急停/恢复热键 |

### 6.2 `src/tools.ts` 新增工具声明草案

1. **`dgr_autopilot`**（`tags: ['act']`）
   - 参数：`mode?`（`'advisor_watch' | 'pet_play' | 'solver_autopilot'`）、`targetEnding?`（`'none' | 'auto_next_unowned' | 'END_000'..'END_100'`）、`paused?`（`boolean`）。
   - 行为：未开 `allowAutopilotInput` 时仅更新 `targetEnding` 并在回执中明确提示硬件输入锁未开启；已开锁时实时向桥接下发模式与目标更新。
2. **`dgr_screen_rescue`**（`tags: ['read', 'act']`，`barrierAfter: true`）
   - 参数：`action`（`'capture' | 'press_key' | 'hold_move' | 'turn_view' | 'click_norm' | 'give_up_to_human'`）、`rescueToken?`、`key?`、`durationMs?`（`100..1200`）、`deltaYaw?`（`-90..90`）、`deltaPitch?`（`-45..45`）、`nx?` / `ny?`（`0.02..0.98`）、`showGrid?`（默认 `true`）、`reasonZh?`。
   - 返回：`ToolOutcome { text, blobs?: [JPEG BlobInput] }`，每次操作后自动附带更新后的内存态或复核截图。

### 6.3 `src/protocol.ts` 桥接协议增量（向后兼容 v1 → v2 字段扩展）

- `welcome` / `config_sync`：新增 `targetEnding`、`allowAutopilotInput`、`petTimeoutPolicy`、`pauseBeforeEndingChoice`、`enableVisualRescue`、`maxRescueSteps`、`emergencyStopHotkey`。
- `state`：新增 `endingPlan`（当前目标结局、阶段说明、下一步动作与 `tacticalObjective`）、`autopilotStatus`（`idle | running | paused_human | paused_focus | visual_rescue | degraded | stopped`）、`navTelemetry`（仅探索态下发：当前房间、目标 `SpotId`、剩余距离）。
- 新增消息对：
  - `rescue_request`（Bridge → World）：附带 `rescueToken`、`reasonCode`、`diagnosticZh`、`screenshotBase64`（可选）与已用步数。
  - `rescue_command`（World → Bridge）：下发 `capture` 或受控救场原语。
  - `rescue_result`（Bridge → World）：返回执行状态、最新内存摘要与复核截图。

---

## 7. UE 5.8 探针偏移与键位核实清单（诚实区分已验证 vs 待验证）

> 以下原生 C++ 偏移与地址均直接提取自正版 `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe` v1.0.0（UE `5.8-CL-58902052`，ImageBase `0x140000000`）的 `FClassParams` / `FPropertyParamsBase` 反射表与 x64 机器码反汇编；键位映射与抛硬币 QTE 规则均直接解包自 `Bacchus-Windows.utoc/.ucas` 内的 cooked Zen `.uasset`（Oodle 解压），**零盲猜**。

### 7.1 Phase 1 已核实可直接复用基线

- 详见 [DGR_INTERNALS.md](./DGR_INTERNALS.md)（`GNamePool` RVA `0x8848980`、`GUObjectArray` RVA `0x8916980`、`FUObjectItem` 步长 `0x18` 且 `UObject*` 在 `+0x08`、`UBCS_MainGameSubsystem`、牌桌/酒瓶池/梵诡/54 灵魂/黑兔/过夜次数/色欲之魂/三联画/摔死标志、`UBCS_SaveGame` 与 `UnlockedEndings`）。

### 7.2 M2 离散界面、焦点与对话偏移（v1.0.0 反编译 100% 核实）

| 类名（`FClassParams`） | 字段 / 方法 | 类型 | 偏移 | 实证依据与 M2 闭环用途 |
| :--- | :--- | :--- | :--- | :--- |
| **`UBCS_ActorSelectionSubsystem`** (`0x14783C010`) | `RegisteredActors` | `TMap<AActor*, ...>` | `+0x068` | 当前桌面已注册可选杯/卡/交互体集合 |
| | `SelectedActor` | `AActor*` | **`+0x0B8`** | `GetSelectedActor` (`0x144CCD640`) 直接读取；判定当前高亮桌杯/酒诡卡 |
| | `SubsystemHoveredActor` | `AActor*` | `+0x0C0` | 鼠标悬停交互体 |
| | `DefaultActor` | `AActor*` | `+0x0C8` | 默认焦点交互体 |
| | `CurrentInputMode` | `uint8` (`EBCS_SelectionInputMode`) | **`+0x0D0`** | `GetCurrentInputMode` (`0x144CCD0B0`)；区分键盘导航 vs 鼠标选择模式 |
| | `bSelectionEnabled` | `bool` | **`+0x0FA`** | `IsSelectionEnabled` (`0x144CCE780`：`movzx eax, byte ptr [rcx+0xfa]`)；**关键动画/选择输入门禁** |
| **`UUINavPCComponent`** (`0x14781C540`) | `ActiveWidget` / `ActiveSubWidget` | `UUINavWidget*` × 2 | **`+0x0C0` / `+0x0C8`** | **UI 焦点总入口**：当前接管键盘导航的根/子弹窗（选酒架、梵诡、灵魂列表、设置/确认弹窗） |
| | `bAllowDirectionalInput` | `bool` | **`+0x0DA`** | `AllowsDirectionalInput` (`0x144C8C280`) |
| | `bAllowSelectInput` | `bool` | **`+0x0DB`** | `AllowsSelectInput` (`0x144C8C2E0`) |
| | `bAllowReturnInput` | `bool` | **`+0x0DC`** | `AllowsReturnInput` (`0x144C8C2A0`) |
| | `bAllowSectionInput` | `bool` | **`+0x0DD`** | `AllowsAllMenuInput` (`0x144C8C230`) 对 `+0x0DA..+0x0DD` 四字节做 AND 判定 |
| | `bWaitingForInputCooldown` | `bool` | **`+0x0E3`** | `IsWaitingForInputCooldown` (`0x144C90190`)；防连点节流必读标志 |
| | `PC` / `CurrentInputContext` / `CurrentInputType` | `APlayerController*` / `UInputMappingContext*` / `uint8` | `+0x0E8` / `+0x1C8` / `+0x378` | 核验当前活跃 IMC 与输入设备模式 |
| **`UUINavWidget`** (`0x147820D70`) | `FirstComponent` / **`CurrentComponent`** | `UUINavComponent*` × 2 | `+0x350` / **`+0x358`** | **`+0x358` 即当前高亮焦点按钮指针**；另有 `HoveredComponent +0x360`、`SelectedComponent +0x368` |
| | `ChildUINavWidgets` / `ParentWidget` / `OuterUINavWidget` / `UINavPC` | `TArray` / 指针 × 3 | `+0x3F8` / `+0x408` / `+0x410` / `+0x418` | 嵌套弹窗层级遍历 |
| **`UUINavComponent`** (`0x1478275C0`) | `NavButton` / `NavText` / `NavRichText` / `ParentWidget` | 指针 × 4 | `+0x328` ~ `+0x340` | 按钮内部控件引用 |
| | **`ComponentText`** | `FText` | **`+0x418`** | 当前按钮显示文案（用于二次核验选项文本、防止错位误点） |
| **`UBCS_ChoiceListWidget`** (`0x1478A06F0`, 继承 `UUINavWidget`) | `bAllowCancel` / `ChoicePanel` | `bool` / `UPanelWidget*` | `+0x588` / `+0x590` | 灵魂三选一、结局对话分支等列表弹窗 |
| | **`ChoiceButtons`** | `TArray<UUINavComponent*>` | **`+0x5F0`** | `GetChoiceCount` (`0x144E4AF50`) 直接读取 `+0x5F8`（`ArrayNum`）；比对 `CurrentComponent (+0x358) == ChoiceButtons[i]` 即得当前高亮索引 `0..N-1` |
| | `HelpNavButtons` / `HelpButtons` | `TArray` × 2 | `+0x600` / `+0x610` | 帮助按钮列表（导航时需与正式选项区分） |
| **`UBCS_HandChoiceWidget`** (`0x1478ECC20`, 继承 `UUINavWidget`) | `bReturnPressesLeft` | `bool` | `+0x560` | 选酒架（就是它了 vs 花币更改）/ 梵诡更改 / 查牌二选一弹窗 |
| | **`NavButtonLeft` / `NavButtonRight`** | `UUINavComponent*` × 2 | **`+0x568` / `+0x570`** | 比对 `CurrentComponent (+0x358)` 与左右按钮指针，100% 确定当前高亮是「确认」还是「更改」 |
| | `HandCheckButton` / `SoulTrickNav` / `BottleNavButtons` / `HandCheckNav` | 指针 / `TArray` | `+0x5B8` / `+0x608` / `+0x610` / `+0x658` | 查牌与酒瓶焦点导航节点 |
| **`UBCS_DialogueSubsystem`** (`0x1478A0AD0`, **权威对话状态源**) | **`WaitingForNext` 集合** | `TSet<TWeakObjectPtr<UObject>>`（`TSparseArray`） | **`+0x0C8`** | `IsWaitingForNext` (`0x144DE0420..0x144DE05FF`) 实证：遍历 `+0x0C8` 有效槽位（`NumBits` 在 `+0x0F0`）并校验 `FWeakObjectPtr::IsValid` (`0x141505050`)，任一有效即返回 `true`（可按翻页键） |
| | `CurrentDialogueText` / `CurrentDialogueRequest` | `FText` / `FBCS_DialogueRequest` | `+0x138` / `+0x148` | 当前台词与请求结构体 |
| | **`bDialogueVisible`** / **`DialogueRequestId`** | `bool` / `int32` | **`+0x199` / `+0x19C`** | `IsDialogueVisible` (`0x144CF7C10`)；用于判断对话框是否打开及台词是否翻到新一句 |
| **`UBCS_DialogueTextWidget`** (`0x1478A40A0`) & **`UBCS_ViewModel_MainGameDialogue`** (`0x14791E5A0`) | `TextBlock_1Line` ~ `TextBlock_2Line_Size_1`；VM `DialogueText` / `1stLine` / `2ndLine` / `bIsMultiLine` | UMG 指针 × 6；`FText` × 3 + `bool` | Widget `+0x328..+0x350`；VM `+0x068/+0x078/+0x088/+0x098` | 注：`DialogueTextWidget` 仅为纯显示层，翻页门禁统一读 `UBCS_DialogueSubsystem`（`+0x199` / `+0x0C8`） |
| **安全护栏专用模态弹窗** | `UBCS_SettingConfirmDialog` (`0x1478DA9F0`) | `YesButton` / `NoButton` / `MessageText` / `bModalWhileOpen` | `+0x578` / `+0x580` / `+0x588` / **`+0x591`** | **第 5 道护栏红线**：一旦 `ActiveWidget` 为本类且 `bModalWhileOpen == true`，立即硬阻断确认键，杜绝误点「初始化存档」 |
| | `UBCS_GameMenuWidget` (`0x1478F90A0`) | `SettingButton` / `TitleButton` / `QuitButton` / `BackButton` | `+0x618` / `+0x620` / `+0x628` / `+0x630` | 识别是否误开系统菜单（仅允许按 `BackButton` / `Escape` 安全退回） |
| | `UBCS_DifficultySelectDialog` (`0x1478AF360`) | `Card_Normal` / `Card_Hard` / `SelectedDifficulty` | `+0x5C0` / `+0x5C8` / `+0x5F0` | 识别开局难度选择弹窗 |

### 7.3 抛硬币与「天堂地狱」QTE 机制（`WB_CoinFlip` / `WB_PaperFlipbook` 100% 实证）

- **结构定位**：`UBCS_CoinFlipAssetSubsystem`（`0x1478ABCE0`）本身无 `UProperty`（纯资产加载缓存），其配置资产类为 `UBCS_CoinFlipAssetSettings`（`0x1478AB840`：`Flipbooks +0x038`、`ResultTextureFront +0x088`、`ResultTextureBack +0x0B0`、`CoinFlipWidgetClass +0x0D8`、`CoinFlipResultWidgetClass +0x100`）。
- **核心发现（真·实时帧判定 QTE，非后台随机数）**：
  1. 先手掷硬币（`GA_MainGameState_CoinFlip`）与「天堂地狱」酒诡（`GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip`）均生成 `WB_CoinFlip_C`（内嵌 `WB_PaperFlipbook_C`，维护当前帧 `int32 Counter`），并调用 `WaitNextInput` 等待玩家按 `IA_Common_Next`（`Enter / SpaceBar / LeftMouseButton`）拍停，随后调用 `WB_CoinFlip_C::IsCurrentFront?()` 判定正反面。
  2. 4 档速度翻转动画 `PF_COINFLIP_A_1212_0..3` 均为 **18 帧循环**（帧索引 `0..17`），实证帧率依次为 **`60 / 40 / 24 / 12 FPS`**（另默认 `PF_COINFLIP_A_1212` 为 `24 FPS`）。
  3. 反编译 `WB_CoinFlip.uasset` Kismet 字节码（`file+0x1DF4 / 0x1E24`）实证判定公式：
     - **`IsFront == true`（正面）**：`0 <= Counter <= 5` 或 `Counter >= 15`（占 `9 / 18 = 50%` 帧窗口）；
     - **`IsFront == false`（反面）**：`6 <= Counter <= 14`（占 `9 / 18 = 50%` 帧窗口）。
  4. 反编译 `GA_SkillEffect_SelectGlass_ChangeDrinkByCoinflip.uasset` 的 `EX_SwitchValue (0x69)` 双重交叉实证（饮品 + 音效）：
     - **`IsFront == true`（正面 / 天堂）** → 变为 **`DA_Drink_0030`（水，`-3°`）**（音效 `Trick_HeavenHell_Water`）；
     - **`IsFront == false`（反面 / 地狱）** → 变为 **`DA_Drink_0040`（地狱生命之水，`+9°`）**（音效 `Trick_HeavenHell_Spirytus`）。
  5. 若已激活固定正面酒诡标签 `Bacchus.SkillEffect.CoinFlip.FixResult.Front`（`GA_SkillEffect_FixCoinFlipResult`），无论拍停在何帧均强制判定为正面。
- **动态属性待核项**：因 `WB_CoinFlip_C` 与 `WB_PaperFlipbook_C` 属 Blueprint 生成类，其运行时 `Counter` / `FlipbookAnimation` 属性偏移需在 M2/M4 通过 UE 5.8 `UStruct::ChildProperties` 动态解析或在首次实机掷硬币时记录（M2 常规开局掷硬币可先直接拍 `Enter`，M4 再按实机延时补偿精确狙击正面/反面帧）。

### 7.4 默认键盘映射表（从 cooked Zen `IMC_*` / `IC_UINav` 实证解析）

| InputMappingContext | InputAction | 默认键盘键位（实证） | 默认手柄键位（参考） | 适用场景与 M2 执行器注意 |
| :--- | :--- | :--- | :--- | :--- |
| **`IMC_Common`** | `IA_Common_Next` | **`Enter`**, **`SpaceBar`**, **`LeftMouseButton`** | `Gamepad_FaceButton_Bottom` | 推进对话、拍停抛硬币、通用确认 |
| | `IA_Select_Up` | **`W`**（**未绑 `Up` 方向键！**） | `DPad_Up`, `LeftStick_Up` | 桌面对象向上切换 |
| | `IA_Select_Down` | **`S`**, `Down` | `DPad_Down`, `LeftStick_Down` | 桌面对象向下切换 |
| | `IA_Select_Left` | **`A`**, `Left` | `DPad_Left`, `LeftStick_Left` | 桌面选杯/选卡向左切换 |
| | `IA_Select_Right` | **`D`**, `Right` | `DPad_Right`, `LeftStick_Right` | 桌面选杯/选卡向右切换 |
| | `IA_MouseMove` | `Mouse2D` | — | 鼠标悬停切回（托管期间严禁无故晃鼠标） |
| **`IMC_MainGame`** | `IA_Interact` | **`Enter`**, **`SpaceBar`** | `Gamepad_FaceButton_Bottom` | 桌面交互/选定杯或卡 |
| | `IA_Look` / `IA_LookGamepad` | `Mouse2D` | `Gamepad_Right2D` | 桌面微调视角 |
| **`IMC_Menu`** 与 **`IC_UINav`**（二者键位完全一致） | `IA_MenuUp` / `IA_MenuDown` | **`W`** / **`S`**（**未绑方向键！**） | `DPad_Up` / `DPad_Down` | 灵魂列表、对话分支、菜单上下移动 |
| | `IA_MenuLeft` / `IA_MenuRight` | **`A`** / **`D`**（**未绑方向键！**） | `DPad_Left` / `DPad_Right` | 选酒架/梵诡二选一左右切换 |
| | `IA_MenuSelect` | **`Enter`**, **`SpaceBar`** | `Gamepad_FaceButton_Bottom` | 确认高亮按钮 |
| | `IA_MenuReturn` | **`Tab`**, **`Escape`** | `Gamepad_FaceButton_Right` | 取消/返回上一级（**推荐优先用 `Tab`**，避免误触设置菜单） |
| | `IA_MenuNext` / `IA_MenuPrevious` | **`E`** / **`Q`** | `RightShoulder` / `LeftShoulder` | 分页/标签页切换 |
| **`IMC_Search`**（M3 酒吧探索） | `IA_Move` | **`W/A/S/D`**, `Up/Down/Left/Right` | `Gamepad_Left2D` | 3D 第一人称行走 |
| | `IA_Interact` | **`E`**, **`SpaceBar`**, **`Enter`** | `Gamepad_FaceButton_Bottom` | 与灵魂/黑兔/门/三联画交互 |
| | `IA_Look` | `Mouse2D` | `Gamepad_Right2D` | 3D 水平/垂直转向 |
| **`IMC_SettingMenu`** | `IA_OpenSettingMenu` | **`Escape`**, **`O`** | `Gamepad_Special_Right` | 打开/关闭设置与暂停菜单（**防误触：托管期间切勿滥发 `Escape`/`O`**） |

> **关键工程结论（避免两大实机暗坑）**：
> 1. **`IMC_Menu` / `IC_UINav` 完全没有绑定上下左右方向键**，且 `IMC_Common` 的向上选择也只绑了 `W` 未绑 `Up`！因此 M2 离散执行器必须全链路统一使用 **`W / A / S / D`** 导航 + **`Enter`**（或 `SpaceBar`）确认。
> 2. `Escape` 同时绑定了 `IMC_SettingMenu::IA_OpenSettingMenu` 与 `IMC_Menu::IA_MenuReturn`；在需要返回/取消弹窗时优先发送 **`Tab`**，避免在过渡帧意外弹出系统菜单。

### 7.5 M3 3D 酒吧探索偏移核实进度（提前已验证 vs 仍待实机校准）

- **已从 `Shipping.exe` 反射表提前 100% 核实**：
  - `AActor::RootComponent`（`USceneComponent*`）：**`+0x1B8`**（`0x146D717E0`）
  - `USceneComponent::RelativeLocation`（`FVector`，3×`double`）：**`+0x148`**（`0x146E5E570`；相邻 `RelativeRotation +0x160`、`RelativeScale3D +0x178`，注意区别于旧版 UE5 的 `+0x110/+0x128`）
  - `AController::ControlRotation`（`FRotator`，3×`double`）：**`+0x320`**（`0x146E886A0`）
  - `UBCS_SearchModeCharacter`（`0x1478E71C0`）：`AbilitySystem +0x678`、`SearchModeCharacterDataAsset +0x680`、`CameraRotationSpeedRate +0x688`（`float`）、`SteamNativeBridge +0x690`
  - `UBCS_InteractObject_Rabbit`（`0x1478CA970`）：`InteractBox +0x418`、`AppearOn +0x438`、`RequiredKeyItemID +0x43C`、`bFaceCamera +0x480`
- **仍需进入 M2/M3 实机阶段校准（未核实绝不写死）**：
  1. Blueprint 类 `WB_CoinFlip_C` / `WB_PaperFlipbook_C` 的 `Counter` 运行时属性偏移（建议通过 UE 5.8 `UStruct::ChildProperties` 动态解析后在 M4 实机验证）；
  2. 探索模式下准星当前聚焦交互体（`FocusedInteractObject`）在搜索角色 / 射线检测组件中的具体指针链；
  3. 三室静态路网 `waypoints.json` 的实机逐点坐标录制与无碰撞实测。

---

## 8. 分阶段实施路线与验收门禁（M1 → M4）

| 里程碑 | 交付范围 | 独立验收标准（DoD） |
| :--- | :--- | :--- |
| **M1：11 结局双层求解器** | `EndingRoutePlanner` + 5 种 `TacticalObjective` + `auto_next_unowned` 巡航 + `dgr_autopilot`（先支持目标设定与参谋联动） | 纯 C# 新增结局路线与 5 战术目标全量单测全绿；现有 56 项 C# 单测 + 19 项 TS 测试零回归；Phase 1 参谋模式立即可按选定结局动态指路（含反转诅咒魂、提示刷 Overkill/呕吐之吻） |
| **M2：离散执行器 + 6 道护栏 + L2 视觉救场** | 校准焦点/对话偏移 + 零注入键盘闭环 + 6 道安全护栏 + `pet_play` / `solver_autopilot` 双轨热切 + 隐私客户区截屏与 `dgr_screen_rescue` | ① 实机连续打完完整牌局（含选酒、打酒诡、换梵诡、灵魂弹窗、结局对话）；② 切屏/动鼠标/按 `F8` 100ms 内全松键挂起；③ 人为弹出陌生教程/设置界面时自动触发 L2 截屏，桌宠看图成功救回 L0 |
| **M3：3D 酒吧外部零注入跑点** | 校准玩家/交互点坐标与 `FocusedInteractObject` + 录制三室 `waypoints.json` + 转向自标定与卡墙自救 + 3D L2 视觉脱困联动 | 实机全自动从吧台出发依次访问灵魂、黑兔、里屋门（Spot 2）、厕所门（Spot 15）、三联画（Spot 32/19/31）并成功交互；人为卡死角时 L1 自救或 L2 视觉脱困成功率达标 |
| **M4：全结局联调与发版门禁** | 「天堂地狱」QTE 核验 + 典型结局端到端跑通（含 `pet_play` 与 `solver_autopilot` 实机切换）+ 文档同步 | C# Release 零警告编译 + 全量单测全绿 + `pnpm run verify` / `pnpm run sim` / `audit-unnori-dev.mjs`（0 errors, 0 warnings, `ENV_PROMPT <= 200 tok`, `Tools <= 1200 tok`）全量通过 |

<!-- Owner: ShippingProfile, Ue5Offsets, BridgeSession -->
# 《酒鬼女神的酒诡》内部符号核对表（`ShippingProfile` / `Ue5Offsets`）

> **构建范围**：v1.0.0 为机制与字段基线；v1.0.1.3088 已静态核对桥接入口和关键字段，详见 §3.1。  
> **基线依据**：2026-12-08 基于正版安装包（Steam AppID `4150720`）只读解包 `.pak` (v12) + `.utoc` (v8) / `.ucas`（无加密，Oodle Kraken 压缩）、UE5 反射元数据，以及 **Ghidra 12.1.4 对 618 个 `/Script/Bacchus` 原生 C++ 核心函数的定向反编译（Pass-1 424/424 + Pass-2 194/194）** 实证填实。  
> **铁律**：所有游戏侧 Bridge / 求解器代码**必须严格引用本表经实证核实过的真实类型、字段、偏移与规则数值**（含源码自身拼写怪癖，如 `DA_Fam_SelectGrassAlgorithm`、`BP_GrassPlacementHandler`、`FamSkilllAbility`）；未核实项严禁臆造。  
> **合规红线**：本表仅记录符号、机制参数与资产路径索引，**零搬运**游戏图片、视频、音频及完整剧情台词文本。

---

## 1. 运行时与依赖基线

| 项目 | 实测确认值 | 来源 |
| :--- | :--- | :--- |
| Steam AppID | `4150720`（*Drunken Goddess Reflux* / *PUKEY GODDESS SHOT TRICK*；Demo AppID `5253020`） | Steam / `DefaultGame.ini` |
| 游戏版本与厂商 | `1.0.0`、`1.0.1.3088` / `Alliance Arts Inc.` | `DefaultGame.ini` / PE VersionInfo |
| 内部开发代号 | **`Bacchus`**（C++ 模块 `/Script/Bacchus`，类前缀 `ABCS_` / `UBCS_` / `EBCS_` / `FBCS_`） | `Shipping.exe` & `.utoc` |
| 游戏引擎与架构 | **Unreal Engine 5.8（Win64 x64 Shipping）** | PE VersionInfo |
| 引擎精确版本 | `++UE5+Release-5.8-CL-58902052` | `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe` |
| 渲染管线 | D3D12（着色器 `PCD3D_SM5`），无反作弊驱动/DLL | `Binaries/Win64` & `.pak` |
| 打包与加密状态 | **完全未加密、未签名**：`.pak` v12（`encryptedIndex=false`, 4,632 文件）+ `.utoc` v8 / `.ucas`（`EncryptionKeyGuid=0`, `ContainerFlags=0x09` 即 `Compressed\|Indexed`, 5,363 资产），压缩算法为 Oodle Kraken | `.pak` & `.utoc` 头部解析 |
| 关键插件与架构 | **GAS（`GameplayAbilities`）+ `GameplayMessageRouter` + `ChobiScript` + `LocalizeSystem` + `PaperZD` + `SteamInputBridge` + `UINavigation`** | `.uproject` / `Shipping.exe` |
| 推荐 Wave 1 接入路线 | **纯读轻探针方案（二选一）**：① **x64 C++ Proxy DLL（`version.dll` / `dwmapi.dll`，复用 `proxy_x64.asm`）直接读 `GUObjectArray` + `ABCS_MainGameDirector` 内存快照并推本地 WebSocket**；或 ② **外部零注入只读进程探针（`ReadProcessMemory` 扫描 `GUObjectArray`）**（注：UE 5.8 极新，现成 UE4SS 可能尚未适配 5.8 UObject 布局，自研轻探针可控性最高） | 引擎版本与符号偏移实测 |

---

## 2. 发售当晚 7 项核心机制实证核对表

对应 [DESIGN_DRAFT.md](./DESIGN_DRAFT.md) §5 的 7 个占位开关：

- [x] **开关 1 · 引擎与注入路线**：**UE 5.8 Win64 Shipping**（非 Unity），核心玩法全部为高规整 C++ `/Script/Bacchus` + GAS；`GUObjectArray` 与全部核心字段偏移已定位，推荐 **UE5 x64 轻探针（Proxy DLL 或外部只读内存探针）** 直接读 `ABCS_MainGameDirector` 状态并走既有 `ws://127.0.0.1` JSON 协议。
- [x] **开关 2 · 爆表边界条件**：实证 `UBCS_DrinkerStatusComponent::WouldBustOnDrink`（`0x144DA8FD0`）采用 **`max(0, AlcoholCurrent + delta) >= AlcoholMax`**（指令 `cmovs` 零截断 + `setge`），即 `LethalCondition = GreaterOrEqual`，且下限归零不出现负醉酒度。另有 **超醉（Overkill）** 机制（`IsFamOverkill`）：`AlcoholCurrent - AlcoholMax >= OverkillAlcoholMargin`（默认 `>= 10`）且玩家未爆表。
- [x] **开关 3 · 选杯指向机制**：**每回合桌面 3 只杯，通过抛硬币决定先手，双方各选 1 只杯自己喝（同时干杯结算）**，并非恶魔轮盘式指定对方喝（`AllowSelfTargetChoice = false`）；但玩家可用酒诡卡改写流程：**双杯双饮**（自己选 2 杯）、**错乱之钟**（让梵喝 2 杯）、**碎杯破局**（砸碎 1 杯并跳过自己选杯）、**呕吐之吻**（本回合自身醉酒度增量全部转嫁给梵）。
- [x] **女神碎片（静态核对）**：`BCS_MainGameSubsystem +0x2E0` 是本轮去重的技能 ID `TArray<int32>`，`WasTrickUsedThisRound` 在 1.0.0 / 1.0.1.3088 分别位于 `0x144D29700` / `0x144D2B020`。正式版开局 `0x144DF8327` 清空；`GiveDeltaAlcohol::PostApply` 在 `0x144DAC105` 用 `OwnerSkillItem (+0x68) → SkillItemID (+0x34)` 调用 `0x144DF4AD0` 登记，再处理转嫁量。点击、手牌消失、尚未喝杯都不能证明已登记。
  - `DrinkerStatus +0x1A8` 的在列效果先执行 `PostApply` 再清理。`+0x60` 是 `bDoOnce`（正式版反射 setter `0x144CE49B0`），`GiveDeltaAlcohol` 构造时为真；`0x144DABF80` 保存 `max(0, 增量)` 并返回 0。己方实际饮酒时才结算，选杯互换时以饮用者为准。
  - `CS_Battle_Win → KeyItemSpitOnWin` 在正式版 `0x144D9228C` 传入同一数组；`0x144E2B2D0` 排除挑战及已拥有的物品，匹配 `GrantOnFamDefeatedBy (+0x78)` 的技能 ID。`DA_KeyItem_GoddessFragment` 对应 9；饮品 120 属于 `UnlockDrinksOnFirstGrant (+0x68)`。`0x144E2E490` 复核后授予并记录本胜利吐出物。该路径不检查转嫁量或最后一击，独立于 `NotifyFamDefeatedBySkillItem`。实机结算演出待验收。
- [x] **开关 4 · 女主能力对称性**：**非对称**。梵·醺儿不持有玩家酒诡手牌，而是拥有 **梵诡槽（`FamRuleGauge`，默认满槽 `FamRuleGaugeMax = 3`）**——每喝下 3 杯酒发动一次 **梵诡（Femme's Deception / `DA_FamSkillItem_*`）**，高关卡还可触发双梵诡组合（`FamSkillCombos`）；玩家可花硬币「更改」酒单或梵诡。
- [x] **开关 5 · 全部酒诡与梵诡枚举**：已 100% 导出全部 **12 种酒**、**10 种主动酒诡（各 Lv.1~Lv.MAX）+ 2 种状态卡**、**18 种正式梵诡**、**Lv1~20 玩家成长表**、**5 大关卡（含 99 轮地狱挑战）配置**与灵魂被动表（见 §4–§5）。
- [x] **开关 6 · 演出触发器**：女主 2D 演出由 **MP4 媒体片段 + `DA_FamAnim_*` + `GameplayTag`（`Bacchus.Anim.Fam.MainGame.*`）+ `UBCS_DialogueSubsystem`** 驱动。正式对白由 `UBCS_DialogueSubsystem` 持有，`UBCS_MainGameSubsystem` 转发通知。

  `1.0.1.3088` 离线核对：`WB_SharedDialogue` 下的 `WB_ApproachMessage` 经 `ShowApproachMessage` / `HideApproachMessage`（VA `0x144de3c60` / `0x144de33a0`）接收提示。来源 `+0x11c`、提示 `+0x128`，与正式正文 `+0x138`、请求 `+0x148`、可见位 `+0x199`、请求号 `+0x19c`、语音 `+0x1a0/+0x1a8` 分离。`HandleApproachMessageChanged`（`0x144e76450`）更新 `TextBlock_Message`；淡出需要主动撤回。主字幕蓝图会通知展开和完成，不可借用。
- [x] **女主实际选杯（1.0.1.3088 静态）**：IoStore 680 `GA_Fam_SelectGlass_C` 等待 0.5 秒，`OnFinish_7256BA67498F20B43B33E483222479BB`（无参）从 `SelectedBy` 无效的杯子中 `Array_Random` → `Select(Glass)`（指针 8 字节）→ `K2_EndAbility()`。父状态 2366 与双杯技能 3737 通过再次激活完成第二杯。`BCS_MainGameSubsystem +0xB8` → Bartender `+0x338` → ASC；`+0x1E8` → Handler `+0x310` → 桌面杯，`+0x2F0` → SelectedBy。每次必须匹配活跃父状态和子实例；不匹配则保留原流程。

  UE 5.8 `UStruct +0x48` 子字段链，`UField +0x28` 下一项，`UFunction +0xB6` 参数大小。字幕签名 `ShowApproachMessage(Requester +0, Text +8)` / `HideApproachMessage(Requester +0)`；`KismetTextLibrary.Conv_StringToText` 为 16 字节 FString + 16 字节 FText。FTextProperty 初始化/析构虚表槽 `+0x150/+0x138`。`FText::IsEmpty` 两版 RVA `0x1205c50/0x1205d30`。控件 `+0x334` 弱绑定、`+0x328` 文本块、`+0xdd/+0xe0` 可见性和透明度，文字 `+0x1a0`。显示确认指控件状态，实际屏幕效果待验收。

---

## 3. 核心对局管理器、反射偏移与回合状态机（Wave 1 Probe 必读）

> 下述偏移均提取自 `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe` v1.0.0（ImageBase `0x140000000`）的 UE 5.8 `FPropertyParamsBase` 反射表。游戏热更新后应以 `dump_ue5_reflection.py` 复核。

### 3.1 全局对象表、名称池与入口查找

两个 Win64 Shipping 构建的 UE 版本及 CL 相同。桥接使用 PE 的 `TimeDateStamp`、`SizeOfImage`、`CheckSum` 三项联合识别。完整的 33 对 RVA 见 [原生配置](../bridge/Dgr.NativeBridge/src/shipping_profile.h)，只读探针与托管宿主共用 [托管配置](../bridge/Dgr.Ue5Probe/Ue5Offsets.cs)。

| 构建标识 / 模块相对地址 | 1.0.0 | 1.0.1.3088 |
| :--- | :--- | :--- |
| `TimeDateStamp` | `0x231E6451` | `0xE5534AB5` |
| `SizeOfImage` | `0x93D9000` | `0x93E0000` |
| `CheckSum` | `0x905DD86` | `0x90612E3` |
| `GNamePool` | `0x8848980` | `0x884FB00` |
| `ObjObjects.Objects` | `0x8916980` | `0x891DB00` |
| `ObjObjects.NumElements` | `0x8916988` | `0x891DB08` |
| `GEngine` | `0x899C1C8` | `0x89A3348` |
| `UGameViewportClient::Tick` | `0x289F6B0` | `0x28A0750` |
| `UObject::ProcessEvent` | `0x14CE1E0` | `0x14CF1C0` |

2026-12-12 对照两版程序：26 个函数的归一化指令匹配，7 个数据项经多处引用交叉核对。`Tick` 和 `ProcessEvent` 的前导校验分别为 20 和 24 字节。原生桥接遇到未知构建会记录三项 PE 标识并停止初始化。外部只读探针在未知构建上需要用 `--offsets` 显式提供全部三项全局表 RVA。

新版关键字段核对：`CurrentTurn +0x37C`、`FamRuleGauge +0x630`、`CurrentCoins +0x238`、`CurrentAlcoholMax +0x23C`、`CurrentRound +0x26C`、`CurrentSkillItems +0x300`、`SkillItemRanks +0x338`、`GlassesOnBoard +0x310`、`SelectedBy +0x2F0`。手牌控件的 `DeferredCards` 从 `+0x618` 移至 `+0x620`，桥接使用的弃牌模式和选择器仍为 `+0x568`、`+0x570`。

- **`GNamePool`（UE 5.8 Shipping）**：块指针数组在 `+0x10`，`BlockIdx = CompIdx >> 16`，`ByteOffset = (CompIdx & 0xFFFF) * 2`；2 字节 `FNameEntryHeader`：`isWide = hdr & 1`，`len = hdr >> 6`，字符串自 `+2` 起。
- **`GUObjectArray`（UE 5.8 Shipping）**：
  - **`FUObjectItem` 布局（UE 5.8 实机确认）**：步长 24 字节（`0x18`），**`+0x00` 为 Flags，`+0x08` 为 `UObject*`**（注意区别于 UE 5.0–5.4！）
  - `UObjectBase`：`ClassPrivate +0x10`，`NamePrivate +0x18`，`OuterPrivate +0x20`
- **实时对局查找路径**：遍历 `GUObjectArray` 查找 **`UBCS_MainGameSubsystem`**（实机类名 `BCS_MainGameSubsystem`，持有当前活跃局内指针）与 **`UBCS_PlayerProgressSubsystem`**（实机类名 `BCS_PlayerProgressSubsystem`，持有硬币、关卡、轮次与当前酒诡手牌）。

### 3.2 `UBCS_MainGameSubsystem` 核心字段偏移（实机已验证）
| 字段名 | 类型 | 偏移 | 说明 |
| :--- | :--- | :--- | :--- |
| `MainGameDirector` | `ABCS_MainGameDirector*` | `+0xA8` (168) | 当前对局 Director Actor |
| `Player` | `ABCS_Drinker_Player*` | `+0xB0` (176) | 玩家角色 Actor |
| `Bartender` | `ABCS_Drinker_Bartender*` | `+0xB8` (184) | 梵·醺儿 Actor |
| `CurrentPhase` | `int32` | `+0xC0` (192) | 当前阶段编号 |
| `DrinkDeck` | `TArray<UBCS_DrinkDataAsset*>` | `+0xC8` (200) | 当前牌库酒瓶 |
| `DrinkPlacementHandler` | `ABCS_DrinkPlacementHandler*` | `+0x1E0` (480) | 酒瓶架管理器 |
| `GlassPlacementHandler` | `ABCS_GlassPlacementHandler*` | `+0x1E8` (488) | 桌面酒杯管理器 |
| `SkillItemPlacementHandler` | `ABCS_SkillItemPlacementHandler*` | `+0x230` (560) | 桌面卡牌展示器 |
| `CurrentFamSkill` / `CurrentFamSkills` | `UBCS_FamSkillItemDataAsset*` / `TArray` | `+0x2B0` / `+0x2B8` | 当前生效的梵诡列表 |
| `DrinkBlessingCounts` | `TMap<int32, int32>` | `+0x178` (376) | 按 `DrinkID` 记录「梵的祝福」层数（步长 `0x10`） |
| `bIsRecoverCoinFlip` / `bIsReverseGlassSelect` | `bool` / `bool` | `+0x2C8` / `+0x2C9` | 选杯交换标志（`+0x2C9` 为真时 `TakeSelectedGlass` 互换双方所选杯） |
| `CurrentTurn` | `int32` | `+0x37C` (892) | 当前回合数 |
| `CoolOffAlcoholOverride` | `int32` | `+0x390` (912) | 冷静覆写数值 |
| `bWonCoinFlip` | `bool` | `+0x394` (916) | 先手抛硬币结果（是否玩家先手） |
| `CoinGainedMultiplier` / `CoinUsedMultiplier` / `FamCoinGainedMultiplier` | `float` × 3 | `+0x398` / `+0x39C` / `+0x3A0` | 双倍 (`2.0`) / 三倍 (`3.0`) 硬币乘数；`+0x39C` 直接乘算诡计税与更改费 |
| `bIsEventScene` | `bool` | `+0x458` (1112) | 是否处于剧情/探索过场 |
| `TrickUseRestriction` | `FBCS_TrickUseRestriction` | `+0x478` ~ `+0x488` | `+0x478` 需玩家醉酒≥梵、`+0x47C` 门槛乘数(`float`)、`+0x480` 锁定首张卡类型、`+0x484` 诡计税基准币耗、`+0x488` 门槛增量(脑雾 `+20`) |
| `FirstUsedTrickSkillItemID` | `int32` | `+0x48C` (1164) | 本回合已用的首张酒诡 `SkillItemID`（`-1` 未锁定；配合 `+0x480` 实现「限制」） |
| `ReservedTrickTaxCoins` | `int32` | `+0x568` (1384) | 待扣减的预留诡计税硬币（可用币 = `CurrentCoins - ReservedTrickTaxCoins`） |
| `FamRuleGauge` / `FamRuleGaugeOverflow` | `int32` / `int32` | `+0x630` / `+0x634` | 梵诡发动进度条（满值 `FamRuleGaugeMax=3`）与溢出缓存 |
| `AlcoholMaxPenalty` / `bPlayerOverkilled` | `int32` / `bool` | `+0x644` / `+0x66B` | 局内酒量上限扣减量（`0x144DEE760`）；`+0x66B` 为输局被灌超限标志，驱动厕所楼梯摔死检定（`TripDeath 0x144D90670`） |
| `LastRerollTurn` / `TurnStartRerollCount` | `int32` / `int32` | `+0x66C` / `+0x670` | 选酒架本回合重随计数基线（`BCS_GetRerollCost 0x144DEDCA0`；扣除 `SoulSubsystem +0x24C/+0x2B4` 免费更改次数） |
| `LastFamRuleChangeTurn` / `FamRuleChangeCount` | `int32` / `int32` | `+0x674` / `+0x678` | 梵诡更改回合标记与当回合更改次数（`BCS_GetFamRuleChangeCost 0x144DEE470` / `BCS_PayFamRuleChangeCost 0x144DF0370`） |
| `LastSuggestedFamSkill` / `Partner` / `HasCombo` / `ComboCost` | `UObject*` / `UObject*` / `bool` / `int32` | `+0x680` / `+0x688` / `+0x690` / `+0x694` | 当前提议的梵诡与组合搭档（`SuggestChangeRules` 弹窗内容） |
| `PendingNextFamSkill` / `bHasPendingRerolled` / `Turn` | `UObject*` / `bool` / `int32` | `+0x698` / `+0x6B0` / `+0x6B4` | 梵诡重随后的待生效缓存（接受后由 `BCS_ApplyFamSkill 0x144DE8A30` 清零并写入 `+0x2B0`） |
| `OnChangedCurrentDialogueText` | MulticastDelegate | `+0x238` (568) | 顶部台词变更通知 |

**梵诡更改**：`WB_Choise_C` 左侧 `NavButtonLeft (+0x568)` 更改、右侧 `+0x570` 接受。正式版 `UWidget::bIsEnabled` setter `0x143D606F0` 写 `+0xD9` 的 `0x04` 位；左组件与其 `NavButton (+0x328)` 必须分别可用。桥接按属性反射读取，按钮缺失或状态不明时只允许接受。

- `1.0.0` 的 `BCS_GetFamRuleChangeCost (0x144DEE470)` 仅在有组合表时用组合显式价；`-1` 表示查表。单规则表 `+0x138`、组合表 `+0x150` 的条目步长分别为 `0x38`、`0x68`，价格在条目 `+0x30`、`+0x60`。挑战模式由 `BCS_GetFamTableGameLevel (0x144E07C50)` 选择显式价格表。
- 无显式价时用当前关卡基价（轮次覆盖优先）乘以本手已更改次数加一；显式价不乘次数。两者均乘硬币及难度倍率后向下取整（`0x144DE9D90`）。原生关卡缺省基价为 10；探针读不到关卡软引用时无法确认游戏实际采用的价格，标为未知，禁止付费更改。已读到的零价与零倍率有效。

### 3.3 回合状态机（GAS `GA_MainGameState_*`）
游戏主流程由以下 `UBCS_MainGameStateAbility` 驱动，同时广播对应 `Bacchus.MainGame.State.*` / `Bacchus.Event.*` GameplayTags：
1. `GA_MainGameState_Start` → `GA_MainGameState_1stCheers`（首轮干杯）
2. `GA_MainGameState_PlayDrinkToBoard`（选酒组合 / 玩家可花硬币「更改」，事件 `Bacchus.Event.DrinkDeck.Setup`）
3. `GA_MainGameState_ShuffleDrinksOnBoard`（洗杯，`Bacchus.Event.Shuffle.Start` / `.End` — **驱动 `CupOrderEpoch++`**）
4. `GA_MainGameState_CoinFlip`（抛硬币决定先手，`Bacchus.Event.CoinFlip.Start` / `.Finish`）
5. `GA_MainGameState_DrawCard` → `GA_MainGameState_SelectTrickCard`（抽牌与使用酒诡卡，`Bacchus.Event.SkillItem.Selected`）
6. `GA_MainGameState_SelectGlassPlayer` / `GA_MainGameState_SelectGlassBartender` → `GA_MainGameState_SelectedGlassBoth`（双方选杯，`Bacchus.Event.Glass.Selected` / `.Fam`）
7. `GA_MainGameState_Cheer`（双方同时干杯结算，`Bacchus.Event.Drank`）
8. `GA_MainGameState_ReduceAlcohol`（醒酒/状态递减，`Bacchus.Event.CoolOff.Finish`）
9. 胜负判定：`GA_MainGameState_BustPlayer` / `GA_MainGameState_BustBartender` / `GA_MainGameState_BustBoth`
10. 梵诡触发：`GA_MainGameState_SuggestChangeRules`（梵每喝 3 杯触发，玩家可花硬币「更改」）

### 3.4 双方状态与桌面杯子偏移
- **`ABCS_Drinker`（`Player` / `Bartender`）**：
  - `StatusComponent`（`UBCS_DrinkerStatusComponent*`）：**`+0x340`**
- **`UBCS_DrinkerStatusComponent`**：
  - `bBusted`（`bool`）：**`+0x120`**（288）
  - `AlcoholCurrent`（`int32`）：**`+0x124`**（292）
  - `AlcoholPrevious`（`int32`）：**`+0x128`**（296）
  - `AlcoholMax`（`int32`）：**`+0x12C`**（300）
  - `AlcoholCurrentPercent`（`float`）：**`+0x130`**（304）
- **`UBCS_PlayerProgressSubsystem`**（跨局永久进度、硬币经济与手牌强化）：
  - `CurrentGameLevel` (`+0x19C`)、`BaseHandLimit` (`+0x234`)、`CurrentCoins` (`+0x238`)、`CurrentAlcoholMax` (`+0x23C`)、`AlcoholMaxDelta` (`+0x240`)、`CurrentLP` (`+0x244`)、`CurrentPlayerLevel` (`+0x24C`)、`CurrentRound` (`+0x26C`)
  - `CurrentSkillItems`（`TArray<UBCS_SkillItemDataAsset*>`）：**`+0x300`**（Count `+0x308`）
  - `SkillItemRanks`（`TMap<int32, int32>`）：**`+0x338`**（元素步长 `0x10`：`[Key:int32(+0), Value:int32(+4), NextIdx:int32(+8), HashIdx:int32(+12)]`，`Num=+0x340`, `FreeCount=+0x36C`，值域 `0..3` 对应 `Lv.1..Lv.MAX`，实证见 `GetSkillRank 0x144E08670`）
  - `SaveData (+0x3D8)`、`NormalSaveData (+0x3E0)`、`bIsChallengeSave (+0x3F0)`（跨周目结局/画作/笔记恒读 `NormalSaveData`，空且非挑战模式时回退 `SaveData`，实证见 `0x144E09300` / `0x144E08E80` / `0x144E08C30`）
- **`UBCS_SaveGame`**（实证见 `PropArray 0x1478D9B10` & Pass-4/5 反编译）：
  - `AchievedEndingIDs (+0x158, TArray<int32>)`、`AcquiredTipIDs (+0x180, TArray<FName>)`、`SeenPaintingIDs (+0x1A0, TArray<FName>)`、`bFamInRoom (+0x1B1, bool)`、`OneNightCount (+0x1B4, int32)`、`bBarDrinkBonusPending (+0x1E0, bool)`
- **`UBCS_SoulSubsystem`**（灵魂永久/单轮加成、钥匙持有与探索分配）：
  - `AcquiredSoulCounts` (`TMap<FName, int32>`, `+0x78`, 步长 `0x14`)、`OwnedKeyItemIDs` (`TArray<FName>`, `+0xC8`)、`PendingNextRoundSoulIDs` (`TArray<FName>`, `+0x108`)、`SearchAssignments` (`TMap<uint8 SpotID, FName SoulID>`, `+0x140`, 步长 `0x14`)、`SoulCache` (`TMap<FName, UBCS_SoulDataAsset*>`, `+0x320`, 步长 `0x18`)
  - 永久修正（`+0x248`）：`AlcoholMaxBonus (+0x248)`、`FreeChangeCountBonus (+0x24C)`、`HandLimitBonus (+0x250)`、`RequiredAlcoholOffset (+0x254)`、`CoinGainedMultiplier (+0x258)`
  - 下轮通用魂修正（`+0x2B0`）：`AlcoholMaxBonus (+0x2B0)`（醉鬼之魂 `+6`）、`FreeChangeCountBonus (+0x2B4)`（拒绝之魂 `+1`）、`HandLimitBonus (+0x2B8)`、`RequiredAlcoholOffset (+0x2BC)`（受祝福之魂 **`-3`**）、`CoinGainedMultiplier (+0x2C0)`（守财奴之魂 `2.0x`）
- **`UBCS_SoulDataAsset`**（全部 54 种灵魂资产）：`SoulID (+0x34 FName)`、`Category (+0x3C uint8: 0=Common/1=Unique/2=Special)`、`RequiredCoin (+0xF0 int32: 基准50币，受诅咒/白银/黄金为0币)`；实付公式 `floor(RequiredCoin * HardModifiers.SoulCostMultiplier(+0x20))`（`BCS_GetEffectiveRequiredCoin 0x144E2A860`）
- **`UBCS_SearchModeSubsystem` & `ABCS_InteractObject`**（酒吧探索，实证见 `PropArray 0x1478F2570` & Pass-3/4 反编译）：
  - `SearchModePlayer (+0x60)`、`bIsWon (+0x70)`、`MaxSearchCount (+0x74)`、`CurrentCanSearchCount (+0x78)`、`InteractObjects (+0xB0)`、**`CurrentInteractingObject (+0xC0)`**（零剧透弹窗探针入口）、`bIsEventScene (+0xC8)`、灵魂点位绑定表 `(+0xD0, TArray stride 0x14)`
  - **`bRabbitFound (+0x1FC)`**、**`ActiveRabbits (+0x200, TArray stride 0x20: +0x00 uint8 SpotID / +0x04 FName MemoID / +0x1C uint8 bFound)`**、**`bFamRetreatOnWin (+0x211)`**、**`bBarDrinkUsed (+0x212)`**、**`bFamRoomDocumentsRead (+0x228)`**
  - `ABCS_InteractObject`：`SpotID (+0x2A8 uint8 EBCS_SearchModeInteractPointID 0..33)`、`RewardEffects (+0x378 TArray<UBCS_RewardEffect*>)`（`AcquireSoul::SoulID +0x60`）
- **`UBCS_SkillItemDataAsset`**（单张手牌实例关键字段）：
  - `SkillItemID` (`+0x34`)、`RequiredAlcohol` (`+0x84`)、`bRequiredAlcoholIsPercentage` (`+0x88`)
  - `RankRequiredAlcohol` (`TArray<int32>`，`Data* +0x90`, `Num +0x98`)、`RankRequiredAlcoholMode` (`uint8 +0xA0`：`0=Fixed`, `1=OffsetFromAlcoholMax`)
  - `bCanSelect` (`bool +0xA1`，被动卡恶魔之肝/烂醉为 `0`)、`bRequiresUnopenedGlass` (`bool +0xA2`，查验为 `1`)、`bAutoRemove` (`bool +0xA3`)、`AutoRemoveRemainTurn` (`int32 +0xA4`)
  - **`bIsSealed`** (`bool +0x130`，梵诡「禁止」封印)、**`bIsFaceDown`** (`bool +0x131`，梵诡「障眼洗牌」盖牌)
- **`ABCS_GlassPlacementHandler`**：
  - `GlassesOnBoard`（`TArray<ABCS_Glass*>`）：**`+0x310`**（784）
  - 屏幕左/中/右顺序由 3D 坐标 `RootComponent (+0x1B8) -> RelativeLocation.X (+0x110)` 决定（`GetGlassLeft 0x144DC3490` / `GetGlassCenter 0x144DC3390` / `GetGlassRight 0x144DC36F0` 实证：`< -1e-4` 最左、`abs(x) < 1e-4` 居中、`> +1e-4` 最右，实机 `-26.0 / 0.0 / +26.0`）
- **`ABCS_Glass`**（⚠️ **防作弊铁律 · C 伪代码实证**）：
  - `CoverGlass (0x144DC1B20)` **仅清零 `bIsOpenedToPlayer (+0x2ED)`，永不清零 `bIsKnownToPlayer (+0x2EE)`**；`Shuffle (0x144DC3F10)` 会连同 `DrinkData` 原样搬运 `+0x2EE`。因此 **严禁读取 `+0x2EE`**，洗杯后**唯一合法的翻开可见位是 `bIsOpenedToPlayer (+0x2ED)`**！
  - `GlassLabel`：`+0x2B8`（696）
  - `DrinkData`（`UBCS_DrinkDataAsset*`）：**`+0x2E0`**（736）
    - `UBCS_DrinkDataAsset::DrinkID`：`+0x34`（52）
    - `UBCS_DrinkDataAsset::Alcohol`：`+0x4C`（76，含全局倍率后度数）
    - `UBCS_DrinkDataAsset::FinalAlcohol`：`+0x50`（80，乘单杯倍率并截断 `[-99, 99]`）
    - `UBCS_DrinkDataAsset::bIgnorePerGlassAlcoholEffects`：`+0x54`（84，水为 `true`）
    - `UBCS_DrinkDataAsset::ResultAlcohol`：`+0x58`（88，经被动修正后的最终度数）
    - `UBCS_DrinkDataAsset::TP`（硬币/奖励点）：`+0x5C`（92）
    - `UBCS_DrinkDataAsset::AppliedBlessingCount`：`+0xAC`（172）
    - `UBCS_DrinkDataAsset::DefaultAlcohol`：`+0xB0`（176，未乘倍率的原始基准度数）
  - `EffectToDrink`（**`float`**，单杯倍率，恶魔的祝福 `2.0/3.0/4.0/5.0`）：**`+0x2E8`**（744，实证见 `TakeSelectedGlass 0x144DC4560`）
  - `bIsFocusing (+0x2EC)` / **`bIsOpenedToPlayer (+0x2ED)`** / `bIsKnownToPlayer (+0x2EE，禁用)` / `bIsKnownToBartender (+0x2EF)`
  - `SelectedBy`（`ABCS_Drinker*`）：**`+0x2F0`**（752）
  - `PlacedBy`（`ABCS_Drinker*`）：**`+0x2F8`**（760）

### 3.5 Ghidra 12.1.4 C 伪代码反编译实证核心公式
1. **酒诡卡实时生效等级（`GetEffectiveTrickRank 0x144DCB900` + `GetRankRequiredAlcoholTable 0x144DCCF20`）**：
   - 先从 `SkillItemRanks (+0x338)` 读取已解锁最高档 `unlockedRank ∈ {0,1,2,3}`（对应 `Lv.1..Lv.MAX`）。
   - 计算 4 档原始门槛 `reqs[0..3]`：当 `RankRequiredAlcohol` 非空时按 `RankRequiredAlcoholMode` 计算（`Fixed`: `max(0, raw)`；`OffsetFromAlcoholMax`: `max(0, PlayerAlcoholMax + raw)`），并保持跨档单调不降。
   - 从 `r = clamp(unlockedRank, 0, 3)` 向下试探至 `0`：
     `effectiveReq(r) = max(0, ReqAddition(+0x488) + Round(reqs[r] * ReqMult(+0x47C)) + SoulOffset(+0x2BC))`（`SoulOffset == 0` 时不做 0 下截断），命中首个 `PlayerAlcohol >= effectiveReq(r)` 即为实时生效等级。
2. **卡牌可用性 8 级校验（`CanUseTrick 0x144DEA6F0` → `EBCS_TrickUseDenyReason`）**：
   - 严格按顺序返回：`1 InvalidItem` → `2 NotSelectable (+0xA1==0，被动卡)` → `7 Sealed (+0x130!=0，禁止)` → `8 NoTargetGlass (+0xA2!=0 且已无未翻开杯)` → `3 RequiredAlcohol (醉酒 < effectiveReq[0])` → `4 FamRestriction (+0x478!=0 且玩家醉酒<梵)` → `5 TrickTypeLocked (+0x480!=0 且已锁他卡 +0x48C)` → `6 CoinShortage (+0x484>0 且 CurrentCoins - ReservedCoins(+0x568) < GetTrickUseCoinCost)` → `0 None (可用)`。
3. **诡计税实时币耗（`GetTrickUseCoinCost 0x144DEEBE0`）**：
   - `actualCost = (baseCost > 0) ? clamp(floor(baseCost * CoinUsedMultiplier(+0x39C) * DifficultyCostMult), 0, INT_MAX) : 0`。
   - **关键发现**：梵诡「双倍 / 三倍」不仅使酒精度 ×2/×3，也会通过 `+0x39C` 使「诡计税」从 100 币同步乘算为 **200 / 300 币**！
4. **饮酒与被动修正结算（`Drink 0x144DA7670` + `ApplyPerDrinkAlcoholModifiers 0x144DA7430`）**：
   - 单杯度数 `finalAlcohol = clamp(int(DrinkData->Alcohol * Glass->EffectToDrink), -99, 99)`。
   - 普通酒（`bIgnorePerGlassAlcoholEffects == false`）：依次应用 `恶魔之肝 (-1..-4)` / `烂醉 (+1..+4)` 后**下限截断为 `0`**（恶魔之肝不会把正度数酒减成负回血）。
   - 负度数饮品（如 `水`，`bIgnorePerGlassAlcoholEffects == true`）：仅接受使度数**变高**的修正（即 `恶魔之肝` 不会把 `-3` 变成 `-4`，但 `烂醉` 会把 `-3` 削弱为 `-2` 甚至更高）。
   - 爆表判定：`max(0, AlcoholCurrent + totalDelta) >= AlcoholMax`（`WouldBustOnDrink 0x144DA8FD0` / `Drink 0x144DA7670`）；终杯宣告下 `param_4 != 0` 跳过常规爆表，仅 `IsFamOverkill (0x144DEF720)` 成立（溢出 `>= OverkillAlcoholMargin` 且玩家未爆表）才胜出。
5. **凡儿选杯 AI 原生分支（`SelectGlass 0x144D9A9E0` + `144D9AFB0` + `144D9B120`）**：
   - 步骤 1：遍历未选杯，若存在 `DrinkID == 0xA0 (160)` 则以 `AmarettoPickChance (+0x28)` 优先选中（注：正式版 `v1.0.0` 中阿斯莫德杏仁酒资产 `DA_Drink_0070` 的 `DrinkID` 为 `70 (0x46)`，疑似开发期旧 ID 残留导致该分支在 v1.0.0 实际不命中）。
   - 步骤 2：仅当场上存在任意已翻开杯（`bIsOpenedToPlayer (+0x2ED) != 0`）时，启用中间杯启发式逻辑（低度阈值 `<= +0x30` 时按概率 `+0x2C` / 玩家低醉酒 `<= +0x34` / 梵逼近上限 `+0x38` 或 `+0x3C` 选中间杯；若中间杯 < 梵自放杯且不爆表则选中间杯；若中间杯会令梵爆表则调用 `144D9B120` 从剩余两杯规避）；否则调用 `144D9AFB0` 在全部未选杯中均匀随机挑选。

---

## 4. 全部 12 种地狱之酒、成长表与 5 大关卡数值

### 4.1 全量 12 瓶地狱之酒（`DA_Drink_0010` ~ `0120`）
> 每瓶酒自带基础三张酒诡权重池（查验 `70` / 双杯双饮 `20` / 冷静 `10`），7 瓶七宗罪特殊酒饮用后会在下次抽牌阶段**额外赋予对应的专属酒诡卡**。

| 资产 ID | DrinkID | 官方中文名 | 英文名 | 基础度数 (ABV) | 奖励硬币 (TP) | 专属绑定酒诡 | 解锁来源 |
| :--- | :---: | :--- | :--- | :---: | :---: | :--- | :--- |
| `DA_Drink_0010` | `10` | **地狱味美思** | Hellmouth | `+1` | `1` | 基础池 | 初始解锁 |
| `DA_Drink_0020` | `20` | **地狱龙舌兰** | Hellquila | `+5` | `1` | 基础池 | 初始解锁 |
| `DA_Drink_0030` | `30` | **水** | Water | **`-3`** | `1` | 基础池 | 梵诡「酒后水 / 末日决战」或「天堂地狱」 |
| `DA_Drink_0040` | `40` | **地狱生命之水** | Hellspirytus | **`+9`** | `2` | 基础池 | 梵诡「地狱生命之水 / 末日决战」或「天堂地狱」 |
| `DA_Drink_0050` | `50` | **路西法苦艾酒** | Lucifabsinthe | `+1` | `2` | `0008` 天堂地狱 | 傲慢之魂Ⅰ |
| `DA_Drink_0060` | `60` | **贝尔芬格蜂蜜酒** | Belphemead | `+1` | `2` | `0005` 错乱之钟 | 怠惰之魂Ⅰ |
| `DA_Drink_0070` | `70` | **阿斯莫德杏仁酒** | Asmoretto | `+1` | `3` | `0009` 呕吐之吻 | 色欲之魂Ⅰ |
| `DA_Drink_0080` | `80` | **撒旦伏特加** | Satavodka | `+5` | `1` | `0006` 碎杯破局 | 愤怒之魂Ⅰ |
| `DA_Drink_0090` | `90` | **玛门君度** | Mammotreau | `+5` | `2` | `0004` 恶魔的祝福 | 贪婪之魂Ⅰ |
| `DA_Drink_0100` | `100` | **利维坦阿夸维特** | Leviavit | `+5` | `3` | `0010` 重置一饮 | 嫉妒之魂Ⅰ |
| `DA_Drink_0110` | `110` | **别西卜波本** | Beelzebourbon | `+5` | `3` | `0007` 兴奋剂 | 暴食之魂Ⅰ |
| `DA_Drink_0120` | `120` | **阿斯塔龙舌兰** | Astaquila | **动态 = 梵减半后醉酒度** | `3` | 基础池 | 梵诡「阿斯塔龙舌兰」 |

### 4.2 玩家等级成长表（`DT_PlayerLevelStatus`，Lv.1 ~ Lv.20）
| Lv | 经验(纯饮/加浓) | 醉酒度上限 | 初始酒诡数 | 手牌上限 | 生命(LP) | 灵魂容量/种类 |
| :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| 1 | 0 / 0 | 15 | 0 | 2 | 0 | 3 / 7 |
| 2 | 30 / 33 | 16 | 0 | 3 | 0 | 3 / 7 |
| 5 | 41 / 50 | 19 | 0 | 3 | 1 | 4 / 7 |
| 6 | 45 / 57 | 20 | 1 | 4 | 2 | 4 / 7 |
| 10 | 64 / 87 | 24 | 1 | 4 | 3 | 5 / 10 |
| 11 | 69 / 96 | 25 | 1 | 5 | 3 | 5 / 10 |
| 15 | 92 / 134 | 29 | 2 | 5 | 3 | 6 / 13 |
| 16 | 98 / 145 | 30 | 2 | 6 | 3 | 6 / 13 |
| 20 | 125 / 191 | 34 | 2 | 7 | 3 | 7 / 13 |

*(Lv.1~20 每级醉酒度上限严格 +1，由 15 线性成长至 34；另有灵魂永久/单局加成，如七美德之魂各 +5、受诅咒之魂Ⅰ~Ⅲ +5/+8/+12、醉鬼之魂单轮 +6、白银/黄金之魂手牌上限各 +1。)*

### 4.3 五大关卡与梵·醺儿耐受上限（`DA_GameLevel_01` ~ `05`）
| 关卡 | 轮数 | 梵·醺儿醉酒度上限（纯饮基准） | 更改基准费 (`RerollCostBase`) | 梵诡池解锁范围 |
| :---: | :---: | :--- | :---: | :--- |
| Level 1 | 3 轮 | `6` → `12` → `18` | `10` | 双倍、酒后水、地狱生命之水、炼狱七宗罪、混沌诡计 |
| Level 2 | 3 轮 | `36` → `42` → `48` | `20` | 追加 殊死一搏、脑雾、诡计税 |
| Level 3 | 3 轮 | `66` → `72` → `78` | `30` | 升级为 三倍，追加 阿斯塔龙舌兰、末日决战、限制、恶魔谕令、终杯宣告 |
| Level 4 | 3 轮 | `108` → `138` → `168` | `40` | 追加 宿醉、障眼洗牌、梵的祝福 |
| Level 5（99 轮地狱挑战） | 99 轮 | 从 `6` 起步逐轮递增（+5 轮跳关 400 币，+10 轮 800 币） | 动态 | 全量高阶梵诡 + 双梵诡组合 |

---

## 5. 酒诡（Tricks）与梵诡（Femme Rules）完整符号表

### 5.1 玩家酒诡卡（`DA_SkillItemV2_0001` ~ `0010` + 被动卡 `0101..0204`）
> **重要实证**：酒诡卡**默认 0 硬币消耗**（仅在梵诡「诡计税」生效时消耗硬币），使用前提是玩家当前醉酒度满足 **`RankRequiredAlcohol`**；满足越高档位且已通过对应灵魂解锁等级，自动触发对应 Lv.1 / Lv.2 / Lv.3 / Lv.MAX 效果。

| 资产 ID | 官方中文名 | 英文名 | 醉酒度门槛 `[Lv1, Lv2, Lv3, LvMAX]` | 门槛模式 | 立即进选杯 | 实证精确效果（Lv1 → Lv2 → Lv3 → LvMAX） | `ITrickRule` 映射 |
| :--- | :--- | :--- | :--- | :--- | :---: | :--- | :--- |
| `DA_SkillItemV2_0001` | **查验** | Check | `[1, 13, 25, 37]` | `Fixed` | 否 | 查看 1 杯酒种；高阶有 `0% / 30% / 60% / 90%` 概率额外随机看 1 杯 | `check` |
| `DA_SkillItemV2_0002` | **双杯双饮** | Double-Fist | `[2, 14, 26, 38]` | `Fixed` | **是** | 自己选 2 杯喝；高阶有 `0% / 10% / 25% / 50%` 概率使醉酒度上升量减半 | `double_fist` |
| `DA_SkillItemV2_0003` | **冷静** | Cool Off | `[2, 14, 26, 38]` | `Fixed` | 否 | 自身醉酒度 `-8 / -8 / -8 / -10`，**永久醉酒度上限 `-3 / -2 / -1 / -1`** | `cool_off` |
| `DA_SkillItemV2_0004` | **恶魔的祝福** | Demon's Blessing | `[10, 22, 34, 46]` | `Fixed` | 否 | 使所选 1 杯酒度数变为 **`2x / 3x / 4x / 5x`** | `demons_blessing` |
| `DA_SkillItemV2_0005` | **错乱之钟** | Bell of Confusion | `[10, 22, 34, 46]` | `Fixed` | **是** | 使梵喝 2 杯，失败率 **`50% / 30% / 10% / 0%`** | `bell_of_confusion` |
| `DA_SkillItemV2_0006` | **碎杯破局** | Breakthrough | `[2, 14, 26, 38]` | `Fixed` | **是** | 砸碎 1 杯并跳过玩家选杯；抽牌时 `无 / 50%得1查验 / 得1查验 / 得2查验` | `breakthrough` |
| `DA_SkillItemV2_0007` | **兴奋剂** | Doping | `[1, 13, 25, 37]` | `Fixed` | 否 | 按本局已喝杯数抽取等量「恶魔之肝 Lv1~MAX」 | `doping` |
| `DA_SkillItemV2_0008` | **天堂地狱** | Heaven or Hell | `[2, 14, 26, 38]` | `Fixed` | 否 | 抛硬币将 1 杯变为「水(-3)」或「地狱生命之水(+9)」（转速 `100%/50%/25%/10%`） | `heaven_or_hell` |
| `DA_SkillItemV2_0009` | **呕吐之吻** | Pukey Kiss | **`[-4, -3, -2, -1]`** | **`OffsetFromAlcoholMax`** | **是** | 本回合上升的全部醉酒度转嫁给梵；下次抽牌后手牌仅剩 `0 / 1 / 2 / 3` 张查验 | `pukey_kiss` |
| `DA_SkillItemV2_0010` | **重置一饮** | Resetting Shot | `[2, 14, 26, 38]` | `Fixed` | 否 | 手牌酒诡卡变为随机卡；`0% / 25% / 50% / 100%` 额外得 1 张查验 | `resetting_shot` |
| `DA_SkillItemV2_0101..0104` | **恶魔之肝** | Demon's Liver | 被动持有 | — | — | 饮酒时醉酒度上升量 **`-1 / -2 / -3 / -4`**，2 回合后消失 | `demons_liver` (passive) |
| `DA_SkillItemV2_0201..0204` | **烂醉** | Bad Buzz | 被动负面 | — | — | 饮酒时醉酒度上升量 **`+1 / +2 / +3 / +4`**，2 回合后消失 | `bad_buzz` (passive) |

### 5.2 梵诡（女主规则改写，`DA_FamSkillItem_0001` ~ `0019`）
> `DA_FamSkillItem_0010` 未出现在 `DA_MainGameRule` 正式池中（保留/废弃位），正式实装共 **18 种梵诡**，分为 `Bottle` / `Card` / `Rule` 三大类（`EBCS_FamTrickCategory`），高关卡支持双梵诡组合。

| 资产 ID | 本地化 Key | 官方中文名 | 英文名 | 核心 C++ / GAS 能力 | 实证精确效果 | `IFemmeRule` 映射 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `0001` | `SYS_01RUL_01` | **双倍** | Double | `MultiplyGlassAlcohol` + `MultiplyCostCoin` | 获币、耗币、酒度数、梵诡进度全部 **`×2`** | `double` |
| `0002` | `SYS_01RUL_02` | **三倍** | Triple | 同上（3x） | 获币、耗币、酒度数 **`×3`**，下回合必触发梵诡 | `triple` |
| `0003` | `SYS_01RUL_03` | **酒后水** | Water Chaser | `GA_FamSkillEffect_Chaser` | 候选酒瓶混入「水（-3）」 | `water_chaser` |
| `0004` | `SYS_01RUL_04` | **地狱生命之水** | Hellspirytus | `GA_FamSkillEffect_HellSpiritus` | 候选酒瓶混入「地狱生命之水（+9）」 | `hellspirytus` |
| `0005` | `SYS_01RUL_05` | **炼狱七宗罪** | Inferno Seven | `GA_FamSkillEffect_InfernoSeven` | 特殊酒（七宗罪系列）出现概率 `×2` | `inferno_seven` |
| `0006` | `SYS_01RUL_06` | **阿斯塔龙舌兰** | Astaquila | `HalveFamAlcoholAstequila` | 梵醉酒度减半，酒池混入「阿斯塔龙舌兰（度数=减半后梵醉酒度）」 | `astaquila` |
| `0007` | `SYS_01RUL_07` | **混沌诡计** | Chaos Trick | `ChangeAllTricksRandom` | 手牌酒诡卡全部变为随机酒诡卡（恶魔之肝/烂醉除外） | `chaos_trick` |
| `0008` | `SYS_01RUL_08` | **殊死一搏** | Sudden Death | `GA_FamSkillEffect_SuddenDeath` | 候选酒瓶仅剩度数 `>= 5` 的酒 | `sudden_death` |
| `0009` | `SYS_01RUL_09` | **脑雾** | Brain Fog | `GA_FamSkillEffect_BrainFog` | 使用酒诡卡所需醉酒度 **`+20`** | `brain_fog` |
| `0011` | `SYS_01RUL_11` | **末日决战** | Armageddon | `GA_FamSkillEffect_Armageddon` | 候选酒瓶仅剩「水（-3）」与「地狱生命之水（+9）」 | `armageddon` |
| `0012` | `SYS_01RUL_12` | **限制** | Limit | `LockRandomTrickType` | 本回合仅可使用 1 种随机类型的酒诡卡 | `limit` |
| `0013` | `SYS_01RUL_13` | **恶魔谕令** | Demon's Decree | `FamDrinkReducesAlcohol` | 梵喝下酒时改为按酒度数**减少**醉酒度（反转！） | `demons_decree` |
| `0014` | `SYS_01RUL_14` | **终杯宣告** | Last Call | `OverkillOnlyFinish` | 梵只能被**超醉（超过上限 +10）**打倒；否则超上限会回弹至 `上限 - 6` | `last_call` |
| `0015` | `SYS_01RUL_15` | **宿醉** | Hangover | `GA_FamSkillEffect_Hangover` | 手牌中随机卡牌变为「烂醉」 | `hangover` |
| `0016` | `SYS_01RUL_16` | **障眼洗牌** | Blind Shuffle | `BlindShuffleTricks` | 可用酒诡卡翻面并随机重排（`bIsFaceDown=true`） | `blind_shuffle` |
| `0017` | `SYS_01RUL_17` | **梵的祝福** | Femme's Blessing | `PlayerMaxDownUnlessStronger` | 若玩家不喝比梵度数更高的酒，玩家醉酒度上限 **`-10`** | `femmes_blessing` |
| `0018` | `SYS_01RUL_18` | **禁止** | Prohibition | `SealRandomTricks` | 仅限本回合，随机手牌禁用（`bIsSealed=true`） | `prohibition` |
| `0019` | `SYS_01RUL_19` | **诡计税** | Trick Tax | `GA_FamSkillEffect_TrickTax` | 使用酒诡卡需要额外消耗硬币（`TrickUseCoinCost`） | `trick_tax` |

---

## 6. 女主 AI 决策接口（Wave 2 Actuator 关键 Hook）

- **原版 AI 决策类与方法**：
  - 数据资产：`UBCS_BartenderSelectGlassAlgorithmDataAsset`（`DA_Fam_SelectGrassAlgorithm`，注意源码拼写 `Grass`）
  - 选杯入口：`SelectGlass(ABCS_GlassPlacementHandler*, ABCS_Drinker* Player, ABCS_Drinker* Bartender) -> ABCS_Glass*`（Native `0x144D9A9E0`，Thunk `0x144CD0A40`）
  - 此数据资产与正式版选杯蓝图为两条路径；不能据此推断实战选杯。
- **6 项原版 AI 参数（`UBCS_BartenderSelectGlassAlgorithmDataAsset`）**：
  - `AmarettoPickChance` (`+0x28`)
  - `CenterGlassLowDegreePickChance` (`+0x2C`)
  - `CenterGlassDegreeThreshold` (`+0x30`)
  - `PlayerIntoxicationThreshold` (`+0x34`)
  - `FamLimitMargin` (`+0x38`)
  - `FamLimitPercentThreshold` (`+0x3C`)
- **数据资产行为特征**：依据自己放置的杯子（`PlacedBy == Bartender`）、中间杯度数、双方醉酒阈值按启发式概率选杯。

---

## 7. 女主演出触发器（动画 / 原版语音 / 字幕，零资源搬运）

- **演出载体**：MP4 媒体流（`Content/Bacchus/Movie/Fam/*.mp4`）+ `DA_FamAnim_*` + `UBCS_AbilityTask_PlayFamAnimation` + `UBCS_FamLipSyncComponent`
- **字幕 / 台词源**：`UBCS_DialogueSubsystem` + `ABCS_MainGameDirector::OnChangedCurrentDialogueText`
- **已验证的 `GameplayTag`（来自 `DefaultGameplayTags.ini`）→ `EmotionTag` 映射**：

| `EmotionTag` | 原版 `GameplayTag`（`Bacchus.Anim.Fam.MainGame.*`） | 对应资产 | 备注 |
| :--- | :--- | :--- | :--- |
| `neutral` | `Idle.Default` / `Idle.Blink` | `DA_FamAnim_STANDBY_A_TYPEA_01` / `_MABATAKI` | 默认待机与眨眼 |
| `thinking` | `Idle.Serious` / `Idle.EyesClosed` | `STANDBY_A_TYPEA_09` / `_06` | 等待思考时循环 |
| `smug` | `Idle.Grin` / `Win` | `STANDBY_A_TYPEA_03` / `DA_FamAnim_Win_00` | 坏笑 / 得意 |
| `teasing` | `Idle.Smile` / `Suggest` | `STANDBY_A_TYPEA_02` / `DA_FamAnim_Suggest_*` | 微笑挑衅 / 抛梵诡 |
| `excited` | `Idle.Happy` / `Cheers` | `STANDBY_A_TYPEA_05` / `DA_FamAnim_Cheer_*` | 兴奋干杯 |
| `drunk_tipsy` | `Idle.Shy` / `Drink.Weak` | `STANDBY_A_TYPEA_12` / `DA_FamAnim_Drink_Weak_*` | 微醺脸红 |
| `drunk_wasted` | `Idle.Yami.Smile` / `Idle.Yami.Serious` | `STANDBY_A_TYPEA_04` / `_10` | 病娇/大醉状态 |
| `shocked` | `Idle.Surprised` / `Idle.Comical.RoundEyes` | `STANDBY_A_TYPEA_07` / `_14` | 惊愕 |
| `flustered` | `Idle.LookAway` / `Idle.Comical.SquintEyes` | `STANDBY_A_TYPEA_11` / `_15` | 移开视线/慌乱 |
| `annoyed` | `Suggest.No` / `Result.Strong` | `DA_FamAnim_Result_*` | 喝到烈酒/不爽 |
| `nauseous` | `Idle.Tears` / `Puke` | `STANDBY_A_TYPEA_13` / `DA_FamAnim_Puke_00..05` | 欲吐 / 呕吐 |
| `defeated` | `Idle.Sad` / `Puke` | `STANDBY_A_TYPEA_08` / `DA_FamAnim_Puke_05` | 醉倒战败 |

---

## 8. 3D 酒吧探索、彩蛋机制与 11 结局实证钩子

- **主地图**：`/Game/Bacchus/Maps/Boot`、`/Game/Bacchus/Maps/Sandbox/MainGame/LV_Sandbox_MainGame`（含 `LV_Sandbox_SearchMode_Fam` 探索子关卡）
- **难度枚举（`EBCS_Difficulty`）**：`Normal`（【纯饮】）/ `Hard`（【加浓】，应用 `HardModifiers` 乘数）
- **酒吧探索特殊交互（Pass-3/4/5 Ghidra 反编译实证）**：
  - **黑兔（`BP_InteractObject_Rabbit` / `CS_Search_Rabbit`）**：点击即得 **+50 免费硬币**（不耗探索次数），普通模式含 5 条笔记黑兔规则 + `50%` 金币兔（点位 `20/22/23/25`），99 轮挑战模式刷新率 `30%`；运行时列表位于 `SearchMode + 0x200`。
  - **酒吧特调「陪我喝一杯」（`CS_Search_BarDrink` / `UseBarDrink 0x144D727E0`）**：免费、不耗次数、每轮探索限 1 次（`SearchMode + 0x212`），置 `SaveData + 0x1E0` 使下局开局双方醉酒度均 `+1`（玩家首回合即可满足查验/兴奋剂 Lv.1 门槛）。
  - **梵的私人房间（`spot 2 后屋门` → `CS_EVENT_090_00`）**：`GameLevel >= 3` 且超醉赢局触发 `bFamRetreatOnWin (+0x211)` 后开放；首次过夜永久解锁「色欲之魂（`LustSoul`）」；**第 3 次过夜（`OneNightEndingCount = 3`）触发 `END_010 为你沉醉 (BAD END)`**。
  - **三联画即死链（`HandleEndingAchievedForPaintings 0x144E172F0`）**：按 `spot 32 里屋挂画 → spot 19 厕所挂画 → spot 31 酒吧挂画` 顺序解锁，非挑战模式且未达 Ending 7 时查看第 3 幅立即触发 **`END_060 潘多拉魔盒 (BAD END)`**。
  - **厕所楼梯摔死（`TripDeath 0x144D90670`）**：输局被灌超限（`MainGameSubsystem + 0x66B != 0`）后走 `spot 15` 回酒吧时判定，首死概率 `50%`，达成 Ending 5 后降至 `5%`，触发 **`END_040 甜心已死 (BAD END)`**。
  - **受诅咒之魂 3 魂判定（`HasEscapeSpecialSoul 0x144D8F570`）**：须**同时持有全部 3 个**受诅咒之魂（`Unique_Ice01/02/03`）才会把双钥匙逃脱 `END_020 重见繁星` 劫持为 **`END_030 极寒冰狱 (BAD END)`**。
  - **冷静上限归零自爆（`IsTrickOveruseSelfDestructPending 0x144DEF890`）**：局内反复使用「冷静」令玩家 `AlcoholMax < 1` 触发 **`END_050 自我亵渎 (BAD END)`**。
  - **真/好结局链（`SoulEnduresRecall 0x144E2B660`）**：严格检查 `OwnedKeyItemIDs` 是否持有 `KEY_GODDESS_FRAGMENT`（女神碎片）；无碎片选「想封闭地狱」进 **`END_070 心生地狱 (BAD END)`**，有碎片则进 Lv.4 终战并通向 **`END_080 女神重临 (TRUE END)`** / **`END_090 失乐园 (HAPPY END)`**；99 轮地狱挑战通关为 **`END_100 为地狱干杯 (HAPPY END)`**（`END_000 永劫沉沦` 为普通战败耗尽 LP 结局）。
  - `DA_LocalizeTextData_Event` 简中选项：`EVE_120_CHOICE_CONTINUE` 为「想继续」，`EVE_120_CHOICE_CLOSE` 为「想封闭地狱」，`EVE_220_CHOICE_CONTINUE` 为「吞下现实的痛苦」。终局 `EVE_240_CHOICE_CLOSE / CONTINUE` 为「封闭地狱 / 继续干杯」，`YES / NO` 为「没问题 / 重新考虑」。
- **存档与跨局状态**：`UBCS_SaveGame`（含 `NormalSaveData` / `ChallengeSaveData`），`CurrentCoins`、`CurrentPlayerLevel`、`AcquiredSoulCounts`、`AchievedEndingIDs`、`SeenPaintingIDs` 等持久化于本地 SaveGame。

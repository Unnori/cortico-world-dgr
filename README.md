<p align="center">
  <img src="https://readme.sqnori.com/hero/dgr.webp" width="170" alt="cortico-world-dgr" />
</p>

<h1 align="center">酒鬼女神的酒诡 · cortico-world-dgr</h1>

<p align="center">
  把 Coo 请进 Steam 版《酒鬼女神的酒诡》（Drunken Goddess Reflux）的酒桌：已实机跑通玩家席 1.0.1.3088 进程内桥接、L0 本地求解器全自动速刷、L2 军师参谋与 11 结局规划，新增 L0–L3 求解器辅助四档热切换（含 L3 纯模型屏蔽层），并内置实验性魂穿女主席与原生署名字幕通道（<strong>未实机验证，标注见下文</strong>）。
</p>

<p align="center">
  简体中文 ｜ <a href="./README_en.md">English</a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/badge?label=Cortico&amp;value=World%20API%20v6&amp;tone=lavender&amp;mode=dark" />
    <img src="https://readme.sqnori.com/svg/badge?label=Cortico&amp;value=World%20API%20v6&amp;tone=lavender&amp;mode=light" alt="Cortico World API v6" />
  </picture>
  <a href="https://www.npmjs.com/package/cortico-world-dgr">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/npm/cortico-world-dgr?mode=dark" />
      <img src="https://readme.sqnori.com/svg/npm/cortico-world-dgr?mode=light" alt="npm version" />
    </picture>
  </a>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/badge?label=License&amp;value=MIT&amp;tone=sky&amp;mode=dark" />
    <img src="https://readme.sqnori.com/svg/badge?label=License&amp;value=MIT&amp;tone=sky&amp;mode=light" alt="License MIT" />
  </picture>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/badge?label=Node&amp;value=%3E%3D22.13&amp;tone=mint&amp;mode=dark" />
    <img src="https://readme.sqnori.com/svg/badge?label=Node&amp;value=%3E%3D22.13&amp;tone=mint&amp;mode=light" alt="Node >= 22.13" />
  </picture>
</p>

> **Cortico 分层与标签**：`kind = "world"` · `api = 6` · Tags：`game`、`external-setup`、`experimental` · 平台：`win32`

---

<!-- UNNORI-GALLERY:START -->
<p align="center">
  <img src="https://img.sqnori.com/readme/screenshots/dgr/01-cover.webp" width="840" alt="酒鬼女神的酒诡 宣传首图" />
</p>
<!-- UNNORI-GALLERY:END -->

## ✨ 核心能力与实测状态（拒绝夸大，如实分档）

| 能力项 | 诚实状态 | 现状说明 |
| :--- | :---: | :--- |
| **Steam `1.0.1.3088` 进程内桥接部署与还原** | ✅ 已实机验证 | 随包附带 `v0.8.0` 产物，自动探测 Steam 库、SHA-256 校验、备份第三方 `version.dll`、关闭游戏即可一键还原 |
| **玩家席读数、记牌后验与 L2 军师参谋** | ✅ 已实机验证 | 实时读取双方醉酒度、手牌、酒池、规则倍率、验杯/推明与 Expectiminimax Top-3 建议 |
| **L0 本地求解器全自动速刷（`solver_autopilot`）** | ✅ 已实机验证 | 进程内免焦点原生直调，不抢键鼠、全程静默零 Token、支持时间倍速、60fps 硬币狙帧与第 5 道防删档护栏 |
| **11 结局路线规划与酒吧探索直调 / 雷达** | ✅ 已实机验证 | 支持 `END_000`～`END_100` 与 `auto_next_unowned` 巡航，默认拟真人零剧透，可热切全图灵魂雷达 |
| **魂穿女主席选杯（`soul_takeover`）** | 🚧 **未实机验证（画大饼）** | 仅通过离线合成与模拟回环测试，**尚未在 Steam `1.0.1.3088` 真机跑通闭环**；且必须由桌宠主动调用 `dgr_autopilot(femmeEnabled=true)` 才会上桌 |
| **游戏内原生署名字幕（`WB_ApproachMessage` / `dgr_say`）** | 🚧 **未实机验证（画大饼）** | 仅通过离线模拟测试，真机弹出样式、显示回执与原版对白抢占行为尚未实机验证 |
| **L1 策略指挥 / L3 纯模型自主（`pet_play` 拍板）** | 🧪 **实验（半实测）** | Node 侧 L3 求解器屏蔽层与 L1 路线指挥已落盘，待长局实机验证；L1 激进/放水风格偏好仍在规划中 |
| **P2 原生 16 种神态 / P3 女主选梵诡 / P4 双 AI 对弈 / 真人 3D 寻路** | 🥧 **规划中（画大饼）** | 尚未写入游戏桥接，当前仅在架构与路线图阶段 |

---

## 🚀 30 秒本地启用

> **运行环境**：Windows x64 · Steam 正版《酒鬼女神的酒诡》（AppID `4150720`，`1.0.0` 或 `1.0.1.3088`）· [.NET 8+ Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/8.0) · Cortico / Coopanion（Node `>= 22.13.0`）。

1. **安装并启用扩展**：打开 Coopanion，进入 **`World 扩展 → 扩展市场`**，安装 `cortico-world-dgr` 并启用。
2. **部署可逆桥接**：先退出《酒鬼女神的酒诡》，打开本扩展 WebUI 面板确认自动定位到的游戏目录，点击 **「一键注入桥接」**（已随包附带所需文件，无需手动编译）。
3. **启动游戏自动连线**：从 Steam 正常启动游戏，进程内桥接会经本机回环自动连入 Coo；在 WebUI「席位与智能辅助分档」卡片即可一键热切 `L0–L3` 档位或体验实验性 `soul_takeover` 诊断台。

> <img src="https://img.sqnori.com/stickers/Nori_peek.webp" width="58" align="left" alt="Nori 扶墙探头" />
> <strong>超时与断连兜底</strong>：关闭桌宠、网络波动或模型超时都不会卡死酒局——女主席位等待超过硬时限（默认 7 秒）或链路断开时，桥接会自动把当次选杯安全交回原版逻辑，并仅撤回自己持有的辅助字幕。<br clear="left" />

---

## 🎮 求解器四档热切换与席位模式

### 求解器辅助四档（`worlds.dgr.solverAssistLevel`，热切换）

| 档位 | 配置值 | 决策主体 | 实测状态 | 表现 |
| :--- | :--- | :--- | :---: | :--- |
| **L0 · 全自动速刷** | `auto_l0` | 本地求解器 | ✅ 已实测 | 搭配 `solver_autopilot`，不抢键鼠、全程静默零 Token 推进牌局与结局 |
| **L1 · 策略指挥** | `strategy_l1` | 桌宠定路线 + 求解器执行 | 🧪 半实测 | 求解器执行具体步并回报轮次结算，桌宠可用 `dgr_autopilot` 调整结局目标与启停（激进/放水风格仍在画大饼） |
| **L2 · 军师辅助** | `advisor_l2` | 真人或桌宠（带参谋） | ✅ 已实测 | 展示酒杯后验、爆杯率与 Top-3 建议，由真人（`advisor_watch`）或桌宠（`pet_play`）拍板 |
| **L3 · 纯模型自主** | `pure_model_l3` | 纯模型思考 | 🧪 实验屏蔽已装 | 在 `dgr_state` 与 `dgr.turn_prompt` 中彻底屏蔽求解器评分、推明与隐藏杯概率，并按 ID 排序合法动作避免暗示 |

### 席位协作模式（`worlds.dgr.bridgeMode`）

| 模式 | 默认可见席位 | 决策与执行 | 实测状态 |
| :--- | :---: | :--- | :---: |
| **只读参谋**（`advisor_watch`） | 玩家 | 仅观察盘面并提供建议（或切 L3 纯聊），绝不操作牌桌 | ✅ 已实测 |
| **全自动托管**（`solver_autopilot`） | 玩家 | 须先开启 `allowAutopilotInput`；支持 L0 静默速刷或 L1 策略指挥 | ✅ L0 已实测 |
| **桌宠亲手玩**（`pet_play`） | 玩家 | 须先开启 `allowAutopilotInput`；由 Coo 通过 `dgr_act` 拍板，支持 L2 军师或 L3 纯模型 | 🧪 实验磨合中 |
| **女主席位**（`soul_takeover`） | 女主 | 你玩玩家席；Coo 须主动调用 `dgr_autopilot(femmeEnabled=true)` 才会上桌 | 🚧 **未实机验证（画大饼）** |

### 为什么 `soul_takeover` 在 0.8.0 实机里可能“毫无反应”？（排查与真相）

1. **未上桌不拦截（遵循桌宠自主原则）**：进入牌局后扩展只会发一次入座通知，若 Coo 选择沉默未调用 `dgr_autopilot(femmeEnabled=true)`，桥接不会强制接管女主，游戏继续由原版 AI 选杯；现已在 WebUI 提供实时诊断卡与 **「重新邀请桌宠上桌」** 按钮。
2. **局内字幕开关独立控制**：若 `worlds.dgr.allowModelSpeak` 为 `false`，`dgr_say` 与动作附言会被直接拒绝；现可在 WebUI 魂穿面板直接热切 `allowModelAct`、`allowModelSpeak`、`personaMode` 与 `speakerName`。
3. **实机真验证尚未闭环**：即便 Coo 成功调用 `femmeEnabled=true`，`GA_Fam_SelectGlass_C` 原生钩子与 `WB_ApproachMessage` 字幕通道目前仍只通过离线模拟测试，尚未在 Steam `1.0.1.3088` 真机跑通完整一局，因此明确标为 **未实机验证（实验画大饼）**。

> <img src="https://img.sqnori.com/stickers/Nori_plead.webp" width="58" align="left" alt="Nori 双手合十提醒" />
> <strong>非官方实验扩展与直播合规提示</strong>：本扩展为独立社区粉丝向实验项目，与 Alliance Arts / WHO YOU 无官方关联，包内<strong>不包含</strong>任何游戏本体美术、语音、视频或拆包资产。发行方官方直播与二次创作指南将修改游戏列为受限事项，并要求收益化视频跳过开场动画——请仅用于本地个人学习体验，公开录屏或直播前请自行确认并遵守发行方最新条款。<br clear="left" />

---

## 🛡️ 隐私边界、可逆注入与安全护栏

- **纯本机回环与短期令牌**：本地 WebSocket 服务仅监听 `127.0.0.1` 临时随机端口，每次启动生成 16 字节随机鉴权令牌写入 `%LOCALAPPDATA%\Coopanion\dgr-bridge.json`（原子落盘、严禁打印至日志或事件），不监听局域网或公网，不上传任何游戏存档。
- **公平视野硬隔离**：在 `soul_takeover` 女主席模式下，桥接、工具与面板共用同一套公开白名单——绝不把玩家手牌、私有查验结果、求解器评分、探索雷达或救场截图暴露给女主席，即使传入 `details=true` 也不会放宽范围。
- **可逆安装与 SHA-256 校验**：安装器仅操作目标游戏 `Binaries/Win64/` 下的受管清单文件，写入前自动将既有第三方 `version.dll` 备份为 `version.dll.pre_cortico.bak`，运行中禁止覆盖或卸载；卸载时清除全部受管文件并原样还原备份。
- **多重操作安全锁**：玩家席自动操作默认关闭（`allowAutopilotInput = false`）且标记 `x-warning`；支持全局急停热键（默认 `F8`）一键暂停并恢复 `1.0x` 时间倍速；视觉救场严格仅截取游戏窗口客户区（绝不截桌面），且在女主席下彻底禁用。
- **透明可清理的本地数据**：扩展在 Cortico `dataDir` 下仅维护一份客观战绩文件（`<dataDir>/dgr/history.json`），已 100% 声明于 `webUi().storage`，可在 WebUI 中一键查看体积与清空。

---

## 🧩 Cortico 契约、Tags 与 Philosophy 对齐

- **契约与四层边界**：声明 `cortico.kind = "world"`、`cortico.api = 6` 与随包同步的 `describe.json`；严格隔离在自身 `dataDir` 与自身配置段 `worlds.dgr` 内运行，不读取 `ctx.botDir`、`ctx.botName` 或其他 World 状态，不替 Bot 管理长期记忆或人格。
- **官方 Tags 依据**：
  - `game`：连接 Steam 单机游戏《酒鬼女神的酒诡》，提供盘面感知、对弈与战绩复盘；
  - `external-setup`：需要本机已安装 Steam 正版游戏、.NET 8+ Runtime，并通过 WebUI 执行一步可逆桥接部署；
  - `experimental`：进程内原生桥接与魂穿对弈仍在持续实机验证与演进，功能与游戏版本适配可能调整。
- **Philosophy 三原则落点**：
  - **面向未来设计**：通过 `dgr_state`、`dgr_act`、`dgr_say`、`dgr_autopilot`、`dgr_history`、`dgr_screen_rescue` 六项低层原子工具与客观电报事件赋能 Coo，协议文档公开在 [`PROTOCOL.md`](./PROTOCOL.md)，不写死僵硬话术或固定策略脚本；
  - **最小先验干预**：只在真正硬边界处拦截（运行中防写盘、非法动作白名单校验、未授权禁操作玩家席、超时安全交回原版），其余——是否参战、认真赢或放水、是否开口、记住什么——全部交由 Coo 与你决定；
  - **诚实的认知论**：字幕发送与控件实显分开回执（`accepted` ≠ `displayed`），动作提交与游戏读回分开核验（`sent` ≠ `confirmed`），推明与实查明确区分，未知杯绝不当零度，断连诚实返回 `uncertain`。

> <img src="https://img.sqnori.com/stickers/Nori_idea.webp" width="58" align="left" alt="Nori 亮起小灯泡" />
> <strong>为什么魂穿默认把「坐不坐下来」交给 Coo？</strong>：打开 `soul_takeover` 只是替桌宠在酒桌对面留了一把椅子——由你授予能力，由 Coo 决定要不要上桌、信不信你的话、要不要开口调侃。如果它决定沉默，游戏就按原版自然流转，不强迫每一手都说话。<br clear="left" />

---

## ⚙️ 常用配置项

所有配置均可在 Coopanion WebUI 的「配置」页修改（除标注需重启项外，其余全部热生效并即时同步至游戏）：

| 配置键 | 默认值 | 热生效 | 说明 |
| :--- | :--- | :---: | :--- |
| `worlds.dgr.gameDir` | 自动探测 | ✅ | Steam 版游戏目录；留空自动检索 AppID `4150720` |
| `worlds.dgr.bridgeMode` | `soul_takeover` | ✅ | 协作模式：`advisor_watch` / `pet_play` / `solver_autopilot` / `soul_takeover`（实验） |
| `worlds.dgr.solverAssistLevel` | `advisor_l2` | ✅ | 求解器辅助四档：`auto_l0` / `strategy_l1` / `advisor_l2` / `pure_model_l3` |
| `worlds.dgr.personaMode` | `companion` | ✅ | 角色口径：`companion` 保持桌宠自身人格；`canonical_rp` 显式启用原作扮演锚点 |
| `worlds.dgr.allowModelAct` | `true` | ✅ | 允许桌宠在魂穿模式下接受邀请并替女主选杯；关闭后立即交回原版 |
| `worlds.dgr.allowModelSpeak` | `true` | ✅ | 允许发送局内原生署名字幕（独立发言与动作附言共用授权） |
| `worlds.dgr.speakerName` | `桌宠` | ✅ | 局内字幕署名（最多 16 字符，独立于其他 World 配置，下一条生效） |
| `worlds.dgr.decisionHardDeadlineMs` | `7000` | ✅ | 女主选杯硬超时上限（`1500–30000ms`），超时交回原版 |
| `worlds.dgr.sayCooldownSec` | `4` | ✅ | 局内字幕最小冷却秒数（`0–120`；填 `0` 关闭冷却） |
| `worlds.dgr.allowAutopilotInput` | `false` | ✅ | 高权限开关：是否授权玩家席自动操作游戏（不影响女主席） |
| `worlds.dgr.targetEnding` | `none` | ✅ | 玩家席路线目标：`none`、`auto_next_unowned` 或 `END_000`～`END_100` |
| `worlds.dgr.petTimeoutPolicy` | `wait_forever` | ✅ | `pet_play` 超时策略：`wait_forever` 纯等待，或 `solver_fallback` 求解器兜底 |
| `worlds.dgr.emergencyStopHotkey` | `F8` | ✅ | 随时一键暂停/恢复托管的全局急停热键（支持 `F1–F12`、`Pause`、`End` 等） |
| `worlds.dgr.timeDilation` | `1` | ✅ | 进程内托管全局时间倍速（`1.0–10.0x`），暂停或断连自动恢复 `1.0x` |
| `worlds.dgr.bridgeBackend` | `inprocess_dll` | ❌ | 桥接后端：`inprocess_dll`（默认）或 `external_probe`（只读外置探针，需重启） |

<details>
<summary>📋 查看其余高级配置项（10 项）</summary>

| 配置键 | 默认值 | 热生效 | 说明 |
| :--- | :--- | :---: | :--- |
| `worlds.dgr.decisionSoftDeadlineMs` | `4500` | ✅ | 下发给游戏侧的参考响应时限（`1000–20000ms`） |
| `worlds.dgr.updateDebounceMs` | `1500` | ✅ | 常规盘面边沿事件合并节流窗口（`0–15000ms`） |
| `worlds.dgr.maxHistoryItems` | `100` | ✅ | 本地保留的客观对局结算上限（`10–500` 条） |
| `worlds.dgr.bridgeFile` | 自动默认 | ❌ | 自定义回环发现文件路径（仅多实例调试使用，需重启） |
| `worlds.dgr.autoLaunchProbe` | `false` | ❌ | 仅 `external_probe` 后端有效：扩展启动时自动拉起只读探针（需重启） |
| `worlds.dgr.enableSearchRadar` | `false` | ✅ | 酒吧探索雷达（剧透模式）：默认关闭，开启后读取全图灵魂分布并推荐路线 |
| `worlds.dgr.pauseBeforeEndingChoice` | `false` | ✅ | 触发结局最终分支对话前是否暂停等待人工确认 |
| `worlds.dgr.enableVisualRescue` | `true` | ✅ | 玩家席异常卡死时是否允许截取游戏窗口客户区进行视觉救场 |
| `worlds.dgr.maxRescueSteps` | `5` | ✅ | 单次异常窗口内视觉救场最大连续操作步数（`1–10`） |
| `worlds.dgr.enableFastSkip` | `false` | ✅ | 进程内托管期间是否自动跳过可跳过的漫画与过场动画 |

</details>

---

## 📜 许可范围与第三方组件声明

本仓库遵循**代码与美术素材分层许可**，完整明细见 [`ASSETS_LICENSE.md`](./ASSETS_LICENSE.md)：

- **源代码与技术文档（MIT）**：根目录 [`LICENSE`](./LICENSE) 仅适用于本扩展源码与文档，不涵盖游戏本体资产、画师约稿表情包及其他装饰配图。
- **内置矢量图标与第三方开源组件**：
  - WebUI 全部 29 对双尺寸应用内矢量图标来自 Unnori Studio 原创「云纪手绘 · 樱夜来信」（`nori/`，`≤ 18px` 自动切换 `-mini` 光学稿，MIT 许可，原文随包见 [`assets/icons/nori/LICENSE.txt`](./assets/icons/nori/LICENSE.txt)）；
  - 进程内原生桥接 `version.dll` 静态编译引用 [MinHook](https://github.com/TsudaKageyu/minhook)（Copyright (C) 2009–2017 Tsuda Kageyu，BSD 2-Clause License）。
- **零游戏本体资产**：本仓库与发布包不包含任何《酒鬼女神的酒诡》的美术、音频、视频、蓝图或原始拆包文件。

---

## 🧰 全部暴露工具、推送事件与本地验证

<details>
<summary>📋 查看 6 项暴露工具、6 类推送事件与本地验证命令</summary>

### 暴露给 Coo 的工具（6 项）

| 工具名 | 权限 | 用途说明 |
| :--- | :---: | :--- |
| `dgr_state` | 只读 | 读取当前席位可见的盘面、双方醉酒度、梵诡与待决策令牌（女主席严守公开白名单） |
| `dgr_act` | 动作 / 发言 | 按待决策令牌提交本席白名单内的合法动作，可附一条自动署名的局内短句 |
| `dgr_say` | 发言 | 发送一句自动署名的原生辅助字幕，等待并返回真实控件显示回执 |
| `dgr_history` | 只读 | 分页查询本地记录的近期酒桌结算与关键翻盘事实（默认 10 条） |
| `dgr_autopilot` | 动作 | 魂穿模式下自主接受或退出女主席位；玩家席可调整路线目标、协作模式或暂停托管 |
| `dgr_screen_rescue` | 只读 / 动作 | 仅限玩家席：隐私隔离截取游戏窗口客户区画面并执行受控救场原语或交回真人 |

### 推送给 Coo 的事件（6 类）

| 事件类型 | 触发策略 | 来源 | 说明 |
| :--- | :---: | :---: | :--- |
| `dgr.turn_prompt` | `flush` | `internal` | 本席可见盘面、合法动作白名单与剩余时限（女主席仅提供可选杯） |
| `dgr.table_update` | `debounce` | `internal` | 酒桌关键战况变化（梵诡改规则、爆表险情、关键验杯或酒诡发动） |
| `dgr.round_result` | `flush` | `internal` | 单轮分胜负或整局结束时的客观结算摘要 |
| `dgr.player_voice` | `flush` | `external` | 玩家在酒桌对局期间的开麦语音转写（外部来源，仅作对话参考） |
| `dgr.bridge_status` | `piggyback` | `internal` | 游戏连接、席位状态与字幕回执；首次可参与女主选杯时通知一次 |
| `dgr.visual_rescue` | `flush` | `internal` | 玩家席触发 L2 视觉救场时附带游戏窗口截图与诊断上下文 |

### 本地开发与验收命令

```powershell
# 1. C++ 原生桥接测试与 Release 构建（需 Visual Studio C++ x64 工具链 + .NET 8 SDK）
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat test
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat

# 2. C# 求解器与执行器全量回归测试
dotnet run --project solver/Dgr.Solver.Tests/Dgr.Solver.Tests.csproj -c Release

# 3. 扩展 WebUI 构建、双端类型检查、自动化单测与无游戏模拟联调
pnpm install
pnpm run verify
pnpm run sim
```

</details>

<!-- 1. 明暗自适应四角星渐隐分割线 -->
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/divider?mode=dark" />
    <img src="https://readme.sqnori.com/svg/divider?mode=light" alt="divider" width="100%" />
  </picture>
</p>

<!-- 2. 云纪的 Cortico 扩展家族（Unnori Suite — 云端热更新卡片） -->
<details>
<summary>✨ 云纪的 Cortico 扩展家族（Unnori Suite）</summary>

<!-- UNNORI-SUITE:START -->
<p align="center">
  <a href="https://readme.sqnori.com/suite?from=cortico-world-dgr">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/suite?current=cortico-world-dgr&amp;mode=dark" />
      <img src="https://readme.sqnori.com/svg/suite?current=cortico-world-dgr&amp;mode=light" alt="云纪的 Cortico 扩展家族（实时目录）" width="100%" />
    </picture>
  </a>
</p>
<p align="center"><sub>云端实时热更新 — 点击上方卡片打开可点击的 GitHub / npm 传送门：<a href="https://readme.sqnori.com/suite?from=cortico-world-dgr">readme.sqnori.com/suite</a></sub></p>
<!-- UNNORI-SUITE:END -->

</details>

<!-- 3. 专属动态小纸条卡片（云端未传专属池时自动回退 default.json） -->
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/note/@dgr?mode=dark" />
    <img src="https://readme.sqnori.com/note/@dgr?mode=light" alt="Cat Note" />
  </picture>
</p>

<!-- 4. 自制 OC 举牌计数器 -->
<p align="center">
  <img src="https://counter.sqnori.com/@Unnori.cortico-world-dgr?length=5&amp;height=112&amp;gap=2&amp;hd=1" alt="Visits" />
</p>

<!-- 5. 折叠赞赏区 -->
<!-- UNNORI-TIP:START -->
<details>
<summary>☕ 请猫猫喝杯奶茶（微信赞赏 · 爱发电与鸣谢名单）</summary>

<p align="center">
  <em>“有钱的捧个钱场，没钱的捧个人场～啥都不捧也可以～祝身体倍儿棒！”</em><br/>
  <strong>优先推荐微信赞赏（0% 平台抽成，直接到账个人钱包）</strong>；微信扫码可<strong>自定义金额</strong>并选择<strong>匿名</strong>或<strong>留言</strong>。
</p>

<p align="center">
  <img src="https://img.sqnori.com/2026/11/d2f19471e015c047bdeaf020ac6a3ea8.jpg" width="210" alt="米诺Minus 的微信赞赏码" />
  &nbsp;&nbsp;&nbsp;&nbsp;
  <img src="https://img.sqnori.com/stickers/Nori_love.webp" width="196" alt="云纪递爱心表情包（画师：米画师 @十一飒）" />
</p>

<p align="center">
  也可前往官方爱发电支持（约 6% 平台抽成，同样支持自定义与留言）：<a href="https://ifdian.net/a/nori-studio">ifdian.net/a/nori-studio</a><br/>
  想上鸣谢名单的朋友，请在打赏/发电留言中写下希望展示的昵称；未留言则默认匿名致谢（保护隐私）。
</p>

<p align="center">
  <a href="https://readme.sqnori.com/sponsor?from=cortico-world-dgr">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/credits?mode=dark" />
      <img src="https://readme.sqnori.com/svg/credits?mode=light" alt="鸣谢名单（仅展示最新几位）" />
    </picture>
  </a>
</p>
<p align="center"><sub>独立赞助与完整鸣谢页（双语同步）：<a href="https://readme.sqnori.com/sponsor?from=cortico-world-dgr">readme.sqnori.com/sponsor</a></sub></p>

<p align="center">
  <sub>
    右侧表情包画师：米画师 <a href="https://www.mihuashi.com/profiles/368212">@十一飒</a> ｜ 约稿人：@云纪<br/>
    允许日常聊天用作表情包，<strong>严禁 AI 生图/训练投喂、冒作个人 OC 或任何商业用途</strong>，完整条款见 <a href="https://img.sqnori.com/stickers/LICENSE">stickers/LICENSE</a> 与 <a href="./ASSETS_LICENSE.md">ASSETS_LICENSE.md</a>。
  </sub>
</p>

</details>
<!-- UNNORI-TIP:END -->

<!-- 6. 轻量撒花感谢语 + 三 OC 联名署名章 + 分层版权一行说明 -->
<p align="center">
  <img src="https://img.sqnori.com/stickers/Nori_sparkle.webp" width="56" align="middle" alt="Nori 抱爱心撒花" />
  &nbsp;如果这个小扩展正好帮到你，欢迎点颗 Star 或在赞赏栏留句话，三只小家伙都会超开心～
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/crest?mode=dark" />
    <img src="https://readme.sqnori.com/svg/crest?mode=light" alt="Made with love by 云纪 &amp; 云洄 &amp; Gemini" />
  </picture>
</p>

<p align="center">
  <sub>
    代码遵循 MIT（<a href="./LICENSE">LICENSE</a>），内含云纪手绘「樱夜来信」矢量图标（MIT）与 MinHook（BSD 2-Clause）；云纪表情包（<code>Nori_*.webp</code>）画师：米画师 <a href="https://www.mihuashi.com/profiles/368212">@十一飒</a>（约稿人 @云纪，见 <a href="https://img.sqnori.com/stickers/LICENSE">stickers/LICENSE</a>）；其余装饰配图均为 AI 辅助生成（含二创改造形象），详见 <a href="./ASSETS_LICENSE.md">ASSETS_LICENSE.md</a>。
  </sub>
</p>

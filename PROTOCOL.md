<!-- Owner: src/bridge.ts, src/protocol.ts, bridge/Dgr.Ue5Probe/BridgeSession.cs -->

# 《酒鬼女神的酒诡》本地桥接协议 v1

适用进程内桥接 **0.8.0**。WebSocket 仍为 `v:1`；C++ 与 C# 的进程内函数表为 **ABI 4**，两端须配套。
游戏版本配置为 `1.0.0` 与 `1.0.1.3088`（UE 5.8）。版本、能力、当前可用窗口和动作结果分别判定。
游戏符号与静态核对范围见 [DGR_INTERNALS.md](./docs/DGR_INTERNALS.md)。

## 1. 回环、握手与生命周期

World 在 `127.0.0.1:0` 监听，默认通过 `%LOCALAPPDATA%\Coopanion\dgr-bridge.json` 发现。
文件以独占临时文件写入后原子改名，字段为 `v`、`port`、`token`、`pid`、`lang`、`startedAt`。
`token` 是 16 字节随机数的十六进制表示，仅用于握手，不能写入日志或事件。`stop()` 发送 `bye`，只移除令牌仍属于自己的发现文件。

客户端连接 `ws://127.0.0.1:<port>/bridge`，在 10 秒内发送 `hello`。候选连接通过版本与令牌校验后才替换旧连接。以下是进程内能力可用时的示例：

```json
{
  "type": "hello", "v": 1, "token": "<discovery-token>",
  "modVersion": "0.8.0-ue5-inprocess-stage3", "gameVersion": "1.0.1.3088-UE5.8",
  "mySide": "player", "companionSide": "femme",
  "capabilities": {
    "probe": true, "inProcessNative": true, "femmeTakeover": true,
    "inGameSubtitle": true, "emotionTrigger": false, "discreteActuator": true,
    "visualRescue": true, "backgroundExecution": true, "directSearchInteract": true,
    "timeDilation": true, "coinFlipSnipe": true
  }
}
```

`femmeTakeover` 和 `inGameSubtitle` 独立协商。外置探针不提供这两种原生操作。缺少选杯能力时，女主席仅旁观；旧客户端未标视角的快照只投影公开信息，不能据此参战。`mySide`、`companionSide` 指明双方身份，不替代授权。

服务端返回 `welcome`，下例列出席位相关字段：

```json
{
  "type": "welcome", "v": 1, "lang": "zh",
  "bridgeMode": "soul_takeover", "personaMode": "companion",
  "allowModelAct": true, "femmeEnabled": false, "allowModelSpeak": true,
  "sayCooldownSec": 4, "decisionSoftDeadlineMs": 4500, "decisionHardDeadlineMs": 7000,
  "allowAutopilotInput": false, "autopilotPaused": false,
  "petTimeoutPolicy": "wait_forever", "timeDilation": 1, "enableFastSkip": false
}
```

- 每次握手两端都重置 `femmeEnabled=false`。World 收帧、调用工具或每 250ms 检查热配置，变化通过 `config_update` 下发。名字随每条字幕发送。
- 服务端每 10 秒发 `ping`，客户端回 `pong`。超过 30 秒未收到心跳响应则关闭；客户端找不到发现文件时每秒检查，连接异常后间隔 1.5 秒重试。
- 进程内游戏线程采样并执行原生操作，后台线程负责 JSON 与 WebSocket。每连接独立的有界队列容量为 64，积压两项起可跳过普通快照。决策和回执不被普通帧挤掉；写满触发链路重建。切席丢弃旧视角帧，撤权使排队的旧请求失效。
- 断线、连接替换或停服清空在途令牌与字幕请求。游戏线程释放仍有效的原版回调，并仅撤回自己持有的字幕。不重发旧动作，不把断线当作执行成功。

## 2. 授权与参战

| `bridgeMode` | 可见席位 | 决策与执行 |
| --- | --- | --- |
| `advisor_watch` | 玩家 | 只读参谋，不操作牌桌 |
| `pet_play` | 玩家 | 用户开启 `allowAutopilotInput` 后，可处理玩家席决策 |
| `solver_autopilot` | 玩家 | 同一玩家席授权，本地求解和执行；World 静默，不推送模型事件 |
| `soul_takeover` | 女主 | 玩家亲自操作；桌宠可接受或退出原版女主选杯 |

玩家自动操作未授权时，`pet_play` 和 `solver_autopilot` 降为 `advisor_watch`。`personaMode=companion` 保持桌宠自身人格；`canonical_rp` 仅在用户显式选择时提供角色口径。身份不授予动作或发言权限。

1. 在 `soul_takeover` 下，用户允许 `allowModelAct`、桥接支持、未暂停且局内 `femmeReady=true` 时，World 首次以 `dgr.bridge_status` 唤醒一次。仅重连不重复邀约。
2. 桌宠可单独调用 `dgr_autopilot({"femmeEnabled":true})` 接受，或 `false` 退出。沉默时原版继续选杯。`joined` 表示本连接已选择参与，不表示已截获窗口或已经选中杯子。
3. 暂停、撤权、退出、换席或断开时停止接管。即便同帧内重新授权，也先释放旧窗口。继续参战需要重新接受。女主席禁止读取玩家截图及操作玩家席。
4. `allowModelSpeak` 单独控制两种字幕入口。选择策略、是否说话以及长期记忆不由 World 写死。World 仅保留客观结算记录。

## 3. 快照与边沿事件

`state` 在可见状态变化时发送，静止时约每 5 秒补帧。`seq` 回退清除待决策令牌，`ts` 为 ISO 时间。`inMatch=false` 时不能假设存在盘面。

### 3.1 女主席

```json
{
  "type": "state", "seq": 42, "ts": "2026-12-13T01:00:00+08:00",
  "view": "femme", "inMatch": true, "femmeReady": true,
  "phase": "trick_and_drink", "round": 4, "turn": 6, "currentActor": "femme",
  "player": { "drunk": 32, "cap": 33 }, "femme": { "drunk": 41, "cap": 45 },
  "activeRule": { "name": "三倍" }, "famRuleGauge": 2,
  "publicProofs": [3, 3, 15],
  "femmeCups": [
    { "slot": 0, "consumed": false, "multiplier": 1 },
    { "slot": 1, "consumed": true, "multiplier": 1 },
    { "slot": 2, "consumed": false, "multiplier": 1, "knownProof": 3 }
  ]
}
```

- 只在目击公开倒酒时记录 `publicProofs`，排序保留重复值，无位置关联。它是当时的公开集合，不能通过减去对手暗杯反推。换盘、离场、切席后清空。
- `slot=0/1/2` 依次为左、中、右。`consumed` 在选中时即为真，可能尚未结算；已选杯移出牌桌后可省略。`knownProof` 只依据女主知情位提供，含规则和杯倍率，缺省或 `null` 为未知，不能当成零度。
- 女主采样在玩家后验、规划及求解前返回。工具与面板共用字段白名单；不提供玩家手牌、金币、查验结果、后验分布、求解器、探索雷达或救场画面。`details=true` 不扩大范围。局外仅保留视角、阶段和可用性等基本字段。
- `event` 须带 `view:"femme"`。只接受公开 `cup_drunk`、`rule_changed`、`round_ended`、`match_ended`。当前进程内端按醉酒度变化或爆表发送边沿，规则随状态帧更新。

### 3.2 玩家席与求解器

玩家席沿用原 `state`（可省略 `view` 或填写 `player`），示例节选：

```json
{
  "type": "state", "seq": 43, "ts": "2026-12-13T01:00:01+08:00",
  "inMatch": true, "phase": "trick_and_drink", "round": 4, "turn": 6,
  "cupOrderEpoch": 2, "currentActor": "player",
  "player": {
    "drunk": 32, "cap": 33, "coins": 210,
    "tricks": [
      { "instanceId": "t1", "ruleId": "check", "name": "查验 Lv.1", "level": 1, "minDrunkReq": 1, "coinCost": 0, "usable": true }
    ]
  },
  "femme": { "drunk": 41, "cap": 45, "coins": -1, "tricks": [] },
  "activeRule": { "ruleId": "triple", "name": "三倍", "proofMultiplier": 3, "coinMultiplier": 3 },
  "remainingPool": [
    { "bottleId": "std_5", "baseProof": 5, "effectiveProof": 15 },
    { "bottleId": "std_1", "baseProof": 1, "effectiveProof": 3 },
    { "bottleId": "std_1", "baseProof": 1, "effectiveProof": 3 }
  ],
  "cups": [
    { "slot": 0, "consumed": false, "knownEffectiveProof": null, "expectedProof": 7, "playerBustProb": 1, "femmeBustProb": 0.33 },
    { "slot": 1, "consumed": false, "knownEffectiveProof": null, "expectedProof": 7, "playerBustProb": 1, "femmeBustProb": 0.33 },
    { "slot": 2, "consumed": false, "knownEffectiveProof": null, "expectedProof": 7, "playerBustProb": 1, "femmeBustProb": 0.33 }
  ],
  "solverSeat": "player", "solverBaselineWinProb": 0.67,
  "solverTopK": [
    { "rank": 1, "actionId": "trick:check#t1@cup_0", "labelZh": "查验左杯", "winProb": 0.67, "immediateBustProb": 0, "expectedSelfDrunkDelta": 0, "riskTag": "info_gain", "reasonZh": "验杯收益，求胜评分67%" }
  ]
}
```

- `winProb`、`solverBaselineWinProb` 沿用原字段名，代表当前目标下含路线收益、局势估值和长期成本的综合评分。`immediateBustProb` 表示此动作即时爆表概率。双杯首次选定尚未结算，第二次按两杯合计判定。
- 独立 CLI 的 `state.pendingGlassSlot` 指定已选待结算的首杯；该杯保留在 `cups` 和 `remainingPool` 中，基酒未知时不填已知值。`state.player.capacity` 可提供 `levelBase`、`persistentDelta`、`persistentSoul`、`roundSoul`、`matchPenalty`、`ceiling`，实测 `cap` 优先。
- CLI 的 `rules.coinAimSuccess` 默认 `0.5`，受控投币可指定至 `1`。候选 `coinWantFront=true` 瞄准水，`false` 瞄准 +9，未受控时不指定。`rules.maxTricksPerTurn` 仅用于显式规则限制，`budget.maxDepth` 控制主动决策深度，到达深度后仍结算本盘选杯。
- 玩家席可附 `uiFocus`、`autopilotStatus`、`endingPlan`、`exploration` 等字段。`match_started`、`rack_confirmed` 搭车投递；`turn_advice`、`rule_changed`、`cup_drunk`、`trick_used` 等变化默认合并 1500ms，`highPriority` 绕过本地合并。结算写入历史并清除在途决策。

## 4. P0 原生署名字幕

独立 `dgr_say` 发送 `say_command`；`dgr_act.line` 在 `decision_response` 顶层携带相同的三个字段。`requestId` 由 World 生成，格式为带连字符的 UUID。

```json
{
  "type": "say_command", "requestId": "047c8fc3-e4a7-4285-8153-675a3ce6042e",
  "speakerName": "桌宠", "line": "刚才那杯我没看清。"
}
```

- `worlds.dgr.speakerName` 是唯一名字来源，默认及清洗后为空时用「桌宠」，最多 16 个 Unicode 码点，去掉冒号，下一条生效。正文单行、最多 80 个码点。工具不允许指定署名。独立发言与动作附言共用权限和冷却，默认 4 秒，`0` 关闭冷却。
- 游戏线程通过原生 `WB_ApproachMessage` 显示 `名字：正文`。同时最多显示一条、等待一条，等待窗口为 1000ms；原版对白、演出和提示优先。确认可见后停留 2500ms。撤回前核验同世界、请求来源和文本身份，原版已接管时不得调用隐藏。
- 原版主字幕、配音和剧情完成回调由游戏管理。`emotionTag` 可省略，兼容词表见 [protocol.ts](./src/protocol.ts)；本版 `emotionTrigger=false`，不派发表情或配音。

```json
{ "type": "say_ack", "requestId": "047c8fc3-e4a7-4285-8153-675a3ce6042e", "status": "displayed" }
```

| `status` | 证据或含义 |
| --- | --- |
| `accepted` | 进入调度队列，尚未显示 |
| `displayed` | 原生控件与文本块的可见性、透明度、文字身份及来源通过检查 |
| `expired` | 未在等待窗口内获得空位 |
| `interrupted` | 已开始的提示被抢占、场景失效或授权撤回；可发生在 `displayed` 后 |
| `unavailable` | 当前无可用控件、场景、授权、队列空位或仍在冷却 |
| `failed` | 文本、原生执行、显示核验或撤回失败 |

独立发言等待 2200ms，只有 `accepted`、超时或断线时返回 `uncertain`。附言随动作立即返回 `sent`，后续按 `requestId` 搭车报告。附言被拦下不阻止合法动作。`displayed` 是控件读回，不证明玩家已看到画面。

## 5. P1 女主选杯

游戏侧仅截留已授权的 `GA_Fam_SelectGlass_C` 延迟完成回调，核验世界、活跃父状态和子能力实例、反射签名及合法杯。任何前置条件不符均透传原版。跨帧等待，不阻塞游戏线程。

### 5.1 游戏 → World：`decision_request`

```json
{
  "type": "decision_request", "actor": "femme",
  "turnToken": "f_eedb9a44722b4fe08faeb3e17200f714",
  "deadlineMs": 6920, "waitForever": false, "round": 4, "turn": 6, "phase": "trick_and_drink",
  "boardSummaryZh": "第4轮第6手｜女主席41/45，玩家32/33｜梵诡:三倍，量表2｜倒酒时公开度数（无序）:3/3/15｜左杯未知、中杯已选、右杯3°",
  "legalActions": [
    { "actionId": "drink:cup_0", "labelZh": "左杯" },
    { "actionId": "drink:cup_2", "labelZh": "右杯" }
  ],
  "solverTopK": [], "fallbackActionId": "native"
}
```

先同步本次可见盘面，再发送请求。每次能力激活独立生成 `f_` 加 32 位十六进制 GUID；双杯由游戏两次激活，不能按 `round/turn` 合并。按空间杯位排序，只提供尚可选的 `drink:cup_0` 至 `drink:cup_2`，无求解器排序或答案。`native` 仅为协议交还标志，不是模型合法动作。

`decisionHardDeadlineMs` 默认 7000，范围 1500–30000。硬时限从截获回调起算，`deadlineMs` 是发送时剩余毫秒，等待队列不会延长原生时限。`decisionSoftDeadlineMs` 是参考值；玩家席 `petTimeoutPolicy` 不适用于女主。

### 5.2 World → 游戏：`decision_response`

`dgr_act` 只要求 `turnToken` 和 `actionId`。无附言时发空正文，省略 `requestId` 和 `speakerName`。

```json
{
  "type": "decision_response", "turnToken": "f_eedb9a44722b4fe08faeb3e17200f714",
  "actionId": "drink:cup_2", "line": ""
}
```

World 校验席位、授权、当前窗口、时限和白名单，每个令牌最多提交一次。无效调用返回 `{text,failed:true}`。发送成功返回 `sent`。游戏线程再核验能力、轮次、牌桌变化、杯位映射和 `SelectedBy`，再调用原生 `Select(Glass)`，仍活跃时结束该能力。梵诡发动、饮用、结算与原版演出由游戏继续处理。

### 5.3 游戏 → World：`decision_ack`

```json
{
  "type": "decision_ack", "actor": "femme", "turnToken": "f_eedb9a44722b4fe08faeb3e17200f714",
  "status": "confirmed", "ok": true, "fallbackUsed": false, "executedActionId": "drink:cup_2"
}
```

- `confirmed`：游戏读回 `SelectedBy == Bartender`，World 核对同令牌、同席位、同提交动作、`ok=true` 且 `fallbackUsed=false`。仅表示选中，未宣称喝完或已结算。
- `fallback`：尚未进入 `Select`，超时、撤权、盘面变化或主动交回时，仅在原能力仍有效的情况下回放原回调一次。`fallbackUsed=true`，不猜原版结果。
- `cancelled`：原窗口消失、对象已换代或能力失效。`uncertain`：进入 `Select` 后证据不足，或回执与提交不一致。两者均不补选；未确认时 `executedActionId=""`。原生看门狗独立于托管采样。
- `submitted` / `rejected`：玩家席对请求的接收或拒绝，不代表游戏已完成动作。`pet_play` 可传玩家的 `solverTopK`、`fallbackActionId`；`wait_forever` 时 `deadlineMs=0`，`solver_fallback` 时由玩家席执行器计时。
- 玩家席 `femme_rule_reveal` 的 `rule:reroll` 为左键更改，`rule:accept` 为右键接受。兼容旧名 `rule:change`，发送本次白名单中的实际拼写。`ruleSuggestion.changeCoinCost` 为 `-1` 时费用未知（`dgr_state` 返回 `null`），`0` 表示免费。只有按钮可用、费用已知且能支付时才允许更改。提议、组合、费用、次数或可用性变化使旧决策失效。
- 玩家席灵魂弹窗：参谋的 `soul:accept` / `soul:reject` 分别对应获取和跳过。桥接在 `decision_request` 中将建议映射为执行器的 `soul:acquire` / `soul:skip`，提交以该次 `legalActions` 为准。

## 6. Cortico 映射与离线验证

固定工具表见 [tools.ts](./src/tools.ts)：`dgr_state` 读取当前席位，`dgr_act` 提交动作，`dgr_say` 独立字幕，`dgr_history` 分页读取结算（默认 10 条），`dgr_autopilot` 管理席位或已授权托管，`dgr_screen_rescue` 仅供玩家视角。断线读状态为 `uncertain`，已连接但尚无快照为 `empty`。

事件声明见 [events.ts](./src/events.ts)：`dgr.turn_prompt`、`dgr.round_result`、`dgr.visual_rescue` 使用 `flush`，`dgr.table_update` 默认 `debounce`，`dgr.bridge_status` 默认 `piggyback`。`dgr.player_voice` 为 `external` 来源的转写，仅供对话参考。

在扩展目录运行：

```powershell
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat test
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat
dotnet run --project solver/Dgr.Solver.Tests/Dgr.Solver.Tests.csproj -c Release
pnpm.cmd run verify
pnpm.cmd run sim
```

C++ 测试在合成 UE 对象表上执行实际原生实现；跨端回环使用真实 `BridgeSession`、合成内存和 `INativeStage` 替身。两者均不启动游戏。实际控件呈现、输入焦点、抢占顺序、选杯回调命中与双杯动画仍须在对应游戏版本中目击。

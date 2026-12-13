<p align="center">
  <img src="https://readme.sqnori.com/hero/dgr.webp" width="170" alt="cortico-world-dgr" />
</p>

<h1 align="center">Drunken Goddess Reflux · cortico-world-dgr</h1>

<p align="center">
  Invite Coo to the Steam table of Drunken Goddess Reflux (PUKEY GODDESS SHOT TRICK): live-verified on Steam 1.0.1.3088 for in-process player telemetry, L0 local solver autopilot, L2 advisor, and 11-ending routing—now with hot-switchable L0–L3 solver assist tiers (including L3 Pure Model filtering) plus experimental Femme-seat takeover &amp; signed subtitles (<strong>unverified live; see honest status matrix below</strong>).
</p>

<p align="center">
  <a href="./README.md">简体中文</a> ｜ English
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

> **Cortico Layer & Tags**: `kind = "world"` · `api = 6` · Tags: `game`, `external-setup`, `experimental` · Platform: `win32`

---

<!-- UNNORI-GALLERY:START -->
<p align="center">
  <img src="https://img.sqnori.com/readme/screenshots/dgr/01-cover-en.webp" width="840" alt="Drunken Goddess Reflux Cover" />
</p>
<!-- UNNORI-GALLERY:END -->

## ✨ Capabilities & Honest Verification Matrix

| Capability | Honest Status | Reality Check |
| :--- | :---: | :--- |
| **Steam `1.0.1.3088` In-Process Bridge Deploy & Restore** | ✅ Verified Live | Ships bundled `v0.8.0` payloads with Steam auto-detect, SHA-256 verification, foreign `version.dll` backup, and one-click restore |
| **Player Telemetry, Cup Posteriors & L2 Advisor** | ✅ Verified Live | Reads live drunkenness, hand cards, bottle pool, rule multipliers, revealed/deduced cups, and Expectiminimax Top-3 advice |
| **L0 Local Solver Silent Autopilot (`solver_autopilot`)** | ✅ Verified Live | Background-safe native in-process calls, zero mouse/keyboard hijack, silent 0-token, time dilation, 60fps coin-flip snipe, and save-reset guardrail |
| **11-Ending Route Planner & Bar Direct Interact / Radar** | ✅ Verified Live | Supports `END_000`–`END_100` and `auto_next_unowned`, zero-spoiler default, and hot-toggle map-wide soul radar |
| **Femme Seat Takeover (`soul_takeover`)** | 🚧 **Unverified Live (Roadmap)** | Passed offline mock loopback tests only—**not yet proven end-to-end on live Steam `1.0.1.3088`**; also requires the pet to opt in via `dgr_autopilot(femmeEnabled=true)` |
| **Native Signed Subtitles (`WB_ApproachMessage` / `dgr_say`)** | 🚧 **Unverified Live (Roadmap)** | Tested in mock loopback only; live in-game display appearance and native dialogue preemption are unverified |
| **L1 Strategy Command / L3 Pure Model (`pet_play`)** | 🧪 **Experimental** | Node L3 solver-stripping layer and L1 route command routing are live, pending long-match playtesting; L1 playstyle knobs are still planned |
| **P2 16 Idle Expressions / P3 Femme Rules / P4 Dual-AI / 3D Pathfinding** | 🥧 **Planned (Roadmap)** | Design roadmap only; not implemented in the native game bridge yet |

---

## 🚀 30-Second Quick Start

> **Requirements**: Windows x64 · Steam copy of *Drunken Goddess Reflux* (AppID `4150720`, `1.0.0` or `1.0.1.3088`) · [.NET 8+ Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) · Cortico / Coopanion (Node `>= 22.13.0`).

1. **Install & Enable**: Open Coopanion, go to **`World extensions → Extension market`**, install `cortico-world-dgr`, and enable it.
2. **Deploy the Reversible Bridge**: Close the game first, open this extension's WebUI panel to verify the detected Steam folder, and click **One-Click Inject** (all bridge payloads are bundled; no manual build required).
3. **Launch the Game**: Start *Drunken Goddess Reflux* from Steam. The in-process bridge connects automatically over localhost loopback; use the WebUI **Seat & Assist Tier Deck** to hot-switch between `L0–L3` or inspect the experimental `soul_takeover` diagnostic bar.

> <img src="https://img.sqnori.com/stickers/Nori_peek.webp" width="58" align="left" alt="Nori peeking" />
> <strong>Timeout &amp; Disconnect Safety</strong>: Closing Coopanion, network hiccups, or slow model replies never soft-lock a match—if the Femme decision hard deadline expires (default 7 s) or the socket drops, control returns cleanly to the game's native selection and only the bridge's own subtitle is cleared.<br clear="left" />

---

## 🎮 Hot-Switchable L0–L3 Assist Tiers & Seat Modes

### Solver Assist Tiers (`worlds.dgr.solverAssistLevel`, hot-reloadable)

| Tier | Value | Decision Maker | Status | Behavior |
| :--- | :--- | :--- | :---: | :--- |
| **L0 · Full Autopilot** | `auto_l0` | Local solver | ✅ Verified | Paired with `solver_autopilot`: silent 0-token, zero input hijack |
| **L1 · Strategy Command** | `strategy_l1` | Pet route + solver moves | 🧪 Partial | Solver plays moves while reporting round recaps; pet steers endings/pause via `dgr_autopilot` (playstyle knobs planned) |
| **L2 · Advisor Assist** | `advisor_l2` | Human or pet + advisor | ✅ Verified | Exposes cup posteriors, bust odds, and Top-3 solver advice |
| **L3 · Pure Model** | `pure_model_l3` | Pure LLM reasoning | 🧪 Filter Live | Strips solver scores, deductions, and hidden cup probabilities from `dgr_state` & `dgr.turn_prompt`, with neutral action ordering |

### Seat Modes (`worlds.dgr.bridgeMode`)

| Mode | Visible Seat | Decision & Execution | Status |
| :--- | :---: | :--- | :---: |
| **Advisor** (`advisor_watch`) | Player | Read-only board telemetry & L2 advice (or L3 pure chat); never touches controls | ✅ Verified |
| **Autopilot** (`solver_autopilot`) | Player | Requires `allowAutopilotInput = true`; supports L0 silent cruise or L1 strategy command | ✅ L0 Verified |
| **Pet Play** (`pet_play`) | Player | Requires `allowAutopilotInput = true`; Coo picks moves via `dgr_act` in L2 or L3 | 🧪 Experimental |
| **Femme Seat** (`soul_takeover`) | Femme | You play player seat; Coo must opt in via `dgr_autopilot(femmeEnabled=true)` | 🚧 **Unverified Live** |

### Why `soul_takeover` May Appear Inactive in `0.8.0`

1. **Opt-In Required**: Entering a match sends one opt-in prompt; if Coo stays silent and never calls `dgr_autopilot(femmeEnabled=true)`, native AI keeps picking glasses. The revamped WebUI now displays live seat diagnostics and a **Re-Invite Pet** button.
2. **Independent Subtitle Gate**: If `worlds.dgr.allowModelSpeak` is `false`, all subtitles are rejected; `allowModelAct`, `allowModelSpeak`, `personaMode`, and `speakerName` are now directly editable in the Femme WebUI deck.
3. **Live Hook Still Unverified**: Even after opt-in, `GA_Fam_SelectGlass_C` interception and `WB_ApproachMessage` display have only been verified in mock loopback tests, not yet across a full live Steam `1.0.1.3088` match.

> <img src="https://img.sqnori.com/stickers/Nori_plead.webp" width="58" align="left" alt="Nori pleading reminder" />
> <strong>Unofficial Fan Extension &amp; Streaming Guidelines</strong>: This is an independent community experimental project unaffiliated with Alliance Arts or WHO YOU, and ships <strong>zero</strong> game artwork, audio, video, or extracted assets. The publisher's official streaming and fan-work guidelines mark game modification as restricted and note that monetized videos should skip the opening movie—please use this strictly for personal local play and review the publisher's latest terms before recording or streaming.<br clear="left" />

---

## 🛡️ Privacy, Reversible Injection & Guardrails

- **Localhost Loopback & Ephemeral Token**: The WebSocket server binds strictly to `127.0.0.1:0` with a fresh 16-byte random handshake token written atomically to `%LOCALAPPDATA%\Coopanion\dgr-bridge.json` (never printed in logs or events). Nothing is exposed to LAN or uploaded externally.
- **Strict Fair-Vision Isolation**: In `soul_takeover`, the bridge, tools, and WebUI panel share a single public whitelist—player hand cards, private cup checks, solver scores, exploration radar, and screen rescue are never exposed to the Femme seat, even with `details=true`.
- **Reversible Install & SHA-256 Checks**: Managed files are tracked in `.managed_by_cortico.json`, existing third-party `version.dll` files are backed up as `version.dll.pre_cortico.bak`, installs/uninstalls are blocked while the game is running, and uninstalling restores backups cleanly.
- **Layered Input Guardrails**: Automated player-seat input defaults to `false` (`x-warning`); global emergency stop (`F8` by default) pauses input and resets `1.0x` time dilation; visual rescue captures strictly the game client window (never the desktop) and is disabled in Femme seat mode.
- **Transparent Local Storage**: Only one local file (`<dataDir>/dgr/history.json`) is stored inside Cortico `dataDir`, registered in `webUi().storage` for one-click inspection and clearing.

---

## 🧩 Cortico Contract, Tags & Philosophy

- **Contract & Layer Isolation**: Declares `cortico.kind = "world"`, `cortico.api = 6`, and synced `describe.json`. Stays isolated inside its own `dataDir` and `worlds.dgr` config section—never reads `ctx.botDir`, `ctx.botName`, or sibling World state, and never overrides Bot Persona or Memory.
- **Tag Rationale**:
  - `game`: Bridges the single-player Steam title *Drunken Goddess Reflux* for live perception, co-play, and recaps;
  - `external-setup`: Requires the Steam game, .NET 8+ Runtime, and one-click bridge setup in the WebUI panel;
  - `experimental`: Native `0.8.0` Femme takeover and signed subtitles are actively being playtested and may evolve across game updates.
- **Philosophy in Practice**:
  - **Future-Proof Primitives**: Six compact tools (`dgr_state`, `dgr_act`, `dgr_say`, `dgr_history`, `dgr_autopilot`, `dgr_screen_rescue`) and factual telemetry events documented in [`PROTOCOL.md`](./PROTOCOL.md), without hardcoded dialogue scripts;
  - **Minimal Intervention**: Blocks only real safety boundaries (running-game writes, illegal action IDs, unauthorized player input, hard-timeout fallback), leaving participation, strategy, banter, and silence up to Coo and you;
  - **Honest Epistemology**: Separates subtitle dispatch from widget display verification (`accepted` ≠ `displayed`), separates action submission from read-back confirmation (`sent` ≠ `confirmed`), distinguishes inferred vs. revealed cups, and reports `uncertain` on disconnect.

> <img src="https://img.sqnori.com/stickers/Nori_idea.webp" width="58" align="left" alt="Nori lightbulb idea" />
> <strong>Why Coo Chooses Whether to Sit Down</strong>: Enabling `soul_takeover` simply pulls out the chair across the table—you grant permission, and Coo decides whether to join, trust your bluff, or tease you. If Coo chooses silence, the game flows on naturally.<br clear="left" />

---

## ⚙️ Configuration

All settings live in Coopanion's WebUI config page (hot-reloaded unless marked otherwise):

| Config Key | Default | Hot | Description |
| :--- | :--- | :---: | :--- |
| `worlds.dgr.gameDir` | Auto-detect | ✅ | Steam game root folder; leave blank to detect AppID `4150720` |
| `worlds.dgr.bridgeMode` | `soul_takeover` | ✅ | Mode: `advisor_watch`, `pet_play`, `solver_autopilot`, or `soul_takeover` (experimental) |
| `worlds.dgr.solverAssistLevel` | `advisor_l2` | ✅ | Solver assist tier: `auto_l0`, `strategy_l1`, `advisor_l2`, or `pure_model_l3` |
| `worlds.dgr.personaMode` | `companion` | ✅ | `companion` keeps Coo's own persona; `canonical_rp` adds opt-in character framing |
| `worlds.dgr.allowModelAct` | `true` | ✅ | Allows Coo to accept the Femme seat and pick glasses; disabling returns control to the game |
| `worlds.dgr.allowModelSpeak` | `true` | ✅ | Allows signed in-game subtitles (shared by standalone lines and action lines) |
| `worlds.dgr.speakerName` | `桌宠` | ✅ | Subtitle speaker prefix (up to 16 chars, isolated from other Worlds; next line) |
| `worlds.dgr.decisionHardDeadlineMs` | `7000` | ✅ | Femme glass selection hard timeout (`1500–30000ms`) before native fallback |
| `worlds.dgr.sayCooldownSec` | `4` | ✅ | Minimum seconds between subtitles (`0–120`; `0` disables cooldown) |
| `worlds.dgr.allowAutopilotInput` | `false` | ✅ | High-privilege opt-in for automated player-seat control (does not affect Femme seat) |
| `worlds.dgr.targetEnding` | `none` | ✅ | Player-seat route goal: `none`, `auto_next_unowned`, or `END_000`–`END_100` |
| `worlds.dgr.petTimeoutPolicy` | `wait_forever` | ✅ | `pet_play` timeout behavior: `wait_forever` or `solver_fallback` |
| `worlds.dgr.emergencyStopHotkey` | `F8` | ✅ | Global hotkey to pause/resume autopilot and reset `1.0x` speed (`F1–F12`, `Pause`, `End`) |
| `worlds.dgr.timeDilation` | `1` | ✅ | In-process autopilot game speed (`1.0–10.0x`), auto-resets to `1.0x` on pause/disconnect |
| `worlds.dgr.bridgeBackend` | `inprocess_dll` | ❌ | `inprocess_dll` (default) or `external_probe` (read-only probe; restart required) |

<details>
<summary>📋 View 10 Advanced Configuration Options</summary>

| Config Key | Default | Hot | Description |
| :--- | :--- | :---: | :--- |
| `worlds.dgr.decisionSoftDeadlineMs` | `4500` | ✅ | Advisory response target sent to the bridge (`1000–20000ms`) |
| `worlds.dgr.updateDebounceMs` | `1500` | ✅ | Debounce window for routine table updates (`0–15000ms`) |
| `worlds.dgr.maxHistoryItems` | `100` | ✅ | Max objective round/match recaps kept locally (`10–500`) |
| `worlds.dgr.bridgeFile` | Default path | ❌ | Custom loopback discovery file path for isolated debugging (restart required) |
| `worlds.dgr.autoLaunchProbe` | `false` | ❌ | `external_probe` only: auto-spawn read-only UE 5.8 probe on start (restart required) |
| `worlds.dgr.enableSearchRadar` | `false` | ✅ | Spoiler mode: off by default; when on, ranks map-wide soul spots in bar exploration |
| `worlds.dgr.pauseBeforeEndingChoice` | `false` | ✅ | Pause before the final ending-branch dialogue for manual confirmation |
| `worlds.dgr.enableVisualRescue` | `true` | ✅ | Allow game-window-only multimodal capture if player-seat automation stalls |
| `worlds.dgr.maxRescueSteps` | `5` | ✅ | Max consecutive visual-rescue actions per stall window (`1–10`) |
| `worlds.dgr.enableFastSkip` | `false` | ✅ | Auto-skip skippable comics/cutscenes during in-process autopilot |

</details>

---

## 📜 Licensing & Third-Party Notices

This repository uses **layered code and visual asset licensing**—see [`ASSETS_LICENSE.md`](./ASSETS_LICENSE.md) for full details:

- **Source Code & Docs (MIT)**: Root [`LICENSE`](./LICENSE) applies to this extension's code and documentation only, excluding game assets, commissioned stickers, and decorative images.
- **Bundled Vector Icons & Open-Source Components**:
  - 29 dual-size hand-drawn WebUI SVG icon pairs from Unnori Studio's "Sakura Night Letters" (`nori/`, auto-switching to `-mini` at `≤ 18px`, MIT License, bundled at [`assets/icons/nori/LICENSE.txt`](./assets/icons/nori/LICENSE.txt));
  - [MinHook](https://github.com/TsudaKageyu/minhook) (Copyright (C) 2009–2017 Tsuda Kageyu, BSD 2-Clause License), statically linked into `version.dll`.
- **Zero Game Assets**: Neither this repository nor the npm package contains any artwork, audio, video, blueprints, or extracted files from *Drunken Goddess Reflux*.

---

## 🧰 Tools, Events & Local Verification

<details>
<summary>📋 View All 6 Tools, 6 Events &amp; Local Verification Commands</summary>

### Tools Exposed to Coo (6)

| Tool | Scope | Purpose |
| :--- | :---: | :--- |
| `dgr_state` | Read | Read visible board state, drunkenness, active rule, and pending turn token (public whitelist in Femme seat) |
| `dgr_act` | Act / Speak | Submit a whitelisted legal action for the active seat with an optional signed subtitle |
| `dgr_say` | Speak | Send a signed native auxiliary subtitle and wait for the real widget display receipt |
| `dgr_history` | Read | Paginated query over local objective round and match recaps (default 10) |
| `dgr_autopilot` | Act | Opt in/out of the Femme seat, or update player-seat ending route, mode, and pause state |
| `dgr_screen_rescue` | Read / Act | Player seat only: capture strictly the game client window and run guarded rescue primitives |

### Events Pushed to Coo (6)

| Event Type | Trigger | Origin | Description |
| :--- | :---: | :---: | :--- |
| `dgr.turn_prompt` | `flush` | `internal` | Visible board, legal action whitelist, and deadline (Femme sees legal glasses only) |
| `dgr.table_update` | `debounce` | `internal` | Notable table updates (rule shifts, close calls, checks, or trick plays) |
| `dgr.round_result` | `flush` | `internal` | Objective summary when a round or match ends |
| `dgr.player_voice` | `flush` | `external` | Player microphone speech transcript during a match (non-instructional reference) |
| `dgr.bridge_status` | `piggyback` | `internal` | Connection, seat, and subtitle receipts; notifies once when Femme seat opens |
| `dgr.visual_rescue` | `flush` | `internal` | Delivers a game-window screenshot and diagnostics when L2 visual rescue triggers |

### Local Build & Verification

```powershell
# 1. C++ native bridge tests & Release build (requires Visual Studio C++ x64 tools + .NET 8 SDK)
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat test
cmd.exe /d /c bridge\Dgr.NativeBridge\build.bat

# 2. C# solver & actuator regression suite
dotnet run --project solver/Dgr.Solver.Tests/Dgr.Solver.Tests.csproj -c Release

# 3. WebUI bundle, dual TypeScript checks, Vitest suite & headless simulation
pnpm install
pnpm run verify
pnpm run sim
```

</details>

<!-- 1. Adaptive four-pointed star divider -->
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/divider?mode=dark" />
    <img src="https://readme.sqnori.com/svg/divider?mode=light" alt="divider" width="100%" />
  </picture>
</p>

<!-- 2. Unnori Suite (live cloud SVG card) -->
<details>
<summary>✨ Unnori's Cortico Extension Suite</summary>

<!-- UNNORI-SUITE-EN:START -->
<p align="center">
  <a href="https://readme.sqnori.com/suite?lang=en&amp;from=cortico-world-dgr">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/suite?current=cortico-world-dgr&amp;mode=dark&amp;lang=en" />
      <img src="https://readme.sqnori.com/svg/suite?current=cortico-world-dgr&amp;mode=light&amp;lang=en" alt="Unnori's Cortico Extension Suite (Live Directory)" width="100%" />
    </picture>
  </a>
</p>
<p align="center"><sub>Live cloud directory — click the card above to open clickable GitHub &amp; npm links at <a href="https://readme.sqnori.com/suite?lang=en&amp;from=cortico-world-dgr">readme.sqnori.com/suite</a>.</sub></p>
<!-- UNNORI-SUITE-EN:END -->

</details>

<!-- 3. Random English studio note card (falls back gracefully until readme/notes/dgr.json is uploaded) -->
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/note/@dgr?mode=dark&amp;lang=en" />
    <img src="https://readme.sqnori.com/note/@dgr?mode=light&amp;lang=en" alt="Studio Note" />
  </picture>
</p>

<!-- 4. Custom OC visit counter -->
<p align="center">
  <img src="https://counter.sqnori.com/@Unnori.cortico-world-dgr?length=5&amp;height=112&amp;gap=2&amp;hd=1" alt="Visits" />
</p>

<!-- 5. Collapsible tip jar (Afdian recommended for international users + WeChat 0% fee + Credits preview) -->
<!-- UNNORI-TIP-EN:START -->
<details>
<summary>☕ Buy the Little Fox a Milk Tea (Afdian, WeChat Tip &amp; Credits)</summary>

<p align="center">
  <em>"Support with a tip if you can, or just stop by and say hi—no pressure at all, wishing you good health!"</em><br/>
  <strong>Recommended for international users — Afdian:</strong> <a href="https://ifdian.net/a/nori-studio">ifdian.net/a/nori-studio</a> (supports custom amounts &amp; messages; ~6% platform fee, whereas WeChat Pay below has <strong>0% fee</strong>).
</p>

<p align="center">
  <img src="https://img.sqnori.com/2026/11/d2f19471e015c047bdeaf020ac6a3ea8.jpg" width="210" alt="WeChat Tip QR Code" />
  &nbsp;&nbsp;&nbsp;&nbsp;
  <img src="https://img.sqnori.com/stickers/Nori_love.webp" width="196" alt="Nori Love Sticker (Artist: MihuaShi @十一飒)" />
</p>

<p align="center">
  <strong>WeChat Pay (0% platform fee, straight to personal wallet):</strong> supports custom amounts, <strong>anonymous tips</strong>, and optional messages.<br/>
  Want to be in the credits? Leave your preferred display name in the message — otherwise I'll keep you anonymous to respect your privacy.
</p>

<p align="center">
  <a href="https://readme.sqnori.com/sponsor?lang=en&amp;from=cortico-world-dgr">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/credits?mode=dark&amp;lang=en" />
      <img src="https://readme.sqnori.com/svg/credits?mode=light&amp;lang=en" alt="Supporters &amp; Credits (Latest Only)" />
    </picture>
  </a>
</p>
<p align="center"><sub>Standalone sponsor &amp; full credits page: <a href="https://readme.sqnori.com/sponsor?lang=en&amp;from=cortico-world-dgr">readme.sqnori.com/sponsor</a></sub></p>

<p align="center">
  <sub>
    Sticker artist: MihuaShi <a href="https://www.mihuashi.com/profiles/368212">@十一飒</a> | Commissioner: @云纪 (Nori)<br/>
    Free for personal chat stickers; <strong>no AI training/generation, no claiming as your own OC, and no commercial use</strong>. See <a href="https://img.sqnori.com/stickers/LICENSE">stickers/LICENSE</a> &amp; <a href="./ASSETS_LICENSE.md">ASSETS_LICENSE.md</a>.
  </sub>
</p>

</details>
<!-- UNNORI-TIP-EN:END -->

<!-- 6. Thank-you line + English Studio Crest -->
<p align="center">
  <img src="https://img.sqnori.com/stickers/Nori_sparkle.webp" width="56" align="middle" alt="Nori Sparkle" />
  &nbsp;If this extension helped you out, a Star or a quick note makes all three of us super happy!
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://readme.sqnori.com/svg/crest?mode=dark&amp;lang=en" />
    <img src="https://readme.sqnori.com/svg/crest?mode=light&amp;lang=en" alt="Made with love by Nori, Yuni &amp; Gemini" />
  </picture>
</p>

<p align="center">
  <sub>
    Code is MIT licensed (<a href="./LICENSE">LICENSE</a>), bundling Unnori Hand-Drawn "Sakura Night Letters" SVG icons (MIT) &amp; MinHook (BSD 2-Clause); commissioned Nori stickers (<code>Nori_*.webp</code>) by MihuaShi <a href="https://www.mihuashi.com/profiles/368212">@十一飒</a> (commissioned by @云纪, see <a href="https://img.sqnori.com/stickers/LICENSE">stickers/LICENSE</a>); other decorative visuals are AI-generated (including fan-art adaptations)—see <a href="./ASSETS_LICENSE.md">ASSETS_LICENSE.md</a>.
  </sub>
</p>

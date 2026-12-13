# 《酒鬼女神的酒诡》方案 A 进程内注入架构设计（薄 C++ `version.dll` + `hostfxr` 托管现成 C# 求解器）

> **文档状态**：原始架构以游戏 `1.0.0` 为基线。桥接 `0.8.0` 增加 ABI 4、原生辅助字幕和女主选杯；现行契约见 [PROTOCOL.md](../PROTOCOL.md)。选杯蓝图静态证据来自 `1.0.1.3088`，两版均需实机验收。  
> **适用项目**：`cortico-world-dgr`（向后兼容现有 `PROTOCOL.md`、C# `Dgr.Solver` 与外置只读探针 `Dgr.Ue5Probe`）  
> **前置基线**：内部字段偏移见 [DGR_INTERNALS.md](./DGR_INTERNALS.md)，11 结局双层规划与护栏规范见 [PHASE2_DESIGN.md](./PHASE2_DESIGN.md)。

---

## 1. 架构目标与三层存量复用（零重造轮子）

### 1.1 为什么从「外置探针 + 模拟键鼠」升级为方案 A

| 痛点维度 | 旧路线（外置 `Dgr.Ue5Probe.exe` + `SendInput`） | 方案 A（进程内 `version.dll` + `hostfxr` 托管 C#） |
| :--- | :--- | :--- |
| **采样速度与延迟** | 每 `250ms` 跨进程几十次 `ReadProcessMemory` 系统调用 | 进程内指针直读（纳秒级，SEH 保护）+ `ProcessEvent` 边沿标脏（当帧响应） |
| **执行精度** | `W/A/S/D` 逐格挪焦点 + 95ms 冷却；多手牌难以精确定位；3D 需录 35 个路点防卡墙 | 直接调用游戏原生 C++ 方法：直指目标 `ABCS_Glass*` / `ABCS_SkillItem*` / `UUINavComponent*` / `ABCS_InteractObject*`，**100% 精准零漂移** |
| **运行速度** | 原速播动画 + 逐键步进 + 3D 跑路 | 免走路 + 免按键步进 + 漫画/对白直跳 + UE5 原生 **`SetTimeDilation` (1x–10x)** 全局倍速 |
| **前台与键鼠占用** | 必须游戏窗口置顶前台，人类一动鼠标就停 | **完全解绑前台焦点与键鼠硬件**，游戏挂后台/最小化照样全速运行 |
| **代码复用度** | — | **100% 复用现有 `Dgr.Solver`、`EndingRoutePlanner`、`Ue5MemoryReader` 采样逻辑、`AutopilotGuardrails` 与 `BridgeSession`**，不重写一行求解器或协议代码 |

### 1.2 总体分层架构

```mermaid
flowchart TB
    subgraph GameProc["UE 5.8 游戏进程 (PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe)"]
        subgraph Native["薄 C++ 原生桥接层 (Binaries/Win64/version.dll, ~500 行)"]
            Proxy["VERSION.dll 17 导出透传<br/>(复用 proxy_x64.asm 模板)"]
            Hooks["MinHook 挂钩层<br/>UGameViewportClient::Tick<br/>UObject::ProcessEvent<br/>女主选杯延迟完成回调（授权时）"]
            Queue["GameThread 单线程命令队列<br/>+ SEH SafeReadMemory<br/>+ IsValidUObject GC 校验"]
            Invoker["原生执行器原语<br/>SetSelectedActor + HandleConfirmInput<br/>NotifyNavigatedTo + SimulateSelect/Return<br/>ABCS_InteractObject::Interacted<br/>ASC::HandleGameplayEvent(Input.Next)<br/>SetTimeDilation / RequestSkip"]
            HostFxr["hostfxr.dll 动态引导器<br/>(工作线程初始化 .NET 8 CLR)"]
        end

        subgraph Managed["进程内托管 C# 层 (Binaries/Win64/dgr_bridge/)"]
            Bootstrap["Dgr.InProcessHost.dll<br/>(UnmanagedCallersOnly 入口 + NativeApi 绑定)"]
            MemAcc["InProcessMemoryAccessor<br/>(实现 IMemoryAccessor -> SafeReadMemory)"]
            Reader["复用 Ue5MemoryReader<br/>(900+ 行实证快照 + 严格雾战隔离)"]
            Solver["复用 Dgr.Solver.dll<br/>(Expectiminimax + 11 结局路线规划器)"]
            Exec["InProcessNativeExecutor<br/>(替代 Win32InputDriver, 复用 Guardrails)"]
            WSClient["复用 BridgeSession<br/>(127.0.0.1 WS 客户端 + 静默退避)"]
        end

        UE5["UE 5.8 引擎主循环 & /Script/Bacchus"]
    end

    subgraph Host["Cortico / Coopanion 宿主 (cortico-world-dgr TypeScript)"]
        WSServer["本地 WS 服务端 (127.0.0.1:0 + dgr-bridge.json)"]
        World["DgrWorld 路由 / 工具 / 事件节流"]
        LLM["桌宠 LLM (Cortina)"]
    end

    UE5 -- "每帧 GameThread" --> Hooks
    Hooks --> Queue
    Queue --> Invoker --> UE5
    HostFxr -. "一次加载" .-> Bootstrap
    Bootstrap --> MemAcc --> Reader
    Reader --> Solver --> Exec
    Exec -- "入队 NativeCommand" --> Queue
    Bootstrap <--> WSClient
    WSClient <-->|"JSON over WS (PROTOCOL v1/v2)"| WSServer
    WSServer <--> World <--> LLM
```

### 1.3 可复用存量盘点（遵循 `unnori-cortico-dev` 第一铁律）

| 层级 | 已有资产路径 | 复用方式 |
| :--- | :--- | :--- |
| **原生 Proxy 模板** | `cortico-world-dancingline/native-mod/src/proxy_x64.asm`<br/>`cortico-world-dancingline/native-mod/third_party/minhook/`<br/>`cortico-world-dancingline/native-mod/build.bat` | 直接复用 `ml64` + `cl` + `MinHook`（BSD-2-Clause）构建管线，将 47 个 `hid.dll` 导出替换为 `version.dll` 17 个导出 |
| **C# 求解与规划** | `solver/Dgr.Solver/`（56+ 项单测） | 零改动直接由 `Dgr.InProcessHost` 引用 |
| **C# 内存读模型** | `bridge/Dgr.Ue5Probe/Ue5MemoryReader.cs` & `Ue5Offsets.cs` | 仅抽出 2 方法接口 `IMemoryAccessor`，外置 `ReadProcessMemory` 与进程内 `SafeReadMemory` 共用同一份读取逻辑与防作弊雾战规则 |
| **C# 协议与护栏** | `bridge/Dgr.Ue5Probe/BridgeSession.cs`<br/>`bridge/Dgr.Ue5Probe/Actuator/AutopilotGuardrails.cs` | 直接复用 WebSocket 协议、双锁授权校验、高危确认弹窗拦截与 11 结局偏航红线 |
| **TS World 层** | `src/world.ts`、`src/bridge.ts`、`src/protocol.ts`、`src/installer.ts` | 协议向后兼容扩展能力位；`installer.ts` 参照 `cortico-world-dancingline/src/installer.ts` 补齐可逆 DLL 安装/卸载 |

---

## 2. UE 5.8 精确调用签名与二进制实证核对表

> **基线二进制**：`PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe` v1.0.0（`++UE5+Release-5.8-CL-58902052`，ImageBase = `0x140000000`，x64 MSVC `__fastcall` ABI）。  
> 下表**全部地址、虚表槽位、字节特征与内部门禁逻辑均已通过 Capstone x64 反汇编逐条核实**。

### 2.1 引擎全局入口与核心钩子

| 符号 | VA (`ImageBase=0x140000000`) | RVA | 精确 C++ x64 签名 / 虚表槽位 | 核实依据与用途 |
| :--- | :---: | :---: | :--- | :--- |
| **`GNamePool`** | `0x148848980` | `0x8848980` | `FNamePool*`（块数组 `+0x10`） | Phase 1 已实机核实 |
| **`GUObjectArray`** | `0x148916980` | `0x8916980` | `Objects` @ `+0x00`, `NumElements` @ `+0x08` (`0x8916988`) | UE 5.8 `FUObjectItem` 步长 `0x18`，`+0x00` Flags（高 32 位含 `0x10200000` Garbage/PendingKill 掩码），`+0x08` `UObject*` |
| **`GEngine`** | `0x14899C1C8` | `0x899C1C8` | `UEngine**` | 从 `execSetGlobalTimeDilation` (`0x1428B0ABE`) 核实 |
| **`UGameViewportClient::Tick`** | **`0x14289F6B0`** | **`0x289F6B0`** | `void __fastcall Tick(UGameViewportClient* This, float DeltaTime);`<br/>（`UGameViewportClient` 主虚表 `0x146F07148` 槽位 **99 / `+0x318`**） | **主 GameThread 帧泵钩子**。前 24 字节：`48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 40 48 8D 99 18`（无 RIP 相对寻址，MinHook 极稳）。标题/对局/3D 探索及**窗口最小化后台均稳定每帧触发 1 次** |
| **`UObject::ProcessEvent`** | **`0x1414CE1E0`** | **`0x14CE1E0`** | `void __fastcall ProcessEvent(UObject* This, UFunction* Function, void* Parms);`<br/>（`UObject` 虚表槽位 **74 / `+0x250`**） | 已在 `UBCS_ActorSelectionSubsystem` 与 `UBCS_AbilityTask_WaitNextInput` 双虚表交叉验证为同一地址。前 24 字节：`40 55 56 57 41 54 41 55 41 56 41 57 48 81 EC 00 01 00 00 48 8D 6C 24 30`。支持动态读 `vtable[74]` 抗小补丁 |
| **`UObject::FindFunctionChecked`** | `0x1414C96A0` | `0x14C96A0` | `UFunction* __fastcall FindFunctionChecked(const UObject* This, FName InName);` | 从 `OnStartSelect` 包装 (`0x144C8B32C`) 核实；也可通过遍历 `UClass` / `GUObjectArray` 查 `UFunction*` 避免找不到时触发断言 |
| **`FMulticastScriptDelegate::ProcessMulticastDelegate`** | `0x142301F30` | `0x2301F30` | `void __fastcall ProcessMulticastDelegate(void* Delegate, void* Parameters);` | 统一广播任意 Blueprint MulticastDelegate（如 `OnSelectedActorConfirmed`） |

### 2.2 牌桌选杯与酒诡卡执行（`UBCS_ActorSelectionSubsystem` + `ABCS_SkillItem`）

| 符号 | VA | RVA | 精确 C++ x64 签名 | 反汇编核实的前置条件与行为 |
| :--- | :---: | :---: | :--- | :--- |
| **`UBCS_ActorSelectionSubsystem::SetInputMode`** | `0x144E230B0` | `0x4E230B0` | `void __fastcall SetInputMode(void* This, uint8_t Mode);` | `Mode`: `0 = Mouse`，`1 = Keyboard/Gamepad Nav`。若当前已是目标模式直接返回；切至 `1` 时内部调 `0x144E1FAD0` 初始化导航态 |
| **`UBCS_ActorSelectionSubsystem::SetSelectedActor`** | **`0x144E230D0`** | **`0x4E230D0`** | `void __fastcall SetSelectedActor(void* This, void* NewActor);` | ① 检查重入保护 `[This + 0xF9] == 0`；② 若 `SelectedActor (+0xB8) == NewActor` 直接返回；③ 写入 `SelectedActor (+0xB8) = NewActor`，且在 `CurrentInputMode (+0xD0) == 1` 时同步置 `SubsystemHoveredActor (+0xC0) = NewActor`；④ 广播 `OnSelectedActorChanged (+0x38)` |
| **`UBCS_ActorSelectionSubsystem::HandleConfirmInput`** | **`0x144E20AE0`** | **`0x4E20AE0`** | `void __fastcall HandleConfirmInput(void* This);` | **核心确认入口（与实机按 `Enter` 完全等价）**：① 校验 `bSelectionEnabled (+0xFA) != 0`；② 要求 `CurrentInputMode (+0xD0) == 1`；③ 校验 `SelectedActor (+0xB8)` 有效且 `SubsystemHoveredActor (+0xC0) == SelectedActor`；④ 广播 `OnSelectedActorConfirmed (+0x58)`（传 `{ AActor* }`）并调用 `SelectedActor->NotifyActorOnClicked(LeftMouseButton)`（虚表 `+0x3A8`） |
| **`ABCS_SkillItem::SkillItemData`** | 字段偏移 | **`+0x2B0`** | `UBCS_SkillItemDataAsset*` | 通过 `UBCS_ActorSelectionSubsystem::RegisteredActors (+0x68)` 枚举当前桌面全部已注册 Actor：类名含 `Glass` 按 `RootComponent->RelativeLocation.X` 匹配 `slot 0/1/2`，类名含 `SkillItem` 读 `+0x2B0 -> SkillItemID (+0x34)` 精确匹配目标酒诡手牌实例，**彻底解决多张手牌下无法精确定位的问题** |

> **关键工程发现（避免暗坑 #1）**：  
> `HandleConfirmInput`（`0x144E20AE0`）在 `CurrentInputMode (+0xD0) == 0`（鼠标模式）时**不会直接确认**，而是走 `0x144E1FAD0` 仅切回键盘模式并置 `[This+0x160]=1` 后返回！  
> **正确调用序列**（GameThread 内）：
> 1. 校验 `IsSelectionEnabled (+0xFA) != 0`；
> 2. 若 `CurrentInputMode (+0xD0) != 1`，先调 `SetInputMode(sub, 1)`；
> 3. 调 `SetSelectedActor(sub, targetActor)`；
> 4. 核验 `SelectedActor (+0xB8) == targetActor && SubsystemHoveredActor (+0xC0) == targetActor`（若 `targetActor` 原本已是 `SelectedActor` 但 `SubsystemHoveredActor != targetActor`，先 `SetSelectedActor(sub, nullptr)` 再 `SetSelectedActor(sub, targetActor)`）；
> 5. 调 `HandleConfirmInput(sub)` 完成 100% 原生确认。

### 2.3 UINav 菜单 / 选酒架 / 梵诡 / 灵魂 / 结局分支按钮执行

| 符号 | VA | RVA | 精确 C++ x64 签名 | 反汇编核实的前置条件与行为 |
| :--- | :---: | :---: | :--- | :--- |
| **`UUINavComponent::OnButtonClicked`** | `0x144C99060` | `0x4C99060` | `void __fastcall OnButtonClicked(void* This);` | **反汇编揪出隐蔽暗坑 #2**：内部检查 `UINavPC->bWaitingForInputCooldown (+0xE3) == 0` **且在 `0x144C9915D` 校验 `NavButton->IsHovered()`（`0x143D89E10`）**！游戏在后台或鼠标未悬停在该按钮时，直接调 `OnButtonClicked` 会被静默拦截！ |
| **`UUINavPCComponent::NotifyNavigatedTo`** | **`0x144CAFB20`** | **`0x4CAFB20`** | `void __fastcall NotifyNavigatedTo(void* This, void* TargetUINavComp);` | 将 `ActiveWidget` 的当前焦点合法切换至目标 `UUINavComponent*`（更新 `CurrentComponent (+0x358)` 并刷新按钮高亮样式），**不需要发送任何 `W/A/S/D` 键** |
| **`UUINavPCComponent::SimulateSelect`** | **`0x144CB2250`** | **`0x4CB2250`** | `void __fastcall SimulateSelect(void* This);` | **推荐主通道（零鼠标悬停依赖、无视按键冷却、后台窗口 100% 生效）**：读取 `ActiveWidget (+0xC0) -> CurrentComponent (+0x358)`，依次完整触发 `NavButton->OnPressed (+0x558)` → `ActiveWidget->OnStartSelect` (`0x144C8B310`) → `NavButton->OnClicked (+0x548)` → `NavButton->OnReleased (+0x568)` → `ActiveWidget->OnStopSelect` (`0x144C8B390`) |
| **`UUINavPCComponent::SimulateReturn`** | **`0x144CB21D0`** | **`0x4CB21D0`** | `void __fastcall SimulateReturn(void* This);` | 直接触发 `ActiveWidget` 虚表 `+0x5B0`（`OnStartReturn`）与 `+0x5B8`（`OnStopReturn`），用于安全退出系统菜单或放弃弹窗，永不误触 `Escape` |

> **正确调用序列**（覆盖选酒架 `NavButtonLeft (+0x568) / NavButtonRight (+0x570)`、梵诡建议弹窗、灵魂弹窗与 `UBCS_ChoiceListWidget::ChoiceButtons[i] (+0x5F0)`）：
> 1. **安全护栏前置拦截**：检查 `ActiveWidget` 类名，若为 `BCS_SettingConfirmDialog` 且 `bModalWhileOpen (+0x591) != 0`，**一律硬拒**；
> 2. 校验目标 `UUINavComponent*` 有效（`IsValidUObject`）；
> 3. 若 `ActiveWidget->CurrentComponent (+0x358) != targetComp`，先调 `NotifyNavigatedTo(uinavPc, targetComp)`（若焦点仍未更新，回退写入 `CurrentComponent` 后再同步）；
> 4. 调 `SimulateSelect(uinavPc)` 一步到位触发点击。

### 2.4 3D 酒吧探索零走路直调交互（`UBCS_SearchModeSubsystem` + `ABCS_InteractObject`）

| 符号 | VA | RVA | 精确 C++ x64 签名 / 虚表槽位 | 反汇编核实的前置条件与行为 |
| :--- | :---: | :---: | :--- | :--- |
| **`UBCS_SearchModeSubsystem::FindInteractObject`** | `0x144E168D0` | `0x4E168D0` | `void* __fastcall FindInteractObject(void* This, uint8_t SpotID);` | 按枚举 `EBCS_SearchModeInteractPointID` (`0..33`) 直接查找场景中的 `ABCS_InteractObject*` |
| **`ABCS_InteractObject::CanAcceptInteractInput`** | **`0x144DC6030`** | **`0x4DC6030`** | `bool __fastcall CanAcceptInteractInput(void* This);` | 检查当前玩家控制器状态与可交互锁；返回 `true` 方可交互 |
| **`ABCS_InteractObject::Interacted`** | **`0x144DC6760`** | **`0x4DC6760`** | `void __fastcall Interacted(void* This);`<br/>（**虚表槽位 `+0x748`**，须走虚函数分发以兼容 `ABCS_InteractObject_Rabbit` 等子类） | **实证零距离检查、零参数**：① 置 `bIsInteracted (+0x2EA) = 1`；② 向系统登记当前交互对象；③ 广播 `OnInteracted (+0x3A8)`（参数 `{ this }`）；④ 尾调 `0x144DC7210` 启动对应 ChobiScript / 奖励效果（灵魂弹窗、黑兔 +50 币、酒吧特调、开门、挂画） |

> **合法性门禁（严禁破坏探索剧本状态机）**：  
> 仅当同时满足以下条件时才允许调用 `obj->Interacted()`：
> 1. 处于 3D 探索态（`SearchModeSubsystem != null && !InMatch`）；
> 2. `bIsEventScene (+0xC8) == 0` 且 `CurrentInteractingObject (+0xC0) == null`（无在途事件/弹窗）；
> 3. `CanAcceptInteractInput(obj) == true`；
> 4. 目标点位确实在当前探索轮已激活（`InteractObjects (+0xB0)` 或 `ActiveRabbits (+0x200)` 在册，且满足当前房间合法可达规则，例如未触发 `bFamRetreatOnWin (+0x211)` 时绝不越权交互里屋点位；且经过 `AutopilotGuardrails` 11 结局红线复核，如非 `END_060` 禁止交互第 3 幅挂画）。

### 2.5 对话推进、漫画过场跳过、抛硬币 QTE 狙击、全局倍速与对手接管

| 符号 | VA | RVA | 精确 C++ x64 签名 / 虚表槽位 | 反汇编核实的作用 |
| :--- | :---: | :---: | :--- | :--- |
| **`TAG_Bacchus_Input_Next`（静态全局）** | **`0x148AFB650`** | **`0x8AFB650`** | `uint64_t`（已初始化的 `FGameplayTag` 值） | 游戏 `IA_Common_Next` 统一事件标签（对应 `Bacchus.Input.Next`） |
| **`UAbilitySystemGlobals::GetAbilitySystemComponentFromActor`** | `0x1448DA110` | `0x48DA110` | `void* __fastcall GetASC(void* Actor, bool LookForComponent);` | 从 `Player` / `MainGameDirector` / `SearchModeCharacter` 安全获取 `UAbilitySystemComponent*` |
| **`UAbilitySystemComponent::HandleGameplayEvent`** | 虚表分发 | **虚表 `+0x738`** | `int32_t __fastcall HandleGameplayEvent(void* Asc, uint64_t EventTagVal, const void* EmptyPayload);` | **一键零键鼠推进核心**：向当前活跃 ASC（如 `MainGameSubsystem->GetAbilitySystemComponent()` 或 `Player` ASC）发送 `TAG_Bacchus_Input_Next`（`EmptyPayload` 为清零 `0xB0` 字节缓冲区），瞬间唤醒所有 `UBCS_AbilityTask_WaitNextInput`、`WaitDelayOrInput`、对话翻页与 **`WB_CoinFlip_C` 拍停**！ |
| **`UBCS_DialogueSubsystem::RequestCompleteDialogueTextReveal`** | `0x144DE0970` | `0x4DE0970` | `void __fastcall RequestCompleteDialogueTextReveal(void* This, int32_t RequestId);` | 若当前台词仍在打字机逐字播报，立即一帧打完全文进入可翻页态 |
| **`UBCS_ChobiComicSkipSubsystem::RequestSkip`** | `0x144D53C80` | `0x4D53C80` | `bool __fastcall RequestSkip(void* This);` | 原生跳过可跳过的漫画/过场演出（仅在用户开启 `enableFastSkip` 时使用） |
| **`AWorldSettings::SetTimeDilation`** | **`0x1425648E0`** | **`0x25648E0`** | `void __fastcall SetTimeDilation(void* WorldSettings, float TimeDilation, float MinTimeDilation);` | 也支持通过 `UObject::ProcessEvent` 调用 `UGameplayStatics::SetGlobalTimeDilation(WorldContext, Rate)`。用于 `solver_autopilot` / 速刷时实现 `1.0x ~ 10.0x` 全局加速（支持热切恢复 `1.0x`） |
| `UBCS_BartenderSelectGlassAlgorithmDataAsset::SelectGlass` | `0x144D9A9E0` | `0x4D9A9E0` | `void* __fastcall SelectGlass(void* This, void* GlassHandler, void* Player, void* Bartender);` | 早期候选，正式版女主选杯蓝图未走该函数。实际入口为 `GA_Fam_SelectGlass_C` 的 `WaitDelay` 完成回调，详见[实证表](./DGR_INTERNALS.md)。 |

---

## 3. C++ ⇄ C# 跨边界 ABI 与安全机制

### 3.1 `version.dll` 代理导出与零 Loader-Lock 启动

- 代理转发 `System32\version.dll` 全部 **17 个导出函数**：
  `GetFileVersionInfoA/W`、`GetFileVersionInfoByHandle`、`GetFileVersionInfoExA/W`、`GetFileVersionInfoSizeA/W`、`GetFileVersionInfoSizeExA/W`、`VerFindFileA/W`、`VerInstallFileA/W`、`VerLanguageNameA/W`、`VerQueryValueA/W`。
- `DllMain(DLL_PROCESS_ATTACH)` 仅做两件极简操作：`DisableThreadLibraryCalls(hModule)` + 转发指针初始化（`SetupVersionProxy()`）+ `CreateThread(BootstrapThread)`；**严禁在 `DllMain` 里加载 `hostfxr.dll`、调用 `MinHook` 或访问 UE 全局表**，彻底规避 Windows Loader Lock 死锁。
- `BootstrapThread` 启动流程：
  1. 等待 UE 5.8 初始化完毕（`GUObjectArray.NumElements > 5000` 且 `GEngine != nullptr`）；
  2. 初始化 `MinHook`，校验前导字节（支持 RVA + 特征码/虚表双保险），挂钩 `UGameViewportClient::Tick`（与可选 `UObject::ProcessEvent` 轻观测）；
  3. 定位本机 `.NET 8+` 的 `hostfxr.dll`（优先 `%DOTNET_ROOT%\host\fxr\`，次选 `%ProgramFiles%\dotnet\host\fxr\`，优先匹配 `8.*` 或最高主版本，完全无需静态链接 `nethost.lib`）；
  4. 调用 `hostfxr_initialize_for_runtime_config` 加载同级子目录 `dgr_bridge\Dgr.InProcessHost.runtimeconfig.json`；
  5. 通过 `hdt_load_assembly_and_get_function_pointer` 获取 `[UnmanagedCallersOnly]` 入口 `Dgr.InProcessHost.NativeEntry::Initialize(NativeApiTable* api, ManagedCallbacks* outCallbacks)` 并执行。

### 3.2 SEH 崩溃隔离与 GC 安全不变量

1. **`SafeReadMemory(uint64_t addr, void* dst, uint32_t size)`**：
   - 使用 MSVC `__try / __except(EXCEPTION_EXECUTE_HANDLER)` 保护每一次进程内读取；遇到野指针/已卸载页直接返回 `0 (false)` 而非触发 `0xC0000005` 闪退。
   - **重要**：C# 侧的 `InProcessMemoryAccessor` 全部通过该函数读内存，且**在 GameThread 回调帧内完成整帧快照采样**，从根源杜绝多线程与 UE GC 竞争。
2. **`IsValidUObject(void* obj)`**：
   - 复刻 UE 5.8 自身在 `SimulateSelect` / `OnButtonClicked` 中编译出的校验逻辑：
     检查 `obj != nullptr` → 读 `InternalIndex = *(int32_t*)(obj + 0x0C)` → 校验 `0 <= InternalIndex < GUObjectArray.NumElements` → 取 `FUObjectItem* item`（步长 `0x18`）→ 验证 `item->Object (+0x08) == obj` 且 `(int32_t)(item->Flags >> 32) & 0x10200000 == 0`（非 Garbage / 非 PendingKill）。
   - **所有动作原语落地前均强制过一遍 `IsValidUObject`**。
3. **每帧限流与断连自停**：
   - GameThread `Tick` 每次最多消费 **1 条状态变更型命令**（如一次按钮点击或一次确认选择），防止同一帧连发两次点击引发重入；
   - `BridgeSession` 断连后，下一次游戏线程回调清理旧连接的选杯和字幕，并恢复原速。原生选杯看门狗独立于托管采样。

### 3.3 C++ ⇄ C# 固定 ABI 结构体（`NativeApiTable`）

以 [C++ 函数表](../bridge/Dgr.NativeBridge/src/native_abi.h) 与 [C# 顺序布局](../bridge/Dgr.InProcessHost/NativeInterop.cs) 为准。托管入口先检查 `abiVersion == 4`，再解引用函数表。ABI 4 在弃牌接口之后追加两个仅限游戏线程的接口：

- `Subtitle`：`Show / Inspect / Withdraw`，字幕来源租约与 `requestId` 分开，原生层不持有托管字符串指针。
- `FemmeChoice`：`Disarm / Poll / Choose / Release`。`NativeFemmeWindow` 为 40 字节，含窗口 ID、三个候选杯指针、数量与剩余毫秒。指针只在进程内使用，World 只接收杯位和独立令牌。

---

## 4. C# 层最小改动复用方案

为严守「最小改动、零回归、保留外置探针作降级备份」，C# 侧只做轻量接口抽象：

1. **抽离 `IMemoryAccessor`（位于 `bridge/Dgr.Ue5Probe/IMemoryAccessor.cs`）**：
   - `bool IsAttached { get; }`、`int AttachedPid { get; }`、`ulong ModuleBase { get; }`、`bool TryReadBytes(ulong address, byte[] buffer, int length)`；
   - 现有 `Ue5MemoryReader` 新增构造函数 `Ue5MemoryReader(IMemoryAccessor accessor, Ue5Offsets offsets)`，原有 `ReadProcessMemory` 路径封装为默认 `ExternalMemoryAccessor`，**现有 `Dgr.Ue5Probe.exe` CLI 与全部单测零破坏**；
   - 新增 `Ue5MemoryReader` 扩展读取：扫描 `UBCS_ActorSelectionSubsystem::RegisteredActors (+0x68)` 输出桌面各杯 `ABCS_Glass*` 与各手牌 `ABCS_SkillItem*`（附 `SkillItemID`）指针表，以及当前 `UUINavPCComponent`、`ActiveWidget`、`NavButtonLeft/Right`、`ChoiceButtons[]`、`DialogueSubsystem`、`SearchModeSubsystem`、`PlayerASC` 指针句柄（仅在进程内执行器消费，不泄露给 LLM，防作弊雾战规则 `bIsOpenedToPlayer (+0x2ED)` 100% 保持不变）。
2. **新增进程内执行器 `InProcessNativeExecutor`（位于 `bridge/Dgr.InProcessHost/`）**：
   - 接收 `BridgeSession` + `LiveSnapshot` + `AutopilotRuntimeConfig`；
   - 复用 `AutopilotGuardrails.CheckHardwareAuth`、`CheckPauseState`、`CheckIrreversibleRedlines`（保留 `allowAutopilotInput` 双锁、`SettingConfirmDialog` 硬拦截、11 结局偏航红线与急停热键）；
   - **解除 `CheckForegroundPidLock` 前台限制与鼠标抢占限制**（进程内直调不依赖窗口焦点，也不动用户键鼠！）；
   - 将抽象动作 ID 直接映射为 1 次原生调用：
     - `drink:cup_<slot>` → `SelectAndConfirmActor(actorSelSubsys, cupActorPtr[slot])`
     - `trick:<ruleId>#<inst>` → `SelectAndConfirmActor(actorSelSubsys, skillCardActorPtr[inst])`（若该酒诡需要后续选杯目标，下一帧继续 `SelectAndConfirmActor` 目标杯）
     - `rack:confirm` / `rule:accept` → `ClickUINavComponent(uinavPc, activeWidget, navButtonRight)`
     - `rack:reroll` / `rule:reroll`（兼容 `rule:change`）→ `ClickUINavComponent(uinavPc, activeWidget, navButtonLeft)`
     - 梵诡更改要求左组件和内层按钮均启用，报价可读且余额足够。提交与执行均复核主规则、搭档、更改次数、价格及可用性。
     - `choice:<idx>` → `ClickUINavComponent(uinavPc, activeWidget, choiceButtons[idx])`。三钥路线逐次匹配当前选项，钥匙未齐时阻止提前开门或封闭地狱。
     - `soul:acquire` / `soul:skip`（分别由求解器 `soul:accept` / `soul:reject` 映射）→ `ClickUINavComponent(...)` 或 `SimulateUINavReturn(uinavPc)`。列表式灵魂弹窗同样走灵魂决策。
     - `search:spot_<id>` → `InteractSearchSpot(searchSubsys, spotId)`（免走路直达黑兔/灵魂/特调/挂画/门）
     - 非分支对白等待 → `CompleteDialogueReveal` + `SendNextInputEvent`
     - 抛硬币 / 天堂地狱 QTE → `ArmCoinFlipSnipe(true, wantFront)`（GameThread 60fps 逐帧读 `WB_PaperFlipbook_C::Counter`，命中瞬间 `SendNextInputEvent`）
3. **新增轻量项目 `bridge/Dgr.InProcessHost/Dgr.InProcessHost.csproj`**：
   - `OutputType = Library`，`TargetFramework = net8.0`，`EnableDynamicLoading = true`（自动产出 `Dgr.InProcessHost.runtimeconfig.json` 供 `hostfxr` 加载）；
   - 引用 `Dgr.Solver` 与 `Dgr.Ue5Probe`，发布产物精简拷贝至 `dgr_bridge/`。

---

## 5. TypeScript 宿主层同步设计（向后兼容）

1. **`src/protocol.ts`**：
   - `hello.capabilities` 新增可选布尔位：`inProcessNative?: boolean`、`backgroundExecution?: boolean`、`directSearchInteract?: boolean`、`timeDilation?: boolean`、`coinFlipSnipe?: boolean`。
   - `welcome` / `config_sync` 新增可选字段：`timeDilation?: number`（`1.0..10.0`，默认 `1.0`）、`enableFastSkip?: boolean`（默认 `false`）。
2. **`src/config.ts`**：
   - 新增 `bridgeBackend`（`'inprocess_dll' | 'external_probe'`，默认 `'inprocess_dll'`，热生效说明；当目录未安装 DLL 时自动优雅回退外置探针或提示一键安装）；
   - 新增 `timeDilation`（`number`，默认 `1.0`，范围 `1.0..10.0`，`x-hot: true`）与 `enableFastSkip`（`boolean`，默认 `false`，`x-hot: true`）；
   - 保持 `allowAutopilotInput`（默认 `false`，`x-warning: true`）作为所有自动操作（含进程内原生直调）的统一总授权锁。
3. **`src/installer.ts`（严格对齐 `game-mod-bridge.md` §6 可逆注入规范）**：
   - 新增 `installInProcessBridge(gameDir)` / `uninstallInProcessBridge(gameDir)` / `inspectInProcessBridge(gameDir)`：
     - 安装前强制检查 `PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe` 未在运行；
     - 所有目标路径经 `resolveContainedPath` 防穿越校验；
     - 若 `<GameDir>/PUKEY_GODDESS_SHOT_TRICK/Binaries/Win64/version.dll` 已存在且非本扩展受管文件，自动备份为 `version.dll.pre_cortico.bak`；
     - 写入 `version.dll` + `dgr_bridge/*` + `.managed_by_cortico.json`（含版本号与全部受管文件 SHA-256）；
     - 卸载时精准删除受管文件并还原 `.pre_cortico.bak`，100% 可逆。
4. **`src/world.ts`**：
   - 当检测到已有 `inProcessNative: true` 的客户端连入（或配置为 `inprocess_dll` 且 DLL 已就绪）时，不拉起外置 `Dgr.Ue5Probe.exe` 子进程；保持 `ENV_PROMPT.md <= 200 tok` 与 `Tools <= 1200 tok` 预算红线不漂移。

---

## 6. 分阶段落地计划与验收门禁（Stage 1 → Stage 4）

| 阶段 | 交付范围 | 独立验收标准（DoD） |
| :--- | :--- | :--- |
| **Stage 1：原生骨架 + `hostfxr` 引导 + 进程内只读采样（最小可运行闭环）** | ① 新建 `bridge/Dgr.NativeBridge/`（`version.dll` 17 导出代理、`proxy_x64.asm`、MinHook、`UGameViewportClient::Tick` 钩子、SEH `SafeReadMemory`、`IsValidUObject`、`hostfxr` 引导与 `build.bat`）；<br/>② 抽离 `IMemoryAccessor` 零破坏复用 `Ue5MemoryReader`；<br/>③ 新建 `bridge/Dgr.InProcessHost/`，通过 `BridgeSession` 自动连上 `cortico-world-dgr` WS | ① `build.bat` + `dotnet build -c Release` 零警告通过；<br/>② 现有 C# 单测与 `pnpm run verify` 零回归；<br/>③ 实机放入 `Binaries/Win64/` 启动游戏：零崩溃、`dgr_native.log` 确认 GameThread Tick + CLR 加载成功，不启动 `Dgr.Ue5Probe.exe` 即可实时收到 `state` 帧 |
| **Stage 2：全量零键鼠原生执行器 + 后台运行 + 全局倍速** | ① 在 C++ 实现全部原生执行原语（`SelectAndConfirmActor`、`ClickUINavComponent`、`SimulateUINavReturn`、`InteractSearchSpot`、`SendNextInputEvent`、`CompleteDialogueReveal`、`RequestComicSkip`、`SetTimeDilation`）；<br/>② 实现 `InProcessNativeExecutor`（含精准选卡、3D 免走路探索直调、后台安全运行与 6 道护栏）；<br/>③ 同步 `src/protocol.ts` / `src/config.ts` / `src/world.ts` 与多语言键 | ① 新增 C# 执行器与护栏单测全绿 + `pnpm run verify` 全绿；<br/>② 实机最小化/挂后台运行：完成整局牌桌选酒、打多张酒诡卡、选杯、换梵诡、对白推进与 3D 酒吧直达黑兔/灵魂/门交互；<br/>③ 实机验证 `timeDilation` 1x ↔ 5x 热切换平滑无卡死 |
| **Stage 3：0ms 事件驱动 + 天堂地狱 QTE 狙帧 + 可逆安装器与门禁** | ① 接入 `UObject::ProcessEvent` 轻量指针过滤，状态突变当帧推送；<br/>② 动态解析 `WB_PaperFlipbook_C::Counter` 实现抛硬币/天堂地狱 60fps 当帧精准狙击；<br/>③ `src/installer.ts` 补齐 `version.dll` 可逆安装/卸载与 `.managed_by_cortico.json` 校验；<br/>④ 更新 `describe.json`、`zh/en.json`、单测与 `audit-unnori-dev.mjs` 全绿 | ① `pnpm run verify`、`dotnet test` 与 `audit-unnori-dev.mjs`（0 errors）全绿；<br/>② 实机验证天堂地狱 100% 命中指定「水(-3)」或「生命之水(+9)」；<br/>③ 验证 `installer.ts` 一键安装/卸载后游戏目录 100% 干净还原 |
| **魂穿 P0 / P1** | 署名文字走 `WB_ApproachMessage`，不改主字幕或声音。自主参战后仅处理原版女主选杯回调，一次激活一杯。 | 离线验证抢占、撤回、双杯独立令牌、超时和断线回退；实机待核对显示、焦点、回调命中和结算。 |

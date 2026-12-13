#include "ue5_bridge.h"
#include "shipping_profile.h"

#include <MinHook.h>
#include <atomic>
#include <cctype>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <share.h>

namespace dgr_native {

namespace {

// Selected before the first engine read and immutable for the life of the process.
const ShippingProfile* g_profile = nullptr;
constexpr uint64_t kOffGNamePoolBlocks            = 0x10ULL;
constexpr uint64_t kVtableOffInteractInteracted   = 0x748ULL;

constexpr uint64_t kVtableOffAscHandleEvent             = 0x738ULL;     // UAbilitySystemComponent::HandleGameplayEvent (0x1448dfc70)
constexpr uint64_t kOffAscGenericGameplayEventCallbacks = 0x2C8ULL;     // UAbilitySystemComponent::GenericGameplayEventCallbacks TMap (0x1448dfc70 L160, 0x144d464f0 L367)

constexpr uint64_t kOffHandCardsDiscardMode               = 0x568ULL;
constexpr uint64_t kOffHandCardsDiscardSelector           = 0x570ULL;

// Verified UE 5.8 (CL-58902052) UObject / UStruct / FField / FProperty struct offsets.
constexpr uint64_t kOffUObjectInternalIndex       = 0x0CULL;
constexpr uint64_t kOffUObjectClassPrivate        = 0x10ULL;
constexpr uint64_t kOffUObjectNamePrivate         = 0x18ULL;
constexpr uint64_t kOffUStructSuperStruct         = 0x40ULL; // verified via UClass::FindFunctionByName (0x1413E8CB4)
constexpr uint64_t kOffUStructChildProperties     = 0x50ULL; // verified via ProcessEvent (0x1414CE428) & AddCppProperty (0x1413E5440)
constexpr uint64_t kOffFFieldNext                 = 0x18ULL; // verified via ProcessEvent (0x1414CE483) & FField::FField (0x1413FCDCC)
constexpr uint64_t kOffFFieldNamePrivate          = 0x20ULL; // verified via FField::FField (0x1413FCDD3)
constexpr uint64_t kOffFPropertyOffsetInternal    = 0x44ULL; // verified via ProcessEvent (0x1414CE455) & FProperty::FProperty (0x14146E080)

constexpr uint64_t kOffFUObjectItemSize           = 0x18ULL;
constexpr uint64_t kOffFUObjectItemObject         = 0x08ULL;
constexpr uint32_t kGUObjectChunkSize             = 0x10000U;
constexpr uint32_t kUObjectGarbageMaskHigh32      = 0x10200000U;
constexpr uint64_t kOffGameViewportWorld          = 0x78ULL;
constexpr uint64_t kOffActorSelConfirmedDelegate  = 0x58ULL; // OnSelectedActorConfirmed
constexpr uint64_t kOffActorSelRegisteredMap      = 0x68ULL; // RegisteredActors TMap<AActor*, ...>
constexpr uint64_t kOffActorSelEnabled            = 0xFAULL; // bSelectionEnabled
constexpr uint64_t kVtableOffActorBeginCursorOver = 0x398ULL; // AActor::NotifyActorBeginCursorOver()
constexpr uint64_t kVtableOffActorNotifyOnClicked = 0x3A8ULL; // AActor::NotifyActorOnClicked(FKey)
constexpr uint64_t kVtableOffUINavWidgetNavTo     = 0x598ULL; // UUINavWidget::NavigateToComponent(UUINavComponent*, bool bNotifyUINavPC)
constexpr uint64_t kOffUINavCompNavButton         = 0x328ULL; // UUINavComponent::NavButton (UButton*)
constexpr uint64_t kOffUINavCompParentWidget      = 0x340ULL; // UUINavComponent::ParentWidget (UUINavWidget*)
constexpr uint64_t kOffUINavCompOnNavigatedToEvt  = 0x3C0ULL; // UUINavComponent::OnNavigatedToEvent
constexpr uint64_t kOffUINavCompBypassHover       = 0x8F8ULL; // Gate #1 in OnButtonPressed/Clicked/Released (0x144C906F0/144C99060/144C995D0)
constexpr uint64_t kOffUINavWidgetHasFocus        = 0x347ULL; // Gate #2 in OnButtonPressed/Clicked/Released (initialized 0 in mouse mode)
constexpr uint64_t kOffUINavWidgetCurrentComp     = 0x358ULL; // UUINavWidget::CurrentComponent
constexpr uint64_t kOffUINavWidgetHoveredComp     = 0x360ULL; // UUINavWidget::HoveredComponent
constexpr uint64_t kOffUINavWidgetParentWidget    = 0x410ULL; // UUINavWidget::ParentWidget
constexpr uint64_t kOffUINavWidgetUINavPC         = 0x418ULL; // UUINavWidget::UINavPC
constexpr uint64_t kOffUINavWidgetStopParentProp  = 0x444ULL; // Stop parent propagation flag (checked in 0x144CBB910)
constexpr uint64_t kOffButtonOnClicked            = 0x548ULL; // UButton::OnClicked
constexpr uint64_t kOffButtonOnPressed            = 0x558ULL; // UButton::OnPressed
constexpr uint64_t kOffButtonOnReleased           = 0x568ULL; // UButton::OnReleased
constexpr uint64_t kVtableOffProcessEvent         = 0x250ULL;

constexpr int32_t kMaxWatchObjects = 16;

// Expected first 20 bytes of UGameViewportClient::Tick (CL-58902052) for patch safety check.
static const uint8_t kExpectedTickPrologue[20] = {
    0x48, 0x89, 0x5C, 0x24, 0x08,
    0x48, 0x89, 0x6C, 0x24, 0x10,
    0x48, 0x89, 0x74, 0x24, 0x18,
    0x57, 0x48, 0x83, 0xEC, 0x40
};

// Expected first 24 bytes of UObject::ProcessEvent (0x1414CE1E0, CL-58902052, zero RIP-relative ops).
static const uint8_t kExpectedProcessEventPrologue[24] = {
    0x40, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55,
    0x41, 0x56, 0x41, 0x57, 0x48, 0x81, 0xEC, 0x00,
    0x01, 0x00, 0x00, 0x48, 0x8D, 0x6C, 0x24, 0x30
};

using FnGameViewportTick = void(__fastcall*)(void* self, float deltaTime);
using FnProcessEvent = void(__fastcall*)(void* self, void* ufunc, void* parms);

struct CoinFlipSnipeState {
    uint64_t flipbookWidgetPtr = 0;
    uint64_t ascOrActorPtr = 0;
    int32_t  counterOffset = -1;
    int32_t  minFrame = 0;
    int32_t  maxFrame = 5;
    int32_t  wrapMinFrame = 15;
    int32_t  wrapMaxFrame = 17;
    int32_t  isActor = 1;
};

std::mutex g_logMutex;
FILE* g_logFile = nullptr;

uint64_t g_moduleBase = 0;
std::atomic<uint64_t> g_mainThreadId{ 0 };
std::atomic<uint64_t> g_lastViewport{ 0 };
std::atomic<uint64_t> g_lastWorld{ 0 };
std::atomic<bool> g_hooksInstalled{ false };
std::atomic<bool> g_processEventHooked{ false };
std::atomic<bool> g_shuttingDown{ false };
std::atomic<bool> g_inManagedTick{ false };
std::atomic<int32_t> g_dirtyFlags{ 0 };
std::atomic<float> g_appliedTimeDilation{ 1.0f };

// Lock-free O(1) pointer watchlist for 0ms ProcessEvent edge flagging.
std::atomic<int32_t>  g_watchCount{ 0 };
std::atomic<uint64_t> g_watchPtrs[kMaxWatchObjects];
std::atomic<int32_t>  g_watchBits[kMaxWatchObjects];
std::atomic<uint64_t> g_processEventHits{ 0 };
std::atomic<uint64_t> g_dirtyWakeups{ 0 };

// GameThread-only 60fps CoinFlip / Heaven-or-Hell QTE sniper state.
std::atomic<int32_t> g_snipeState{ DGR_SNIPE_IDLE };
std::atomic<int32_t> g_lastSnipedFrame{ -1 };
std::atomic<int32_t> g_snipeHitCount{ 0 };
CoinFlipSnipeState g_snipeCfg{};
int32_t g_snipeWaitNoListenerTicks = 0;
bool g_snipeErrorLogged = false;

FnGameViewportTick g_origViewportTick = nullptr;
FnProcessEvent g_origProcessEvent = nullptr;
std::mutex g_cbMutex;
ManagedCallbacks g_callbacks = { nullptr, nullptr };

bool IsLikelyUserPtr(uint64_t ptr) {
    return ptr >= 0x10000ULL && ptr < 0x00007FFFFFFFFFFFULL;
}

bool IsOnGameThread() {
    uint64_t mainTid = g_mainThreadId.load(std::memory_order_acquire);
    return mainTid != 0 && static_cast<uint64_t>(GetCurrentThreadId()) == mainTid;
}

// ── Pure SEH helpers (no C++ objects with destructors inside __try) ─────────

int32_t SafeReadMemorySeh(uint64_t address, void* dst, uint32_t size) {
    if (!IsLikelyUserPtr(address) || dst == nullptr || size == 0 || size > (16U * 1024U * 1024U)) {
        return 0;
    }
    __try {
        std::memcpy(dst, reinterpret_cast<const void*>(address), size);
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return 0;
    }
}

int32_t IsValidUObjectSeh(uint64_t objPtr) {
    if (!IsLikelyUserPtr(objPtr) || (objPtr & 0x7ULL) != 0 || g_moduleBase == 0) {
        return 0;
    }
    __try {
        int32_t numElements = *reinterpret_cast<const int32_t*>(g_moduleBase + g_profile->GUObjectArrayNumElements);
        uint64_t chunksPtr = *reinterpret_cast<const uint64_t*>(g_moduleBase + g_profile->GUObjectArrayObjects);
        if (chunksPtr == 0 || numElements <= 0 || numElements > 2000000) {
            return 0;
        }
        int32_t idx = *reinterpret_cast<const int32_t*>(objPtr + kOffUObjectInternalIndex);
        if (idx < 0 || idx >= numElements) {
            return 0;
        }
        uint32_t chunkIdx = static_cast<uint32_t>(idx) / kGUObjectChunkSize;
        uint32_t inChunk = static_cast<uint32_t>(idx) % kGUObjectChunkSize;
        uint64_t chunkAddr = *reinterpret_cast<const uint64_t*>(chunksPtr + static_cast<uint64_t>(chunkIdx) * 8ULL);
        if (!IsLikelyUserPtr(chunkAddr)) {
            return 0;
        }
        uint64_t itemAddr = chunkAddr + static_cast<uint64_t>(inChunk) * kOffFUObjectItemSize;
        uint64_t flags64 = *reinterpret_cast<const uint64_t*>(itemAddr);
        uint64_t slotObj = *reinterpret_cast<const uint64_t*>(itemAddr + kOffFUObjectItemObject);
        if (slotObj != objPtr) {
            return 0;
        }
        uint32_t highFlags = static_cast<uint32_t>(flags64 >> 32);
        if ((highFlags & kUObjectGarbageMaskHigh32) != 0) {
            return 0;
        }
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return 0;
    }
}

bool FNameEqualsAsciiIgnoreCaseSeh(uint32_t comparisonIndex, const char* target, size_t targetLen) {
    if (g_moduleBase == 0 || target == nullptr || targetLen == 0 || targetLen > 200) {
        return false;
    }
    __try {
        uint32_t blockIdx = comparisonIndex >> 16;
        uint32_t byteOffset = (comparisonIndex & 0xFFFFU) * 2U;
        uint64_t blockPtr = *reinterpret_cast<const uint64_t*>(
            g_moduleBase + g_profile->GNamePool + kOffGNamePoolBlocks + static_cast<uint64_t>(blockIdx) * 8ULL);
        if (!IsLikelyUserPtr(blockPtr)) {
            return false;
        }
        uint16_t hdr = *reinterpret_cast<const uint16_t*>(blockPtr + byteOffset);
        bool isWide = (hdr & 1U) != 0;
        uint32_t len = static_cast<uint32_t>(hdr >> 6);
        if (len != targetLen) {
            return false;
        }
        const uint8_t* strPtr = reinterpret_cast<const uint8_t*>(blockPtr + byteOffset + 2U);
        if (!isWide) {
            for (size_t i = 0; i < targetLen; ++i) {
                unsigned char a = static_cast<unsigned char>(strPtr[i]);
                unsigned char b = static_cast<unsigned char>(target[i]);
                if (std::tolower(a) != std::tolower(b)) {
                    return false;
                }
            }
            return true;
        } else {
            const uint16_t* wptr = reinterpret_cast<const uint16_t*>(strPtr);
            for (size_t i = 0; i < targetLen; ++i) {
                uint16_t wc = wptr[i];
                if (wc >= 128) return false;
                if (std::tolower(static_cast<unsigned char>(wc)) != std::tolower(static_cast<unsigned char>(target[i]))) {
                    return false;
                }
            }
            return true;
        }
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

int32_t FindPropertyOffsetSeh(uint64_t uobjectOrStructPtr, int32_t isStructPtr, const char* propNameUtf8) {
    if (!IsLikelyUserPtr(uobjectOrStructPtr) || propNameUtf8 == nullptr || propNameUtf8[0] == '\0') {
        return -1;
    }
    size_t targetLen = std::strlen(propNameUtf8);
    if (targetLen == 0 || targetLen > 200) {
        return -1;
    }
    __try {
        uint64_t curStruct = uobjectOrStructPtr;
        if (isStructPtr == 0) {
            if (!IsValidUObjectSeh(uobjectOrStructPtr)) {
                return -1;
            }
            curStruct = *reinterpret_cast<const uint64_t*>(uobjectOrStructPtr + kOffUObjectClassPrivate);
        }

        int32_t depth = 0;
        while (IsLikelyUserPtr(curStruct) && depth++ < 32) {
            uint64_t prop = *reinterpret_cast<const uint64_t*>(curStruct + kOffUStructChildProperties);
            int32_t steps = 0;
            while (IsLikelyUserPtr(prop) && steps++ < 512) {
                uint32_t compIdx = *reinterpret_cast<const uint32_t*>(prop + kOffFFieldNamePrivate);
                if (FNameEqualsAsciiIgnoreCaseSeh(compIdx, propNameUtf8, targetLen)) {
                    int32_t offset = *reinterpret_cast<const int32_t*>(prop + kOffFPropertyOffsetInternal);
                    if (offset >= 0 && offset < 0x10000) {
                        return offset;
                    }
                }
                prop = *reinterpret_cast<const uint64_t*>(prop + kOffFFieldNext);
            }
            curStruct = *reinterpret_cast<const uint64_t*>(curStruct + kOffUStructSuperStruct);
        }
        return -1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -1;
    }
}

bool IsUObjectSubclassOfAsciiSeh(uint64_t objPtr, const char* className) {
    if (!IsValidUObjectSeh(objPtr) || className == nullptr || className[0] == '\0') {
        return false;
    }
    size_t targetLen = std::strlen(className);
    if (targetLen == 0 || targetLen > 128) {
        return false;
    }
    __try {
        uint64_t cur = *reinterpret_cast<const uint64_t*>(objPtr + kOffUObjectClassPrivate);
        int32_t depth = 0;
        while (IsLikelyUserPtr(cur) && depth++ < 32) {
            uint32_t compIdx = *reinterpret_cast<const uint32_t*>(cur + kOffUObjectNamePrivate);
            if (FNameEqualsAsciiIgnoreCaseSeh(compIdx, className, targetLen)) {
                return true;
            }
            cur = *reinterpret_cast<const uint64_t*>(cur + kOffUStructSuperStruct);
        }
        return false;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

uint32_t ComputeActorSelPointerHash(uint64_t ptrVal) {
    // Exact MurmurHash3 fmix64 pointer hash verified in BCS_ActorSel_HandleActorBeginCursorOver (0x144E20810)
    // and BCS_ActorSel_RefreshMouseHover (0x144E22BA0).
    uint64_t h = (ptrVal ^ (ptrVal >> 33)) * 0xFF51AFD7ED558CCDULL;
    h = (h ^ (h >> 33)) * 0xC4CEB9FE1A85EC53ULL;
    uint32_t hi = static_cast<uint32_t>(h >> 32);
    uint32_t lo = static_cast<uint32_t>(h);
    return hi * 23U + ((hi >> 1) ^ lo);
}

int32_t CallSelectAndConfirmActorSeh(uint64_t actorSelSubsys, uint64_t targetActor) {
    if (!IsValidUObjectSeh(actorSelSubsys) || !IsValidUObjectSeh(targetActor)) {
        return -1;
    }
    __try {
        // Mouse-safe confirmation verified against BCS_ActorSel_HandleConfirmInput (0x144E20AE0):
        // NEVER calls SetInputMode(1) (which clears PlayerController->bEnableMouseOverEvents at +0x54C)
        // and NEVER calls SetSelectedActor (which warps the physical mouse cursor via UINavPC::SetMousePosition).
        uint8_t enabled = *reinterpret_cast<const uint8_t*>(actorSelSubsys + kOffActorSelEnabled);
        if (enabled == 0) {
            return -2;
        }

        auto fnLock1 = reinterpret_cast<uint8_t(__fastcall*)()>(g_moduleBase + g_profile->ActorSelIsBlockedByLock1);
        auto fnLock2 = reinterpret_cast<uint8_t(__fastcall*)(void*)>(g_moduleBase + g_profile->ActorSelIsBlockedByLock2);
        if (fnLock1() != 0 && fnLock2(reinterpret_cast<void*>(actorSelSubsys)) != 0) {
            return -5;
        }

        auto fnFindReg = reinterpret_cast<int32_t(__fastcall*)(void*, uint32_t, uint64_t*)>(
            g_moduleBase + g_profile->ActorSelFindRegistered);
        uint32_t hash = ComputeActorSelPointerHash(targetActor);
        uint64_t keyActor = targetActor;
        if (fnFindReg(reinterpret_cast<void*>(actorSelSubsys + kOffActorSelRegisteredMap), hash, &keyActor) == -1) {
            return -3;
        }

        auto fnIsBlocked = reinterpret_cast<uint8_t(__fastcall*)(void*, void*)>(
            g_moduleBase + g_profile->ActorSelIsActorBlocked);
        if (fnIsBlocked(reinterpret_cast<void*>(actorSelSubsys), reinterpret_cast<void*>(targetActor)) != 0) {
            return -4;
        }

        // Step 0 (Hoverless Focus): Dispatch AActor::NotifyActorBeginCursorOver() (vtable + 0x398).
        // BP_Glass::ReceiveActorOnClicked (BP_Glass.uasset 0x7EA9) gates on BP_Glass::IsFocused, which is only
        // set to true inside ReceiveActorBeginCursorOver (0x7E06). In mouse mode (+0xD0 == 0), this also runs
        // BCS_ActorSel_HandleActorBeginCursorOver (0x144E20810) to update SelectedActor (+0xB8) with ZERO
        // SetMousePosition / SetInputMode side effects.
        {
            uint64_t vtable = *reinterpret_cast<const uint64_t*>(targetActor);
            if (IsLikelyUserPtr(vtable)) {
                uint64_t fnBeginHoverAddr = *reinterpret_cast<const uint64_t*>(vtable + kVtableOffActorBeginCursorOver);
                if (IsLikelyUserPtr(fnBeginHoverAddr)) {
                    auto fnBeginHover = reinterpret_cast<void(__fastcall*)(void*)>(fnBeginHoverAddr);
                    fnBeginHover(reinterpret_cast<void*>(targetActor));
                }
            }
        }
        if (!IsValidUObjectSeh(targetActor) || !IsValidUObjectSeh(actorSelSubsys) ||
            *reinterpret_cast<const uint8_t*>(actorSelSubsys + kOffActorSelEnabled) == 0) {
            return 1;
        }

        // Step 1: Broadcast UBCS_ActorSelectionSubsystem::OnSelectedActorConfirmed (+0x58).
        auto fnBroadcast = reinterpret_cast<void(__fastcall*)(void*, void*)>(
            g_moduleBase + g_profile->ProcessMulticastDelegate);
        uint64_t confirmedActor = targetActor;
        fnBroadcast(reinterpret_cast<void*>(actorSelSubsys + kOffActorSelConfirmedDelegate), &confirmedActor);

        // Step 2: If actor is still live, enabled, and registered (i.e. not already consumed by Step 1),
        // dispatch AActor::NotifyActorOnClicked(EKeys::LeftMouseButton) via vtable + 0x3A8.
        if (IsValidUObjectSeh(targetActor) &&
            IsValidUObjectSeh(actorSelSubsys) &&
            *reinterpret_cast<const uint8_t*>(actorSelSubsys + kOffActorSelEnabled) != 0) {
            uint64_t recheckKey = targetActor;
            if (fnFindReg(reinterpret_cast<void*>(actorSelSubsys + kOffActorSelRegisteredMap), hash, &recheckKey) != -1) {
                uint64_t vtable = *reinterpret_cast<const uint64_t*>(targetActor);
                if (IsLikelyUserPtr(vtable)) {
                    uint64_t fnAddr = *reinterpret_cast<const uint64_t*>(vtable + kVtableOffActorNotifyOnClicked);
                    if (IsLikelyUserPtr(fnAddr)) {
                        alignas(16) uint64_t keyCopy[3];
                        keyCopy[0] = *reinterpret_cast<const uint64_t*>(g_moduleBase + g_profile->LeftMouseButtonKey);
                        keyCopy[1] = *reinterpret_cast<const uint64_t*>(g_moduleBase + g_profile->LeftMouseButtonKey + 0x08ULL);
                        keyCopy[2] = *reinterpret_cast<const uint64_t*>(g_moduleBase + g_profile->LeftMouseButtonKey + 0x10ULL);
                        if (IsLikelyUserPtr(keyCopy[2])) {
                            InterlockedIncrement(reinterpret_cast<volatile LONG*>(keyCopy[2] + 8ULL));
                        }
                        auto fnNotifyClicked = reinterpret_cast<void(__fastcall*)(void*, void*)>(fnAddr);
                        fnNotifyClicked(reinterpret_cast<void*>(targetActor), keyCopy);
                    }
                }
            }
        }
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

void FireButtonDelegatesSeh(uint64_t navBtn) {
    if (!IsValidUObjectSeh(navBtn)) return;
    auto fnBroadcast = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->ProcessMulticastDelegate);
    uint64_t dummy[2] = { 0, 0 };
    fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnPressed), dummy);
    if (IsValidUObjectSeh(navBtn)) {
        fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnClicked), dummy);
    }
    if (IsValidUObjectSeh(navBtn)) {
        fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnReleased), dummy);
    }
}

int32_t ClickResolvedUINavComponentSeh(uint64_t activeWidget, uint64_t targetComp) {
    uint64_t navBtn = *reinterpret_cast<const uint64_t*>(targetComp + kOffUINavCompNavButton);
    if (!IsValidUObjectSeh(navBtn)) {
        int32_t btnOff = FindPropertyOffsetSeh(targetComp, 0, "NavButton");
        if (btnOff >= 0) {
            navBtn = *reinterpret_cast<const uint64_t*>(targetComp + static_cast<uint64_t>(btnOff));
        }
    }
    if (!IsValidUObjectSeh(navBtn)) {
        navBtn = 0;
    }

    uint64_t owner = *reinterpret_cast<const uint64_t*>(targetComp + kOffUINavCompParentWidget);
    if (!IsValidUObjectSeh(owner) || !IsUObjectSubclassOfAsciiSeh(owner, "UINavWidget")) {
        owner = (IsValidUObjectSeh(activeWidget) && IsUObjectSubclassOfAsciiSeh(activeWidget, "UINavWidget"))
            ? activeWidget
            : 0;
    }
    if (navBtn == 0 && owner == 0) {
        return -3;
    }

    auto fnBroadcast = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->ProcessMulticastDelegate);
    auto fnOnStartSelect = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->UINavWidgetOnStartSelect);
    auto fnOnStopSelect = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->UINavWidgetOnStopSelect);
    auto fnSetHoveredComp = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->UINavWidgetSetHoveredComp);
    auto fnCompOnNavigatedTo = reinterpret_cast<void(__fastcall*)(void*)>(g_moduleBase + g_profile->UINavCompOnNavigatedTo);
    auto fnCompBroadcast = reinterpret_cast<void(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->UINavCompBroadcastDelegate);
    auto fnIsWidgetActive = reinterpret_cast<uint8_t(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->UINavPcIsWidgetActive);

    // Hoverless focus preparation (zero mouse movement, zero SetShowMouseCursor(false)):
    // 1. Satisfy Gate #2: *(owner + 0x347) != 0 (checked in OnButtonPressed/Clicked/Released).
    // 2. Navigate owner to targetComp via vtable[+0x598](owner, targetComp, bNotifyUINavPC=0)
    //    so Blueprint OnNavigatedTo runs (setting Focused=true on WB_ChoiseHandItem_Right / SkillCard)
    //    without calling 0x144CAFB20 or warping the cursor.
    bool ranNavigate = false;
    if (owner != 0 && IsValidUObjectSeh(owner)) {
        fnSetHoveredComp(reinterpret_cast<void*>(owner), reinterpret_cast<void*>(targetComp));

        // Mark owner (and non-isolated parent UINavWidgets) as focused (Gate #2).
        uint64_t walk = owner;
        for (int32_t depth = 0; depth < 6 && IsValidUObjectSeh(walk); ++depth) {
            *reinterpret_cast<uint8_t*>(walk + kOffUINavWidgetHasFocus) = 1;
            uint64_t parent = *reinterpret_cast<const uint64_t*>(walk + kOffUINavWidgetParentWidget);
            if (!IsValidUObjectSeh(parent) ||
                *reinterpret_cast<const uint8_t*>(parent + kOffUINavWidgetStopParentProp) != 0) {
                break;
            }
            walk = parent;
        }

        uint64_t prevComp = *reinterpret_cast<const uint64_t*>(owner + kOffUINavWidgetCurrentComp);
        if (prevComp != targetComp) {
            uint64_t ownerVtable = *reinterpret_cast<const uint64_t*>(owner);
            if (IsLikelyUserPtr(ownerVtable)) {
                uint64_t fnNavToAddr = *reinterpret_cast<const uint64_t*>(ownerVtable + kVtableOffUINavWidgetNavTo);
                if (IsLikelyUserPtr(fnNavToAddr)) {
                    auto fnNavTo = reinterpret_cast<void(__fastcall*)(void*, void*, uint8_t)>(fnNavToAddr);
                    fnNavTo(reinterpret_cast<void*>(owner), reinterpret_cast<void*>(targetComp), 0);
                    if (IsValidUObjectSeh(owner) &&
                        *reinterpret_cast<const uint64_t*>(owner + kOffUINavWidgetCurrentComp) == targetComp) {
                        ranNavigate = true;
                    }
                }
            }
        }
    }

    if (!IsValidUObjectSeh(targetComp)) {
        return 1;
    }

    // If CurrentComponent was already targetComp (or owner->UINavPC was null so NavigateToComponent returned early),
    // explicitly run UUINavComponent::OnNavigatedTo() + OnNavigatedToEvent so Blueprint Focused flags are set.
    if (!ranNavigate) {
        if (owner != 0 && IsValidUObjectSeh(owner)) {
            *reinterpret_cast<uint64_t*>(owner + kOffUINavWidgetCurrentComp) = targetComp;
            *reinterpret_cast<uint64_t*>(owner + kOffUINavWidgetHoveredComp) = targetComp;
            *reinterpret_cast<uint8_t*>(owner + kOffUINavWidgetHasFocus) = 1;
        }
        fnCompOnNavigatedTo(reinterpret_cast<void*>(targetComp));
        if (IsValidUObjectSeh(targetComp)) {
            fnCompBroadcast(reinterpret_cast<void*>(targetComp + kOffUINavCompOnNavigatedToEvt), nullptr);
        }
    }

    if (!IsValidUObjectSeh(targetComp)) {
        return 1;
    }

    // Re-check navBtn validity after OnNavigatedTo callbacks.
    if (navBtn != 0 && !IsValidUObjectSeh(navBtn)) {
        navBtn = 0;
    }

    // Satisfy Gate #1: OnButtonPressed/Clicked/Released check (IsHovered(NavButton) || *(comp + 0x8F8) != 0).
    // Temporarily enable +0x8F8 during delegate dispatch and restore immediately afterward.
    const uint8_t prevBypassHover = *reinterpret_cast<const uint8_t*>(targetComp + kOffUINavCompBypassHover);
    *reinterpret_cast<uint8_t*>(targetComp + kOffUINavCompBypassHover) = 1;

    // When navBtn != 0 and owner is active in UINavPC, OnButtonPressed/OnButtonReleased already invoke
    // owner->OnStartSelect (via 0x144CBA2A0) and owner->OnStopSelect (via 0x144CBA450) — do not double-fire!
    bool uinavHandlesSelectEvents = false;
    if (navBtn != 0 && owner != 0 && IsValidUObjectSeh(owner)) {
        uint64_t ownerPc = *reinterpret_cast<const uint64_t*>(owner + kOffUINavWidgetUINavPC);
        if (IsValidUObjectSeh(ownerPc) &&
            fnIsWidgetActive(reinterpret_cast<void*>(ownerPc), reinterpret_cast<void*>(owner)) != 0) {
            uinavHandlesSelectEvents = true;
        }
    }

    uint64_t dummy[2] = { 0, 0 };
    if (navBtn != 0 && IsValidUObjectSeh(navBtn)) {
        fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnPressed), dummy);
    }
    if (!uinavHandlesSelectEvents && owner != 0 && IsValidUObjectSeh(owner) && IsValidUObjectSeh(targetComp)) {
        fnOnStartSelect(reinterpret_cast<void*>(owner), reinterpret_cast<void*>(targetComp));
    }
    if (navBtn != 0 && IsValidUObjectSeh(navBtn)) {
        fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnClicked), dummy);
    }
    if (navBtn != 0 && IsValidUObjectSeh(navBtn)) {
        fnBroadcast(reinterpret_cast<void*>(navBtn + kOffButtonOnReleased), dummy);
    }
    if (!uinavHandlesSelectEvents && owner != 0 && IsValidUObjectSeh(owner) && IsValidUObjectSeh(targetComp)) {
        fnOnStopSelect(reinterpret_cast<void*>(owner), reinterpret_cast<void*>(targetComp));
    }

    if (IsValidUObjectSeh(targetComp)) {
        *reinterpret_cast<uint8_t*>(targetComp + kOffUINavCompBypassHover) = prevBypassHover;
    }
    return 1;
}

int32_t CallClickUINavComponentSeh(uint64_t uinavPc, uint64_t activeWidget, uint64_t targetComp) {
    if (!IsValidUObjectSeh(targetComp)) {
        return -1;
    }
    if (uinavPc != 0 && !IsValidUObjectSeh(uinavPc)) {
        return -1;
    }
    __try {
        // Mouse-safe, hoverless widget click verified against UUINavComponent::OnButtonPressed/Clicked/Released
        // (0x144C906F0/0x144C99060/0x144C995D0) and UUINavWidget::NavigateToComponent (0x144CB9CD0):
        // NEVER calls 0x144CAFB20 (which takes UUINavWidget* and hides the mouse cursor via SetShowMouseCursor(false)).
        if (IsUObjectSubclassOfAsciiSeh(targetComp, "UINavComponent")) {
            return ClickResolvedUINavComponentSeh(activeWidget, targetComp);
        }

        if (IsUObjectSubclassOfAsciiSeh(targetComp, "Button")) {
            FireButtonDelegatesSeh(targetComp);
            return 1;
        }

        // Fallback for custom UserWidget wrappers exposing NavButton (either UUINavComponent or UButton).
        int32_t btnOff = FindPropertyOffsetSeh(targetComp, 0, "NavButton");
        if (btnOff >= 0) {
            uint64_t navBtn = *reinterpret_cast<const uint64_t*>(targetComp + static_cast<uint64_t>(btnOff));
            if (IsValidUObjectSeh(navBtn)) {
                if (IsUObjectSubclassOfAsciiSeh(navBtn, "UINavComponent")) {
                    return ClickResolvedUINavComponentSeh(activeWidget, navBtn);
                }
                if (IsUObjectSubclassOfAsciiSeh(navBtn, "Button")) {
                    FireButtonDelegatesSeh(navBtn);
                    return 1;
                }
            }
        }
        return -2;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallSimulateUINavReturnSeh(uint64_t uinavPc) {
    if (!IsValidUObjectSeh(uinavPc)) {
        return -1;
    }
    __try {
        auto fnSimReturn = reinterpret_cast<void(__fastcall*)(void*)>(g_moduleBase + g_profile->UINavPcSimulateReturn);
        fnSimReturn(reinterpret_cast<void*>(uinavPc));
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallToggleDiscardCardSeh(uint64_t handCardsWidget, uint64_t skillCardWidget) {
    if (!IsValidUObjectSeh(handCardsWidget) || !IsValidUObjectSeh(skillCardWidget)) {
        return -1;
    }
    __try {
        const uint8_t bDiscardMode = *reinterpret_cast<const uint8_t*>(handCardsWidget + kOffHandCardsDiscardMode);
        if (bDiscardMode == 0) {
            return -2;
        }
        const uint64_t selectorPtr = *reinterpret_cast<const uint64_t*>(handCardsWidget + kOffHandCardsDiscardSelector);
        if (!IsValidUObjectSeh(selectorPtr)) {
            return -3;
        }
        auto fnToggle = reinterpret_cast<uint8_t(__fastcall*)(void*, void*)>(
            g_moduleBase + g_profile->HandCardsHandleDiscardCardSelected);
        const uint8_t ok = fnToggle(reinterpret_cast<void*>(handCardsWidget), reinterpret_cast<void*>(skillCardWidget));
        return ok != 0 ? 1 : 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallConfirmDiscardSeh(uint64_t handCardsWidget) {
    if (!IsValidUObjectSeh(handCardsWidget)) {
        return -1;
    }
    __try {
        const uint8_t bDiscardMode = *reinterpret_cast<const uint8_t*>(handCardsWidget + kOffHandCardsDiscardMode);
        if (bDiscardMode == 0) {
            return -2;
        }
        const uint64_t selectorPtr = *reinterpret_cast<const uint64_t*>(handCardsWidget + kOffHandCardsDiscardSelector);
        if (!IsValidUObjectSeh(selectorPtr)) {
            return -3;
        }
        auto fnConfirm = reinterpret_cast<uint8_t(__fastcall*)(void*)>(
            g_moduleBase + g_profile->HandCardsConfirmDiscard);
        const uint8_t ok = fnConfirm(reinterpret_cast<void*>(handCardsWidget));
        return ok != 0 ? 1 : 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallInteractSearchSpotSeh(uint64_t searchSubsys, uint8_t spotId) {
    if (!IsValidUObjectSeh(searchSubsys) || spotId == 0) {
        return -1;
    }
    __try {
        auto fnFindObj = reinterpret_cast<void*(__fastcall*)(void*, uint8_t)>(g_moduleBase + g_profile->SearchFindInteractObject);
        auto fnCanAccept = reinterpret_cast<uint8_t(__fastcall*)(void*)>(g_moduleBase + g_profile->InteractCanAcceptInput);

        void* obj = fnFindObj(reinterpret_cast<void*>(searchSubsys), spotId);
        uint64_t objAddr = reinterpret_cast<uint64_t>(obj);
        if (!IsValidUObjectSeh(objAddr)) {
            return -2;
        }
        if (fnCanAccept(obj) == 0) {
            return -3;
        }

        // Virtual dispatch via ABCS_InteractObject vtable + 0x748 so subclasses (e.g. Rabbit) run overrides.
        uint64_t vtable = *reinterpret_cast<const uint64_t*>(objAddr);
        if (!IsLikelyUserPtr(vtable)) {
            return -4;
        }
        uint64_t fnAddr = *reinterpret_cast<const uint64_t*>(vtable + kVtableOffInteractInteracted);
        if (!IsLikelyUserPtr(fnAddr)) {
            return -5;
        }
        auto fnInteracted = reinterpret_cast<void(__fastcall*)(void*)>(fnAddr);
        fnInteracted(obj);
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

// Resolves either a direct UAbilitySystemComponent* (isActor == 0) or an AActor*'s ASC via GetAscFromActor (0x1448da110).
uint64_t ResolveAscPtrSeh(uint64_t ascOrActor, int32_t isActor) {
    if (!IsValidUObjectSeh(ascOrActor)) {
        return 0;
    }
    if (isActor == 0) {
        return ascOrActor;
    }
    __try {
        auto fnGetAsc = reinterpret_cast<void*(__fastcall*)(void*, uint8_t)>(g_moduleBase + g_profile->GetAscFromActor);
        void* asc = fnGetAsc(reinterpret_cast<void*>(ascOrActor), 1);
        uint64_t ascAddr = reinterpret_cast<uint64_t>(asc);
        return IsValidUObjectSeh(ascAddr) ? ascAddr : 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return 0;
    }
}

// Counts live bound delegates in UAbilitySystemComponent::GenericGameplayEventCallbacks (+0x2C8) for tagVal.
// Exact TMap/TMulticastDelegateBase layout verified via HandleGameplayEvent (0x1448dfc70 L158-195),
// WaitNextInput::Activate/Unbind (0x144d464f0/0x144d467c0), and TMulticastDelegateBase::Remove (0x144c59110).
int32_t CountBoundGameplayEventCallbacksSeh(uint64_t ascAddr, uint64_t tagVal) {
    if (!IsValidUObjectSeh(ascAddr) || tagVal == 0) {
        return 0;
    }
    __try {
        const uint64_t mapBase = ascAddr + kOffAscGenericGameplayEventCallbacks;
        const int32_t arrayNum = *reinterpret_cast<const int32_t*>(mapBase + 0x08);
        const int32_t numFree  = *reinterpret_cast<const int32_t*>(mapBase + 0x34);
        if (arrayNum <= 0 || arrayNum == numFree || arrayNum > 4096) {
            return 0;
        }
        const uint64_t dataPtr = *reinterpret_cast<const uint64_t*>(mapBase + 0x00);
        if (!IsLikelyUserPtr(dataPtr)) {
            return 0;
        }
        const int32_t hashSize = *reinterpret_cast<const int32_t*>(mapBase + 0x48);
        if (hashSize <= 0 || hashSize > 4096 || (hashSize & (hashSize - 1)) != 0) {
            return 0;
        }
        const uint64_t secHash  = *reinterpret_cast<const uint64_t*>(mapBase + 0x40);
        const uint64_t hashBase = IsLikelyUserPtr(secHash) ? secHash : (mapBase + 0x38);

        const uint32_t h = static_cast<uint32_t>(tagVal >> 32) + static_cast<uint32_t>(tagVal);
        const uint32_t hash = (h * 0x40U + static_cast<uint32_t>(tagVal) + (h >> 2) + 0x9E3779B9U) ^ h;
        int32_t idx = *reinterpret_cast<const int32_t*>(hashBase + static_cast<uint64_t>(hash & static_cast<uint32_t>(hashSize - 1)) * 4ULL);

        int32_t hops = 0;
        while (idx >= 0 && idx < arrayNum && hops++ < 64) {
            const uint64_t entry  = dataPtr + static_cast<uint64_t>(idx) * 0x28ULL;
            const uint64_t keyTag = *reinterpret_cast<const uint64_t*>(entry + 0x00);
            if (keyTag == tagVal) {
                const uint64_t invData = *reinterpret_cast<const uint64_t*>(entry + 0x08);
                const int32_t invNum   = *reinterpret_cast<const int32_t*>(entry + 0x10);
                if (!IsLikelyUserPtr(invData) || invNum <= 0 || invNum > 64) {
                    return 0;
                }
                int32_t liveCount = 0;
                for (int32_t i = 0; i < invNum; ++i) {
                    const uint64_t elem    = invData + static_cast<uint64_t>(i) * 0x10ULL;
                    const uint64_t instPtr = *reinterpret_cast<const uint64_t*>(elem + 0x00);
                    const int32_t allocSz  = *reinterpret_cast<const int32_t*>(elem + 0x08);
                    if (instPtr != 0 && allocSz != 0) {
                        ++liveCount;
                    }
                }
                return liveCount;
            }
            idx = *reinterpret_cast<const int32_t*>(entry + 0x20);
        }
        return 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -1;
    }
}

// Dispatches TAG_Bacchus_Input_Next directly to UAbilitySystemComponent::HandleGameplayEvent (vtable + 0x738).
// Initializes a valid empty 0xB0-byte FGameplayEventData verbatim from execSendGameplayEventToActor (0x1448ad2a0 L259-279)
// instead of calling 0x1448616b0 (which is the 2-arg copy constructor and crashed with garbage RDX!).
int32_t SendNextInputEventDetailedSeh(
    uint64_t ascOrActor,
    int32_t isActor,
    int32_t* outBoundBefore,
    int32_t* outBoundAfter,
    int32_t* outHandled,
    uint64_t* outResolvedAsc) {
    if (outBoundBefore) *outBoundBefore = 0;
    if (outBoundAfter)  *outBoundAfter = 0;
    if (outHandled)     *outHandled = 0;
    if (outResolvedAsc) *outResolvedAsc = 0;

    uint64_t ascAddr = ResolveAscPtrSeh(ascOrActor, isActor);
    if (ascAddr == 0) {
        return isActor != 0 ? -2 : -1;
    }
    if (outResolvedAsc) *outResolvedAsc = ascAddr;

    __try {
        uint64_t tagVal = *reinterpret_cast<const uint64_t*>(g_moduleBase + g_profile->TagBacchusInputNext);
        if (tagVal == 0) {
            return -3;
        }

        const int32_t boundBefore = CountBoundGameplayEventCallbacksSeh(ascAddr, tagVal);
        if (outBoundBefore) *outBoundBefore = boundBefore;

        alignas(16) uint8_t payload[0xC0] = {};
        *reinterpret_cast<uint64_t*>(payload + 0x00) = tagVal; // FGameplayEventData::EventTag
        *reinterpret_cast<uint64_t*>(payload + 0x28) = g_moduleBase + g_profile->GameplayEffectContextHandleVtbl;
        *reinterpret_cast<int32_t*>(payload + 0xAC)  = 1;      // TargetData.Data TInlineAllocator<1> ArrayMax = 1

        auto fnDtor = reinterpret_cast<void(__fastcall*)(void*)>(g_moduleBase + g_profile->GameplayEventDataDtor);

        uint64_t vtable = *reinterpret_cast<const uint64_t*>(ascAddr);
        int32_t handled = -4;
        if (IsLikelyUserPtr(vtable)) {
            uint64_t fnAddr = *reinterpret_cast<const uint64_t*>(vtable + kVtableOffAscHandleEvent);
            if (IsLikelyUserPtr(fnAddr)) {
                auto fnHandle = reinterpret_cast<int32_t(__fastcall*)(void*, uint64_t, const void*)>(fnAddr);
                handled = fnHandle(reinterpret_cast<void*>(ascAddr), tagVal, payload);
            }
        }

        fnDtor(payload);

        const int32_t boundAfter = CountBoundGameplayEventCallbacksSeh(ascAddr, tagVal);
        if (outBoundAfter) *outBoundAfter = boundAfter;
        if (outHandled)    *outHandled = handled;

        return handled >= 0 ? 1 : handled;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallSendNextInputEventSeh(uint64_t ascOrActor, int32_t isActor) {
    return SendNextInputEventDetailedSeh(ascOrActor, isActor, nullptr, nullptr, nullptr, nullptr);
}

int32_t CallCompleteDialogueRevealSeh(uint64_t dialogueSubsys, int32_t requestId) {
    if (!IsValidUObjectSeh(dialogueSubsys)) {
        return -1;
    }
    __try {
        auto fnComplete = reinterpret_cast<void(__fastcall*)(void*, int32_t)>(g_moduleBase + g_profile->DialogueCompleteReveal);
        fnComplete(reinterpret_cast<void*>(dialogueSubsys), requestId);
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallRequestComicSkipSeh(uint64_t comicSkipSubsys) {
    if (!IsValidUObjectSeh(comicSkipSubsys)) {
        return -1;
    }
    __try {
        auto fnSkip = reinterpret_cast<uint8_t(__fastcall*)(void*)>(g_moduleBase + g_profile->ComicSkipRequestSkip);
        return fnSkip(reinterpret_cast<void*>(comicSkipSubsys)) != 0 ? 1 : 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallSetTimeDilationSeh(uint64_t worldPtr, float rate) {
    if (!IsValidUObjectSeh(worldPtr)) {
        return -1;
    }
    if (!(rate >= 0.05f && rate <= 20.0f)) {
        rate = 1.0f;
    }
    __try {
        // Exact mirror of UGameplayStatics::execSetGlobalTimeDilation (0x1428B0B04..0x1428B0B34).
        alignas(16) uint8_t wsHandle[0x20] = {};
        auto fnGetWs = reinterpret_cast<void*(__fastcall*)(void*, void*)>(g_moduleBase + g_profile->WorldGetWorldSettings);
        auto fnIsValid = reinterpret_cast<uint8_t(__fastcall*)(void*)>(g_moduleBase + g_profile->WorldSettingsHandleValid);
        auto fnSetDil = reinterpret_cast<void(__fastcall*)(void*, float, float)>(g_moduleBase + g_profile->WorldSettingsSetTimeDil);
        auto fnRelease = reinterpret_cast<void(__fastcall*)(void*)>(g_moduleBase + g_profile->WorldSettingsHandleRelease);

        fnGetWs(reinterpret_cast<void*>(worldPtr), wsHandle);
        int32_t result = -2;
        if (fnIsValid(wsHandle) != 0) {
            void* wsPtr = *reinterpret_cast<void**>(wsHandle + 0x08);
            if (IsLikelyUserPtr(reinterpret_cast<uint64_t>(wsPtr))) {
                fnSetDil(wsPtr, rate, 0.0001f);
                g_appliedTimeDilation.store(rate, std::memory_order_release);
                result = 1;
            }
        }
        fnRelease(wsHandle);
        return result;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

int32_t CallProcessEventRawSeh(uint64_t obj, uint64_t ufunc, void* parms) {
    if (!IsValidUObjectSeh(obj) || !IsValidUObjectSeh(ufunc)) {
        return -1;
    }
    __try {
        uint64_t vtable = *reinterpret_cast<const uint64_t*>(obj);
        uint64_t fnAddr = IsLikelyUserPtr(vtable)
            ? *reinterpret_cast<const uint64_t*>(vtable + kVtableOffProcessEvent)
            : (g_moduleBase + g_profile->ProcessEvent);
        if (!IsLikelyUserPtr(fnAddr)) {
            return -2;
        }
        auto fnPE = reinterpret_cast<void(__fastcall*)(void*, void*, void*)>(fnAddr);
        fnPE(reinterpret_cast<void*>(obj), reinterpret_cast<void*>(ufunc), parms);
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -99;
    }
}

#include "ue5_subtitle.inl"
#include "ue5_femme.inl"

// 60fps GameThread frame-exact CoinFlip / Heaven-or-Hell QTE sniper (zero managed overhead!).
void TickCoinFlipSniperSeh() {
    if (g_snipeState.load(std::memory_order_acquire) != DGR_SNIPE_ARMED) {
        return;
    }
    const uint64_t widgetPtr = g_snipeCfg.flipbookWidgetPtr;
    const uint64_t ascTarget = g_snipeCfg.ascOrActorPtr;
    const int32_t off = g_snipeCfg.counterOffset;
    if (off < 0 || off > 0x4000 || !IsValidUObjectSeh(widgetPtr) || !IsValidUObjectSeh(ascTarget)) {
        g_snipeState.store(DGR_SNIPE_IDLE, std::memory_order_release);
        return;
    }

    int32_t counter = -1;
    if (!SafeReadMemorySeh(widgetPtr + static_cast<uint64_t>(off), &counter, sizeof(counter))) {
        return;
    }
    if (counter < 0 || counter > 64) {
        return;
    }

    // Verify UBCS_AbilityTask_WaitNextInput is actually bound to TAG_Bacchus_Input_Next on the target ASC!
    // Prevents premature frame-0 misfire during WB_CoinFlip spawn/intro delay before WaitNextInput::Activate runs.
    const uint64_t ascAddr = ResolveAscPtrSeh(ascTarget, g_snipeCfg.isActor);
    if (ascAddr == 0) {
        return;
    }
    uint64_t tagVal = 0;
    if (!SafeReadMemorySeh(g_moduleBase + g_profile->TagBacchusInputNext, &tagVal, sizeof(tagVal)) || tagVal == 0) {
        return;
    }
    const int32_t boundBefore = CountBoundGameplayEventCallbacksSeh(ascAddr, tagVal);
    if (boundBefore == 0) {
        ++g_snipeWaitNoListenerTicks;
        if (g_snipeWaitNoListenerTicks == 30) {
            LogFmt(1, "[CoinFlip] waiting for WaitNextInput listener on asc=0x%llX (counter=%d win=[%d..%d/%d..%d])",
                ascAddr, counter, g_snipeCfg.minFrame, g_snipeCfg.maxFrame, g_snipeCfg.wrapMinFrame, g_snipeCfg.wrapMaxFrame);
        }
        return;
    }

    const bool hitPrimary = counter >= g_snipeCfg.minFrame && counter <= g_snipeCfg.maxFrame;
    const bool hitWrap = g_snipeCfg.wrapMinFrame >= 0 && counter >= g_snipeCfg.wrapMinFrame && counter <= g_snipeCfg.wrapMaxFrame;
    if (!hitPrimary && !hitWrap) {
        return;
    }

    int32_t bBefore = 0;
    int32_t bAfter = 0;
    int32_t handled = 0;
    uint64_t resolvedAsc = 0;
    const int32_t rc = SendNextInputEventDetailedSeh(ascAddr, 0, &bBefore, &bAfter, &handled, &resolvedAsc);
    // Note: HandleGameplayEvent (0x1448dfc70) only counts AbilityTriggers in 'handled', NOT GenericGameplayEventCallbacks!
    // WaitNextInput's callback (0x144d46700 -> 0x144d467c0) synchronously unbinds itself from ASC + 0x2C8 upon consumption,
    // so (bAfter < bBefore) is the exact proof that WaitNextInput::OnNext fired on this frame!
    if (rc > 0 && (bAfter < bBefore || handled > 0 || bBefore < 0)) {
        g_lastSnipedFrame.store(counter, std::memory_order_release);
        g_snipeHitCount.fetch_add(1, std::memory_order_relaxed);
        g_snipeState.store(DGR_SNIPE_FIRED, std::memory_order_release);
        g_dirtyFlags.fetch_or(DGR_DIRTY_SNIPED | DGR_DIRTY_COINFLIP, std::memory_order_release);
        LogFmt(0, "[CoinFlip] SNIPED frame=%d win=[%d..%d/%d..%d] bound=%d->%d handled=%d asc=0x%llX",
            counter, g_snipeCfg.minFrame, g_snipeCfg.maxFrame, g_snipeCfg.wrapMinFrame, g_snipeCfg.wrapMaxFrame,
            bBefore, bAfter, handled, resolvedAsc);
    } else if (!g_snipeErrorLogged) {
        g_snipeErrorLogged = true;
        LogFmt(2, "[CoinFlip] SendNextInputEvent did not consume listener: rc=%d frame=%d bound=%d->%d handled=%d asc=0x%llX",
            rc, counter, bBefore, bAfter, handled, resolvedAsc);
    }
}

void InvokeManagedTickSeh(FnManagedGameThreadTick cb, float deltaTime, int32_t dirtyFlags) {
    if (!cb) return;
    __try {
        cb(deltaTime, dirtyFlags);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        // Isolate managed/native faults so the game process never crashes.
    }
}

// ── Exported C ABI functions passed to C# via NativeApiTable ────────────────

int32_t __stdcall ApiSafeReadMemory(uint64_t address, void* dst, uint32_t size) {
    return SafeReadMemorySeh(address, dst, size);
}

int32_t __stdcall ApiIsValidUObject(uint64_t objPtr) {
    return IsValidUObjectSeh(objPtr);
}

void __stdcall ApiLogLine(int32_t level, const char* utf8Msg) {
    if (!utf8Msg) return;
    LogFmt(level, "[managed] %s", utf8Msg);
}

int32_t __stdcall ApiSelectAndConfirmActor(uint64_t actorSelSubsys, uint64_t targetActor) {
    if (!IsOnGameThread()) return -10;
    return CallSelectAndConfirmActorSeh(actorSelSubsys, targetActor);
}

int32_t __stdcall ApiClickUINavComponent(uint64_t uinavPc, uint64_t activeWidget, uint64_t targetComp) {
    if (!IsOnGameThread()) return -10;
    return CallClickUINavComponentSeh(uinavPc, activeWidget, targetComp);
}

int32_t __stdcall ApiSimulateUINavReturn(uint64_t uinavPc) {
    if (!IsOnGameThread()) return -10;
    return CallSimulateUINavReturnSeh(uinavPc);
}

int32_t __stdcall ApiToggleDiscardCard(uint64_t handCardsWidget, uint64_t skillCardWidget) {
    if (!IsOnGameThread()) return -10;
    return CallToggleDiscardCardSeh(handCardsWidget, skillCardWidget);
}

int32_t __stdcall ApiConfirmDiscard(uint64_t handCardsWidget) {
    if (!IsOnGameThread()) return -10;
    return CallConfirmDiscardSeh(handCardsWidget);
}

int32_t __stdcall ApiInteractSearchSpot(uint64_t searchSubsys, uint8_t spotId) {
    if (!IsOnGameThread()) return -10;
    return CallInteractSearchSpotSeh(searchSubsys, spotId);
}

int32_t __stdcall ApiSendNextInputEvent(uint64_t ascOrActor, int32_t isActor) {
    if (!IsOnGameThread()) return -10;
    return CallSendNextInputEventSeh(ascOrActor, isActor);
}

int32_t __stdcall ApiCompleteDialogueReveal(uint64_t dialogueSubsys, int32_t requestId) {
    if (!IsOnGameThread()) return -10;
    return CallCompleteDialogueRevealSeh(dialogueSubsys, requestId);
}

int32_t __stdcall ApiRequestComicSkip(uint64_t comicSkipSubsys) {
    if (!IsOnGameThread()) return -10;
    return CallRequestComicSkipSeh(comicSkipSubsys);
}

int32_t __stdcall ApiSetTimeDilation(float rate) {
    if (!IsOnGameThread()) return -10;
    uint64_t world = g_lastWorld.load(std::memory_order_acquire);
    return CallSetTimeDilationSeh(world, rate);
}

int32_t __stdcall ApiProcessEventRaw(uint64_t obj, uint64_t ufunc, void* parms) {
    if (!IsOnGameThread()) return -10;
    return CallProcessEventRawSeh(obj, ufunc, parms);
}

uint64_t __stdcall ApiGetCurrentWorld(void) {
    return g_lastWorld.load(std::memory_order_acquire);
}

int32_t __stdcall ApiSetWatchObjects(const uint64_t* objPtrs, const int32_t* dirtyBits, int32_t count) {
    if (count < 0) count = 0;
    if (count > kMaxWatchObjects) count = kMaxWatchObjects;
    if (count > 0 && (objPtrs == nullptr || dirtyBits == nullptr)) {
        return -1;
    }
    // Publish safely for lock-free readers on ProcessEvent: zero count first, fill slots, then publish count.
    g_watchCount.store(0, std::memory_order_release);
    int32_t written = 0;
    for (int32_t i = 0; i < count; ++i) {
        uint64_t ptr = objPtrs[i];
        int32_t bit = dirtyBits[i];
        if (IsLikelyUserPtr(ptr) && bit != 0) {
            g_watchPtrs[written].store(ptr, std::memory_order_relaxed);
            g_watchBits[written].store(bit, std::memory_order_relaxed);
            ++written;
        }
    }
    g_watchCount.store(written, std::memory_order_release);
    return written;
}

int32_t __stdcall ApiFindPropertyOffset(uint64_t uobjectOrStructPtr, int32_t isStructPtr, const char* propNameUtf8) {
    return FindPropertyOffsetSeh(uobjectOrStructPtr, isStructPtr, propNameUtf8);
}

int32_t __stdcall ApiArmCoinFlipSnipe(
    int32_t enabled,
    uint64_t flipbookWidgetPtr,
    int32_t counterOffset,
    int32_t minFrame,
    int32_t maxFrame,
    int32_t wrapMinFrame,
    int32_t wrapMaxFrame,
    uint64_t ascOrActorPtr,
    int32_t isActor) {
    if (!IsOnGameThread()) return -10;
    if (enabled == 0) {
        g_snipeState.store(DGR_SNIPE_IDLE, std::memory_order_release);
        g_snipeCfg.flipbookWidgetPtr = 0;
        g_snipeCfg.ascOrActorPtr = 0;
        return 1;
    }
    if (counterOffset < 0 || counterOffset > 0x4000 ||
        !IsValidUObjectSeh(flipbookWidgetPtr) || !IsValidUObjectSeh(ascOrActorPtr)) {
        g_snipeState.store(DGR_SNIPE_IDLE, std::memory_order_release);
        return -1;
    }

    g_snipeCfg.flipbookWidgetPtr = flipbookWidgetPtr;
    g_snipeCfg.ascOrActorPtr = ascOrActorPtr;
    g_snipeCfg.counterOffset = counterOffset;
    g_snipeCfg.minFrame = minFrame;
    g_snipeCfg.maxFrame = maxFrame;
    g_snipeCfg.wrapMinFrame = wrapMinFrame;
    g_snipeCfg.wrapMaxFrame = wrapMaxFrame;
    g_snipeCfg.isActor = isActor;
    g_snipeWaitNoListenerTicks = 0;
    g_snipeErrorLogged = false;
    g_snipeState.store(DGR_SNIPE_ARMED, std::memory_order_release);
    LogFmt(0, "[CoinFlip] ARMED flipbook=0x%llX+0x%X win=[%d..%d/%d..%d] target=0x%llX(isActor=%d)",
        flipbookWidgetPtr, counterOffset, minFrame, maxFrame, wrapMinFrame, wrapMaxFrame, ascOrActorPtr, isActor);

    // Check immediately on the current frame as well (safe: gated by WaitNextInput listener check!).
    TickCoinFlipSniperSeh();
    return 1;
}

void __stdcall ApiGetRuntimeStats(NativeRuntimeStats* outStats) {
    if (!outStats) return;
    outStats->processEventHooked = g_processEventHooked.load(std::memory_order_acquire) ? 1 : 0;
    outStats->coinFlipSnipeState = g_snipeState.load(std::memory_order_acquire);
    outStats->lastSnipedFrame = g_lastSnipedFrame.load(std::memory_order_acquire);
    outStats->snipeHitCount = g_snipeHitCount.load(std::memory_order_relaxed);
    outStats->processEventHits = g_processEventHits.load(std::memory_order_relaxed);
    outStats->dirtyWakeups = g_dirtyWakeups.load(std::memory_order_relaxed);
}

// ── UObject::ProcessEvent Detour (lock-free 0ms edge-dirty observer) ────────

void __fastcall HookedProcessEvent(void* self, void* ufunc, void* parms) {
    if (g_femmeArmed.load(std::memory_order_relaxed) && IsOnGameThread() &&
        CaptureFemmeFinish(reinterpret_cast<uint64_t>(self), reinterpret_cast<uint64_t>(ufunc))) return;
    if (g_origProcessEvent) {
        g_origProcessEvent(self, ufunc, parms);
    }

    if (g_shuttingDown.load(std::memory_order_relaxed) || self == nullptr) {
        return;
    }

    const int32_t count = g_watchCount.load(std::memory_order_acquire);
    if (count <= 0) {
        return;
    }

    const uint64_t selfAddr = reinterpret_cast<uint64_t>(self);
    for (int32_t i = 0; i < count; ++i) {
        if (g_watchPtrs[i].load(std::memory_order_relaxed) == selfAddr) {
            const int32_t bit = g_watchBits[i].load(std::memory_order_relaxed);
            g_dirtyFlags.fetch_or(bit, std::memory_order_release);
            g_processEventHits.fetch_add(1, std::memory_order_relaxed);
            break;
        }
    }
}

// ── UGameViewportClient::Tick Detour (GameThread pump) ──────────────────────

void __fastcall HookedGameViewportTick(void* self, float deltaTime) {
    // Always execute the original UE 5.8 viewport tick first so world/UI state is current.
    if (g_origViewportTick) {
        g_origViewportTick(self, deltaTime);
    }

    if (g_shuttingDown.load(std::memory_order_acquire)) {
        return;
    }

    uint64_t tid = static_cast<uint64_t>(GetCurrentThreadId());
    if (g_mainThreadId.load(std::memory_order_relaxed) != tid) {
        g_mainThreadId.store(tid, std::memory_order_release);
    }

    uint64_t vpAddr = reinterpret_cast<uint64_t>(self);
    g_lastViewport.store(vpAddr, std::memory_order_release);
    uint64_t worldAddr = 0;
    if (SafeReadMemorySeh(vpAddr + kOffGameViewportWorld, &worldAddr, sizeof(worldAddr))) {
        g_lastWorld.store(worldAddr, std::memory_order_release);
    }

    // Run 60fps frame-exact CoinFlip / Heaven-or-Hell QTE sniper EVERY single frame (zero throttling!).
    TickCoinFlipSniperSeh();

    bool expected = false;
    if (!g_inManagedTick.compare_exchange_strong(expected, true, std::memory_order_acq_rel)) {
        return;
    }

    FnManagedGameThreadTick tickCb = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_cbMutex);
        tickCb = g_callbacks.OnGameThreadTick;
    }

    if (tickCb) {
        int32_t dirty = g_dirtyFlags.exchange(0, std::memory_order_acq_rel);
        if (dirty != 0) {
            g_dirtyWakeups.fetch_add(1, std::memory_order_relaxed);
        }
        InvokeManagedTickSeh(tickCb, deltaTime, dirty);
    }

    TickFemmeDeadline();
    g_inManagedTick.store(false, std::memory_order_release);
}

} // namespace

void InitLogging() {
    std::lock_guard<std::mutex> lock(g_logMutex);
    if (g_logFile) return;

    wchar_t localApp[MAX_PATH] = {};
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", localApp, MAX_PATH);
    if (n == 0 || n + 40 >= MAX_PATH) return;

    wchar_t dirPath[MAX_PATH] = {};
    swprintf_s(dirPath, L"%s\\Coopanion", localApp);
    CreateDirectoryW(dirPath, nullptr);

    wchar_t filePath[MAX_PATH] = {};
    swprintf_s(filePath, L"%s\\dgr-native-bridge.log", dirPath);
    g_logFile = _wfsopen(filePath, L"w", _SH_DENYWR);
    if (g_logFile) {
        std::fprintf(g_logFile, "=== Dgr.NativeBridge v%s Stage3 initialized (abi=v%d, pid=%lu) ===\n",
            DGR_BRIDGE_VERSION, DGR_NATIVE_ABI_VERSION, GetCurrentProcessId());
        std::fflush(g_logFile);
    }
}

void LogFmt(int32_t level, const char* fmt, ...) {
    std::lock_guard<std::mutex> lock(g_logMutex);
    if (!g_logFile) return;

    SYSTEMTIME st = {};
    GetLocalTime(&st);
    const char* tag = level >= 2 ? "ERR" : (level == 1 ? "WRN" : "INF");
    std::fprintf(g_logFile, "[%02u:%02u:%02u.%03u][%s] ", st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, tag);

    va_list args;
    va_start(args, fmt);
    std::vfprintf(g_logFile, fmt, args);
    va_end(args);
    std::fprintf(g_logFile, "\n");
    std::fflush(g_logFile);
}

void LogInfo(const char* msg) { LogFmt(0, "%s", msg); }
void LogWarn(const char* msg) { LogFmt(1, "%s", msg); }
void LogError(const char* msg) { LogFmt(2, "%s", msg); }

bool WaitForUe5Ready(int maxWaitMs) {
    const auto base = reinterpret_cast<uint64_t>(GetModuleHandleW(nullptr));
    IMAGE_DOS_HEADER dos{};
    IMAGE_NT_HEADERS64 nt{};
    if (!SafeReadMemorySeh(base, &dos, sizeof(dos)) || dos.e_magic != IMAGE_DOS_SIGNATURE ||
        dos.e_lfanew < static_cast<LONG>(sizeof(dos)) || dos.e_lfanew > 4096 - static_cast<LONG>(sizeof(nt)) ||
        !SafeReadMemorySeh(base + dos.e_lfanew, &nt, sizeof(nt)) || nt.Signature != IMAGE_NT_SIGNATURE ||
        nt.FileHeader.Machine != IMAGE_FILE_MACHINE_AMD64 || nt.OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC) {
        LogError("Unable to identify the Win64 Shipping image");
        return false;
    }
    g_profile = FindShippingProfile(nt.FileHeader.TimeDateStamp, nt.OptionalHeader.SizeOfImage, nt.OptionalHeader.CheckSum);
    if (!g_profile) {
        LogFmt(2, "Unsupported Shipping build (stamp=%08lX image=%08lX checksum=%08lX); update the DGR bridge",
            nt.FileHeader.TimeDateStamp, nt.OptionalHeader.SizeOfImage, nt.OptionalHeader.CheckSum);
        return false;
    }
    g_moduleBase = base;
    LogFmt(0, "Shipping profile: %s (UE 5.8)", g_profile->version);

    const int stepMs = 100;
    int waited = 0;
    int32_t numObjects = 0;
    uint64_t enginePtr = 0;
    bool okObj = false, okEng = false;
    while (waited < maxWaitMs && !g_shuttingDown.load(std::memory_order_acquire)) {
        okObj = SafeReadMemorySeh(g_moduleBase + g_profile->GUObjectArrayNumElements, &numObjects, sizeof(numObjects));
        okEng = SafeReadMemorySeh(g_moduleBase + g_profile->GEngine, &enginePtr, sizeof(enginePtr));
        if (okObj && okEng && numObjects > 3000 && IsLikelyUserPtr(enginePtr)) {
            LogFmt(0, "UE 5.8 ready: base=0x%llX, GUObjectArray.Num=%d, GEngine=0x%llX",
                static_cast<unsigned long long>(g_moduleBase),
                numObjects,
                static_cast<unsigned long long>(enginePtr));
            return true;
        }
        Sleep(stepMs);
        waited += stepMs;
    }
    if (!g_shuttingDown.load(std::memory_order_acquire)) {
        LogFmt(2, "UE 5.8 initialization timeout after %d ms (objects=%d, engineReady=%d)",
            waited, okObj ? numObjects : -1, okEng && IsLikelyUserPtr(enginePtr));
    }
    return false;
}

bool InstallUe5Hooks() {
    if (g_hooksInstalled.load(std::memory_order_acquire)) {
        return true;
    }
    if (g_moduleBase == 0) {
        return false;
    }

    uint64_t tickAddr = g_moduleBase + g_profile->GameViewportClientTick;
    uint8_t prologue[sizeof(kExpectedTickPrologue)] = {};
    if (!SafeReadMemorySeh(tickAddr, prologue, sizeof(prologue))) {
        LogError("Unable to read UGameViewportClient::Tick prologue");
        return false;
    }
    if (std::memcmp(prologue, kExpectedTickPrologue, sizeof(kExpectedTickPrologue)) != 0) {
        LogWarn("UGameViewportClient::Tick prologue mismatch (game version updated?); refusing unsafe hook");
        return false;
    }

    if (MH_Initialize() != MH_OK) {
        LogError("MH_Initialize failed");
        return false;
    }
    if (MH_CreateHook(
            reinterpret_cast<LPVOID>(tickAddr),
            reinterpret_cast<LPVOID>(&HookedGameViewportTick),
            reinterpret_cast<LPVOID*>(&g_origViewportTick)) != MH_OK) {
        LogError("MH_CreateHook(UGameViewportClient::Tick) failed");
        MH_Uninitialize();
        return false;
    }
    if (MH_EnableHook(reinterpret_cast<LPVOID>(tickAddr)) != MH_OK) {
        LogError("MH_EnableHook(UGameViewportClient::Tick) failed");
        MH_Uninitialize();
        return false;
    }

    g_hooksInstalled.store(true, std::memory_order_release);
    LogFmt(0, "Installed UGameViewportClient::Tick hook @ 0x%llX", static_cast<unsigned long long>(tickAddr));

    // Stage 3: Install lightweight 0ms UObject::ProcessEvent edge observer (gracefully optional on mismatch).
    uint64_t peAddr = g_moduleBase + g_profile->ProcessEvent;
    uint8_t pePrologue[sizeof(kExpectedProcessEventPrologue)] = {};
    if (SafeReadMemorySeh(peAddr, pePrologue, sizeof(pePrologue)) &&
        std::memcmp(pePrologue, kExpectedProcessEventPrologue, sizeof(kExpectedProcessEventPrologue)) == 0) {
        if (MH_CreateHook(
                reinterpret_cast<LPVOID>(peAddr),
                reinterpret_cast<LPVOID>(&HookedProcessEvent),
                reinterpret_cast<LPVOID*>(&g_origProcessEvent)) == MH_OK &&
            MH_EnableHook(reinterpret_cast<LPVOID>(peAddr)) == MH_OK) {
            g_processEventHooked.store(true, std::memory_order_release);
            LogFmt(0, "Installed UObject::ProcessEvent 0ms observer @ 0x%llX", static_cast<unsigned long long>(peAddr));
        } else {
            LogWarn("UObject::ProcessEvent hook failed; continuing with Tick-only mode");
        }
    } else {
        LogWarn("UObject::ProcessEvent prologue mismatch; continuing with Tick-only mode");
    }

    return true;
}

void UninstallUe5Hooks() {
    g_shuttingDown.store(true, std::memory_order_release);
    g_watchCount.store(0, std::memory_order_release);
    g_snipeState.store(DGR_SNIPE_IDLE, std::memory_order_release);
    ClearManagedCallbacks();
    if (g_hooksInstalled.exchange(false, std::memory_order_acq_rel)) {
        g_processEventHooked.store(false, std::memory_order_release);
        MH_DisableHook(MH_ALL_HOOKS);
        MH_Uninitialize();
        LogInfo("UE 5.8 hooks removed");
    }
    std::lock_guard<std::mutex> lock(g_logMutex);
    if (g_logFile) {
        std::fclose(g_logFile);
        g_logFile = nullptr;
    }
}

void FillNativeApiTable(NativeApiTable* outApi) {
    if (!outApi) return;
    std::memset(outApi, 0, sizeof(*outApi));
    outApi->abiVersion             = DGR_NATIVE_ABI_VERSION;
    outApi->moduleBase             = g_moduleBase;
    outApi->mainThreadId           = g_mainThreadId.load(std::memory_order_acquire);
    outApi->SafeReadMemory         = &ApiSafeReadMemory;
    outApi->IsValidUObject         = &ApiIsValidUObject;
    outApi->LogLine                = &ApiLogLine;
    outApi->SelectAndConfirmActor  = &ApiSelectAndConfirmActor;
    outApi->ClickUINavComponent    = &ApiClickUINavComponent;
    outApi->SimulateUINavReturn    = &ApiSimulateUINavReturn;
    outApi->InteractSearchSpot     = &ApiInteractSearchSpot;
    outApi->SendNextInputEvent     = &ApiSendNextInputEvent;
    outApi->CompleteDialogueReveal = &ApiCompleteDialogueReveal;
    outApi->RequestComicSkip       = &ApiRequestComicSkip;
    outApi->SetTimeDilation        = &ApiSetTimeDilation;
    outApi->ProcessEventRaw        = &ApiProcessEventRaw;
    outApi->GetCurrentWorld        = &ApiGetCurrentWorld;
    outApi->SetWatchObjects        = &ApiSetWatchObjects;
    outApi->FindPropertyOffset     = &ApiFindPropertyOffset;
    outApi->ArmCoinFlipSnipe       = &ApiArmCoinFlipSnipe;
    outApi->GetRuntimeStats        = &ApiGetRuntimeStats;
    outApi->ToggleDiscardCard      = &ApiToggleDiscardCard;
    outApi->ConfirmDiscard         = &ApiConfirmDiscard;
    outApi->Subtitle               = &ApiSubtitle;
    outApi->FemmeChoice            = &ApiFemmeChoice;
}

void SetManagedCallbacks(const ManagedCallbacks& callbacks) {
    std::lock_guard<std::mutex> lock(g_cbMutex);
    g_callbacks = callbacks;
}

void InvokeManagedShutdownSeh(FnManagedShutdown cb) {
    if (!cb) return;
    __try {
        cb();
    } __except (EXCEPTION_EXECUTE_HANDLER) {
    }
}

void ClearManagedCallbacks() {
    FnManagedShutdown shutdownCb = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_cbMutex);
        shutdownCb = g_callbacks.OnShutdown;
        g_callbacks = { nullptr, nullptr };
    }
    InvokeManagedShutdownSeh(shutdownCb);
}

void ResetTimeDilationSafe() {
    if (g_appliedTimeDilation.load(std::memory_order_acquire) != 1.0f && IsOnGameThread()) {
        uint64_t world = g_lastWorld.load(std::memory_order_acquire);
        CallSetTimeDilationSeh(world, 1.0f);
    }
}

} // namespace dgr_native

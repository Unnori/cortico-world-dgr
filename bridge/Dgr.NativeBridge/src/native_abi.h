#pragma once

#include <stdint.h>

#define DGR_NATIVE_ABI_VERSION 4

#define DGR_DIRTY_MAINGAME  (1 << 0)
#define DGR_DIRTY_ACTORSEL  (1 << 1)
#define DGR_DIRTY_UINAV     (1 << 2)
#define DGR_DIRTY_DIALOGUE  (1 << 3)
#define DGR_DIRTY_SEARCH    (1 << 4)
#define DGR_DIRTY_WIDGET    (1 << 5)
#define DGR_DIRTY_COINFLIP  (1 << 6)
#define DGR_DIRTY_SNIPED    (1 << 7)

#define DGR_SNIPE_IDLE   0
#define DGR_SNIPE_ARMED  1
#define DGR_SNIPE_FIRED  2

#ifdef __cplusplus
extern "C" {
#endif

typedef struct NativeRuntimeStats {
    int32_t  processEventHooked;
    int32_t  coinFlipSnipeState;
    int32_t  lastSnipedFrame;
    int32_t  snipeHitCount;
    uint64_t processEventHits;
    uint64_t dirtyWakeups;
} NativeRuntimeStats;

typedef int32_t(__stdcall* FnSafeReadMemory)(uint64_t address, void* dst, uint32_t size);
typedef int32_t(__stdcall* FnIsValidUObject)(uint64_t objPtr);
typedef void(__stdcall* FnLogLine)(int32_t level, const char* utf8Msg);

// Strictly GameThread-only UE 5.8 native action primitives (return 1 on success, <= 0 error code).
typedef int32_t(__stdcall* FnSelectAndConfirmActor)(uint64_t actorSelSubsys, uint64_t targetActor);
typedef int32_t(__stdcall* FnClickUINavComponent)(uint64_t uinavPc, uint64_t activeWidget, uint64_t targetComp);
typedef int32_t(__stdcall* FnSimulateUINavReturn)(uint64_t uinavPc);
typedef int32_t(__stdcall* FnInteractSearchSpot)(uint64_t searchSubsys, uint8_t spotId);
typedef int32_t(__stdcall* FnSendNextInputEvent)(uint64_t ascOrActor, int32_t isActor);
typedef int32_t(__stdcall* FnCompleteDialogueReveal)(uint64_t dialogueSubsys, int32_t requestId);
typedef int32_t(__stdcall* FnRequestComicSkip)(uint64_t comicSkipSubsys);
typedef int32_t(__stdcall* FnSetTimeDilation)(float rate);
typedef int32_t(__stdcall* FnProcessEventRaw)(uint64_t obj, uint64_t ufunc, void* parms);
typedef uint64_t(__stdcall* FnGetCurrentWorld)(void);

// Stage 3: 0ms ProcessEvent pointer watchlist, UE 5.8 dynamic reflection, 60fps CoinFlip QTE sniper & telemetry.
typedef int32_t(__stdcall* FnSetWatchObjects)(const uint64_t* objPtrs, const int32_t* dirtyBits, int32_t count);
typedef int32_t(__stdcall* FnFindPropertyOffset)(uint64_t uobjectOrStructPtr, int32_t isStructPtr, const char* propNameUtf8);
typedef int32_t(__stdcall* FnArmCoinFlipSnipe)(
    int32_t enabled,
    uint64_t flipbookWidgetPtr,
    int32_t counterOffset,
    int32_t minFrame,
    int32_t maxFrame,
    int32_t wrapMinFrame,
    int32_t wrapMaxFrame,
    uint64_t ascOrActorPtr,
    int32_t isActor);
typedef void(__stdcall* FnGetRuntimeStats)(NativeRuntimeStats* outStats);
typedef int32_t(__stdcall* FnToggleDiscardCard)(uint64_t handCardsWidget, uint64_t skillCardWidget);
typedef int32_t(__stdcall* FnConfirmDiscard)(uint64_t handCardsWidget);
// Show=1, inspect=2, withdraw=3. Lease is local to a single display attempt.
typedef int32_t(__stdcall* FnSubtitle)(int32_t op, uint64_t dialogue, uint64_t lease, const uint16_t* text, int32_t length);
typedef struct NativeFemmeWindow {
    uint64_t id;
    uint64_t glasses[3];
    int32_t count;
    int32_t remainingMs;
} NativeFemmeWindow;
typedef int32_t(__stdcall* FnFemmeChoice)(int32_t op, uint64_t main, int32_t timeoutMs, uint64_t id, uint64_t glass, NativeFemmeWindow* out);

typedef struct NativeApiTable {
    uint32_t abiVersion;
    uint32_t reserved;
    uint64_t moduleBase;
    uint64_t mainThreadId;
    FnSafeReadMemory         SafeReadMemory;
    FnIsValidUObject         IsValidUObject;
    FnLogLine                LogLine;
    FnSelectAndConfirmActor  SelectAndConfirmActor;
    FnClickUINavComponent    ClickUINavComponent;
    FnSimulateUINavReturn    SimulateUINavReturn;
    FnInteractSearchSpot     InteractSearchSpot;
    FnSendNextInputEvent     SendNextInputEvent;
    FnCompleteDialogueReveal CompleteDialogueReveal;
    FnRequestComicSkip       RequestComicSkip;
    FnSetTimeDilation        SetTimeDilation;
    FnProcessEventRaw        ProcessEventRaw;
    FnGetCurrentWorld        GetCurrentWorld;
    FnSetWatchObjects        SetWatchObjects;
    FnFindPropertyOffset     FindPropertyOffset;
    FnArmCoinFlipSnipe       ArmCoinFlipSnipe;
    FnGetRuntimeStats        GetRuntimeStats;
    FnToggleDiscardCard      ToggleDiscardCard;
    FnConfirmDiscard         ConfirmDiscard;
    FnSubtitle               Subtitle;
    FnFemmeChoice            FemmeChoice;
} NativeApiTable;

typedef void(__stdcall* FnManagedGameThreadTick)(float deltaTime, int32_t dirtyFlags);
typedef void(__stdcall* FnManagedShutdown)(void);

typedef struct ManagedCallbacks {
    FnManagedGameThreadTick OnGameThreadTick;
    FnManagedShutdown       OnShutdown;
} ManagedCallbacks;

typedef int32_t(__stdcall* FnManagedInitialize)(const NativeApiTable* api, ManagedCallbacks* outCallbacks);

#ifdef __cplusplus
}
#endif

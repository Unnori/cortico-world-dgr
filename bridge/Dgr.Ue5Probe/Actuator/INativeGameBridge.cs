using System;

namespace Dgr.Ue5Probe.Actuator
{
    public static class NativeDirtyFlags
    {
        public const int MainGame = 1 << 0;
        public const int ActorSel = 1 << 1;
        public const int UINav = 1 << 2;
        public const int Dialogue = 1 << 3;
        public const int Search = 1 << 4;
        public const int Widget = 1 << 5;
        public const int CoinFlip = 1 << 6;
        public const int Sniped = 1 << 7;
    }

    public readonly record struct NativeRuntimeTelemetry(
        bool ProcessEventHooked,
        int CoinFlipSnipeState,
        int LastSnipedFrame,
        int SnipeHitCount,
        ulong ProcessEventHits,
        ulong DirtyWakeups
    );

    /// <summary>
    /// Managed abstraction over the C++ NativeApiTable GameThread calls (Dgr.NativeBridge / version.dll).
    /// Allows InProcessNativeSupervisor to be unit-tested deterministically without launching the game.
    /// </summary>
    public interface INativeGameBridge
    {
        bool IsValidUObject(ulong objPtr);
        void Log(int level, string message);

        /// <summary>Sets InputMode=1, selects targetActor, and invokes UBCS_ActorSelectionSubsystem::HandleConfirmInput.</summary>
        bool SelectAndConfirmActor(ulong actorSelSubsys, ulong targetActor);

        /// <summary>Navigates UINav focus to targetComp and invokes UUINavPCComponent::SimulateSelect (background-safe).</summary>
        bool ClickUINavComponent(ulong uinavPc, ulong activeWidget, ulong targetComp);

        /// <summary>Invokes UUINavPCComponent::SimulateReturn (safely cancels modals/menus without sending Escape).</summary>
        bool SimulateUINavReturn(ulong uinavPc);

        /// <summary>Finds ABCS_InteractObject by SpotID, checks CanAcceptInteractInput, and invokes virtual Interacted() (+0x748).</summary>
        bool InteractSearchSpot(ulong searchSubsys, byte spotId);

        /// <summary>Sends TAG_Bacchus_Input_Next (0x8AFB650) via UAbilitySystemComponent::HandleGameplayEvent (+0x738).</summary>
        bool SendNextInputEvent(ulong ascOrActor, bool isActor);

        /// <summary>Invokes UBCS_DialogueSubsystem::RequestCompleteDialogueTextReveal.</summary>
        bool CompleteDialogueReveal(ulong dialogueSubsys, int requestId);

        /// <summary>Invokes UBCS_ChobiComicSkipSubsystem::RequestSkip.</summary>
        bool RequestComicSkip(ulong comicSkipSubsys);

        /// <summary>Sets UE5 global time dilation (1.0f..10.0f) via live UWorld -> AWorldSettings::SetTimeDilation.</summary>
        bool SetTimeDilation(float rate);

        /// <summary>Stage 3: Updates the lock-free O(1) UObject::ProcessEvent pointer watchlist for 0ms edge wakeup.</summary>
        int SetWatchObjects(ReadOnlySpan<ulong> objPtrs, ReadOnlySpan<int> dirtyBits);

        /// <summary>Stage 3: Dynamically resolves a UE 5.8 FProperty offset by name via UStruct::ChildProperties.</summary>
        int FindPropertyOffset(ulong uobjectOrStructPtr, bool isStructPtr, string propertyName);

        /// <summary>Stage 3: Arms the 60fps GameThread CoinFlip / Heaven-or-Hell QTE frame sniper.</summary>
        bool ArmCoinFlipSnipe(
            ulong flipbookWidgetPtr,
            int counterOffset,
            int minFrame,
            int maxFrame,
            int wrapMinFrame,
            int wrapMaxFrame,
            ulong ascOrActorPtr,
            bool isActor);

        /// <summary>Stage 3: Disarms any armed CoinFlip QTE frame sniper immediately.</summary>
        void DisarmCoinFlipSnipe();

        /// <summary>Stage 3: Reads native ProcessEvent &amp; CoinFlip sniper runtime counters.</summary>
        NativeRuntimeTelemetry GetRuntimeStats();

        /// <summary>
        /// Directly invokes UBCS_HandCardsWidget::HandleDiscardCardSelected (0x144E6B000) on GameThread,
        /// toggling skillCardWidget->SkillData in DiscardSelector and refreshing discard visuals without UINav focus fighting.
        /// </summary>
        bool ToggleDiscardCard(ulong handCardsWidget, ulong skillCardWidget);

        /// <summary>
        /// Directly invokes UBCS_HandCardsWidget::ConfirmDiscard (0x144E693A0) on GameThread,
        /// bypassing the 5-tick InitDiscardTimer focus yank and WB_ChoiseHandItem_Right animation gate.
        /// </summary>
        bool ConfirmDiscard(ulong handCardsWidget);
    }
}

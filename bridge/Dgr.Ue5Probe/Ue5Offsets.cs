using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dgr.Ue5Probe
{
    /// <summary>
    /// Verified UE 5.8 (CL-58902052) Shipping profiles and C++ struct byte offsets
    /// extracted from PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe via Ghidra 12.1.4 decompilation
    /// (618 /Script/Bacchus C++ functions; see docs/DGR_INTERNALS.md).
    /// Supports JSON override via --offsets for future game patches without recompiling.
    /// </summary>
    public sealed record Ue5Offsets
    {
        public string ProfileVersion { get; init; } = "1.0.0-UE5.8-CL58902052-ghidra";
        public string GameVersion { get; init; } = "1.0.0-UE5.8";

        // Global UE 5.8 tables (relative to Shipping.exe base address)
        public ulong GNamePoolRva { get; init; } = 0x8848980;
        public int GNamePoolBlocksOffset { get; init; } = 0x10;
        public ulong GUObjectArrayObjectsRva { get; init; } = 0x8916980;
        public ulong GUObjectArrayNumElementsRva { get; init; } = 0x8916988;
        public int FUObjectItemSize { get; init; } = 0x18;
        public int FUObjectItemObjectOffset { get; init; } = 0x08; // UE 5.8: +0x00 is Flags, +0x08 is UObject*
        public int GUObjectChunkSize { get; init; } = 0x10000;

        // UObjectBase & UE 5.8 dynamic reflection (verified via ProcessEvent 0x1414CE428 & FField::FField 0x1413FCD90)
        public int UObjectFlagsOffset { get; init; } = 0x08;
        public int UObjectInternalIndexOffset { get; init; } = 0x0C;
        public int UObjectClassOffset { get; init; } = 0x10;
        public int UObjectNameOffset { get; init; } = 0x18;
        public int UObjectOuterOffset { get; init; } = 0x20;
        public int UStructSuperStructOffset { get; init; } = 0x40;
        public int UStructChildPropertiesOffset { get; init; } = 0x50;
        public int FFieldNextOffset { get; init; } = 0x18;
        public int FFieldNamePrivateOffset { get; init; } = 0x20;
        public int FPropertyOffsetInternalOffset { get; init; } = 0x44;

        // UBCS_MainGameSubsystem (verified via Ghidra C pseudocode)
        public int DirectorActorOffset { get; init; } = 0xA8; // ABCS_MainGameDirector* (verified 0x144E88180 / 0x144E90830)
        public int DirectorPlayerOffset { get; init; } = 0xB0;
        public int DirectorBartenderOffset { get; init; } = 0xB8;
        public int DirectorCurrentPhaseOffset { get; init; } = 0xC0;
        public int DirectorDrinkDeckOffset { get; init; } = 0xC8;

        // ABCS_MainGameDirector & UAbilitySystemComponent & UBCS_HandCardsWidget (verified 0x144DE4B00 / 0x144E88180 / 0x1448E3EF0)
        public int DirectorAscOffset { get; init; } = 0x330; // UAbilitySystemComponent* on ABCS_MainGameDirector
        public int DirectorHandCardsWidgetOffset { get; init; } = 0x340; // UBCS_HandCardsWidget* (WB_MainGame_BeforeStart_V2_C)
        public int DirectorHandCardsOwnerWeakOffset { get; init; } = 0x348; // TWeakObjectPtr owner (zeroed on HideHandCards)
        public int AscActivatableAbilitiesItemsOffset { get; init; } = 0x520; // TArray<FGameplayAbilitySpec>
        public int AbilitySpecStride { get; init; } = 0x108;
        public int AbilitySpecHandleOffset { get; init; } = 0x0C; // FGameplayAbilitySpecHandle (uint32 tie-breaker)
        public int AbilitySpecAbilityOffset { get; init; } = 0x10; // UGameplayAbility* CDO
        public int AbilitySpecActiveCountOffset { get; init; } = 0x28; // uint8 ActiveCount (>0 == active)
        public int AbilitySpecNonReplicatedInstancesOffset { get; init; } = 0x88; // TArray<UGameplayAbility*>
        public int AbilitySpecReplicatedInstancesOffset { get; init; } = 0x98; // TArray<UGameplayAbility*>
        public int MainGameStateAbilityPhaseOffset { get; init; } = 0x49D; // uint8: 1=SelectTrickCard, 2=SelectGlassPlayer
        public int HandCardsDiscardModeOffset { get; init; } = 0x568; // bool bDiscardMode (verified 0x144E87B60 / 0x144E693A0)
        public int HandCardsDiscardSelectorOffset { get; init; } = 0x570; // UBCS_DiscardSelector* (verified 0x144E693A0 / 0x144E699E0 / 0x144E6B000)
        public int DiscardSelectorCandidatesOffset { get; init; } = 0x38; // TArray<UBCS_SkillItemDataAsset*> (verified 0x144E717F0 / 0x144E71940)
        public int DiscardSelectorSelectedItemsOffset { get; init; } = 0x48; // TArray<UBCS_SkillItemDataAsset*> (verified 0x144E71720 / 0x144E71900)
        public int DiscardSelectorRequiredCountOffset { get; init; } = 0x58; // int32 RequiredCount (verified 0x144E716E0 / 0x144E71700 / 0x144E717F0)

        // UPanelWidget / UPanelSlot / UWidgetSwitcher (verified via UWidgetSwitcher::GetActiveWidget 0x143DCB040 & UPanelWidget::GetChildAt 0x143D83DD0)
        public int PanelWidgetSlotsOffset { get; init; } = 0x178; // TArray<UPanelSlot*>
        public int PanelSlotContentOffset { get; init; } = 0x30; // UWidget*
        public int WidgetSwitcherActiveIndexOffset { get; init; } = 0x190; // int32 ActiveWidgetIndex
        public int WidgetSwitcherSlatePtrOffset { get; init; } = 0x198; // SWidgetSwitcher* MyWidgetSwitcher
        public int SlateWidgetSwitcherIndexOffset { get; init; } = 0x1D8; // int32 SWidgetSwitcher::WidgetIndex
        public int DirectorDrinkBlessingMapOffset { get; init; } = 0x178; // TMap<int32, int32> stride 0x10
        public int DirectorGlassPlacementHandlerOffset { get; init; } = 0x1E8;
        public int DirectorCurrentFamSkillOffset { get; init; } = 0x2B0;
        public int DirectorCurrentFamSkillsOffset { get; init; } = 0x2B8;
        public int DirectorIsReverseGlassSelectOffset { get; init; } = 0x2C9; // bool: TakeSelectedGlass swaps selected glasses
        public int DirectorMainGameRuleOffset { get; init; } = 0x2D0; // UBCS_MainGameRuleDataAsset*
        public int DirectorUsedTrickIdsOffset { get; init; } = 0x2E0; // TArray<int32>, WasTrickUsedThisRound (both profiles)
        public int DirectorCurrentTurnOffset { get; init; } = 0x37C;
        public int DirectorCoolOffOverrideOffset { get; init; } = 0x390; // int32
        public int DirectorWonCoinFlipOffset { get; init; } = 0x394;
        public int DirectorCoinGainedMultiplierOffset { get; init; } = 0x398; // float
        public int DirectorCoinUsedMultiplierOffset { get; init; } = 0x39C; // float (Double=2.0, Triple=3.0)
        public int DirectorIsEventSceneOffset { get; init; } = 0x458;
        public int DirectorRestrictionRequireAtLeastFemmeOffset { get; init; } = 0x478; // bool
        public int DirectorRestrictionReqAlcoholMultOffset { get; init; } = 0x47C; // float
        public int DirectorRestrictionLockFirstTrickOffset { get; init; } = 0x480; // bool (Limit)
        public int DirectorRestrictionTrickCoinCostOffset { get; init; } = 0x484; // int32 (TrickTax base)
        public int DirectorRestrictionReqAlcoholAddOffset { get; init; } = 0x488; // int32 (BrainFog +20)
        public int DirectorFirstUsedTrickSkillItemIdOffset { get; init; } = 0x48C; // int32 (-1 if none)
        public int DirectorReservedTrickTaxCoinsOffset { get; init; } = 0x568; // int32 (subtracted from CurrentCoins in CanUseTrick)
        public int DirectorFamRuleGaugeOffset { get; init; } = 0x630;
        public int DirectorFamRuleGaugeOverflowOffset { get; init; } = 0x634;
        public int DirectorAlcoholMaxPenaltyOffset { get; init; } = 0x644;
        public int DirectorPlayerOverkilledOffset { get; init; } = 0x66B; // bool (UBCS_ChobiCondition_TripDeath 0x144D90670)
        public int DirectorLastRerollTurnOffset { get; init; } = 0x66C; // int32 (BCS_GetRerollCost 0x144DEDCA0)
        public int DirectorTurnStartRerollCountOffset { get; init; } = 0x670; // int32
        public int DirectorLastFamRuleChangeTurnOffset { get; init; } = 0x674; // int32 (BCS_GetFamRuleChangeCost 0x144DEE470)
        public int DirectorFamRuleChangeCountOffset { get; init; } = 0x678; // int32
        public int DirectorLastSuggestedFamSkillOffset { get; init; } = 0x680; // UBCS_FamSkillItemDataAsset*
        public int DirectorLastSuggestedFamSkillPartnerOffset { get; init; } = 0x688; // UBCS_FamSkillItemDataAsset*
        public int DirectorHasSuggestedFamSkillComboOffset { get; init; } = 0x690; // bool
        public int DirectorSuggestedFamSkillComboCostOffset { get; init; } = 0x694; // int32 (-1 = use table/default)
        public int DirectorPendingNextFamSkillOffset { get; init; } = 0x698; // UBCS_FamSkillItemDataAsset*
        public int DirectorPendingNextFamSkillPartnerOffset { get; init; } = 0x6A0; // UBCS_FamSkillItemDataAsset*
        public int DirectorHasPendingRerolledFamSkillOffset { get; init; } = 0x6B0; // bool
        public int DirectorPendingRerolledTurnOffset { get; init; } = 0x6B4; // int32

        // ABCS_Drinker & UBCS_DrinkerStatusComponent
        public int DrinkerStatusComponentOffset { get; init; } = 0x340;
        public int StatusBustedOffset { get; init; } = 0x120;
        public int StatusAlcoholCurrentOffset { get; init; } = 0x124;
        public int StatusAlcoholPreviousOffset { get; init; } = 0x128;
        public int StatusAlcoholMaxOffset { get; init; } = 0x12C;
        public int StatusDrinkHistoryMapOffset { get; init; } = 0x138; // TMap<int32 /* Turn */, TArray<UBCS_DrinkDataAsset*>> stride 0x20 (BCS_GetLastDrink 0x144DA8040)
        public int StatusTotalAlcoholConsumedOffset { get; init; } = 0x19C;
        public int StatusDrinkResultEffectsOffset { get; init; } = 0x1A8; // TArray<UBCS_DrinkResultEffect*> (BCS_Drink_sub_144da7670 L26081: GiveDeltaAlcohol=PukeyKiss, MultiplyAlco=DoubleFist halve)

        // AActor & USceneComponent (UE 5.8 Win64 LWC double FVector — verified live: X = -26 / 0 / +26)
        public int ActorRootComponentOffset { get; init; } = 0x1B8;
        public int SceneComponentRelativeLocationOffset { get; init; } = 0x110;

        // ABCS_GlassPlacementHandler & ABCS_Glass
        public int GlassHandlerBoardArrayOffset { get; init; } = 0x310;
        public int GlassDrinkDataOffset { get; init; } = 0x2E0;
        public int GlassEffectToDrinkOffset { get; init; } = 0x2E8; // float per-glass multiplier (Demon's Blessing 2x..5x)
        public int GlassOpenedToPlayerOffset { get; init; } = 0x2ED; // ONLY valid post-shuffle reveal flag!
        public int GlassKnownToPlayerOffset { get; init; } = 0x2EE; // NEVER READ (CoverGlass/Shuffle never clears it)
        public int GlassKnownToBartenderOffset { get; init; } = 0x2EF;
        public int GlassSelectedByOffset { get; init; } = 0x2F0;
        public int GlassPlacedByOffset { get; init; } = 0x2F8;

        // UBCS_DrinkDataAsset
        public int DrinkDataIdOffset { get; init; } = 0x34;
        public int DrinkDataIsSpecialOffset { get; init; } = 0x48; // bool (BCS_CalcDrinkDeckBonus 0x144DE9E50)
        public int DrinkDataAlcoholOffset { get; init; } = 0x4C;
        public int DrinkDataFinalAlcoholOffset { get; init; } = 0x50;
        public int DrinkDataIgnorePerGlassEffectsOffset { get; init; } = 0x54; // bool (Water = true)
        public int DrinkDataResultAlcoholOffset { get; init; } = 0x58;
        public int DrinkDataTpOffset { get; init; } = 0x5C;
        public int DrinkDataAppliedBlessingCountOffset { get; init; } = 0xAC;
        public int DrinkDataDefaultAlcoholOffset { get; init; } = 0xB0; // unscaled base ABV

        // UBCS_PlayerProgressSubsystem
        public int ProgressGameLevelOffset { get; init; } = 0x19C;
        public int ProgressChallengeOverrideRoundOffset { get; init; } = 0x1DC; // BCS_GetFamTableGameLevel 0x144E07C50
        public int ProgressChallengeUseLevel4Offset { get; init; } = 0x1E0;
        public int ProgressBaseHandLimitOffset { get; init; } = 0x234;
        public int ProgressCoinsOffset { get; init; } = 0x238;
        public int ProgressAlcoholMaxOffset { get; init; } = 0x23C;
        public int ProgressPersistentAlcoholMaxBonusOffset { get; init; } = 0x240;
        public int ProgressLpOffset { get; init; } = 0x244;
        public int ProgressPlayerLevelOffset { get; init; } = 0x24C;
        public int ProgressIsHardModeOffset { get; init; } = 0x254; // bool (BCS_GetRerollCost_sub 0x144E079B0)
        public int ProgressRoundOffset { get; init; } = 0x26C;
        public int ProgressCurrentLevelWinCountOffset { get; init; } = 0x274; // int32 (+1 = 1-based round index within GameLevel)
        public int ProgressMainGameRuleOffset { get; init; } = 0x2D0; // UBCS_MainGameRuleDataAsset*
        public int ProgressCurrentSkillItemsOffset { get; init; } = 0x300;
        public int ProgressSkillItemRanksOffset { get; init; } = 0x338; // TMap<int32, int32> (0..3 -> Lv.1..Lv.MAX), stride 0x10
        public int ProgressSaveDataOffset { get; init; } = 0x3D8; // UBCS_SaveGame* (active run save)
        public int ProgressNormalSaveDataOffset { get; init; } = 0x3E0; // UBCS_SaveGame* (cross-run endings/paintings/tips)
        public int ProgressIsChallengeSaveFlagOffset { get; init; } = 0x3F0; // bool (verified 0x144E09300)

        // UBCS_SaveGame (verified via PropArray 0x1478D9B10 & Pass-4/Pass-5 decompile 0x144E08C30..0x144E0C5E0)
        public int SaveAchievedEndingIdsOffset { get; init; } = 0x158; // TArray<int32>
        public int SaveAcquiredTipIdsOffset { get; init; } = 0x180; // TArray<FName>
        public int SaveSeenPaintingIdsOffset { get; init; } = 0x1A0; // TArray<FName>
        public int SaveFamInRoomOffset { get; init; } = 0x1B1; // bool
        public int SaveOneNightCountOffset { get; init; } = 0x1B4; // int32
        public int SaveBarDrinkBonusPendingOffset { get; init; } = 0x1E0; // bool (SetBarDrinkBonusPending 0x144E0C5E0)

        // UBCS_MainGameRuleDataAsset & UBCS_GameLevelDataAsset (verified via 0x144DE3BE0 / 0x144DED8B0 / 0x144DED9B0 / 0x144DEF720 / 0x144E06600)
        public int MainGameRuleHardModifiersOffset { get; init; } = 0x40; // FBCS_DifficultyModifiers (+0x14 DrinkRerollMult, +0x18 FamRuleChangeMult)
        public int MainGameRuleDiscardCoinRewardOffset { get; init; } = 0xC8; // int32 coins rewarded per discarded overflow card (verified 0x144E06600)
        public int MainGameRuleOverkillMarginOffset { get; init; } = 0xCC; // int32 OverkillAlcoholMargin (default 10, clamped >=1; verified BCS_IsFamOverkill 0x144DEF720)
        public int MainGameRuleAlcoholMaxCeilingOffset { get; init; } = 0xD8; // BCS_GetAlcoholMax (0x144E07000)
        public int MainGameRuleGameLevelDatasOffset { get; init; } = 0xF8; // TArray<TSoftObjectPtr<UBCS_GameLevelDataAsset>>, stride 0x28
        public int GameLevelRoundsOffset { get; init; } = 0x30; // stride 0x10: +0x04 FamTableGameLevel, +0x0C RerollCostBaseOverride
        public int GameLevelRerollCostBaseOffset { get; init; } = 0x50; // int32
        public int GameLevelFamSkillItemsOffset { get; init; } = 0x138; // TArray<FBCS_WeightedFamSkillItem>, stride 0x38 (+0x30 ChangeCost)
        public int GameLevelFamSkillCombosOffset { get; init; } = 0x150; // TArray<FBCS_WeightedFamSkillCombo>, stride 0x68 (+0x60 ChangeCost)

        // UBCS_SkillItemDataAsset (verified via BCS_CanUseTrick 0x144DEA6F0 & BCS_GetRankRequiredAlcoholTable 0x144DCCF20)
        public int SkillItemIdOffset { get; init; } = 0x34;
        public int SkillItemRequiredAlcoholOffset { get; init; } = 0x84;
        public int SkillItemRequiredAlcoholIsPctOffset { get; init; } = 0x88;
        public int SkillItemRankReqAlcoholArrayOffset { get; init; } = 0x90; // TArray<int32>
        public int SkillItemRankReqAlcoholModeOffset { get; init; } = 0xA0; // uint8: 0=Fixed, 1=OffsetFromAlcoholMax
        public int SkillItemCanSelectOffset { get; init; } = 0xA1; // bool (false for Demon's Liver / Bad Buzz)
        public int SkillItemRequiresUnopenedGlassOffset { get; init; } = 0xA2; // bool (true for Check)
        public int SkillItemAutoRemoveOffset { get; init; } = 0xA3; // bool (true for Demon's Liver / Bad Buzz)
        public int SkillItemAutoRemoveRemainTurnOffset { get; init; } = 0xA4; // int32
        public int SkillItemIsSealedOffset { get; init; } = 0x130; // bool (Prohibition)
        public int SkillItemIsFaceDownOffset { get; init; } = 0x131; // bool (Blind Shuffle)

        // UBCS_SoulSubsystem (verified via 0x144DCBCE0, 0x144E04D00, 0x144E26260, 0x144E2AC80)
        public int SoulAcquiredCountsMapOffset { get; init; } = 0x78; // TMap<FName, int32>, stride 0x14
        public int SoulOwnedKeyItemsOffset { get; init; } = 0xC8; // TArray<FName>
        public int SoulPendingNextRoundIdsOffset { get; init; } = 0x108; // TArray<FName>
        public int SoulSearchAssignmentsMapOffset { get; init; } = 0x140; // TMap<uint8 SpotID, FName SoulID>, stride 0x14
        public int SoulPersistentAlcoholMaxBonusOffset { get; init; } = 0x248;
        public int SoulPersistentFreeChangeBonusOffset { get; init; } = 0x24C;
        public int SoulPersistentHandLimitBonusOffset { get; init; } = 0x250;
        public int SoulPersistentReqAlcoholOffset { get; init; } = 0x254;
        public int SoulRoundAlcoholMaxBonusOffset { get; init; } = 0x2B0;
        public int SoulRoundFreeChangeBonusOffset { get; init; } = 0x2B4;
        public int SoulRoundReqAlcoholOffset { get; init; } = 0x2BC; // e.g. Blessed Soul = -3
        public int SoulRoundCoinGainedMultOffset { get; init; } = 0x2C0;
        public int SoulCacheMapOffset { get; init; } = 0x320; // TMap<FName, UBCS_SoulDataAsset*>, stride 0x18

        // UBCS_SoulDataAsset (verified via PropArray 0x1478F8AB0 & BCS_GetEffectiveRequiredCoin 0x144E2A860)
        public int SoulDataIdOffset { get; init; } = 0x34; // FName
        public int SoulDataCategoryOffset { get; init; } = 0x3C; // uint8: 0=Common, 1=Unique, 2=Special
        public int SoulDataRequiredCoinOffset { get; init; } = 0xF0; // int32

        // UBCS_SearchModeSubsystem & ABCS_InteractObject (verified via PropArray 0x1478F2570 & 0x144E172E0/0x144E17580)
        public int SearchPlayerOffset { get; init; } = 0x60; // ABCS_SearchModeCharacter*
        public int SearchIsWonOffset { get; init; } = 0x70; // bool
        public int SearchMaxCountOffset { get; init; } = 0x74; // int32
        public int SearchRemainingCountOffset { get; init; } = 0x78; // int32
        public int SearchInteractObjectsOffset { get; init; } = 0xB0; // TArray<ABCS_InteractObject*>
        public int SearchCurrentInteractingObjectOffset { get; init; } = 0xC0; // ABCS_InteractObject* (zero-spoiler active popup!)
        public int SearchIsEventSceneOffset { get; init; } = 0xC8; // bool
        public int SearchSoulBindingsOffset { get; init; } = 0xD0; // TArray<{WeakObj:8B, FName SoulID:8B, byte Flag:1B}>, stride 0x14
        public int SearchRabbitFoundOffset { get; init; } = 0x1FC; // bool (IsRabbitFoundInSearch 0x144D22960)
        public int SearchActiveRabbitsOffset { get; init; } = 0x200; // TArray<{uint8 SpotID@+0, FName MemoID@+4, uint8 bFound@+0x1C}>, stride 0x20
        public int SearchFamRetreatOnWinOffset { get; init; } = 0x211; // bool (FamRetreatOnWin 0x144D8F130)
        public int SearchBarDrinkUsedOffset { get; init; } = 0x212; // bool (UseBarDrink 0x144D727E0)
        public int SearchFamRoomDocumentsReadOffset { get; init; } = 0x228; // bool (SetFamRoomDocumentsRead 0x144D71880)
        public int InteractObjectSpotIdOffset { get; init; } = 0x2A8; // uint8 EBCS_SearchModeInteractPointID
        public int InteractObjectIsInteractedOffset { get; init; } = 0x2EA; // bool bIsInteracted (verified 0x144DC6769)
        public int InteractObjectRewardEffectsOffset { get; init; } = 0x378; // TArray<UBCS_RewardEffect*>
        public int RewardAcquireSoulIdOffset { get; init; } = 0x60; // FName SoulID on UBCS_RewardEffect_AcquireSoul

        // Phase 2 M2 / In-Process: UBCS_ActorSelectionSubsystem (FClassParams 0x14783C010) & ABCS_SkillItem
        public int ActorSelRegisteredActorsOffset { get; init; } = 0x68;
        public int ActorSelRegisteredActorsStride { get; init; } = 0x38; // verified via 0x144E22756 (imul r12, rax, 0x38)
        public int SkillItemActorDataAssetOffset { get; init; } = 0x2B0; // ABCS_SkillItem::SkillItemData (PropArray 0x1478DAB60)
        public int ActorSelSelectedActorOffset { get; init; } = 0xB8; // GetSelectedActor 0x144CCD640
        public int ActorSelHoveredActorOffset { get; init; } = 0xC0;
        public int ActorSelDefaultActorOffset { get; init; } = 0xC8;
        public int ActorSelInputModeOffset { get; init; } = 0xD0; // GetCurrentInputMode 0x144CCD0B0
        public int ActorSelEnabledOffset { get; init; } = 0xFA; // IsSelectionEnabled 0x144CCE780

        // Phase 2 M2: UUINavPCComponent (FClassParams 0x14781C540)
        public int UINavActiveWidgetOffset { get; init; } = 0xC0;
        public int UINavActiveSubWidgetOffset { get; init; } = 0xC8;
        public int UINavAllowDirectionalOffset { get; init; } = 0xDA; // AllowsDirectionalInput 0x144C8C280
        public int UINavAllowSelectOffset { get; init; } = 0xDB; // AllowsSelectInput 0x144C8C2E0
        public int UINavAllowReturnOffset { get; init; } = 0xDC; // AllowsReturnInput 0x144C8C2A0
        public int UINavAllowSectionOffset { get; init; } = 0xDD;
        public int UINavWaitingCooldownOffset { get; init; } = 0xE3; // IsWaitingForInputCooldown 0x144C90190
        public int UINavPcOffset { get; init; } = 0xE8;
        public int UINavCurrentInputContextOffset { get; init; } = 0x1C8;
        public int UINavCurrentInputTypeOffset { get; init; } = 0x378;

        // Phase 2 M2: UUINavWidget (0x147820D70) & UUINavComponent (0x1478275C0)
        public int UINavWidgetFirstCompOffset { get; init; } = 0x350;
        public int UINavWidgetCurrentCompOffset { get; init; } = 0x358; // Active highlighted button
        public int UINavWidgetHoveredCompOffset { get; init; } = 0x360;
        public int UINavWidgetSelectedCompOffset { get; init; } = 0x368;
        public int UINavCompTextOffset { get; init; } = 0x418; // FText ComponentText

        // Phase 2 M2: UBCS_ChoiceListWidget (0x1478A06F0) & UBCS_HandChoiceWidget (0x1478ECC20)
        public int ChoiceListAllowCancelOffset { get; init; } = 0x588;
        public int ChoiceListButtonsOffset { get; init; } = 0x5F0; // TArray<UUINavComponent*> (GetChoiceCount +0x5F8)
        public int HandChoiceReturnPressesLeftOffset { get; init; } = 0x560;
        public int HandChoiceNavLeftOffset { get; init; } = 0x568; // UUINavComponent*
        public int HandChoiceNavRightOffset { get; init; } = 0x570; // UUINavComponent*
        public int HandChoiceHandCheckButtonOffset { get; init; } = 0x5B8;
        public int HandChoiceBottleNavButtonsOffset { get; init; } = 0x610; // TArray<UUINavComponent*>

        // Phase 2 M2: UBCS_DialogueSubsystem (0x1478A0AD0)
        public int DialogueWaitingForNextSetOffset { get; init; } = 0xC8; // TSparseArray/TSet<TWeakObjectPtr> (IsWaitingForNext 0x144DE0420)
        public int DialogueCurrentTextOffset { get; init; } = 0x138; // FText
        public int DialogueVisibleOffset { get; init; } = 0x199; // bool (IsDialogueVisible 0x144CF7C10)
        public int DialogueRequestIdOffset { get; init; } = 0x19C; // int32

        // Phase 2 M2: Safety Guardrail Modal Widgets
        public int ConfirmDialogYesButtonOffset { get; init; } = 0x578; // UBCS_SettingConfirmDialog (0x1478DA9F0)
        public int ConfirmDialogNoButtonOffset { get; init; } = 0x580;
        public int ConfirmDialogMessageTextOffset { get; init; } = 0x588;
        public int ConfirmDialogModalWhileOpenOffset { get; init; } = 0x591; // bool
        public int GameMenuSettingButtonOffset { get; init; } = 0x618; // UBCS_GameMenuWidget (0x1478F90A0)
        public int GameMenuBackButtonOffset { get; init; } = 0x630;

        // Phase 2 M3 Pre-verified 3D offsets (v1.0.0)
        public int SceneComponentRelativeLocationV58Offset { get; init; } = 0x148; // USceneComponent::RelativeLocation
        public int ControllerControlRotationOffset { get; init; } = 0x320; // AController::ControlRotation (FRotator)

        public static readonly Ue5Offsets Default = new();

        private static readonly Ue5Offsets Patch101 = new()
        {
            ProfileVersion = "1.0.1.3088-UE5.8-CL58902052",
            GameVersion = "1.0.1.3088-UE5.8",
            GNamePoolRva = 0x884FB00,
            GUObjectArrayObjectsRva = 0x891DB00,
            GUObjectArrayNumElementsRva = 0x891DB08
        };

        // Same Win64 PE identity as the native bootstrap. The engine CL alone is shared by both builds.
        private static Ue5Offsets? Detect(IMemoryAccessor accessor)
        {
            var header = new byte[4096];
            if (!accessor.TryReadBytes(accessor.ModuleBase, header, header.Length) ||
                !header.AsSpan(0, 2).SequenceEqual("MZ"u8)) return null;
            int pe = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0x3C));
            const int ntHeaders64Size = 264;
            if (pe < 64 || pe > header.Length - ntHeaders64Size ||
                !header.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8) ||
                BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(pe + 4)) != 0x8664 ||
                BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(pe + 24)) != 0x20B) return null;

            uint stamp = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(pe + 8));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(pe + 24 + 56));
            uint checksum = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(pe + 24 + 64));
            return (stamp, size, checksum) switch
            {
                (0x231E6451, 0x93D9000, 0x905DD86) => Default,
                (0xE5534AB5, 0x93E0000, 0x90612E3) => Patch101,
                _ => null
            };
        }

        public static Ue5Offsets LoadOrDefault(string? path) => WithOverrides(Default, path);

        internal static Ue5Offsets? Resolve(IMemoryAccessor accessor, string? path)
        {
            var detected = Detect(accessor);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return detected;
            // Only a complete external --offsets profile can supply globals for an unknown build.
            var merged = WithOverrides(detected ?? new Ue5Offsets
            {
                ProfileVersion = "custom",
                GameVersion = "unknown",
                GNamePoolRva = 0,
                GUObjectArrayObjectsRva = 0,
                GUObjectArrayNumElementsRva = 0
            }, path);
            if (merged.GNamePoolRva == 0 || merged.GUObjectArrayObjectsRva == 0 ||
                merged.GUObjectArrayNumElementsRva == 0) return null;
            return detected == null ? merged : merged with { GameVersion = detected.GameVersion };
        }

        private static Ue5Offsets WithOverrides(Ue5Offsets profile, string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return profile;
            var overrides = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (overrides == null) return profile;
            var merged = JsonSerializer.SerializeToNode(profile)!.AsObject();
            foreach (var (key, value) in overrides) merged[key] = value?.DeepClone();
            return merged.Deserialize<Ue5Offsets>(new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? profile;
        }
    }
}

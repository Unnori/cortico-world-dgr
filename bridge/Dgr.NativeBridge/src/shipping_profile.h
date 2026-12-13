#pragma once

#include <cstdint>

namespace dgr_native {

// The two Shipping builds share the same engine CL, but their code and global
// tables moved independently. Keep each symbol's two verified RVAs together.
struct ShippingProfile {
    enum class Build { Release100, Patch101 };
    Build build;
    const char* version;
    uint32_t timeDateStamp;
    uint32_t imageSize;
    uint32_t checksum;

    constexpr uint32_t Rva(uint32_t release100, uint32_t patch101) const {
        return build == Build::Release100 ? release100 : patch101;
    }

    uint32_t GNamePool                          = Rva(0x8848980, 0x884FB00);
    uint32_t GUObjectArrayObjects               = Rva(0x8916980, 0x891DB00);
    uint32_t GUObjectArrayNumElements           = Rva(0x8916988, 0x891DB08);
    uint32_t GEngine                            = Rva(0x899C1C8, 0x89A3348);
    uint32_t GameViewportClientTick             = Rva(0x289F6B0, 0x28A0750);
    uint32_t ProcessEvent                       = Rva(0x14CE1E0, 0x14CF1C0);
    uint32_t WorldGetWorldSettings              = Rva(0x2FAD120, 0x2FAE1C0);
    uint32_t WorldSettingsHandleValid           = Rva(0x1470720, 0x1471700);
    uint32_t WorldSettingsSetTimeDil            = Rva(0x25648E0, 0x2565920);
    uint32_t WorldSettingsHandleRelease         = Rva(0x25778D0, 0x2578910);
    uint32_t ProcessMulticastDelegate           = Rva(0x2301F30, 0x2302F10);
    uint32_t ActorSelFindRegistered             = Rva(0x4E1E7F0, 0x4E219E0);
    uint32_t ActorSelIsActorBlocked             = Rva(0x4E23FD0, 0x4E271C0);
    uint32_t ActorSelIsBlockedByLock1           = Rva(0x4DE2600, 0x4DE5680);
    uint32_t ActorSelIsBlockedByLock2           = Rva(0x4DE2640, 0x4DE56C0);
    uint32_t LeftMouseButtonKey                 = Rva(0x89179F0, 0x891EB70);
    uint32_t UINavWidgetOnStartSelect           = Rva(0x4C8B310, 0x4C8C5C0);
    uint32_t UINavWidgetOnStopSelect            = Rva(0x4C8B390, 0x4C8C640);
    uint32_t UINavWidgetSetHoveredComp          = Rva(0x4CBB910, 0x4CBCBC0);
    uint32_t UINavCompOnNavigatedTo             = Rva(0x4C8AFB0, 0x4C8C260);
    uint32_t UINavCompBroadcastDelegate         = Rva(0x4C97040, 0x4C982F0);
    uint32_t UINavPcIsWidgetActive              = Rva(0x4CAED10, 0x4CAFFC0);
    uint32_t UINavPcSimulateReturn              = Rva(0x4CB21D0, 0x4CB3480);
    uint32_t SearchFindInteractObject           = Rva(0x4E168D0, 0x4E19AC0);
    uint32_t InteractCanAcceptInput             = Rva(0x4DC6030, 0x4DC90B0);
    uint32_t TagBacchusInputNext                = Rva(0x8AFB650, 0x8B02800);
    uint32_t GetAscFromActor                    = Rva(0x48DA110, 0x48DB3C0);
    uint32_t GameplayEventDataDtor              = Rva(0x4863050, 0x4864300);
    uint32_t GameplayEffectContextHandleVtbl    = Rva(0x76A0F70, 0x76A61B0);
    uint32_t DialogueCompleteReveal             = Rva(0x4DE0970, 0x4DE39F0);
    uint32_t TextIsEmpty                        = Rva(0x1205C50, 0x1205D30);
    // Only the patch's property methods have independently verified RVAs.
    uint32_t TextPropertyInit                   = Rva(0, 0x13D87B0);
    uint32_t TextPropertyDestroy                = Rva(0, 0x13D22B0);
    uint32_t ComicSkipRequestSkip               = Rva(0x4D53C80, 0x4D56510);
    uint32_t HandCardsHandleDiscardCardSelected = Rva(0x4E6B000, 0x4E6E2E0);
    uint32_t HandCardsConfirmDiscard            = Rva(0x4E693A0, 0x4E6C680);
};

inline constexpr ShippingProfile kShippingProfiles[] = {
    { ShippingProfile::Build::Release100, "1.0.0",      0x231E6451, 0x93D9000, 0x905DD86 },
    { ShippingProfile::Build::Patch101,   "1.0.1.3088", 0xE5534AB5, 0x93E0000, 0x90612E3 }
};

constexpr const ShippingProfile* FindShippingProfile(uint32_t stamp, uint32_t size, uint32_t checksum) {
    for (const auto& profile : kShippingProfiles) {
        if (profile.timeDateStamp == stamp && profile.imageSize == size && profile.checksum == checksum)
            return &profile;
    }
    return nullptr;
}

} // namespace dgr_native

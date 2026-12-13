// Included inside ue5_bridge.cpp's anonymous namespace. Only the viewport tick owns these references.
template<typename T> T At(uint64_t p, uint32_t offset = 0) {
    return *reinterpret_cast<const T*>(p + offset);
}

bool Named(uint64_t obj, const char* name) {
    return IsLikelyUserPtr(obj) && FNameEqualsAsciiIgnoreCaseSeh(
        At<uint32_t>(obj, kOffUObjectNamePrivate), name, std::strlen(name));
}

uint64_t ResolveWeak(uint64_t ref) {
    const auto index = At<uint32_t>(ref);
    const auto serial = At<int32_t>(ref, 4);
    if (serial <= 0 || index >= At<uint32_t>(g_moduleBase, g_profile->GUObjectArrayNumElements)) return 0;
    const auto chunks = At<uint64_t>(g_moduleBase, g_profile->GUObjectArrayObjects);
    const auto item = At<uint64_t>(chunks, (index / kGUObjectChunkSize) * 8) +
        (index % kGUObjectChunkSize) * kOffFUObjectItemSize;
    if (At<int32_t>(item, 0x10) != serial) return 0;
    const auto obj = At<uint64_t>(item, kOffFUObjectItemObject);
    return IsValidUObjectSeh(obj) ? obj : 0;
}

bool IsFunction(uint64_t fn, const char* owner, const char* name, uint16_t size) {
    return IsValidUObjectSeh(fn) && Named(fn, name) && IsUObjectSubclassOfAsciiSeh(fn, "Function") &&
        Named(At<uint64_t>(fn, 0x20), owner) && At<uint16_t>(fn, 0xB6) == size;
}

struct SubtitleBindings {
    uint64_t library, convert, show, hide, textProp;
    bool Valid() const {
        return IsValidUObjectSeh(library) && Named(library, "Default__KismetTextLibrary") &&
            IsFunction(convert, "KismetTextLibrary", "Conv_StringToText", 32) &&
            IsFunction(show, "BCS_DialogueSubsystem", "ShowApproachMessage", 24) &&
            IsFunction(hide, "BCS_DialogueSubsystem", "HideApproachMessage", 8);
    }
};
SubtitleBindings g_subtitleFns{};

// Resolve only the named native functions, once, checking names, outer, field offsets and sizes.
bool ResolveSubtitleBindings() {
    auto& f = g_subtitleFns;
    if (f.textProp && f.Valid()) return true;
    f = {};
    const int count = At<int>(g_moduleBase, g_profile->GUObjectArrayNumElements);
    const auto chunks = At<uint64_t>(g_moduleBase, g_profile->GUObjectArrayObjects);
    if (count <= 0 || count > 2000000 || !IsLikelyUserPtr(chunks)) return false;
    for (int i = 0; i < count; ++i) {
        const auto item = At<uint64_t>(chunks, (i / kGUObjectChunkSize) * 8) +
            (i % kGUObjectChunkSize) * kOffFUObjectItemSize;
        if (At<uint32_t>(item, 4) & kUObjectGarbageMaskHigh32) continue;
        const auto obj = At<uint64_t>(item, kOffFUObjectItemObject);
        if (!IsLikelyUserPtr(obj)) continue;
        if (Named(obj, "Default__KismetTextLibrary") && IsUObjectSubclassOfAsciiSeh(obj, "KismetTextLibrary"))
            f.library = obj;
        else if (Named(obj, "Conv_StringToText") && IsFunction(obj, "KismetTextLibrary", "Conv_StringToText", 32))
            f.convert = obj;
        else if (Named(obj, "ShowApproachMessage") && IsFunction(obj, "BCS_DialogueSubsystem", "ShowApproachMessage", 24))
            f.show = obj;
        else if (Named(obj, "HideApproachMessage") && IsFunction(obj, "BCS_DialogueSubsystem", "HideApproachMessage", 8))
            f.hide = obj;
        if (f.library && f.convert && f.show && f.hide) break;
    }
    if (!f.Valid() || FindPropertyOffsetSeh(f.convert, 1, "ReturnValue") != 16 ||
        FindPropertyOffsetSeh(f.show, 1, "Requester") != 0 || FindPropertyOffsetSeh(f.show, 1, "Text") != 8 ||
        FindPropertyOffsetSeh(f.hide, 1, "Requester") != 0) return false;
    auto prop = At<uint64_t>(f.convert, kOffUStructChildProperties);
    for (int i = 0; i < 2 && IsLikelyUserPtr(prop); ++i, prop = At<uint64_t>(prop, kOffFFieldNext)) {
        if (At<int>(prop, kOffFPropertyOffsetInternal) != 16 || At<int>(prop, 0x30) != 1 ||
            At<int>(prop, 0x34) != 16) continue;
        const auto table = At<uint64_t>(prop);
        if (table < g_moduleBase || table >= g_moduleBase + g_profile->imageSize) return false;
        const auto init = At<uint64_t>(table, 0x150), destroy = At<uint64_t>(table, 0x138);
        if (init - g_moduleBase >= g_profile->imageSize || destroy - g_moduleBase >= g_profile->imageSize ||
            (g_profile->TextPropertyInit && init != g_moduleBase + g_profile->TextPropertyInit) ||
            (g_profile->TextPropertyDestroy && destroy != g_moduleBase + g_profile->TextPropertyDestroy)) return false;
        f.textProp = prop;
        return true;
    }
    return false;
}

uint64_t BoundPromptWidget(uint64_t dialogue) {
    const auto listeners = At<uint64_t>(dialogue, 0xB8);
    const int count = At<int>(dialogue, 0xC0);
    if (!IsLikelyUserPtr(listeners) || count < 1 || count > 64) return 0;
    for (int i = 0; i < count; ++i) {
        const auto entry = listeners + 16ULL * i;
        constexpr char callback[] = "HandleApproachMessageChanged";
        if (!FNameEqualsAsciiIgnoreCaseSeh(At<uint32_t>(entry, 8), callback, sizeof(callback) - 1)) continue;
        const auto widget = ResolveWeak(entry);
        if (IsUObjectSubclassOfAsciiSeh(widget, "BCS_ApproachMessageWidget") &&
            ResolveWeak(widget + 0x334) == dialogue &&
            IsUObjectSubclassOfAsciiSeh(At<uint64_t>(widget, 0x328), "TextBlock")) return widget;
    }
    return 0;
}

struct PromptLease {
    uint64_t id, dialogue, widget, textData;
    int request;
    bool Owns() const {
        return id && IsUObjectSubclassOfAsciiSeh(dialogue, "BCS_DialogueSubsystem") &&
            At<uint64_t>(dialogue, 0x20) == g_lastWorld.load() &&
            ResolveWeak(dialogue + 0x11C) == dialogue && At<uint64_t>(dialogue, 0x128) == textData;
    }
};
PromptLease g_prompt{};

bool NoPromptRequester(uint64_t dialogue) {
    const int index = At<int>(dialogue, 0x11C);
    return (index == 0 || index == -1) && At<int>(dialogue, 0x120) == 0;
}

bool OriginalSpeaking(uint64_t dialogue) {
    auto empty = reinterpret_cast<bool(__fastcall*)(uint64_t)>(g_moduleBase + g_profile->TextIsEmpty);
    return (At<uint8_t>(dialogue, 0x199) && !empty(dialogue + 0x138)) ||
        IsValidUObjectSeh(At<uint64_t>(dialogue, 0x1A0)) || IsValidUObjectSeh(At<uint64_t>(dialogue, 0x1A8));
}

// A single FText lives at +16 in the conversion frame and +8 in the Show frame.
// Reuse its storage; the borrowed FString header is dead after conversion.
int ShowSignedPrompt(uint64_t dialogue, uint64_t id, uint64_t widget, const uint16_t* text, int length) {
    const auto& f = g_subtitleFns;
    const auto table = At<uint64_t>(f.textProp);
    using PropertyOp = void(__fastcall*)(uint64_t, void*);
    auto init = reinterpret_cast<PropertyOp>(At<uint64_t>(table, 0x150));
    auto destroy = reinterpret_cast<PropertyOp>(At<uint64_t>(table, 0x138));
    struct Frame {
        const uint16_t* data;
        union { struct { int num, max; } size; uint64_t requester; };
        uint64_t value[2];
    } args{};
    static_assert(sizeof(Frame) == 32);
    args.data = text;
    args.size = { length + 1, length + 1 };
    init(f.textProp, args.value);
    int result = -1;
    __try {
        if (CallProcessEventRawSeh(f.library, f.convert, &args) > 0 && args.value[0] &&
            NoPromptRequester(dialogue) && !OriginalSpeaking(dialogue)) {
            args.requester = dialogue;
            g_prompt = { id, dialogue, widget, args.value[0], At<int>(dialogue, 0x19C) };
            if (CallProcessEventRawSeh(dialogue, f.show, &args.requester) > 0 && g_prompt.Owns()) result = 1;
        }
    } __finally {
        destroy(f.textProp, args.value);
    }
    return result;
}

// -2 preempted, -1 failed, 0 busy, 1 fading in, 2 visible, 3 unavailable.
int32_t __stdcall ApiSubtitle(int32_t op, uint64_t dialogue, uint64_t id, const uint16_t* text, int32_t length) {
    if (!IsOnGameThread() || !id) return -1;
    __try {
        if (op == 3) {
            if (id != g_prompt.id || dialogue != g_prompt.dialogue) return -2;
            auto d = g_prompt.dialogue;
            const bool ours = g_prompt.Owns();
            g_prompt = {};
            if (!ours || !g_subtitleFns.Valid()) return -2;
            return CallProcessEventRawSeh(d, g_subtitleFns.hide, &d) > 0 ? 1 : -1;
        }
        if (!IsUObjectSubclassOfAsciiSeh(dialogue, "BCS_DialogueSubsystem") ||
            At<uint64_t>(dialogue, 0x20) != g_lastWorld.load() || (At<uint32_t>(dialogue, 8) & 0x10)) return 3;
        const auto widget = BoundPromptWidget(dialogue);
        if (!widget) return 3;
        if (op == 2) {
            if (id != g_prompt.id || dialogue != g_prompt.dialogue || widget != g_prompt.widget || !g_prompt.Owns() ||
                g_prompt.request != At<int>(dialogue, 0x19C) || OriginalSpeaking(dialogue)) return -2;
            const auto block = At<uint64_t>(widget, 0x328);
            return At<uint8_t>(widget, 0xDD) == 3 && At<float>(widget, 0xE0) > 0.01f &&
                At<uint64_t>(block, 0x1A0) == g_prompt.textData &&
                At<uint8_t>(block, 0xDD) != 1 && At<uint8_t>(block, 0xDD) != 2 &&
                At<float>(block, 0xE0) > 0.01f ? 2 : 1;
        }
        if (op != 1 || !text || length < 1 || length > 193 || text[length] != 0) return -1;
        auto empty = reinterpret_cast<bool(__fastcall*)(uint64_t)>(g_moduleBase + g_profile->TextIsEmpty);
        if (!NoPromptRequester(dialogue) || !empty(dialogue + 0x128) || OriginalSpeaking(dialogue) ||
            At<uint8_t>(widget, 0xDD) != 1) return 0;
        if (!ResolveSubtitleBindings()) return 3;
        return ShowSignedPrompt(dialogue, id, widget, text, length);
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -1;
    }
}

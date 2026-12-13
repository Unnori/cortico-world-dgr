// Standalone, synthetic UObject/FName tables. Exercise the real reflection, detour and ABI
// without loading a game, installing hooks, starting the CLR or touching the live discovery file.
#include "../src/ue5_bridge.cpp"
#include <cstdlib>

namespace dgr_native {
namespace {
#define CHECK(expr) do { if (!(expr)) { std::fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #expr); std::exit(1); } } while (0)

struct Image {
    uint64_t names[3], chunks, chunk;
    int count;
    alignas(8) unsigned char items[64 * 24], strings[8192], objects[64][0x600], fields[12][0x60];
    uint64_t vtable[80], propertyTable[48], glasses[3], listeners[2], instances[1];
    unsigned char specs[2][0x108];
    uint32_t nextName, nextField;
    uint64_t world, main, bartender, director, ability, finish, select, end, handler;
    uint64_t dialogue, widget, block, convert, show, hide;
    int replays, selections, ends, inits, destroys, shows, hides;
    bool uncertain;
} img;

template<class T> uint64_t Addr(T p) { return reinterpret_cast<uint64_t>(p); }
template<class T> void Put(uint64_t p, int off, T v) { std::memcpy(reinterpret_cast<void*>(p + off), &v, sizeof(v)); }

uint32_t Name(const char* name) {
    uint32_t index = img.nextName;
    const auto len = std::strlen(name);
    auto dst = img.strings + index * 2;
    Put(Addr(dst), 0, static_cast<uint16_t>(len << 6));
    std::memcpy(dst + 2, name, len);
    img.nextName += static_cast<uint32_t>(len / 2 + 2);
    return index;
}

uint64_t Object(const char* name, uint64_t cls = 0, uint64_t outer = 0) {
    const int idx = img.count++;
    CHECK(idx < 64);
    const auto p = Addr(img.objects[idx]), item = Addr(img.items + idx * 24);
    Put(item, 8, p);
    Put(item, 16, 500 + idx);
    Put(p, 0, Addr(img.vtable));
    Put(p, 12, idx);
    Put(p, 16, cls);
    Put(p, 24, Name(name));
    Put(p, 32, outer);
    return p;
}

void Weak(uint64_t dest, uint64_t obj) {
    Put(dest, 0, At<int>(obj, 12));
    Put(dest, 4, ObjectSerial(obj));
}

uint64_t Function(uint64_t owner, const char* name, uint16_t size) {
    const auto fn = Object(name, Object("Function"), owner);
    Put(fn, 0xB6, size);
    Put(fn, 0x28, At<uint64_t>(owner, 0x48));
    Put(owner, 0x48, fn);
    return fn;
}

void Field(uint64_t fn, const char* name, int off, int size) {
    const auto p = Addr(img.fields[img.nextField++]);
    Put(p, 0, Addr(img.propertyTable));
    Put(p, 0x18, At<uint64_t>(fn, 0x50));
    Put(p, 0x20, Name(name));
    Put(p, 0x30, 1);
    Put(p, 0x34, size);
    Put(p, 0x44, off);
    Put(fn, 0x50, p);
}

bool __fastcall Empty(uint64_t field) { return At<uint64_t>(field) == 0; }
void __fastcall InitText(uint64_t, void* text) { ++img.inits; Put(Addr(text), 0, 1ULL); }
void __fastcall DestroyText(uint64_t, void* text) {
    CHECK(At<uint64_t>(Addr(text)) == 0x60000);
    ++img.destroys;
}
constexpr char16_t line[] = u"离线席：选☕";
void __fastcall Process(void* self, void* fn, void* params) {
    const auto p = Addr(params);
    if (Addr(fn) == img.finish) { ++img.replays; return; }
    if (Addr(fn) == img.select) {
        CHECK(Addr(self) == img.ability);
        ++img.selections;
        if (!img.uncertain) Put(At<uint64_t>(p), 0x2F0, img.bartender);
    } else if (Addr(fn) == img.end) {
        CHECK(Addr(self) == img.ability);
        ++img.ends;
    } else if (Addr(fn) == img.convert) {
        CHECK(At<uint64_t>(p, 16) == 1 && At<int>(p, 8) == sizeof(line) / 2);
        CHECK(!std::memcmp(At<void*>(p), line, sizeof(line)));
        Put(p, 16, 0x60000ULL);
    } else if (Addr(fn) == img.show) {
        CHECK(Addr(self) == img.dialogue && At<uint64_t>(p) == img.dialogue);
        ++img.shows;
        Weak(img.dialogue + 0x11C, img.dialogue);
        Put(img.dialogue, 0x128, At<uint64_t>(p, 8));
        Put(img.block, 0x1A0, At<uint64_t>(p, 8));
    } else if (Addr(fn) == img.hide) {
        CHECK(Addr(self) == img.dialogue && At<uint64_t>(p) == img.dialogue);
        ++img.hides;
        Put(img.dialogue, 0x11C, 0ULL);
        Put(img.dialogue, 0x128, 0ULL);
        Put(img.widget, 0xDD, uint8_t{1}); // The block deliberately retains stale text.
    } else CHECK(false);
}

void Setup(ShippingProfile& profile) {
    std::memset(&img, 0, sizeof(img));
    g_subtitleFns = {};
    g_prompt = {};
    g_moduleBase = Addr(GetModuleHandleW(nullptr));
    auto rva = [](uint64_t p) { return static_cast<uint32_t>(p - g_moduleBase); };
    profile.GUObjectArrayNumElements = rva(Addr(&img.count));
    profile.GUObjectArrayObjects = rva(Addr(&img.chunks));
    profile.GNamePool = rva(Addr(img.names));
    profile.TextIsEmpty = rva(Addr(&Empty));
    if (profile.TextPropertyInit) {
        profile.TextPropertyInit = rva(Addr(&InitText));
        profile.TextPropertyDestroy = rva(Addr(&DestroyText));
    }
    g_profile = &profile;
    img.chunks = Addr(&img.chunk);
    img.chunk = Addr(img.items);
    img.names[2] = Addr(img.strings);
    img.nextName = 1;
    img.vtable[0x250 / 8] = Addr(&Process);
    img.propertyTable[0x150 / 8] = Addr(&InitText);
    img.propertyTable[0x138 / 8] = Addr(&DestroyText);
    g_origProcessEvent = &Process;
    g_mainThreadId = GetCurrentThreadId();
    g_processEventHooked = true;
    img.world = Object("World");
    g_lastWorld = img.world;
    img.main = Object("Main", Object("BCS_MainGameSubsystem"), img.world);
    img.director = Object("Director");
    img.bartender = Object("Bartender");
    img.handler = Object("Handler", Object("BCS_GlassPlacementHandler"));
    Put(img.main, 0xA8, img.director);
    Put(img.main, 0xB8, img.bartender);
    Put(img.main, 0x1E8, img.handler);
    Put(img.main, 0x37C, 6);
    Put(img.handler, 0x310, Addr(img.glasses));
    Put(img.handler, 0x318, 3);
    const auto glassClass = Object("BCS_Glass");
    for (auto& cup : img.glasses) cup = Object("Cup", glassClass);
    Put(img.glasses[1], 0x2F0, img.director);
    const auto cls = Object(kFemmeClass), base = Object("GameplayAbility");
    Put(cls, 0x40, base);
    img.ability = Object("Ability", cls);
    img.finish = Function(cls, kFemmeFinish, 0);
    img.select = Function(cls, "Select", 8);
    Field(img.select, "Glass", 0, 8);
    img.end = Function(base, "K2_EndAbility", 0);
    for (int i = 0; i < 2; ++i) {
        auto asc = Object("ASC"), spec = Addr(img.specs[i]);
        Put(i ? img.bartender : img.director, i ? 0x338 : 0x330, asc);
        Put(asc, 0x520, spec);
        Put(asc, 0x528, 1);
        Put(spec, 0x0C, 42 + i);
        Put(spec, 0x10, Object("CDO", i ? cls : Object(kFemmeParent)));
        Put(spec, 0x28, uint8_t{1});
    }
    img.instances[0] = img.ability;
    Put(Addr(img.specs[1]), 0x98, Addr(img.instances));
    Put(Addr(img.specs[1]), 0xA0, 1);
    const auto library = Object("KismetTextLibrary"), dialogue = Object("BCS_DialogueSubsystem");
    Object("Default__KismetTextLibrary", library);
    img.convert = Function(library, "Conv_StringToText", 32);
    Field(img.convert, "ReturnValue", 16, 16);
    Field(img.convert, "InString", 0, 16);
    img.show = Function(dialogue, "ShowApproachMessage", 24);
    Field(img.show, "Requester", 0, 8);
    Field(img.show, "Text", 8, 16);
    img.hide = Function(dialogue, "HideApproachMessage", 8);
    Field(img.hide, "Requester", 0, 8);
    img.dialogue = Object("Dialogue", dialogue, img.world);
    img.widget = Object("Widget", Object("BCS_ApproachMessageWidget"));
    img.block = Object("Text", Object("TextBlock"));
    Put(img.dialogue, 0xB8, Addr(img.listeners));
    Put(img.dialogue, 0xC0, 1);
    Weak(Addr(img.listeners), img.widget);
    img.listeners[1] = Name("HandleApproachMessageChanged");
    Weak(img.widget + 0x334, img.dialogue);
    Put(img.widget, 0x328, img.block);
    Put(img.widget, 0xDD, uint8_t{1});
    Put(img.widget, 0xE0, 1.f);
    Put(img.block, 0xE0, 1.f);
}

void TestWindows(NativeApiTable api) {
    NativeFemmeWindow w{};
    auto poll = [&] { return api.FemmeChoice(1, img.main, 7000, 0, 0, &w); };
    auto finish = [] { HookedProcessEvent(reinterpret_cast<void*>(img.ability), reinterpret_cast<void*>(img.finish), nullptr); };
    auto choose = [&](uint64_t id, int index) { return api.FemmeChoice(2, img.main, 0, id, img.glasses[index], &w); };
    CHECK(poll() == Idle);
    img.instances[0] = 0;
    finish();
    img.instances[0] = img.ability;
    Put(img.select, 0xB6, uint16_t{16});
    finish();
    Put(img.select, 0xB6, uint16_t{8});
    CHECK(img.replays == 2 && poll() == Idle);
    finish();
    finish();
    CHECK(poll() == Waiting && w.count == 2 && w.glasses[1] == img.glasses[2] && img.replays == 2);
    auto first = w.id;
    CHECK(choose(first, 0) == Confirmed && choose(first, 0) == Cancelled);
    finish();
    CHECK(poll() == Waiting && w.count == 1 && w.id != first);
    auto second = w.id;
    img.uncertain = true;
    CHECK(choose(first, 2) == Cancelled && choose(second, 2) == Uncertain);
    CHECK(img.selections == 2 && img.ends == 2 && img.replays == 2);
    finish();
    CHECK(poll() == Waiting);
    CHECK(choose(w.id, 1) == Fallback && img.replays == 3);
    finish();
    CHECK(poll() == Waiting);
    g_hold.deadline = GetTickCount64();
    TickFemmeDeadline();
    TickFemmeDeadline();
    CHECK(poll() == Fallback && img.replays == 4 && poll() == Idle);
    finish();
    CHECK(poll() == Waiting);
    Put(img.main, 0x37C, 7);
    CHECK(choose(w.id, 2) == Cancelled && img.replays == 4);
    finish();
    CHECK(poll() == Waiting);
    auto item = Addr(img.items + At<int>(img.ability, 12) * 24);
    Put(item, 16, ObjectSerial(img.ability) + 1);
    CHECK(choose(w.id, 2) == Cancelled && img.selections == 2 && img.replays == 4);
    finish();
    CHECK(poll() == Waiting);
    CHECK(api.FemmeChoice(0, 0, 0, 0, 0, &w) == Fallback);
    CHECK(api.FemmeChoice(0, 0, 0, 0, 0, &w) == Idle && img.replays == 5);
}

void TestPrompt(NativeApiTable api) {
    auto show = [&] { return api.Subtitle(1, img.dialogue, 42, reinterpret_cast<const uint16_t*>(line), sizeof(line) / 2 - 1); };
    auto inspect = [&] { return api.Subtitle(2, img.dialogue, 42, nullptr, 0); };
    auto hide = [&] { return api.Subtitle(3, img.dialogue, 42, nullptr, 0); };
    Put(img.dialogue, 0x1A0, img.director);
    CHECK(show() == 0);
    Put(img.dialogue, 0x1A0, 0ULL);
    Weak(img.dialogue + 0x11C, img.bartender);
    CHECK(show() == 0 && img.shows == 0);
    Put(img.dialogue, 0x11C, 0ULL);
    CHECK(show() == 1 && inspect() == 1);
    Put(img.widget, 0xDD, uint8_t{3});
    Put(img.block, 0xE0, 0.f);
    CHECK(inspect() == 1);
    Put(img.block, 0xE0, 1.f);
    CHECK(inspect() == 2 && api.Subtitle(3, img.dialogue, 41, nullptr, 0) == -2);
    Put(img.dialogue, 0x19C, 1);
    CHECK(inspect() == -2 && hide() == 1 && img.hides == 1);
    CHECK(show() == 1 && inspect() == 1);
    Put(img.dialogue, 0x128, 0x70000ULL);
    CHECK(inspect() == -2 && hide() == -2 && img.hides == 1);
    Put(img.dialogue, 0x11C, 0ULL);
    Put(img.dialogue, 0x128, 0ULL);
    CHECK(show() == 1);
    Weak(img.dialogue + 0x11C, img.bartender);
    CHECK(inspect() == -2 && hide() == -2 && img.hides == 1);
    CHECK(img.inits == 3 && img.destroys == 3 && img.shows == 3);
}
} // namespace
} // namespace dgr_native

int main() {
    using namespace dgr_native;
    for (auto profile : kShippingProfiles) {
        Setup(profile);
        NativeApiTable api{};
        FillNativeApiTable(&api);
        CHECK(api.abiVersion == 4 && api.FemmeChoice && api.Subtitle);
        TestWindows(api);
        TestPrompt(api);
        std::printf("PASS: %s synthetic native ABI 4, decisions and subtitles\n", profile.version);
    }
}

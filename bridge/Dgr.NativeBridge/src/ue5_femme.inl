// GameThread only. Hold the one-shot WaitDelay completion, never the engine thread or a parameter frame.
constexpr char kFemmeClass[] = "GA_Fam_SelectGlass_C";
constexpr char kFemmeFinish[] = "OnFinish_7256BA67498F20B43B33E483222479BB";
constexpr char kFemmeParent[] = "GA_MainGameState_SelectGlassBartender_C";
enum FemmeResult { Idle, Waiting, Confirmed, Fallback, Cancelled, Uncertain };
struct FemmeHold {
    uint64_t id, world, main, bartender, ability, finish, select, end, deadline;
    uint32_t spec, parent, serial;
    int turn;
    NativeFemmeWindow window;
};
static_assert(sizeof(NativeFemmeWindow) == 40);
std::atomic<bool> g_femmeArmed{false};
FemmeHold g_hold{};
uint64_t g_femmeMain = 0, g_femmeHeartbeat = 0, g_femmeSequence = 0;
int g_femmeTimeout = 0;
NativeFemmeWindow g_lastClosed{};
int g_lastResult = Idle;

uint64_t ClassMethod(uint64_t obj, const char* owner, const char* name, uint16_t size) {
    auto cls = At<uint64_t>(obj, 0x10);
    for (int d = 0; d < 32 && IsValidUObjectSeh(cls); ++d, cls = At<uint64_t>(cls, 0x40)) {
        if (!Named(cls, owner)) continue;
        auto fn = At<uint64_t>(cls, 0x48);
        for (int i = 0; i < 512 && IsValidUObjectSeh(fn); ++i, fn = At<uint64_t>(fn, 0x28))
            if (IsFunction(fn, owner, name, size)) return fn;
        break;
    }
    return 0;
}

uint32_t LiveSpec(uint64_t asc, const char* type, uint64_t instance = 0) {
    if (!IsValidUObjectSeh(asc)) return 0;
    const auto specs = At<uint64_t>(asc, 0x520);
    const int count = At<int>(asc, 0x528);
    if (!IsLikelyUserPtr(specs) || count > 256) return 0;
    for (int i = 0; i < count; ++i) {
        const auto spec = specs + 0x108ULL * i;
        if (!At<uint8_t>(spec, 0x28) || !IsUObjectSubclassOfAsciiSeh(At<uint64_t>(spec, 0x10), type)) continue;
        if (!instance) return At<uint32_t>(spec, 0x0C);
        for (int off = 0x88; off <= 0x98; off += 16) {
            const auto data = At<uint64_t>(spec, off);
            const int n = At<int>(spec, off + 8);
            if (!IsLikelyUserPtr(data) || n > 32) continue;
            for (int j = 0; j < n; ++j)
                if (At<uint64_t>(data, 8 * j) == instance) return At<uint32_t>(spec, 0x0C);
        }
    }
    return 0;
}

uint32_t ObjectSerial(uint64_t obj) {
    const auto index = At<uint32_t>(obj, kOffUObjectInternalIndex);
    const auto chunks = At<uint64_t>(g_moduleBase, g_profile->GUObjectArrayObjects);
    const auto item = At<uint64_t>(chunks, (index / kGUObjectChunkSize) * 8) +
        (index % kGUObjectChunkSize) * kOffFUObjectItemSize;
    return At<uint32_t>(item, 0x10);
}

bool SameFemmeTurn(const FemmeHold& h) {
    if (!h.id || !h.world || h.world != g_lastWorld.load() || !IsUObjectSubclassOfAsciiSeh(h.main, "BCS_MainGameSubsystem") ||
        At<uint64_t>(h.main, 0x20) != h.world || At<int>(h.main, 0x37C) != h.turn ||
        At<uint64_t>(h.main, 0xB8) != h.bartender || !IsValidUObjectSeh(h.bartender) ||
        !IsUObjectSubclassOfAsciiSeh(h.ability, kFemmeClass) || ObjectSerial(h.ability) != h.serial ||
        !IsFunction(h.finish, kFemmeClass, kFemmeFinish, 0)) return false;
    const auto director = At<uint64_t>(h.main, 0xA8);
    return IsValidUObjectSeh(director) && LiveSpec(At<uint64_t>(director, 0x330), kFemmeParent) == h.parent &&
        LiveSpec(At<uint64_t>(h.bartender, 0x338), kFemmeClass, h.ability) == h.spec;
}

bool LegalGlasses(uint64_t main, NativeFemmeWindow& w) {
    const auto handler = At<uint64_t>(main, 0x1E8);
    if (!IsUObjectSubclassOfAsciiSeh(handler, "BCS_GlassPlacementHandler")) return false;
    const int n = At<int>(handler, 0x318);
    const auto board = At<uint64_t>(handler, 0x310);
    if (n < 1 || n > 3 || !IsLikelyUserPtr(board)) return false;
    for (int i = 0; i < n; ++i) {
        const auto cup = At<uint64_t>(board, 8 * i);
        if (!IsUObjectSubclassOfAsciiSeh(cup, "BCS_Glass")) return false;
        if (!IsValidUObjectSeh(At<uint64_t>(cup, 0x2F0))) {
            for (int j = 0; j < w.count; ++j) if (w.glasses[j] == cup) return false;
            w.glasses[w.count++] = cup;
        }
    }
    return w.count > 0;
}

bool CaptureFemmeFinish(uint64_t self, uint64_t fn) {
    __try {
        if (!Named(fn, kFemmeFinish) || !g_origProcessEvent || g_shuttingDown.load() ||
            !IsFunction(fn, kFemmeClass, kFemmeFinish, 0) || !IsUObjectSubclassOfAsciiSeh(self, kFemmeClass) ||
            (At<uint32_t>(self, 8) & 0x10)) return false;
        if (g_hold.id) return self == g_hold.ability && fn == g_hold.finish && SameFemmeTurn(g_hold);
        const uint64_t now = GetTickCount64();
        if (now - g_femmeHeartbeat > 1000 || !IsValidUObjectSeh(g_femmeMain) || At<uint8_t>(g_femmeMain, 0x458)) return false;
        FemmeHold h{};
        h.main = g_femmeMain;
        h.world = g_lastWorld.load();
        h.bartender = At<uint64_t>(h.main, 0xB8);
        const auto director = At<uint64_t>(h.main, 0xA8);
        if (!IsValidUObjectSeh(h.bartender) || !IsValidUObjectSeh(director)) return false;
        h.spec = LiveSpec(At<uint64_t>(h.bartender, 0x338), kFemmeClass, self);
        h.parent = LiveSpec(At<uint64_t>(director, 0x330), kFemmeParent);
        if (!h.spec || !h.parent || !LegalGlasses(h.main, h.window)) return false;
        h.select = ClassMethod(self, kFemmeClass, "Select", 8);
        h.end = ClassMethod(self, "GameplayAbility", "K2_EndAbility", 0);
        if (!h.select || !h.end || FindPropertyOffsetSeh(h.select, 1, "Glass") != 0) return false;
        h.ability = self;
        h.finish = fn;
        h.serial = ObjectSerial(self);
        h.turn = At<int>(h.main, 0x37C);
        h.id = h.window.id = ++g_femmeSequence;
        h.deadline = now + g_femmeTimeout;
        if (!h.serial || !SameFemmeTurn(h)) return false;
        g_hold = h;
        g_dirtyFlags.fetch_or(DGR_DIRTY_MAINGAME);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

int FinishFemme(uint64_t glass) {
    const auto h = g_hold;
    g_hold = {}; // Claim before entering the blueprint; no replays after Select.
    if (!SameFemmeTurn(h)) return Cancelled;
    NativeFemmeWindow current{};
    const bool same = LegalGlasses(h.main, current) && current.count == h.window.count &&
        std::memcmp(current.glasses, h.window.glasses, sizeof(current.glasses)) == 0;
    bool valid = false;
    for (int i = 0; i < current.count; ++i) valid |= current.glasses[i] == glass;
    if (!glass || !valid || !same || GetTickCount64() >= h.deadline || At<uint8_t>(h.main, 0x458) ||
        !IsFunction(h.select, kFemmeClass, "Select", 8) || !IsFunction(h.end, "GameplayAbility", "K2_EndAbility", 0)) {
        g_origProcessEvent(reinterpret_cast<void*>(h.ability), reinterpret_cast<void*>(h.finish), nullptr);
        return Fallback;
    }
    bool observed = false;
    __try {
        g_origProcessEvent(reinterpret_cast<void*>(h.ability), reinterpret_cast<void*>(h.select), &glass);
        observed = IsValidUObjectSeh(glass) && At<uint64_t>(glass, 0x2F0) == h.bartender;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        // Select may have changed game state already. Only end the same live ability, never retry a cup.
        observed = false;
    }
    if (IsValidUObjectSeh(h.ability) && ObjectSerial(h.ability) == h.serial && IsValidUObjectSeh(h.bartender) &&
        g_lastWorld.load() == h.world && IsFunction(h.end, "GameplayAbility", "K2_EndAbility", 0) &&
        LiveSpec(At<uint64_t>(h.bartender, 0x338), kFemmeClass, h.ability) == h.spec)
        g_origProcessEvent(reinterpret_cast<void*>(h.ability), reinterpret_cast<void*>(h.end), nullptr);
    return observed ? Confirmed : Uncertain;
}

// Independent watchdog: failure of managed sampling or the socket cannot strand WaitDelay.
void TickFemmeDeadline() {
    __try {
        const auto now = GetTickCount64();
        if (now - g_femmeHeartbeat > 1000) g_femmeArmed.store(false);
        if (g_hold.id && (!g_femmeArmed.load() || now >= g_hold.deadline)) {
            g_lastClosed = g_hold.window;
            g_lastResult = FinishFemme(0);
        }
    } __except (EXCEPTION_EXECUTE_HANDLER) { g_lastResult = Uncertain; }
}

int32_t __stdcall ApiFemmeChoice(int32_t op, uint64_t main, int32_t timeoutMs, uint64_t id, uint64_t glass,
                               NativeFemmeWindow* out) {
    if (!IsOnGameThread() || !out || !g_processEventHooked.load()) return Cancelled;
    __try {
        *out = {};
        if (op == 0) {
            g_femmeArmed.store(false);
            if (!g_hold.id && g_lastClosed.id) {
                *out = g_lastClosed;
                g_lastClosed = {};
                return g_lastResult;
            }
            g_lastClosed = {};
            if (!g_hold.id) return Idle;
            *out = g_hold.window;
            return FinishFemme(0);
        }
        if (g_lastClosed.id && (!id || g_lastClosed.id == id)) {
            *out = g_lastClosed;
            g_lastClosed = {};
            return g_lastResult;
        }
        if (op == 2 || op == 3) {
            if (!id || id != g_hold.id) return Cancelled;
            *out = g_hold.window;
            return FinishFemme(op == 2 && main == g_hold.main ? glass : 0);
        }
        const auto now = GetTickCount64();
        if (op != 1 || timeoutMs < 1500 || timeoutMs > 30000 || !IsUObjectSubclassOfAsciiSeh(main, "BCS_MainGameSubsystem") ||
            At<uint64_t>(main, 0x20) != g_lastWorld.load()) {
            g_femmeArmed.store(false);
            return g_hold.id ? FinishFemme(0) : Cancelled;
        }
        g_femmeHeartbeat = now;
        g_femmeTimeout = timeoutMs;
        g_femmeMain = main;
        g_femmeArmed.store(true);
        if (!g_hold.id) return Idle;
        *out = g_hold.window;
        if (main != g_hold.main || now >= g_hold.deadline || !SameFemmeTurn(g_hold)) return FinishFemme(0);
        out->remainingMs = static_cast<int32_t>(g_hold.deadline - now);
        return Waiting;
    } __except (EXCEPTION_EXECUTE_HANDLER) { return Uncertain; }
}

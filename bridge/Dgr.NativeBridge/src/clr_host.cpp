#include "clr_host.h"
#include "native_abi.h"
#include "ue5_bridge.h"

#include <cstdio>
#include <cwchar>
#include <string>
#include <vector>

namespace dgr_native {

namespace {

using hostfxr_handle = void*;
using hostfxr_initialize_for_runtime_config_fn = int32_t(__cdecl*)(
    const wchar_t* runtime_config_path,
    const void* parameters,
    hostfxr_handle* host_context_handle);
using hostfxr_get_runtime_delegate_fn = int32_t(__cdecl*)(
    const hostfxr_handle host_context_handle,
    int32_t type,
    void** delegate);
using hostfxr_close_fn = int32_t(__cdecl*)(const hostfxr_handle host_context_handle);
using load_assembly_and_get_function_pointer_fn = int32_t(__stdcall*)(
    const wchar_t* assembly_path,
    const wchar_t* type_name,
    const wchar_t* method_name,
    const wchar_t* delegate_type_name,
    void* reserved,
    void** delegate);

constexpr int32_t kHdtLoadAssemblyAndGetFunctionPointer = 5;
const wchar_t* const kUnmanagedCallersOnlyMethod = reinterpret_cast<const wchar_t*>(-1);

HMODULE g_hostfxrModule = nullptr;
hostfxr_handle g_hostfxrCtx = nullptr;
hostfxr_close_fn g_hostfxrClose = nullptr;
NativeApiTable g_nativeApi = {};

struct VersionTuple {
    int major = 0;
    int minor = 0;
    int patch = 0;
    std::wstring path;
};

bool ParseVersionDir(const wchar_t* name, int& major, int& minor, int& patch) {
    major = minor = patch = 0;
    return swscanf_s(name, L"%d.%d.%d", &major, &minor, &patch) >= 2;
}

bool FindBestHostFxrInDir(const std::wstring& fxrRoot, std::wstring& outPath) {
    std::wstring pattern = fxrRoot + L"\\*";
    WIN32_FIND_DATAW ffd = {};
    HANDLE hFind = FindFirstFileW(pattern.c_str(), &ffd);
    if (hFind == INVALID_HANDLE_VALUE) {
        return false;
    }

    std::vector<VersionTuple> candidates;
    do {
        if ((ffd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0) continue;
        int maj = 0, min = 0, pat = 0;
        if (!ParseVersionDir(ffd.cFileName, maj, min, pat) || maj < 8) continue;

        std::wstring dllPath = fxrRoot + L"\\" + ffd.cFileName + L"\\hostfxr.dll";
        DWORD attrs = GetFileAttributesW(dllPath.c_str());
        if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_DIRECTORY) == 0) {
            candidates.push_back({ maj, min, pat, dllPath });
        }
    } while (FindNextFileW(hFind, &ffd));
    FindClose(hFind);

    if (candidates.empty()) return false;

    // Prefer highest 8.x runtime for net8.0; fallback to highest >= 8.x (rollForward: Major).
    const VersionTuple* best = &candidates[0];
    for (const auto& c : candidates) {
        bool bestIs8 = best->major == 8;
        bool curIs8 = c.major == 8;
        if (curIs8 && !bestIs8) {
            best = &c;
        } else if (curIs8 == bestIs8) {
            if (c.major > best->major ||
                (c.major == best->major && c.minor > best->minor) ||
                (c.major == best->major && c.minor == best->minor && c.patch > best->patch)) {
                best = &c;
            }
        }
    }

    outPath = best->path;
    return true;
}

bool LocateHostFxr(std::wstring& outPath) {
    wchar_t envBuf[MAX_PATH] = {};
    DWORD len = GetEnvironmentVariableW(L"DOTNET_ROOT", envBuf, MAX_PATH);
    if (len > 0 && len < MAX_PATH) {
        if (FindBestHostFxrInDir(std::wstring(envBuf) + L"\\host\\fxr", outPath)) {
            return true;
        }
    }

    len = GetEnvironmentVariableW(L"ProgramFiles", envBuf, MAX_PATH);
    if (len > 0 && len < MAX_PATH) {
        if (FindBestHostFxrInDir(std::wstring(envBuf) + L"\\dotnet\\host\\fxr", outPath)) {
            return true;
        }
    }

    return FindBestHostFxrInDir(L"C:\\Program Files\\dotnet\\host\\fxr", outPath);
}

std::wstring GetModuleDirectory(HMODULE mod) {
    wchar_t buf[MAX_PATH] = {};
    DWORD len = GetModuleFileNameW(mod, buf, MAX_PATH);
    if (len == 0 || len >= MAX_PATH) return L"";
    std::wstring path(buf, len);
    size_t slash = path.find_last_of(L"\\/");
    return slash == std::wstring::npos ? L"" : path.substr(0, slash);
}

std::string WideToUtf8(const std::wstring& ws) {
    if (ws.empty()) return "";
    int needed = WideCharToMultiByte(CP_UTF8, 0, ws.c_str(), static_cast<int>(ws.size()), nullptr, 0, nullptr, nullptr);
    if (needed <= 0) return "";
    std::string out(static_cast<size_t>(needed), '\0');
    WideCharToMultiByte(CP_UTF8, 0, ws.c_str(), static_cast<int>(ws.size()), out.data(), needed, nullptr, nullptr);
    return out;
}

} // namespace

bool StartManagedHost(HMODULE selfModule) {
    std::wstring dllDir = GetModuleDirectory(selfModule);
    if (dllDir.empty()) {
        LogError("Failed to resolve version.dll directory");
        return false;
    }

    std::wstring bridgeDir = dllDir + L"\\dgr_bridge";
    std::wstring configPath = bridgeDir + L"\\Dgr.InProcessHost.runtimeconfig.json";
    std::wstring assemblyPath = bridgeDir + L"\\Dgr.InProcessHost.dll";

    if (GetFileAttributesW(configPath.c_str()) == INVALID_FILE_ATTRIBUTES ||
        GetFileAttributesW(assemblyPath.c_str()) == INVALID_FILE_ATTRIBUTES) {
        LogFmt(2, "Missing managed payload under dgr_bridge (expected Dgr.InProcessHost.dll + runtimeconfig.json)");
        return false;
    }

    std::wstring hostfxrPath;
    if (!LocateHostFxr(hostfxrPath)) {
        LogError("Unable to locate .NET 8+ hostfxr.dll; install .NET 8 x64 Desktop/Runtime");
        return false;
    }

    LogFmt(0, "Loading hostfxr from: %s", WideToUtf8(hostfxrPath).c_str());
    g_hostfxrModule = LoadLibraryW(hostfxrPath.c_str());
    if (!g_hostfxrModule) {
        LogFmt(2, "LoadLibraryW(hostfxr.dll) failed (err=%lu)", GetLastError());
        return false;
    }

    auto initFn = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(
        GetProcAddress(g_hostfxrModule, "hostfxr_initialize_for_runtime_config"));
    auto getDelFn = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(
        GetProcAddress(g_hostfxrModule, "hostfxr_get_runtime_delegate"));
    g_hostfxrClose = reinterpret_cast<hostfxr_close_fn>(
        GetProcAddress(g_hostfxrModule, "hostfxr_close"));

    if (!initFn || !getDelFn || !g_hostfxrClose) {
        LogError("hostfxr exports missing");
        return false;
    }

    int32_t rc = initFn(configPath.c_str(), nullptr, &g_hostfxrCtx);
    if (rc < 0 || !g_hostfxrCtx) {
        LogFmt(2, "hostfxr_initialize_for_runtime_config failed: 0x%08X", static_cast<unsigned int>(rc));
        return false;
    }

    load_assembly_and_get_function_pointer_fn loadAsmFn = nullptr;
    rc = getDelFn(g_hostfxrCtx, kHdtLoadAssemblyAndGetFunctionPointer, reinterpret_cast<void**>(&loadAsmFn));
    if (rc != 0 || !loadAsmFn) {
        LogFmt(2, "hostfxr_get_runtime_delegate failed: 0x%08X", static_cast<unsigned int>(rc));
        return false;
    }

    FnManagedInitialize initManaged = nullptr;
    rc = loadAsmFn(
        assemblyPath.c_str(),
        L"Dgr.InProcessHost.NativeEntry, Dgr.InProcessHost",
        L"Initialize",
        kUnmanagedCallersOnlyMethod,
        nullptr,
        reinterpret_cast<void**>(&initManaged));
    if (rc != 0 || !initManaged) {
        LogFmt(2, "load_assembly_and_get_function_pointer failed: 0x%08X", static_cast<unsigned int>(rc));
        return false;
    }

    FillNativeApiTable(&g_nativeApi);
    ManagedCallbacks cbs = { nullptr, nullptr };
    int32_t initOk = initManaged(&g_nativeApi, &cbs);
    if (initOk <= 0 || !cbs.OnGameThreadTick) {
        LogFmt(2, "Dgr.InProcessHost.NativeEntry::Initialize returned %d", initOk);
        return false;
    }

    SetManagedCallbacks(cbs);
    LogInfo("Dgr.InProcessHost CLR initialized and bound to GameThread Tick");
    return true;
}

void ShutdownManagedHost() {
    ClearManagedCallbacks();
    if (g_hostfxrCtx && g_hostfxrClose) {
        g_hostfxrClose(g_hostfxrCtx);
        g_hostfxrCtx = nullptr;
    }
}

} // namespace dgr_native

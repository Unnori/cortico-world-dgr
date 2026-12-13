#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>

#include "clr_host.h"
#include "proxy.h"
#include "ue5_bridge.h"

namespace {

HMODULE g_selfModule = nullptr;

DWORD WINAPI BootstrapWorkerThread(LPVOID) {
    dgr_native::InitLogging();
    dgr_native::LogInfo("BootstrapWorkerThread started");

    if (!dgr_native::WaitForUe5Ready(60000)) {
        return 0;
    }

    if (!dgr_native::InstallUe5Hooks()) {
        dgr_native::LogWarn("Proceeding without GameThread hook is unsafe; aborting managed bootstrap");
        return 0;
    }

    // Give UE5 a few ticks to populate g_mainThreadId & g_lastWorld before starting CLR.
    Sleep(400);

    if (!dgr_native::StartManagedHost(g_selfModule)) {
        dgr_native::LogError("Managed host failed to start; game remains playable untouched");
    }
    return 0;
}

} // namespace

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID) {
    if (ul_reason_for_call == DLL_PROCESS_ATTACH) {
        g_selfModule = hModule;
        DisableThreadLibraryCalls(hModule);
        SetupVersionProxy();
        HANDLE hThread = CreateThread(nullptr, 0, BootstrapWorkerThread, nullptr, 0, nullptr);
        if (hThread) {
            CloseHandle(hThread);
        }
    } else if (ul_reason_for_call == DLL_PROCESS_DETACH) {
        dgr_native::ShutdownManagedHost();
        dgr_native::UninstallUe5Hooks();
        CleanupVersionProxy();
    }
    return TRUE;
}

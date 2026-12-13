#include "proxy.h"

static HMODULE g_hRealVersion = nullptr;
extern "C" FARPROC g_version_procs[17] = { nullptr };

static const char* kVersionExportNames[17] = {
    "GetFileVersionInfoA",
    "GetFileVersionInfoByHandle",
    "GetFileVersionInfoExA",
    "GetFileVersionInfoExW",
    "GetFileVersionInfoSizeA",
    "GetFileVersionInfoSizeExA",
    "GetFileVersionInfoSizeExW",
    "GetFileVersionInfoSizeW",
    "GetFileVersionInfoW",
    "VerFindFileA",
    "VerFindFileW",
    "VerInstallFileA",
    "VerInstallFileW",
    "VerLanguageNameA",
    "VerLanguageNameW",
    "VerQueryValueA",
    "VerQueryValueW"
};

void SetupVersionProxy() {
    wchar_t path[MAX_PATH] = {};
    UINT len = GetSystemDirectoryW(path, MAX_PATH);
    if (len == 0 || len + 14 >= MAX_PATH) return;
    lstrcatW(path, L"\\version.dll");
    g_hRealVersion = LoadLibraryW(path);
    if (!g_hRealVersion) return;

    for (int i = 0; i < 17; ++i) {
        g_version_procs[i] = GetProcAddress(g_hRealVersion, kVersionExportNames[i]);
    }
}

void CleanupVersionProxy() {
    if (g_hRealVersion) {
        FreeLibrary(g_hRealVersion);
        g_hRealVersion = nullptr;
    }
}

extern "C" void GetFileVersionInfoA_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoA=GetFileVersionInfoA_wrapper")
extern "C" void GetFileVersionInfoByHandle_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoByHandle=GetFileVersionInfoByHandle_wrapper")
extern "C" void GetFileVersionInfoExA_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoExA=GetFileVersionInfoExA_wrapper")
extern "C" void GetFileVersionInfoExW_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoExW=GetFileVersionInfoExW_wrapper")
extern "C" void GetFileVersionInfoSizeA_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoSizeA=GetFileVersionInfoSizeA_wrapper")
extern "C" void GetFileVersionInfoSizeExA_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoSizeExA=GetFileVersionInfoSizeExA_wrapper")
extern "C" void GetFileVersionInfoSizeExW_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoSizeExW=GetFileVersionInfoSizeExW_wrapper")
extern "C" void GetFileVersionInfoSizeW_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoSizeW=GetFileVersionInfoSizeW_wrapper")
extern "C" void GetFileVersionInfoW_wrapper();
#pragma comment(linker, "/export:GetFileVersionInfoW=GetFileVersionInfoW_wrapper")
extern "C" void VerFindFileA_wrapper();
#pragma comment(linker, "/export:VerFindFileA=VerFindFileA_wrapper")
extern "C" void VerFindFileW_wrapper();
#pragma comment(linker, "/export:VerFindFileW=VerFindFileW_wrapper")
extern "C" void VerInstallFileA_wrapper();
#pragma comment(linker, "/export:VerInstallFileA=VerInstallFileA_wrapper")
extern "C" void VerInstallFileW_wrapper();
#pragma comment(linker, "/export:VerInstallFileW=VerInstallFileW_wrapper")
extern "C" void VerLanguageNameA_wrapper();
#pragma comment(linker, "/export:VerLanguageNameA=VerLanguageNameA_wrapper")
extern "C" void VerLanguageNameW_wrapper();
#pragma comment(linker, "/export:VerLanguageNameW=VerLanguageNameW_wrapper")
extern "C" void VerQueryValueA_wrapper();
#pragma comment(linker, "/export:VerQueryValueA=VerQueryValueA_wrapper")
extern "C" void VerQueryValueW_wrapper();
#pragma comment(linker, "/export:VerQueryValueW=VerQueryValueW_wrapper")

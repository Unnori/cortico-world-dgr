#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>

#include "native_abi.h"

namespace dgr_native {

void InitLogging();
void LogInfo(const char* msg);
void LogWarn(const char* msg);
void LogError(const char* msg);
void LogFmt(int32_t level, const char* fmt, ...);

bool WaitForUe5Ready(int maxWaitMs);
bool InstallUe5Hooks();
void UninstallUe5Hooks();

void FillNativeApiTable(NativeApiTable* outApi);
void SetManagedCallbacks(const ManagedCallbacks& callbacks);
void ClearManagedCallbacks();
void ResetTimeDilationSafe();

} // namespace dgr_native

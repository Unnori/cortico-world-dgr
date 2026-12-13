#pragma once

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>

namespace dgr_native {

bool StartManagedHost(HMODULE selfModule);
void ShutdownManagedHost();

} // namespace dgr_native

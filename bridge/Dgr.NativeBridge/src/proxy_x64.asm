.data
extern g_version_procs:QWORD
.code
GetFileVersionInfoA_wrapper proc
    jmp qword ptr [g_version_procs + 0]
GetFileVersionInfoA_wrapper endp
GetFileVersionInfoByHandle_wrapper proc
    jmp qword ptr [g_version_procs + 8]
GetFileVersionInfoByHandle_wrapper endp
GetFileVersionInfoExA_wrapper proc
    jmp qword ptr [g_version_procs + 16]
GetFileVersionInfoExA_wrapper endp
GetFileVersionInfoExW_wrapper proc
    jmp qword ptr [g_version_procs + 24]
GetFileVersionInfoExW_wrapper endp
GetFileVersionInfoSizeA_wrapper proc
    jmp qword ptr [g_version_procs + 32]
GetFileVersionInfoSizeA_wrapper endp
GetFileVersionInfoSizeExA_wrapper proc
    jmp qword ptr [g_version_procs + 40]
GetFileVersionInfoSizeExA_wrapper endp
GetFileVersionInfoSizeExW_wrapper proc
    jmp qword ptr [g_version_procs + 48]
GetFileVersionInfoSizeExW_wrapper endp
GetFileVersionInfoSizeW_wrapper proc
    jmp qword ptr [g_version_procs + 56]
GetFileVersionInfoSizeW_wrapper endp
GetFileVersionInfoW_wrapper proc
    jmp qword ptr [g_version_procs + 64]
GetFileVersionInfoW_wrapper endp
VerFindFileA_wrapper proc
    jmp qword ptr [g_version_procs + 72]
VerFindFileA_wrapper endp
VerFindFileW_wrapper proc
    jmp qword ptr [g_version_procs + 80]
VerFindFileW_wrapper endp
VerInstallFileA_wrapper proc
    jmp qword ptr [g_version_procs + 88]
VerInstallFileA_wrapper endp
VerInstallFileW_wrapper proc
    jmp qword ptr [g_version_procs + 96]
VerInstallFileW_wrapper endp
VerLanguageNameA_wrapper proc
    jmp qword ptr [g_version_procs + 104]
VerLanguageNameA_wrapper endp
VerLanguageNameW_wrapper proc
    jmp qword ptr [g_version_procs + 112]
VerLanguageNameW_wrapper endp
VerQueryValueA_wrapper proc
    jmp qword ptr [g_version_procs + 120]
VerQueryValueA_wrapper endp
VerQueryValueW_wrapper proc
    jmp qword ptr [g_version_procs + 128]
VerQueryValueW_wrapper endp
end

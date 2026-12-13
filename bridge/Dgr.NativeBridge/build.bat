@echo off
setlocal

where cl >nul 2>nul
if not errorlevel 1 goto :vc_ready

set "VCVARS="
set "VS_INST="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
  "%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath > "%TEMP%\dgr_vswhere.tmp" 2>nul
  set /p VS_INST=<"%TEMP%\dgr_vswhere.tmp"
  del /q "%TEMP%\dgr_vswhere.tmp" >nul 2>nul
)
if defined VS_INST if exist "%VS_INST%\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%VS_INST%\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS if exist "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS if exist "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS if exist "C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS if exist "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS (
  echo ERROR: Visual Studio C++ x64 build tools not found.
  exit /b 1
)
call "%VCVARS%" || exit /b 1

:vc_ready
set "DGR_VERSION="
set /p DGR_VERSION=<"%~dp0..\..\src\bridge-version.txt"
if not defined DGR_VERSION exit /b 1
if not exist "%~dp0build" mkdir "%~dp0build"
pushd "%~dp0build"
rc /nologo /d DGR_BRIDGE_VERSION=\"%DGR_VERSION%\" /d DGR_VERSION_TUPLE=%DGR_VERSION:.=,%,0 /fo bridge_version.res ..\src\bridge_version.rc || exit /b 1
ml64 /nologo /c /Fo proxy_x64.obj ..\src\proxy_x64.asm || exit /b 1
cl /nologo /O2 /MT /W3 /I..\third_party\minhook\include /c ^
  ..\third_party\minhook\src\buffer.c ^
  ..\third_party\minhook\src\hook.c ^
  ..\third_party\minhook\src\trampoline.c ^
  ..\third_party\minhook\src\hde\hde64.c || exit /b 1
if /i "%~1"=="test" (
  cl /nologo /O2 /EHsc /std:c++17 /utf-8 /MT /W3 /DDGR_BRIDGE_VERSION=\"%DGR_VERSION%\" /I..\third_party\minhook\include ^
    ..\tests\stage_tests.cpp buffer.obj hook.obj trampoline.obj hde64.obj user32.lib /Fe:stage_tests.exe || exit /b 1
  stage_tests.exe || exit /b 1
  popd
  exit /b 0
)
cl /nologo /O2 /EHsc /std:c++17 /utf-8 /MT /W3 /DDGR_BRIDGE_VERSION=\"%DGR_VERSION%\" /I..\third_party\minhook\include /c ^
  ..\src\proxy.cpp ^
  ..\src\ue5_bridge.cpp ^
  ..\src\clr_host.cpp ^
  ..\src\dllmain.cpp || exit /b 1
link /nologo /DLL /OUT:version.dll ^
  dllmain.obj proxy.obj proxy_x64.obj bridge_version.res ^
  ue5_bridge.obj clr_host.obj ^
  buffer.obj hook.obj trampoline.obj hde64.obj ^
  kernel32.lib user32.lib || exit /b 1
popd

REM Clear Platform=x64 injected by vcvars64.bat so MSBuild outputs to bin\Release\net8.0\ (PlatformTarget=x64 in csproj still emits x64)
set "Platform="
dotnet build "%~dp0..\Dgr.InProcessHost\Dgr.InProcessHost.csproj" -c Release || exit /b 1
if not exist "%~dp0package\dgr_bridge" mkdir "%~dp0package\dgr_bridge"
copy /Y "%~dp0build\version.dll" "%~dp0package\version.dll" > nul || exit /b 1
copy /Y "%~dp0..\Dgr.InProcessHost\bin\Release\net8.0\Dgr.InProcessHost.dll" "%~dp0package\dgr_bridge\" > nul || exit /b 1
copy /Y "%~dp0..\Dgr.InProcessHost\bin\Release\net8.0\Dgr.InProcessHost.runtimeconfig.json" "%~dp0package\dgr_bridge\" > nul || exit /b 1
copy /Y "%~dp0..\Dgr.InProcessHost\bin\Release\net8.0\Dgr.InProcessHost.deps.json" "%~dp0package\dgr_bridge\" > nul || exit /b 1
copy /Y "%~dp0..\Dgr.InProcessHost\bin\Release\net8.0\Dgr.Ue5Probe.dll" "%~dp0package\dgr_bridge\" > nul || exit /b 1
copy /Y "%~dp0..\Dgr.InProcessHost\bin\Release\net8.0\Dgr.Solver.dll" "%~dp0package\dgr_bridge\" > nul || exit /b 1

echo BUILD OK: DGR v%DGR_VERSION% %~dp0package\version.dll + dgr_bridge\

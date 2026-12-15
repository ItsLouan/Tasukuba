@echo off
setlocal
pushd "%~dp0" || exit /b 1

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "VSINSTALL="
if exist "%VSWHERE%" for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSINSTALL=%%I"
if not defined VSINSTALL (
    echo Visual Studio C++ x64 Build Tools not found.
    popd
    exit /b 1
)
call "%VSINSTALL%\VC\Auxiliary\Build\vcvarsall.bat" x64 || goto failed

if exist "publish" rmdir /s /q "publish"
mkdir "publish\app" || goto failed

dotnet publish Tasukuba.csproj -c Release -o "publish\app" --nologo || goto failed
powershell -NoProfile -ExecutionPolicy Bypass -Command "Compress-Archive -Path 'publish\app\*' -DestinationPath 'publish\TasukubaPayload.zip' -CompressionLevel Optimal" || goto failed

rc.exe /nologo /fo "publish\TasukubaSetup.res" "installer\TasukubaSetup.rc" || goto failed
cl.exe /nologo /c /std:c++20 /utf-8 /O1 /MT /GS /guard:cf /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN /DNOMINMAX /Fo"publish\TasukubaSetup.obj" "installer\TasukubaSetup.cpp" || goto failed
link.exe /nologo /MACHINE:X64 /SUBSYSTEM:WINDOWS /OPT:REF,ICF /DYNAMICBASE /HIGHENTROPYVA /NXCOMPAT /GUARD:CF /OUT:"publish\Tasukuba-v1.0.0-Setup.exe" "publish\TasukubaSetup.obj" "publish\TasukubaSetup.res" || goto failed

for %%F in ("publish\Tasukuba-v1.0.0-Setup.exe") do echo Built Setup: %%~fF ^(%%~zF bytes^)
popd
exit /b 0

:failed
popd
exit /b 1

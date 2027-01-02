@echo off
rem Builds NovaStart.exe next to this file (needs the C++ build tools of Visual Studio). Without it the dock uses its own, slower start screen.
cd /d "%~dp0"
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -products * -latest -property installationPath`) do call "%%i\VC\Auxiliary\Build\vcvars64.bat" >nul
if not exist obj mkdir obj
rc /nologo /fo obj\NovaStart.res NovaStart.rc || exit /b 1
cl /nologo /std:c++17 /O2 /MT /EHsc /W3 /utf-8 /Foobj\ /FeNovaStart.exe NovaStart.cpp obj\NovaStart.res /link /SUBSYSTEM:WINDOWS /MANIFEST:NO user32.lib gdi32.lib gdiplus.lib dwmapi.lib shell32.lib || exit /b 1

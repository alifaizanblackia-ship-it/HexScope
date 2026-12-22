@echo off
rem Builds native\build\AsmCore.dll from asmcore.asm with Microsoft MASM (ml64).
rem Needs Visual Studio (or Build Tools) with "Desktop development with C++".
rem Works from a normal Command Prompt: it finds Visual Studio and sets up ml64 itself.
setlocal
set "HERE=%~dp0"
if not exist "%HERE%build" mkdir "%HERE%build"

rem Already in a Developer Command Prompt?
where ml64 >nul 2>nul && goto :build

rem Otherwise ask the Visual Studio installer where Visual Studio is.
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto :novs
set "VSDIR="
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSDIR=%%i"
if not defined VSDIR goto :novs
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul
where ml64 >nul 2>nul || goto :novs

:build
rem /c: assemble only   /Cp: keep the case of names   /Zi: debug info
ml64 /nologo /c /Cp /Zi /Fo "%HERE%build\asmcore.obj" "%HERE%asmcore.asm" || exit /b 1
rem /DLL /NOENTRY: a DLL without start-up code (it needs no C runtime)
link /nologo /DLL /NOENTRY /MACHINE:X64 /DEBUG /DEF:"%HERE%asmcore.def" /OUT:"%HERE%build\AsmCore.dll" "%HERE%build\asmcore.obj" || exit /b 1
echo built %HERE%build\AsmCore.dll
exit /b 0

:novs
echo error: ml64 (MASM) not found. Install Visual Studio with the "Desktop development with C++" workload. 1>&2
exit /b 1

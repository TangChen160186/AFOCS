@echo off
setlocal

if /i not "%~1"=="Debug" if /i not "%~1"=="Release" (
    echo Usage: Build.cmd Debug^|Release
    exit /b 2
)
set "CONFIGURATION=%~1"

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" (
    echo Visual Studio Installer was not found. Install Visual Studio with MSBuild and the C++ x64 build tools.
    exit /b 1
)

for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSINSTALLDIR=%%i"
if not defined VSINSTALLDIR (
    echo A Visual Studio installation with MSBuild and the C++ x64 build tools was not found.
    exit /b 1
)

set "MSBUILD_EXE=%VSINSTALLDIR%\MSBuild\Current\Bin\MSBuild.exe"
if not exist "%MSBUILD_EXE%" (
    echo MSBuild was not found: "%MSBUILD_EXE%"
    exit /b 1
)

pushd "%~dp0"
if errorlevel 1 exit /b 1

"%MSBUILD_EXE%" "build.xml" /target:Build /property:Configuration=%CONFIGURATION% /property:Platform=x64 /verbosity:minimal
set "BUILD_EXIT=%ERRORLEVEL%"

popd
if not "%BUILD_EXIT%"=="0" exit /b %BUILD_EXIT%

echo %CONFIGURATION% build completed successfully.
exit /b 0

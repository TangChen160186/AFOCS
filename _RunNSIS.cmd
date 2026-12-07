@echo off
setlocal
pushd "%~dp0"
if errorlevel 1 exit /b 1

set "NSIS_COMPILER=%ProgramFiles(x86)%\NSIS\makensis.exe"
if not exist "%NSIS_COMPILER%" (
    echo NSIS compiler not found: "%NSIS_COMPILER%"
    popd
    exit /b 1
)

"%NSIS_COMPILER%" "AppSetup.nsi"
set "NSIS_EXIT=%ERRORLEVEL%"

popd
if not "%NSIS_EXIT%"=="0" exit /b %NSIS_EXIT%
exit /b 0
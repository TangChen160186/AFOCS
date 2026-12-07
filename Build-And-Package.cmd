@echo off
setlocal

call "%~dp0Build-Release.cmd"
if errorlevel 1 (
    echo Release build failed. Packaging was not started.
    exit /b 1
)

call "%~dp0_RunNSIS.cmd"
if errorlevel 1 (
    echo NSIS packaging failed.
    exit /b 1
)

echo Release build and packaging completed successfully.
exit /b 0

pause
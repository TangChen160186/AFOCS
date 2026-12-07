@echo off
call "%~dp0Build.cmd" Debug
exit /b %ERRORLEVEL%

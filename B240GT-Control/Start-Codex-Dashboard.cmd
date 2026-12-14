@echo off
setlocal
set "B240GT_START_TARGET=%~dp0publish\B240GT-Control.exe"
if exist "%~dp0B240GT-Control.exe" set "B240GT_START_TARGET=%~dp0B240GT-Control.exe"
start "Codex Dashboard" /min "%B240GT_START_TARGET%" --dashboard

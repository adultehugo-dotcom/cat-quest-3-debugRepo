@echo off
setlocal
chcp 65001 >nul 2>&1
title Les Chroniques de Felingard
cd /d "%~dp0"

set "PS_EXE=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS_EXE%" set "PS_EXE=powershell"

"%PS_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-and-play.ps1" %*
if errorlevel 1 goto :launch_error
exit /b 0

:launch_error
echo.
echo [ERREUR] Le lancement a rencontre un probleme.
echo Consultez le journal detaille dans : native\build\last-build.log
pause
exit /b 1

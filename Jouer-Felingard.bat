@echo off
setlocal
title Les Chroniques de Felingard
cd /d "%~dp0"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-and-play.ps1"
if errorlevel 1 (
    echo.
    echo [ERREUR] Le lancement a rencontre un probleme.
    echo Consultez le journal detaille dans : native\build\last-build.log
    pause
    exit /b 1
)
exit /b 0

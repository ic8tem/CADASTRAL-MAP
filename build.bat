@echo off
rem Compila CADASTRAL-MAP e crea l'installatore (richiede .NET 10 SDK e Inno Setup 6)
setlocal
cd /d "%~dp0"
set VERSIONE=1.0.11
if not "%~1"=="" set VERSIONE=%~1
echo Compilazione di CADASTRAL-MAP %VERSIONE%...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Recurse | Unblock-File"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Version %VERSIONE%
if errorlevel 1 (
  echo.
  echo *** Compilazione NON riuscita: copia il testo in rosso e invialo. ***
) else (
  echo.
  echo Installatore pronto in installer\Output\CADASTRAL-MAP-Setup-%VERSIONE%.exe
  explorer "%~dp0installer\Output"
)
echo.
pause

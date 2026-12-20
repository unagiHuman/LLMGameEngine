@echo off
rem The engine command of an installed SDK: runs engine.ps1 in PowerShell 7 (pwsh).
setlocal EnableDelayedExpansion
set "ENGINE_PWSH=pwsh.exe"
where pwsh.exe >nul 2>nul || (if exist "%ProgramFiles%\PowerShell\7\pwsh.exe" (set "ENGINE_PWSH=%ProgramFiles%\PowerShell\7\pwsh.exe") else (echo ENGINE_PWSH_MISSING: PowerShell 7 is not installed. Next: run install.bat again, or install it from https://aka.ms/powershell & exit /b 1))
"%ENGINE_PWSH%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0engine.ps1" %* & exit /b !ERRORLEVEL!

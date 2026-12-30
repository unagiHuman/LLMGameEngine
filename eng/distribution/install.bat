@echo off
rem Installs the engine SDK from the package in this folder. Runs install.ps1 in Windows PowerShell 5.1 (part of Windows).
rem   install.bat                 install (asks before installing anything else or changing PATH)
rem   install.bat -WhatIf         only check this PC and say what would be installed
rem   install.bat -InstallDir D:\EngineSdk   another folder (keep it short)
rem   install.bat -NativeAot      also install windows-native ZIP beside this file and offer C++ tools
rem   install.bat -Uninstall      remove the SDK
setlocal
rem PowerShell 7 started from a pwsh window passes its module path; Windows PowerShell then misses its own modules.
set "PSModulePath="
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
set "ENGINE_INSTALL_EXIT=%ERRORLEVEL%"
if not "%ENGINE_INSTALL_EXIT%"=="0" echo install.bat: failed (exit %ENGINE_INSTALL_EXIT%). The lines above name the reason and the next step.
exit /b %ENGINE_INSTALL_EXIT%

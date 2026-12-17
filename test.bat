@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_EXE=dotnet"
if exist "%LOCALAPPDATA%\TmpSectorEditorTools\dotnet\dotnet.exe" set "DOTNET_EXE=%LOCALAPPDATA%\TmpSectorEditorTools\dotnet\dotnet.exe"
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "DOTNET_EXE=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
"%DOTNET_EXE%" run --project "CSharp\TmpSectorEditor.Tests" -c Release -- %*
if errorlevel 1 exit /b 1

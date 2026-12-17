@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_EXE=dotnet"
if exist "%LOCALAPPDATA%\TmpSectorEditorTools\dotnet\dotnet.exe" set "DOTNET_EXE=%LOCALAPPDATA%\TmpSectorEditorTools\dotnet\dotnet.exe"
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "DOTNET_EXE=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
"%DOTNET_EXE%" publish "CSharp\TmpSectorEditor\TmpSectorEditor.csproj" -c Release -o "%~dp0dist-pending" --nologo
if errorlevel 1 (
    echo Build failed. Install the .NET 10 SDK and retry.
    pause
    exit /b 1
)

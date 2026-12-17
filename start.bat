@echo off
setlocal
cd /d "%~dp0"
if not exist "%~dp0dist\TmpSectorEditor.exe" if not exist "%~dp0dist-pending\TmpSectorEditor.exe" (
    call "%~dp0build.bat"
    if errorlevel 1 exit /b 1
)
if exist "%~dp0dist-pending\TmpSectorEditor.exe" (
    robocopy "%~dp0dist-pending" "%~dp0dist" /E /R:0 /W:0 /NFL /NDL /NJH /NJS >nul
    if errorlevel 8 (
        echo Close the running editor and launch start.bat again to apply the update.
        pause
        exit /b 1
    )
)
start "" /D "%~dp0dist" "%~dp0dist\TmpSectorEditor.exe" %*

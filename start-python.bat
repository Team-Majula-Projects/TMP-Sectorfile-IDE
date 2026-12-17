@echo off
cd /d "%~dp0LegacyPython"
python main.py
if errorlevel 1 pause

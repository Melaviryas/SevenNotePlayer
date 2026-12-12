@echo off
cd /d "%~dp0"
start "" /wait "%~dp0SevenNotePlayer.exe" --self-test
if exist "%~dp0self-test-results.txt" type "%~dp0self-test-results.txt"
pause

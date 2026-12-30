@echo off
rem Runs the game in booth mode and starts it again if it ever stops.
rem Staff exit: Ctrl+Shift+Q in the game, or close this window first.
title Radian Tower Stacker booth
cd /d "%~dp0"
if not exist RadianTowerStacker.exe (
  echo Keep this file in the same folder as RadianTowerStacker.exe.
  pause
  exit /b 1
)
:again
start "" /wait RadianTowerStacker.exe -booth %*
if %errorlevel%==42 exit /b 0
ping -n 3 127.0.0.1 >nul
goto again

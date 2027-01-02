@echo off
cd /d "%~dp0"
title Papers, Please guests
rem The download has its own Node. Without that, one that is installed: Windows may not know where it is
set "PATH=%~dp0;%PATH%;E:\nodejs;%ProgramFiles%\nodejs"
where node >nul 2>nul || echo Node is not installed. Get it from https://nodejs.org
node bot.js
pause

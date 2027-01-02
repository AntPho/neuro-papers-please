@echo off
cd /d "%~dp0"
rem Windows may not know where Node is, so these folders are tried too
set "PATH=%PATH%;E:\nodejs;%ProgramFiles%\nodejs"
where node >nul 2>nul || echo Node is not installed. Get it from https://nodejs.org
node bot.js
pause

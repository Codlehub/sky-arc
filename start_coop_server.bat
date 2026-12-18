@echo off
chcp 65001 >nul
cd /d "%~dp0"
title Sky Arc 2D - co-op server
node server\coop_server.js
pause

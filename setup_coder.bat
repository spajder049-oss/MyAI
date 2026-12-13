@echo off
title Akvin - coding model
cd /d "%~dp0"
echo Which coding model? (bigger = writes better code, needs more memory)
echo   1 - up to 8 GB     qwen2.5-coder:3b
echo   2 - 8 to 12 GB     qwen2.5-coder:7b
echo   3 - 16 GB          qwen2.5-coder:14b
echo   4 - 24 GB or more  qwen2.5-coder:32b
choice /c 1234 /n /m "Your choice (1-4): "
if errorlevel 4 set C=qwen2.5-coder:32b& goto go
if errorlevel 3 set C=qwen2.5-coder:14b& goto go
if errorlevel 2 set C=qwen2.5-coder:7b& goto go
set C=qwen2.5-coder:3b
:go
echo Downloading %C% ...
ollama pull %C%
echo.
echo Done. Akvin uses it automatically for code and for the Agent window.
pause

@echo off
title Akvin - smarter model
cd /d "%~dp0"
echo Which memory does your PC have? (video card VRAM, or RAM if no video card)
echo   1 - up to 8 GB      (gemma3:4b, fast, simpler)
echo   2 - 12 to 16 GB     (gemma3:12b, noticeably smarter)
echo   3 - 24 GB or more   (gemma3:27b, the smartest of this family)
choice /c 123 /n /m "Your choice (1/2/3): "
if errorlevel 3 set M=gemma3:27b& goto go
if errorlevel 2 set M=gemma3:12b& goto go
set M=gemma3:4b
:go
>model.txt echo %M%
echo Downloading %M% ...
ollama pull %M%
echo.
echo Done. Now run start_myai.bat: akvin1.0 will be rebuilt on %M%.
pause

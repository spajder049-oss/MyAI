@echo off
title Akvin
cd /d "%~dp0"

rem Look for the project: here, then in subfolders (handles wrong placement / nested folders)
if exist MyAI.csproj goto found
for /d %%D in (*) do if exist "%%D\MyAI.csproj" cd /d "%%D"
if exist MyAI.csproj goto found
for /d %%D in (*) do for /d %%E in ("%%D\*") do if exist "%%E\MyAI.csproj" cd /d "%%E"
if exist MyAI.csproj goto found
goto noproject

:found
rem Model to download (change to gemma3:12b etc. if your PC is powerful)
set MODEL=gemma3:4b
if exist model.txt set /p MODEL=<model.txt

dotnet --list-sdks 2>nul | find "10." >nul
if errorlevel 1 goto nodotnet
where ollama >nul 2>&1
if errorlevel 1 goto noollama

ollama list >nul 2>&1
if not errorlevel 1 goto ollama_ok
echo Starting Ollama...
start "" /min ollama serve
timeout /t 6 /nobreak >nul
:ollama_ok

ollama list | find "nomic-embed-text" >nul
if errorlevel 1 echo Downloading memory model, first time only...
if errorlevel 1 ollama pull nomic-embed-text

ollama list | find "%MODEL%" >nul
if errorlevel 1 echo Downloading %MODEL%, first time only, may take several minutes...
if errorlevel 1 ollama pull %MODEL%

echo Updating akvin1.0 from %MODEL%...
(echo FROM %MODEL%) > Modelfile.tmp
type Modelfile.body >> Modelfile.tmp
ollama create akvin1.0 -f Modelfile.tmp

echo Starting Akvin from: %cd%
dotnet run -c Release
echo.
echo Akvin has stopped. If there was an error above, copy the text and send it to me.
pause
goto :eof

:noproject
echo MyAI.csproj not found.
echo This file is here: %~dp0
echo 1. Extract the ZIP fully first (right click - Extract All). Do not run it from inside the ZIP.
echo 2. Put start_myai.bat in the same folder as MyAI.csproj and run it again.
pause
goto :eof

:nodotnet
echo .NET 10 SDK not found. The Runtime alone is not enough, you need the SDK.
echo Opening the download page.
start https://dotnet.microsoft.com/download
pause
goto :eof

:noollama
echo Ollama not found. Opening the download page.
echo Install Ollama, then run this file again.
start https://ollama.com/download
pause
goto :eof

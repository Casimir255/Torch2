@echo off
echo Starting Torch2 Web UI (Debug)...

REM Run the application in Debug mode
dotnet run --launch-profile "https" --configuration Debug

echo Application exited.
pause
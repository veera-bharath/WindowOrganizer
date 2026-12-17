@echo off
setlocal
if exist "%~dp0windows-organizer.exe" (
    start "" "%~dp0windows-organizer.exe"
    exit /b 0
)
dotnet run --project "%~dp0src\WindowOrganizer\WindowOrganizer.csproj"

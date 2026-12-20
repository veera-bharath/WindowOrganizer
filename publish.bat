@echo off
setlocal
set "PROJECT_DIR=%~dp0"
set "PUBLISH_DIR=%PROJECT_DIR%publish"
if not defined APP_VERSION if exist "%PROJECT_DIR%VERSION" set /p APP_VERSION=<"%PROJECT_DIR%VERSION"
if not defined ISCC set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"

if not exist "%PUBLISH_DIR%" mkdir "%PUBLISH_DIR%"
dotnet publish "%PROJECT_DIR%src\WindowOrganizer\WindowOrganizer.csproj" --configuration Release --runtime win-x64 --self-contained true --property:PublishSingleFile=true --property:IncludeNativeLibrariesForSelfExtract=true --output "%PUBLISH_DIR%"
if errorlevel 1 exit /b 1

copy /Y "%PROJECT_DIR%src\WindowOrganizer\default-profiles.json" "%PUBLISH_DIR%\default-profiles.json" >nul
if errorlevel 1 exit /b 1

copy /Y "%PROJECT_DIR%WindowOrganizer.bat" "%PUBLISH_DIR%\WindowOrganizer.bat" >nul
if errorlevel 1 exit /b 1

if not exist "%ISCC%" (
    echo Inno Setup 6 is required to build the installer.
    echo Install it from https://jrsoftware.org/isinfo.php or set ISCC to the compiler path.
    exit /b 1
)

if defined APP_VERSION (
    "%ISCC%" /Qp /DAppVersion=%APP_VERSION% "%PROJECT_DIR%WindowOrganizer.iss"
) else (
    "%ISCC%" /Qp "%PROJECT_DIR%WindowOrganizer.iss"
)
if errorlevel 1 exit /b 1

if exist "%PUBLISH_DIR%\windows-organizer.dll" del /Q "%PUBLISH_DIR%\windows-organizer.dll"
if exist "%PUBLISH_DIR%\windows-organizer.deps.json" del /Q "%PUBLISH_DIR%\windows-organizer.deps.json"
if exist "%PUBLISH_DIR%\windows-organizer.runtimeconfig.json" del /Q "%PUBLISH_DIR%\windows-organizer.runtimeconfig.json"
if exist "%PUBLISH_DIR%\windows-organizer.pdb" del /Q "%PUBLISH_DIR%\windows-organizer.pdb"
if exist "%PUBLISH_DIR%\profiles.json" del /Q "%PUBLISH_DIR%\profiles.json"

echo Built the Window Organizer app and installer in "%PUBLISH_DIR%"
exit /b 0

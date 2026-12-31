@echo off
rem Network Scanner: setup for Windows. Double-click for the menu, or name what you want: setup.bat app | build | shortcuts
rem It prepares what is needed the first time. The GitHub release is built with: setup.bat build
setlocal
cd /d "%~dp0"
set "DO=%~1"
if defined DO goto :go
echo.
echo   Network Scanner
echo.
echo     1. Start app
echo     2. Build .exe
echo     3. Add to Start menu and desktop
echo.
choice /c 123Q /n /m "  Pick a number, or Q to quit: "
if errorlevel 4 exit /b 0
if errorlevel 3 set "DO=shortcuts" & goto :go
if errorlevel 2 set "DO=build" & goto :go
if errorlevel 1 set "DO=app" & goto :go
:go
call :dispatch %2
set RC=%errorlevel%
rem a double-clicked window must not vanish before the problem can be read
if not "%RC%"=="0" if "%~1"=="" if not defined CI (
    echo.
    echo Something did not work. The messages above say why.
    pause
)
exit /b %RC%

:dispatch
set "DO=%DO:-=_%"
if /i "%DO%"=="app" goto :do_app
if /i "%DO%"=="build" goto :do_build
if /i "%DO%"=="shortcuts" goto :do_shortcuts
echo Use: setup.bat app | build | shortcuts
exit /b 2

:do_app
if not exist "publish\NetworkScanner.exe" call :build
if not exist "publish\NetworkScanner.exe" exit /b 1
start "" "publish\NetworkScanner.exe"
exit /b 0

:do_build
call :build %1
set RC=%errorlevel%
exit /b %RC%

:do_shortcuts
goto :shortcuts

:shortcuts
if not exist "publish\NetworkScanner.exe" call :build
if not exist "publish\NetworkScanner.exe" exit /b 1
set "TARGET=%~dp0publish\NetworkScanner.exe"
set "ARGS="
powershell -NoProfile -Command "$w = New-Object -ComObject WScript.Shell; $to = if ($env:SETUP_SHORTCUT_DIR) { $env:SETUP_SHORTCUT_DIR } else { $null }; foreach ($p in 'Programs','Desktop') { $f = if ($to) { $to } else { [Environment]::GetFolderPath($p) }; $l = $w.CreateShortcut((Join-Path $f 'Network Scanner.lnk')); $l.TargetPath = $env:TARGET; $l.Arguments = $env:ARGS; $l.WorkingDirectory = (Get-Location).Path; $l.Save() }; 'Shortcuts added: Start menu and desktop'"
if not defined CI pause
exit /b 0

rem ---- build the program ----
:build
rem Builds NetworkScanner.exe: one self-contained file, no .NET install needed to run it.
rem Requires the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0

setlocal
cd /d "%~dp0"

rem -- the .NET 10 SDK: if it is missing, offer to install it with winget --
dotnet --list-sdks 2>nul | findstr /b "10." >nul
if errorlevel 1 if not defined CI (
    echo The .NET 10 SDK was not found.
    choice /m "Install it now with winget"
    if not errorlevel 2 winget install -e --id Microsoft.DotNet.SDK.10 --accept-package-agreements --accept-source-agreements
    set "PATH=%ProgramFiles%\dotnet;%PATH%"
)


where dotnet >nul 2>&1
if errorlevel 1 (
    echo The .NET 10 SDK was not found. Install it from:
    echo   https://dotnet.microsoft.com/download/dotnet/10.0
    if not defined CI pause
    exit /b 1
)

echo Building Network Scanner (Release, self-contained single file)...
dotnet publish NetworkScanner\NetworkScanner.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=none ^
    -o publish -nologo -v quiet
if errorlevel 1 (
    echo.
    echo Build failed.
    if not defined CI pause
    exit /b 1
)

copy /y publish\NetworkScanner.exe NetworkScanner.exe >nul
echo.
echo Done: %cd%\NetworkScanner.exe
endlocal
exit /b %errorlevel%

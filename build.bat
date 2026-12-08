@echo off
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

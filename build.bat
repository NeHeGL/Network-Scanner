@echo off
rem Builds NetworkScanner.exe: one self-contained file, no .NET install needed to run it.
rem Requires the .NET 9 SDK: https://dotnet.microsoft.com/download/dotnet/9.0

setlocal
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo The .NET 9 SDK was not found. Install it from:
    echo   https://dotnet.microsoft.com/download/dotnet/9.0
    pause
    exit /b 1
)

echo Building Network Scanner (Release, self-contained single file)...
dotnet publish NetworkScanner\NetworkScanner.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeAllContentForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=none ^
    -o publish -nologo -v quiet
if errorlevel 1 (
    echo.
    echo Build failed.
    pause
    exit /b 1
)

copy /y publish\NetworkScanner.exe NetworkScanner.exe >nul
echo.
echo Done: %cd%\NetworkScanner.exe
endlocal

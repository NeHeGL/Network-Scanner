# Usage: .\Run.ps1          build and run
#        .\Run.ps1 -Demo    run with made-up devices (safe for screenshots)
param([switch]$Demo)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Join-Path $root "NetworkScanner\NetworkScanner.csproj"
$exe = Join-Path $root "NetworkScanner\bin\Release\net10.0-windows\NetworkScanner.exe"

dotnet build $project -c Release | Out-Null
$launchArgs = @()
if ($Demo) { $launchArgs += "--demo" }
if ($launchArgs.Count -gt 0) {
    Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe -Parent) -ArgumentList $launchArgs
} else {
    Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe -Parent)
}
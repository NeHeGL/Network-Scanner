# Re-download IEEE OUI CSV and rebuild oui-vendors.json (run occasionally).
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$csv = Join-Path $here "oui.csv"
$json = Join-Path $here "oui-vendors.json"
$uri = "https://standards-oui.ieee.org/oui/oui.csv"

Invoke-WebRequest -Uri $uri -OutFile $csv -UseBasicParsing
$map = [ordered]@{}
Import-Csv $csv | ForEach-Object {
    $k = ($_.Assignment -replace '[^0-9A-Fa-f]', '').ToUpper()
    if ($k.Length -eq 6) {
        $name = $_.'Organization Name'.Trim()
        if ($name -and $name -ne 'Private') { $map[$k] = $name }
    }
}
@{ ByPrefix = $map } | ConvertTo-Json -Depth 3 -Compress | Set-Content $json -Encoding UTF8
Write-Host "Wrote $($map.Count) vendors to $json"
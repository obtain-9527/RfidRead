# RfidReads MSI packaging via WiX Toolset v4
# Prereq: dotnet tool install --global wix   (WiX v4 CLI)
# Usage:  powershell -ExecutionPolicy Bypass -File build-msi.ps1
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

Write-Host "=== [1/3] dotnet publish (self-contained win-x64) ===" -ForegroundColor Cyan
if (Test-Path "$root\publish") { Remove-Item "$root\publish" -Recurse -Force }
dotnet publish "$root\RfidReads\RfidReads.csproj" -c Release -r win-x64 --self-contained true -o "$root\publish"
if ($LASTEXITCODE -ne 0) { Write-Error "dotnet publish failed"; exit 1 }
if (-not (Test-Path "$root\publish\RfidReads.exe")) { Write-Error "publish output missing RfidReads.exe"; exit 1 }

Write-Host "=== [2/3] locate wix CLI ===" -ForegroundColor Cyan
if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    Write-Host "wix CLI not found. Please install WiX v4 toolset first:" -ForegroundColor Yellow
    Write-Host "  dotnet tool install --global wix" -ForegroundColor Yellow
    exit 1
}

Write-Host "=== [3/3] build MSI ===" -ForegroundColor Cyan
dotnet build "$root\installer\wix\RfidReads.wixproj" -c Release
if ($LASTEXITCODE -ne 0) { Write-Error "wix build failed"; exit 1 }

$msi = Get-ChildItem "$root\installer\wix\bin\Release" -Recurse -Filter "RfidReads-Setup-*.msi" | Select-Object -First 1
if ($msi) {
    Write-Host "DONE -> $($msi.FullName)" -ForegroundColor Green
    Write-Host ("SIZE_MB=" + [math]::Round($msi.Length / 1MB))
}

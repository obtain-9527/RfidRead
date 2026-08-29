# RfidReads one-click packaging script: dotnet publish + Inno Setup compile
# Usage: powershell -ExecutionPolicy Bypass -File build-installer.ps1
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

Write-Host "=== [1/3] dotnet publish (self-contained win-x64) ===" -ForegroundColor Cyan
if (Test-Path "$root\publish") { Remove-Item "$root\publish" -Recurse -Force }
dotnet publish "$root\RfidReads\RfidReads.csproj" -c Release -r win-x64 --self-contained true -o "$root\publish"
if ($LASTEXITCODE -ne 0) { Write-Error "dotnet publish failed"; exit 1 }
if (-not (Test-Path "$root\publish\RfidReads.exe")) { Write-Error "publish output missing RfidReads.exe"; exit 1 }

Write-Host "=== [2/3] locate ISCC.exe (Inno Setup 6) ===" -ForegroundColor Cyan
$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    Write-Host "ISCC.exe not found. Please install Inno Setup 6 first:" -ForegroundColor Yellow
    Write-Host "  winget install JRSoftware.InnoSetup" -ForegroundColor Yellow
    Write-Host "  or download: https://jrsoftware.org/isdl.php" -ForegroundColor Yellow
    exit 1
}

Write-Host "=== [3/3] compile installer ===" -ForegroundColor Cyan
& $iscc "$root\installer\RfidReads-installer.iss"
if ($LASTEXITCODE -ne 0) { Write-Error "ISCC compile failed"; exit 1 }

$setup = Get-ChildItem "$root\installer\output\RfidReads-Setup-*.exe" | Select-Object -First 1
if ($setup) {
    Write-Host "DONE -> $($setup.FullName)" -ForegroundColor Green
    Write-Host ("SIZE_MB=" + [math]::Round($setup.Length / 1MB))
}

param(
    [string]$Version = "1.0.0",
    [switch]$FrameworkDependent,
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $root "dist"
$stageDir = Join-Path $distDir "_stage"
$portableStageDir = Join-Path $distDir "_portable_stage"
$portableDir = Join-Path $distDir "TouchMeNot-$Version-win-x64-portable"
$portableZip = Join-Path $distDir "TouchMeNot-$Version-win-x64-portable.zip"
$installerPayload = Join-Path $root "Installer\payload.zip"
$setupOutDir = Join-Path $distDir "_setup_publish"
$setupExe = Join-Path $distDir "TouchMeNot-$Version-win-x64-setup.exe"
$nugetConfig = Join-Path $root "nuget.config"

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }

Write-Host "Cleaning previous staging outputs..."
foreach ($p in @($stageDir, $portableStageDir, $portableZip, $installerPayload, $setupOutDir, $setupExe)) {
    if (Test-Path $p) { Remove-Item -LiteralPath $p -Recurse -Force }
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

Write-Host "1/4 Publishing TouchMeNot (win-x64, self-contained=$selfContained)..."
if ($NoRestore) {
    & dotnet publish (Join-Path $root "TouchMeNot.csproj") -c Release -r win-x64 --self-contained $selfContained -p:DebugType=None -p:DebugSymbols=false --no-restore -o $stageDir
} else {
    & dotnet publish (Join-Path $root "TouchMeNot.csproj") -c Release -r win-x64 --self-contained $selfContained -p:DebugType=None -p:DebugSymbols=false --configfile $nugetConfig -o $stageDir
}
if ($LASTEXITCODE -ne 0) { throw "TouchMeNot publish failed" }

Write-Host "2/4 Packaging Portable archive..."
Copy-Item -Path $stageDir -Destination $portableStageDir -Recurse -Force
Set-Content -Path (Join-Path $portableStageDir "portable.mode") -Value "portable" -NoNewline
[System.IO.Compression.ZipFile]::CreateFromDirectory($portableStageDir, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# Refresh unpacked portable folder if it is not currently in use
try {
    if (Test-Path $portableDir) { Remove-Item -LiteralPath $portableDir -Recurse -Force -ErrorAction Stop }
    Copy-Item -Path $portableStageDir -Destination $portableDir -Recurse -Force
} catch {
    Write-Warning "Skipped refreshing unpacked folder '$portableDir' because files are currently in use. Fresh archive is at '$portableZip'."
}

Write-Host "3/4 Preparing Setup payload and publishing single-file Setup.exe..."
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $installerPayload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

if ($NoRestore) {
    & dotnet publish (Join-Path $root "Installer\TouchMeNot.Setup.csproj") -c Release -r win-x64 --self-contained $selfContained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false --no-restore -o $setupOutDir
} else {
    & dotnet publish (Join-Path $root "Installer\TouchMeNot.Setup.csproj") -c Release -r win-x64 --self-contained $selfContained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false --configfile $nugetConfig -o $setupOutDir
}
if ($LASTEXITCODE -ne 0) { throw "TouchMeNot.Setup publish failed" }

Copy-Item -Path (Join-Path $setupOutDir "TouchMeNot-Setup.exe") -Destination $setupExe -Force

Write-Host "4/4 Cleaning staging files..."
Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $portableStageDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $setupOutDir -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $installerPayload -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Host "Done!"
Write-Host "  Portable folder : $portableDir"
Write-Host "  Portable zip    : $portableZip"
Write-Host "  Setup installer : $setupExe"

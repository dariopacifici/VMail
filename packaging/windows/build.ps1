# Crea i pacchetti Windows di VMail:
#   dist\VMail-<versione>-win-<arch>.zip            (versione portatile)
#   dist\VMail-Setup-<versione>-win-<arch>.exe      (installer, richiede Inno Setup 6: winget install JRSoftware.InnoSetup)
# Uso: powershell -ExecutionPolicy Bypass -File packaging\windows\build.ps1 [-Arch x64|arm64] [-Version 1.1.0]
param(
    [ValidateSet("x64", "arm64")] [string] $Arch = "x64",
    [string] $Version = ""
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\..\.."
if (-not $Version) {
    $Version = ([xml](Get-Content "$root\src\VMail\VMail.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$out = "$root\dist\win-$Arch"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

Write-Host "-> dotnet publish (win-$Arch, $Version)"
dotnet publish "$root\src\VMail\VMail.csproj" -c Release -r "win-$Arch" --self-contained true `
    -p:Version=$Version -p:DebugType=none -o $out --nologo -v quiet
if ($LASTEXITCODE) { throw "dotnet publish non riuscito" }

$zip = "$root\dist\VMail-$Version-win-$Arch.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
Write-Host "OK $zip"

$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    Write-Warning "Inno Setup 6 non trovato: creato solo lo zip. Installa con: winget install JRSoftware.InnoSetup"
    exit 0
}
& $iscc /Q "/DAppVersion=$Version" "/DSourceDir=$out" "/DArch=$Arch" "$PSScriptRoot\vmail.iss"
if ($LASTEXITCODE) { throw "iscc non riuscito" }
Write-Host "OK $root\dist\VMail-Setup-$Version-win-$Arch.exe"

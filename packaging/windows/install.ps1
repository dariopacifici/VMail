# Installa VMail dai sorgenti per l'utente corrente (richiede .NET SDK 10), senza installer:
#   powershell -ExecutionPolicy Bypass -File packaging\windows\install.ps1 [-Desktop] [-Autostart]
param([switch] $Desktop, [switch] $Autostart)
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\..\.."
$app = "$env:LOCALAPPDATA\Programs\VMail"
$arch = if ($env:PROCESSOR_ARCHITECTURE -eq "ARM64") { "arm64" } else { "x64" }

Get-Process VMail -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Write-Host "-> Compilazione di VMail in $app"
dotnet publish "$root\src\VMail\VMail.csproj" -c Release -r "win-$arch" --self-contained true `
    -p:DebugType=none -o $app --nologo -v quiet
if ($LASTEXITCODE) { throw "dotnet publish non riuscito" }

$shell = New-Object -ComObject WScript.Shell
function New-Shortcut($path) {
    $s = $shell.CreateShortcut($path)
    $s.TargetPath = "$app\VMail.exe"
    $s.WorkingDirectory = $app
    $s.IconLocation = "$app\VMail.exe,0"
    $s.Description = "VMail - Client per Gmail"
    $s.Save()
}
New-Shortcut "$([Environment]::GetFolderPath('Programs'))\VMail.lnk"
if ($Desktop) { New-Shortcut "$([Environment]::GetFolderPath('Desktop'))\VMail.lnk" }
if ($Autostart) { New-Shortcut "$([Environment]::GetFolderPath('Startup'))\VMail.lnk" }
Write-Host "OK VMail installato: lo trovi nel menu Start."

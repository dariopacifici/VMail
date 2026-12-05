# Rimuove VMail installato con install.ps1 (impostazioni e password in Gestione credenziali restano).
$ErrorActionPreference = "SilentlyContinue"
Get-Process VMail | Stop-Process -Force
Remove-Item "$env:LOCALAPPDATA\Programs\VMail" -Recurse -Force
foreach ($dir in 'Programs', 'Desktop', 'Startup') {
    Remove-Item "$([Environment]::GetFolderPath($dir))\VMail.lnk" -Force
}
Remove-Item "HKCU:\Software\Classes\AppUserModelId\dpDev.VMail" -Recurse -Force
Write-Host "OK VMail rimosso. Per cancellare anche le impostazioni elimina %APPDATA%\VMail"

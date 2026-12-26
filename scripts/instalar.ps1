# Publica o agente em %LOCALAPPDATA%\PRTester\app e cria o atalho "PRTester" na área de trabalho.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\instalar.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    Push-Location web; npm ci --include=dev; npm run build; Pop-Location
    $dest = Join-Path $env:LOCALAPPDATA 'PRTester\app'
    Get-CimInstance Win32_Process -Filter "Name='PRTester.Agent.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
    dotnet publish src/PRTester.Agent -c Release -o $dest --nologo
    $exe = Join-Path $dest 'PRTester.Agent.exe'
    $lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'PRTester.lnk'
    $s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
    $s.TargetPath = $exe; $s.Arguments = '--open'; $s.WorkingDirectory = $dest; $s.WindowStyle = 7
    $s.Save()
    Write-Host "Instalado em $dest. Atalho: $lnk"
} finally { Pop-Location }

# Instala ou atualiza o PRTester a partir do último release público no GitHub. Não precisa baixar o projeto.
#   Instalar:  irm https://raw.githubusercontent.com/otaviopj/PRTester/main/install.ps1 | iex
#   Atualizar: o próprio app oferece o botão; ou rode este script de novo.
# Parâmetros (quando salvo em arquivo): -Repo dono/nome  -Open  -WaitPid <pid>
param(
    [string]$Repo = 'otaviopj/PRTester',
    [switch]$Open,
    [int]$WaitPid = 0
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$base = Join-Path $env:LOCALAPPDATA 'PRTester'
$app = Join-Path $base 'app'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("prtester-" + [guid]::NewGuid().ToString('N'))
$headers = @{ 'User-Agent' = 'PRTester-installer'; 'Accept' = 'application/vnd.github+json' }

if ($Repo -like 'OWNER/*') { throw "Defina o repositório: -Repo dono/nome (ou edite o valor padrão do script)." }
if ($WaitPid -gt 0) { Wait-Process -Id $WaitPid -Timeout 30 -ErrorAction SilentlyContinue }

Write-Host "Consultando último release de $Repo ..."
$rel = Invoke-RestMethod "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers
$zipAsset = $rel.assets | Where-Object name -eq 'PRTester-win-x64.zip' | Select-Object -First 1
$shaAsset = $rel.assets | Where-Object name -eq 'PRTester-win-x64.zip.sha256' | Select-Object -First 1
if (-not $zipAsset -or -not $shaAsset) { throw "Release $($rel.tag_name) sem zip/sha256." }

$installed = Join-Path $app 'version.txt'
if ((Test-Path $installed) -and ((Get-Content $installed -Raw).Trim() -eq $rel.tag_name) -and -not $WaitPid) {
    Write-Host "Já está na versão $($rel.tag_name)."
} else {
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $zip = Join-Path $tmp 'app.zip'
        Write-Host "Baixando $($rel.tag_name) ..."
        Invoke-WebRequest $zipAsset.browser_download_url -OutFile $zip -Headers @{ 'User-Agent' = 'PRTester-installer' }
        $expected = ((Invoke-RestMethod $shaAsset.browser_download_url -Headers @{ 'User-Agent' = 'PRTester-installer' }) -split '\s+')[0].Trim().ToLower()
        $actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
        if ($expected -ne $actual) { throw "SHA256 não confere (esperado $expected, obtido $actual). Abortado." }

        Get-CimInstance Win32_Process -Filter "Name='PRTester.Agent.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
        $stage = Join-Path $tmp 'stage'
        Expand-Archive $zip -DestinationPath $stage
        $old = "$app.old"
        if (Test-Path $old) { Remove-Item $old -Recurse -Force }
        if (Test-Path $app) { Move-Item $app $old }   # mantém a anterior para voltar se algo falhar
        New-Item -ItemType Directory -Path (Split-Path $app) -Force | Out-Null
        Move-Item $stage $app
        Set-Content -Path $installed -Value $rel.tag_name -Encoding ascii
        if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
    } finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}

# Guarda uma cópia deste script para o botão "Atualizar" do app.
$saved = Join-Path $base 'install.ps1'
if ($PSCommandPath -and ($PSCommandPath -ne $saved)) { Copy-Item $PSCommandPath $saved -Force }
elseif ($PSCommandPath) { <# já é a cópia guardada #> }
else { (Invoke-RestMethod "https://raw.githubusercontent.com/$Repo/main/install.ps1" -Headers $headers) | Set-Content (Join-Path $base 'install.ps1') -Encoding utf8 }

$exe = Join-Path $app 'PRTester.Agent.exe'
$lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'PRTester.lnk'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = $exe; $s.Arguments = '--open'; $s.WorkingDirectory = $app; $s.WindowStyle = 7; $s.Save()

foreach ($tool in 'git') { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { Write-Warning "$tool não encontrado no PATH. Instale antes de usar." } }
Write-Host "PRTester $($rel.tag_name) instalado. Atalho na área de trabalho: PRTester."
if ($Open) { Start-Process $exe -ArgumentList '--open' -WorkingDirectory $app }

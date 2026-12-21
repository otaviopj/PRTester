# Instala ou atualiza o PRTester a partir do último release público no GitHub. Não precisa baixar o projeto.
#   Instalar:  irm https://raw.githubusercontent.com/otaviopj/PRTester/main/install.ps1 | iex
#   Atualizar: o próprio app oferece o botão; ou rode este script de novo.
# Parâmetros (quando salvo em arquivo): -Repo dono/nome  -Open  -WaitPid <pid>
param(
    [string]$Repo = 'otaviopj/PRTester',
    [switch]$Open,
    [int]$WaitPid = 0,
    [string]$StatusFile = ''   # o app lê este arquivo para mostrar a etapa na tela
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$base = Join-Path $env:LOCALAPPDATA 'PRTester'
$app = Join-Path $base 'app'
# O app inicia este script com a pasta 'app' como diretório atual; sair dela, senão o próprio script trava a troca.
New-Item -ItemType Directory -Path $base -Force | Out-Null
Set-Location $base
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("prtester-" + [guid]::NewGuid().ToString('N'))
$headers = @{ 'User-Agent' = 'PRTester-installer'; 'Accept' = 'application/vnd.github+json' }

function Say([string]$m) {
    Write-Host $m
    if ($StatusFile) { try { Set-Content -Path $StatusFile -Value $m -Encoding utf8 } catch { } }
}
$script:killed = $false
# Qualquer falha: registra o erro para o app mostrar, devolve a versão anterior se já tinha sido movida e reabre o app se ele foi encerrado.
trap {
    Say "ERRO: $($_.Exception.Message)"
    $oldDir = "$app.old"
    if (-not (Test-Path $app) -and (Test-Path $oldDir)) { Move-Item $oldDir $app }
    if ($script:killed) { $e = Join-Path $app 'PRTester.Agent.exe'; if (Test-Path $e) { if ($StatusFile) { Start-Process $e -WorkingDirectory $app } else { Start-Process $e -ArgumentList '--open' -WorkingDirectory $app } } }
    break
}

if ($Repo -like 'OWNER/*') { throw "Defina o repositório: -Repo dono/nome (ou edite o valor padrão do script)." }
if ($WaitPid -gt 0) { Wait-Process -Id $WaitPid -Timeout 30 -ErrorAction SilentlyContinue }

Say "Consultando o ultimo release..."
# Descobre a tag pelo redirect de /releases/latest (a API do GitHub limita 60 consultas/h por IP e falha em redes compartilhadas).
$resp = Invoke-WebRequest "https://github.com/$Repo/releases/latest" -UseBasicParsing -Headers @{ 'User-Agent' = 'PRTester-installer' }
$final = if ($resp.BaseResponse.ResponseUri) { $resp.BaseResponse.ResponseUri.AbsoluteUri } else { $resp.BaseResponse.RequestMessage.RequestUri.AbsoluteUri }
if ($final -notmatch '/releases/tag/(?<t>[^/?#]+)') { throw "Nenhum release publicado em $Repo." }
$tagName = [uri]::UnescapeDataString($Matches['t'])
$dl = "https://github.com/$Repo/releases/download/$tagName"
$rel = [pscustomobject]@{ tag_name = $tagName }
$zipAsset = [pscustomobject]@{ browser_download_url = "$dl/PRTester-win-x64.zip" }
$shaAsset = [pscustomobject]@{ browser_download_url = "$dl/PRTester-win-x64.zip.sha256" }

$installed = Join-Path $app 'version.txt'
if ((Test-Path $installed) -and ((Get-Content $installed -Raw).Trim() -eq $rel.tag_name) -and -not $WaitPid) {
    Write-Host "Já está na versão $($rel.tag_name)."
} else {
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $zip = Join-Path $tmp 'app.zip'
        Say "Baixando $($rel.tag_name)..."
        Invoke-WebRequest $zipAsset.browser_download_url -OutFile $zip -Headers @{ 'User-Agent' = 'PRTester-installer' }
        Say "Verificando integridade (SHA256)..."
        $expected = ((Invoke-RestMethod $shaAsset.browser_download_url -Headers @{ 'User-Agent' = 'PRTester-installer' }) -split '\s+')[0].Trim().ToLower()
        $actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
        if ($expected -ne $actual) { throw "SHA256 não confere (esperado $expected, obtido $actual). Abortado." }

        Say "Extraindo arquivos..."
        $stage = Join-Path $tmp 'stage'
        Expand-Archive $zip -DestinationPath $stage
        Say "Instalando $($rel.tag_name) (o PRTester vai reiniciar)..."
        $script:killed = $true
        Get-CimInstance Win32_Process -Filter "Name='PRTester.Agent.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
        Start-Sleep -Milliseconds 800
        $old = "$app.old"
        if (Test-Path $old) { Remove-Item $old -Recurse -Force }
        if (Test-Path $app) {   # mantém a anterior para voltar se algo falhar; tenta de novo se algo ainda segura a pasta
            for ($i = 1; ; $i++) {
                try { Move-Item $app $old; break }
                catch { if ($i -ge 10) { throw }; Start-Sleep -Seconds 1 }
            }
        }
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
Say "PRTester $($rel.tag_name) instalado."
if ($Open) { Start-Process $exe -ArgumentList '--open' -WorkingDirectory $app }
elseif ($StatusFile) { Start-Process $exe -WorkingDirectory $app }   # atualização pelo botão: reinicia sem abrir aba nova (a página atual recarrega sozinha)

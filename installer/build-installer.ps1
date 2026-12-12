<#
.SYNOPSIS
  Gera o HIDRA-Setup-<versao>.exe (instalador de clique único) a partir de uma pasta publicada.

.DESCRIPTION
  Embrulha a saída de publish.ps1 (HIDRA.exe + HIDRA.Core.exe + DLLs) num único Setup.exe com o
  Inno Setup. O Setup só chama o nosso instalador interno (HIDRA.exe --install --quiet), que já é testado.
  Não assina nada: a assinatura (certificado) é um passo à parte, quando o dono tiver o certificado.

.PARAMETER DistDir
  Pasta publicada por publish.ps1 (a que tem HIDRA.exe e HIDRA.Core.exe).

.PARAMETER OutDir
  Onde gravar o Setup.exe. Padrão: a pasta-mãe de DistDir.

.PARAMETER Version
  Versão (ex.: 1.1.0). Padrão: lê da versão do HIDRA.Core.exe.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1 -DistDir ..\HIDRA-dist
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$DistDir,
    [string]$OutDir,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

if (-not (Test-Path -LiteralPath $DistDir)) { throw "Pasta publicada nao encontrada: $DistDir" }
$DistDir = (Resolve-Path -LiteralPath $DistDir).Path

$launcher = Join-Path $DistDir 'HIDRA.exe'
$core = Join-Path $DistDir 'HIDRA.Core.exe'
if (-not (Test-Path -LiteralPath $launcher)) { throw "Falta HIDRA.exe em $DistDir (rode publish.ps1 antes)." }
if (-not (Test-Path -LiteralPath $core)) { throw "Falta HIDRA.Core.exe em $DistDir (rode publish.ps1 antes)." }

if (-not $Version) { $Version = (Get-Item -LiteralPath $core).VersionInfo.FileVersion }
if (-not $Version) { throw 'Nao consegui ler a versao; passe -Version.' }
# 1.1.0.0 -> 1.1.0 (o nome do Setup.exe fica limpo).
$vp = @($Version -split '\.')
if ($vp.Count -eq 4 -and $vp[3] -eq '0') { $Version = ($vp[0..2] -join '.') }
if (-not $OutDir) { $OutDir = Split-Path $DistDir -Parent }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# Acha o compilador do Inno Setup (ISCC.exe), incluindo a instalacao por usuario.
$isccCandidates = @(
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
$iscc = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup (ISCC.exe) nao encontrado. Instale com:  winget install JRSoftware.InnoSetup"
}

$iss = Join-Path $PSScriptRoot 'HIDRA.iss'
$icon = Join-Path $root 'Assets\app.ico'
$license = Join-Path $root 'LICENSE'

$defs = @(
    "/DVersion=$Version",
    "/DDistDir=$DistDir",
    "/DOutDir=$OutDir"
)
if (Test-Path -LiteralPath $icon) { $defs += "/DIconFile=$icon" }
if (Test-Path -LiteralPath $license) { $defs += "/DLicenseFile=$license" }

Write-Host "Gerando o Setup.exe com $iscc ..."
& $iscc $defs $iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup falhou (codigo $LASTEXITCODE)." }

$setup = Join-Path $OutDir "HIDRA-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "O Setup.exe nao foi gerado em $OutDir." }
$mb = [math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)
Write-Host "Pronto: $setup ($mb MB)"

<#
.SYNOPSIS
  Gera o BLACK HOLE pronto para distribuir: BlackHole.exe (win-x64, autocontido, arquivo unico) + DLLs nativas.

.DESCRIPTION
  Usa o perfil Properties\PublishProfiles\BlackHole.pubxml. O build normal continua gerando ResetExplode.exe;
  so a publicacao troca o nome para BlackHole.exe e a marca para "BLACK HOLE" 1.0.0.
  Nao roda o app nem o instalador. Na outra maquina: extrair a pasta e rodar "BlackHole.exe --install".

.PARAMETER Output
  Pasta de saida. Padrao: ..\BlackHole-dist. Se ja existir, precisa estar vazia ou ter sido criada por este script
  (arquivo .blackhole-dist): o script nunca esvazia uma pasta qualquer.

.PARAMETER Zip
  Tambem gera BlackHole-<versao>-win-x64.zip ao lado da pasta de saida.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1 -Output D:\saida\BlackHole -Zip
#>
[CmdletBinding()]
param(
    [string]$Output = (Join-Path (Split-Path $PSScriptRoot -Parent) 'BlackHole-dist'),
    [switch]$Zip,
    # So para teste interno: publica mesmo com a chave publica PROVISORIA do recibo (a assinatura nunca e conferida).
    [switch]$AllowPlaceholderKey
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot

# Auditoria M4: com a chave provisoria a verificacao da assinatura fica desligada. Nao distribuir assim sem querer.
$receiptSource = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'SubscriptionReceipt.cs')
$keyLine = [regex]::Match($receiptSource, 'ProductionPublicKey\s*=\s*(?<value>[^;]+);')
if (-not $keyLine.Success) { throw 'SubscriptionKeys.ProductionPublicKey nao encontrada em SubscriptionReceipt.cs.' }
$keyValue = $keyLine.Groups['value'].Value.Trim()
$placeholder = ($keyValue -eq 'Placeholder') -or ($keyValue -match '^"PLACEHOLDER')
if ($placeholder -and -not $AllowPlaceholderKey) {
    throw 'A chave publica do recibo ainda e a PROVISORIA (PLACEHOLDER). Troque SubscriptionKeys.ProductionPublicKey pela chave do servidor de licencas, ou passe -AllowPlaceholderKey para uma publicacao de teste.'
}
if ($placeholder) { Write-Warning 'Publicando com a chave PROVISORIA (-AllowPlaceholderKey): a assinatura nao e conferida nesta versao.' }
$project = Join-Path $root 'ResetExplode.csproj'
$marker = '.blackhole-dist'
$Output = [System.IO.Path]::GetFullPath($Output)

# DLLs que precisam sair ao lado do exe: lidas de InstallPayload.Companions (fonte unica, o instalador exige as mesmas).
$plannerSource = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'InstallPlanner.cs')
$block = [regex]::Match($plannerSource, 'Companions\s*=\s*new\[\]\s*\{(?<list>[^}]*)\}')
if (-not $block.Success) { throw 'Lista InstallPayload.Companions nao encontrada em InstallPlanner.cs.' }
$companions = @([regex]::Matches($block.Groups['list'].Value, '"(?<name>[^"]+)"') | ForEach-Object { $_.Groups['name'].Value })

# Pasta de saida: nunca esvaziar uma pasta que nao seja nossa.
if (Test-Path -LiteralPath $Output) {
    $existing = @(Get-ChildItem -LiteralPath $Output -Force)
    if ($existing.Count -gt 0 -and -not (Test-Path -LiteralPath (Join-Path $Output $marker))) {
        throw "A pasta '$Output' ja tem arquivos e nao foi criada por publish.ps1. Escolha outra com -Output."
    }
    $existing | Remove-Item -Recurse -Force
} else {
    New-Item -ItemType Directory -Path $Output | Out-Null
}

# Recompila do zero (como o publicar.bat antigo): so Release; Debug e testes ficam como estao.
foreach ($folder in 'obj\Release', 'bin\Release') {
    $path = Join-Path $root $folder
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
}

$dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
Write-Host "Publicando com $dotnet ..."
& $dotnet publish $project -p:PublishProfile=BlackHole -o $Output -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou (codigo $LASTEXITCODE). Nada foi distribuido." }
Set-Content -LiteralPath (Join-Path $Output $marker) -Value 'Pasta gerada por publish.ps1' -Encoding UTF8

# Conferencia: nome, marca, versao e arquivos exatamente como o instalador espera.
$exe = Join-Path $Output 'BlackHole.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'BlackHole.exe nao foi gerado.' }
$info = (Get-Item -LiteralPath $exe).VersionInfo
if ($info.ProductName -ne 'BLACK HOLE' -or $info.CompanyName -ne 'BLACK HOLE' -or $info.FileDescription -ne 'BLACK HOLE') {
    throw "Marca errada no exe: Produto '$($info.ProductName)', Empresa '$($info.CompanyName)', Titulo '$($info.FileDescription)'."
}
$version = $info.ProductVersion
$produced = @(Get-ChildItem -LiteralPath $Output -File | Where-Object { $_.Name -ne $marker } | ForEach-Object { $_.Name })
$expected = @('BlackHole.exe') + $companions
$missing = @($expected | Where-Object { $produced -notcontains $_ })
$extra = @($produced | Where-Object { $expected -notcontains $_ })
if ($missing.Count -gt 0) { throw "Faltam arquivos que o instalador exige: $($missing -join ', ')" }
if ($extra.Count -gt 0) {
    throw "A publicacao gerou arquivos que o instalador nao copia: $($extra -join ', '). Atualize InstallPayload.Companions."
}

# ---------------------------------------------------------------------------------------------
# Assinatura de codigo (DESLIGADA: ainda nao existe certificado)
#
# Tipo: certificado de assinatura de codigo (Authenticode) OV - Organization Validation - ou EV - Extended
#   Validation -, de uma CA reconhecida (DigiCert, Sectigo, GlobalSign, SSL.com...). Desde junho de 2023 a chave
#   privada tem de ficar em hardware: token USB ou HSM na nuvem (ex.: DigiCert KeyLocker, SSL.com eSigner,
#   Azure Trusted Signing - conferir se atende empresa do Brasil).
#
# Por que importa: o BLACK HOLE pede administrador. Sem assinatura, o UAC mostra "Editor: Desconhecido" e o
#   SmartScreen do Windows bloqueia o download/abertura com "O Windows protegeu o computador" ate o arquivo ganhar
#   reputacao (muitos downloads sem denuncia). Com assinatura a reputacao fica presa ao editor e passa de uma
#   versao para a outra; sem ela, cada versao nova (hash novo) comeca do zero. Desde 2024 o EV nao da mais
#   reputacao imediata: OV e EV comecam iguais, o EV so ajuda na verificacao da empresa.
#
# Onde: aqui, depois da conferencia e antes do hash e do zip. Assinar BlackHole.exe; as DLLs *_cor3 e
#   vcruntime ja vem assinadas pela Microsoft (Mono.Posix nao: assinar tambem se possivel).
#
# $signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.22621.0\x64\signtool.exe'   # caminho completo
# & $signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /n "BLACK HOLE" $exe
# if ($LASTEXITCODE -ne 0) { throw 'Assinatura falhou.' }
# & $signtool verify /pa /v $exe
# if ($LASTEXITCODE -ne 0) { throw 'Assinatura nao confere.' }
# ---------------------------------------------------------------------------------------------

$files = @(Get-ChildItem -LiteralPath $Output -File | Where-Object { $_.Name -ne $marker } | Sort-Object Name)
$total = ($files | Measure-Object Length -Sum).Sum
$hashes = foreach ($file in $files) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    '{0}  {1}' -f $hash, $file.Name
}
Set-Content -LiteralPath (Join-Path $Output 'SHA256SUMS.txt') -Value $hashes -Encoding ASCII

Write-Host ''
Write-Host "BLACK HOLE $version publicado em $Output"
foreach ($file in $files) { Write-Host ('  {0,-30} {1,8:N1} MB' -f $file.Name, ($file.Length / 1MB)) }
Write-Host ('  Total: {0:N1} MB em {1} arquivos (+ SHA256SUMS.txt)' -f ($total / 1MB), $files.Count)

if ($Zip) {
    $zipPath = Join-Path (Split-Path $Output -Parent) ("BlackHole-$version-win-x64.zip")
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -Path ($files.FullName + (Join-Path $Output 'SHA256SUMS.txt')) -DestinationPath $zipPath -CompressionLevel Optimal
    Write-Host ('  Zip: {0} ({1:N1} MB)' -f $zipPath, ((Get-Item -LiteralPath $zipPath).Length / 1MB))
}
Write-Host ''
Write-Host 'Para instalar em outro PC: extrair a pasta inteira e rodar  BlackHole.exe --install  (pede administrador).'

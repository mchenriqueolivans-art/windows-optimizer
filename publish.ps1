<#
.SYNOPSIS
  Gera o Hermes Optimizer pronto para distribuir: BlackHole.exe (lancador nativo, R5) + BlackHole.Core.exe (win-x64, autocontido,
  arquivo unico) + DLLs nativas. Precisa do Visual Studio 2022 com C++ (MSVC) para o lancador.

.DESCRIPTION
  Usa o perfil Properties\PublishProfiles\BlackHole.pubxml. O build normal continua gerando ResetExplode.exe;
  so a publicacao troca o nome para BlackHole.Core.exe (manifesto asInvoker) e a marca para "Hermes Optimizer".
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
function Assert-Brand([string]$path, [string]$what) {
    if (-not (Test-Path -LiteralPath $path)) { throw "$what nao foi gerado." }
    $brand = (Get-Item -LiteralPath $path).VersionInfo
    if ($brand.ProductName -ne 'Hermes Optimizer' -or $brand.CompanyName -ne 'Hermes Optimizer' -or $brand.FileDescription -ne 'Hermes Optimizer') {
        throw "Marca errada em ${what}: Produto '$($brand.ProductName)', Empresa '$($brand.CompanyName)', Titulo '$($brand.FileDescription)'."
    }
    return $brand
}
# Auditoria R5: o app .NET sai como BlackHole.Core.exe (asInvoker). O BlackHole.exe e o lancador nativo, compilado
# AGORA com o SHA-256 do nucleo e das DLLs ja publicados: ele confere esses arquivos a cada
# abertura, limpa CORECLR_*, COREHOST_*, DOTNET_* e COMPlus_* do ambiente e abre o nucleo.
$core = Join-Path $Output 'BlackHole.Core.exe'
$info = Assert-Brand $core 'BlackHole.Core.exe'
$version = $info.ProductVersion
if (Test-Path -LiteralPath (Join-Path $Output 'BlackHole.exe')) { throw 'A publicacao do .NET gerou um BlackHole.exe; o nome do lancador ficaria ocupado.' }
$launcherBuild = Join-Path ([IO.Path]::GetTempPath()) ('bh-launcher-' + [Guid]::NewGuid().ToString('N'))
try {
    & (Join-Path $root 'Launcher\build-launcher.ps1') -OutputDirectory $Output -Verify (@('BlackHole.Core.exe') + $companions) -Version $version -BuildDirectory $launcherBuild
}
finally {
    if (Test-Path -LiteralPath $launcherBuild) { Remove-Item -LiteralPath $launcherBuild -Recurse -Force }
}
$exe = Join-Path $Output 'BlackHole.exe'
[void](Assert-Brand $exe 'BlackHole.exe (lancador)')
$produced = @(Get-ChildItem -LiteralPath $Output -File | Where-Object { $_.Name -ne $marker } | ForEach-Object { $_.Name })
$expected = @('BlackHole.exe', 'BlackHole.Core.exe') + $companions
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
# Por que importa: o Hermes Optimizer pede administrador nas acoes. Sem assinatura, o UAC mostra "Editor: Desconhecido" e o
#   SmartScreen do Windows bloqueia o download/abertura com "O Windows protegeu o computador" ate o arquivo ganhar
#   reputacao (muitos downloads sem denuncia). Com assinatura a reputacao fica presa ao editor e passa de uma
#   versao para a outra; sem ela, cada versao nova (hash novo) comeca do zero. Desde 2024 o EV nao da mais
#   reputacao imediata: OV e EV comecam iguais, o EV so ajuda na verificacao da empresa.
#
# Onde: aqui, depois da conferencia e antes do hash e do zip. Assinar BlackHole.exe e BlackHole.Core.exe (o lancador
#   confere o hash do nucleo: assinar o nucleo ANTES de compilar o lancador, ou recompilar depois); as DLLs *_cor3 e
#   vcruntime ja vem assinadas pela Microsoft (Mono.Posix nao: assinar tambem se possivel).
#
# $signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.22621.0\x64\signtool.exe'   # caminho completo
# & $signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /n "Hermes Optimizer" $exe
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
Write-Host "Hermes Optimizer $version publicado em $Output"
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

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

.PARAMETER Atualizacao
  Tambem gera ..Hermes-atualizacao-<versao> com os pedacos de 9,5 MB e o HermesApp.json da atualizacao automatica.
  Antes: subir a <Version> no ResetExplode.csproj E no PropertiesPublishProfilesBlackHole.pubxml.

.PARAMETER Notas
  Novidades (ate 600 caracteres) que o app mostra antes de atualizar. Ex.: -Notas "Modo de Jogo mais rapido."

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File .\publish.ps1 -Output D:\saida\BlackHole -Zip
#>
[CmdletBinding()]
param(
    [string]$Output = (Join-Path (Split-Path $PSScriptRoot -Parent) 'BlackHole-dist'),
    [switch]$Zip,
    # Tambem gera o pacote da atualizacao automatica (pedacos + HermesApp.json) para o site.
    [switch]$Atualizacao,
    # Novidades mostradas no app antes de atualizar (ate 600 caracteres).
    [string]$Notas = '',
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
if ($Atualizacao) {
    # Atualizacao automatica (3 Dez 2026): o app baixa este pacote pelo site (src/hermes-atualizacao.js).
    # So os arquivos do instalador, na raiz do zip (o app extrai so esses nomes). Pedacos de 9,5 MB porque a
    # Square aceita ate 10 MB por arquivo. Subir para data/hermes-app/ os pedacos e o HermesApp.json POR ULTIMO.
    $plain = [regex]::Match($version, '^\d{1,3}\.\d{1,4}\.\d{1,4}')
    if (-not $plain.Success) { throw "Versao '$version' fora do formato x.y.z: a atualizacao nao seria oferecida." }
    $plain = $plain.Value
    $fileVersion = (Get-Item -LiteralPath $core).VersionInfo.FileVersion
    if (-not $fileVersion.StartsWith("$plain.")) {
        throw "A versao interna do app ($fileVersion) difere do pacote ($plain): o app pediria a atualizacao para sempre. Confira o BlackHole.pubxml."
    }
    $updDir = Join-Path (Split-Path $Output -Parent) ("Hermes-atualizacao-$plain")
    $updMarker = '.hermes-atualizacao'
    if (Test-Path -LiteralPath $updDir) {
        $old = @(Get-ChildItem -LiteralPath $updDir -Force)
        if ($old.Count -gt 0 -and -not (Test-Path -LiteralPath (Join-Path $updDir $updMarker))) {
            throw "A pasta '$updDir' ja tem arquivos e nao foi criada por publish.ps1."
        }
        $old | Remove-Item -Recurse -Force
    } else {
        New-Item -ItemType Directory -Path $updDir | Out-Null
    }
    Set-Content -LiteralPath (Join-Path $updDir $updMarker) -Value 'Pasta gerada por publish.ps1 -Atualizacao' -Encoding UTF8
    $packageName = 'Hermes-Optimizer-atualizacao.zip'
    $updZip = Join-Path $updDir $packageName
    Compress-Archive -Path $files.FullName -DestinationPath $updZip -CompressionLevel Optimal
    $updSize = (Get-Item -LiteralPath $updZip).Length
    if ($updSize -gt 400MB) { throw 'Pacote maior que 400 MB: o app recusaria a oferta.' }
    $updSha = (Get-FileHash -LiteralPath $updZip -Algorithm SHA256).Hash.ToLowerInvariant()

    $partSize = [int](9.5 * 1MB)
    $parts = New-Object System.Collections.Generic.List[string]
    $buffer = New-Object byte[] $partSize
    $reader = [System.IO.File]::OpenRead($updZip)
    try {
        while ($true) {
            $read = 0
            while ($read -lt $partSize) {
                $n = $reader.Read($buffer, $read, $partSize - $read)
                if ($n -le 0) { break }
                $read += $n
            }
            if ($read -le 0) { break }
            $partName = '{0}.{1:D3}' -f $packageName, ($parts.Count + 1)
            $writer = [System.IO.File]::Create((Join-Path $updDir $partName))
            try { $writer.Write($buffer, 0, $read) } finally { $writer.Dispose() }
            $parts.Add($partName)
            if ($read -lt $partSize) { break }
        }
    }
    finally { $reader.Dispose() }
    Remove-Item -LiteralPath $updZip -Force
    if ($parts.Count -gt 64) { throw 'Mais de 64 pedacos: o site recusaria o indice.' }

    $notesText = ''
    if ($Notas) { $notesText = $Notas.Trim() }
    if ($notesText.Length -gt 600) { $notesText = $notesText.Substring(0, 600) }
    $index = [ordered]@{ version = $plain; size = $updSize; sha256 = $updSha; notes = $notesText; parts = @($parts) }
    $json = $index | ConvertTo-Json -Compress
    [System.IO.File]::WriteAllText((Join-Path $updDir 'HermesApp.json'), $json, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ''
    Write-Host "Atualizacao $plain pronta em $updDir"
    Write-Host ('  {0} pedaco(s), {1:N1} MB, SHA-256 {2}' -f $parts.Count, ($updSize / 1MB), $updSha)
    Write-Host '  Subir para data/hermes-app/ do site: os pedacos primeiro e o HermesApp.json POR ULTIMO.'
}

Write-Host ''
Write-Host 'Para instalar em outro PC: extrair a pasta inteira e rodar  BlackHole.exe --install  (pede administrador).'

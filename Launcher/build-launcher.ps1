<#
.SYNOPSIS
  Compila o lancador nativo BlackHole.exe (auditoria R5) com o MSVC (Visual Studio 2022).

.DESCRIPTION
  O lancador pede administrador, confere o SHA-256 do BlackHole.Core.exe e das DLLs da mesma pasta (valores calculados
  AQUI, sobre os arquivos ja publicados em -OutputDirectory, e embutidos no exe), limpa CORECLR_*, COREHOST_*,
  DOTNET_* e COMPlus_* do ambiente e abre o app. Nao roda nada do que compila.

  -Test: variante SO para o teste automatico — manifesto asInvoker (nunca pede administrador), sem janelas de erro, e
  compila antes o filho de teste (Launcher\test\dummy_child.c) como BlackHole.Core.exe. Nunca usar na publicacao.

.PARAMETER OutputDirectory
  Pasta com o BlackHole.Core.exe (e as DLLs de -Verify); o BlackHole.exe sai nela.

.PARAMETER Verify
  Nomes de arquivo (na mesma pasta) que o lancador confere a cada abertura. O primeiro precisa ser BlackHole.Core.exe.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [string[]]$Verify = @('BlackHole.Core.exe'),
    [string]$Version = '1.0.0',
    [string]$BuildDirectory,
    [switch]$Test
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$coreName = 'BlackHole.Core.exe'

$vcvars = @(Get-ChildItem -Path 'C:\Program Files\Microsoft Visual Studio\2022\*\VC\Auxiliary\Build\vcvars64.bat' -ErrorAction SilentlyContinue |
    Select-Object -ExpandProperty FullName)
if ($vcvars.Count -eq 0) { throw 'vcvars64.bat do Visual Studio 2022 nao encontrado (instale "Desenvolvimento para desktop com C++").' }
$vcvars = $vcvars[0]

$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $OutputDirectory -PathType Container)) { throw "Pasta de saida inexistente: $OutputDirectory" }
if (-not $BuildDirectory) { $BuildDirectory = Join-Path ([IO.Path]::GetTempPath()) ('bh-launcher-' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Force -Path $BuildDirectory | Out-Null

function Invoke-Msvc([string[]]$Commands) {
    $script = Join-Path $BuildDirectory ('build-' + [Guid]::NewGuid().ToString('N') + '.cmd')
    $lines = @('@echo off', ('call "{0}" >nul 2>&1' -f $vcvars), ('cd /d "{0}"' -f $BuildDirectory)) +
             ($Commands | ForEach-Object { $_ + ' || exit /b 1' })
    Set-Content -LiteralPath $script -Value $lines -Encoding ASCII
    & (Join-Path $env:SystemRoot 'System32\cmd.exe') /d /c ('"' + $script + '"') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "MSVC falhou (codigo $LASTEXITCODE)." }
}

$common = '/nologo /O2 /W4 /WX /MT /GS /guard:cf /sdl /DUNICODE /D_UNICODE /DNDEBUG'
$link = '/link /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT /HIGHENTROPYVA /CETCOMPAT /GUARD:CF /DEPENDENTLOADFLAG:0x800 /MANIFEST:NO'

if ($Test) {
    $child = Join-Path $here 'test\dummy_child.c'
    Invoke-Msvc @(('cl {0} "{1}" /Fe:"{2}" {3}' -f $common, $child, (Join-Path $OutputDirectory $coreName), $link))
}

if ($Verify.Count -eq 0 -or $Verify[0] -ne $coreName) { throw "O primeiro arquivo conferido precisa ser $coreName." }
$entries = foreach ($name in $Verify) {
    if ($name -notmatch '^[A-Za-z0-9_.\-]{1,100}$') { throw "Nome de arquivo invalido para o lancador: $name" }
    $path = Join-Path $OutputDirectory $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Arquivo para conferir nao encontrado: $path" }
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    '    {{ L"{0}", "{1}" }},' -f $name, $hash
}
$header = @(
    '/* Gerado por build-launcher.ps1 - nao editar. */',
    ('#define LAUNCHER_CORE_NAME L"{0}"' -f $coreName),
    'typedef struct { const wchar_t *name; const char *sha256; } LAUNCHER_FILE;',
    'static const LAUNCHER_FILE kVerified[] = {'
) + $entries + @('};', ('#define LAUNCHER_VERIFIED_COUNT {0}' -f $Verify.Count))
Set-Content -LiteralPath (Join-Path $BuildDirectory 'launcher_hashes.h') -Value $header -Encoding ASCII

$parts = $Version.Split('.') + @('0', '0', '0', '0')
$numeric = ($parts[0..3] | ForEach-Object { [int]$_ }) -join ','
$manifest = Join-Path $here ($(if ($Test) { 'launcher.test.manifest' } else { 'launcher.manifest' }))
$icon = Join-Path (Split-Path $here -Parent) 'Assets\app.ico'
function RcPath([string]$path) { $path.Replace('\', '\\') }
$rc = @(
    '#include <winres.h>',
    ('1 ICON "{0}"' -f (RcPath $icon)),
    ('1 24 "{0}"' -f (RcPath $manifest)),
    'VS_VERSION_INFO VERSIONINFO',
    (' FILEVERSION {0}' -f $numeric),
    (' PRODUCTVERSION {0}' -f $numeric),
    ' FILEFLAGSMASK 0x3fL', ' FILEFLAGS 0x0L', ' FILEOS VOS_NT_WINDOWS32', ' FILETYPE VFT_APP', ' FILESUBTYPE 0x0L',
    'BEGIN', '  BLOCK "StringFileInfo"', '  BEGIN', '    BLOCK "000004b0"', '    BEGIN',
    '      VALUE "CompanyName", "Hermes Optimizer"',
    '      VALUE "FileDescription", "Hermes Optimizer"',
    ('      VALUE "FileVersion", "{0}"' -f ($parts[0..3] -join '.')),
    '      VALUE "InternalName", "BlackHole"',
    '      VALUE "LegalCopyright", "Hermes Optimizer"',
    '      VALUE "OriginalFilename", "BlackHole.exe"',
    '      VALUE "ProductName", "Hermes Optimizer"',
    ('      VALUE "ProductVersion", "{0}"' -f $Version),
    '    END', '  END', '  BLOCK "VarFileInfo"', '  BEGIN', '    VALUE "Translation", 0x0, 1200', '  END', 'END'
)
Set-Content -LiteralPath (Join-Path $BuildDirectory 'launcher.rc') -Value $rc -Encoding ASCII

$defines = if ($Test) { '/DLAUNCHER_NO_UI' } else { '' }
$exe = Join-Path $OutputDirectory 'BlackHole.exe'
Invoke-Msvc @(
    'rc /nologo /fo launcher.res launcher.rc',
    ('cl {0} {1} /I"{2}" "{3}" launcher.res /Fe:"{4}" {5}' -f $common, $defines, $BuildDirectory, (Join-Path $here 'launcher.c'), $exe, $link)
)
if (-not (Test-Path -LiteralPath $exe)) { throw 'BlackHole.exe (lancador) nao foi gerado.' }
Write-Host "Lancador gerado: $exe ($($Verify.Count) arquivo(s) conferido(s))"

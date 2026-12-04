# Builds the settings panel (launcher\ZLauncher.cs) into target\launcher\ZLauncher.exe with the
# C# compiler of the .NET Framework that Windows 10 and 11 have; nothing to install.
#
#   .\scripts\build-launcher.ps1            the window only
#   .\scripts\build-launcher.ps1 -Deploy    and copy it beside ZX.exe in the game folder
#                                           (a plain copy: the panel is not the running game)
param([switch]$Deploy)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "No $csc (the .NET Framework 4 compiler)." }

$out = Join-Path $repo 'target\launcher'
New-Item -ItemType Directory -Force $out | Out-Null
$exe = Join-Path $out 'ZLauncher.exe'

# Roslyn's csc has -deterministic; the .NET Framework's own csc is the pre-Roslyn one and
# refuses it (CS2007: it writes a random module id into every assembly, so two builds of one
# source are never byte-identical). Ask the compiler instead of assuming: on a machine with
# the newer compiler the flag is used, and on this one the build says why it is not.
$deterministic = ((& $csc /help | Out-String) -match '(?i)/deterministic')
$flags = @('-nologo', '-target:winexe', '-platform:x64', '-optimize+', "-out:$exe")
if ($deterministic) { $flags += '-deterministic' }

# The layout travels inside the exe as launcher.layout.json: a copy beside the exe wins at
# startup, and this is the fallback when there is none (or the shipped file is not to hand).
$layout = Join-Path $repo 'launcher\layout.json'
if (-not (Test-Path $layout)) { throw "No ${layout}: the panel has nothing to show." }
$resource = $layout + ',launcher.layout.json'

& $csc @flags `
    -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Core.dll `
    -r:System.Web.Extensions.dll `
    "-resource:$resource" `
    (Join-Path $repo 'launcher\ZLauncher.cs')
if ($LASTEXITCODE -ne 0) { throw 'the launcher did not compile' }

$sha256 = { param($file) (Get-FileHash $file -Algorithm SHA256).Hash }
$hash = & $sha256 $exe
$size = (Get-Item $exe).Length
"built {0} ({1:N0} bytes, sha256 {2})" -f $exe, $size, $hash
if (-not $deterministic) {
    "note: this csc has no -deterministic (a random module id per build), so the sha256 differs run to run; it still tells the deployed copy from this build"
}

if ($Deploy) {
    $game = if ($env:GAME) { $env:GAME } else { 'D:\Installed_Games\GTA6\GTA6.Xbox.v1.0.2.1-CYBERLEEK' }
    if (-not (Test-Path (Join-Path $game 'ZX.exe'))) { throw "no ZX.exe in $game" }
    $dest = Join-Path $game 'ZLauncher.exe'
    $before = if (Test-Path $dest) { & $sha256 $dest } else { $null }
    Copy-Item -Force $exe $dest
    $after = & $sha256 $dest
    "copied to {0} ({1:N0} bytes)" -f $dest, (Get-Item $dest).Length
    # A copy that silently failed (or was blocked by a scanner's lock) is invisible by size:
    # only the hash says the deployed file is the one just built.
    if ($after -eq $hash) {
        $was = if ($null -eq $before) { 'absent before' } elseif ($before -eq $after) { 'unchanged' } else { "was $before" }
        "sha256 {0}: matches the build ({1})" -f $after, $was
    }
    else {
        throw "the deployed exe does not match the build: deployed $after, built $hash"
    }

    # The layout beside the exe is the one the window reads first, so a deploy that left the
    # old one there would silently pin old tabs to a new exe. Copy it and check its hash too.
    $layoutDest = Join-Path $game 'layout.json'
    Copy-Item -Force $layout $layoutDest
    $layoutHash = & $sha256 $layout
    $layoutAfter = & $sha256 $layoutDest
    "copied to {0} ({1:N0} bytes)" -f $layoutDest, (Get-Item $layoutDest).Length
    if ($layoutAfter -ne $layoutHash) {
        throw "the deployed layout.json does not match: deployed $layoutAfter, source $layoutHash"
    }
    "sha256 {0}: matches launcher\layout.json" -f $layoutAfter
}

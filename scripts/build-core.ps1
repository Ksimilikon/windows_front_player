param(
    [string]$Ref = "origin/main",
    [string]$Core = (Join-Path $PSScriptRoot "..\..\rs_dream_player"),
    [string]$BuildDir = (Join-Path $PSScriptRoot "..\.core-build")
)

$ErrorActionPreference = "Stop"
$Core = (Resolve-Path $Core).ProviderPath
$BuildDir = [IO.Path]::GetFullPath($BuildDir)
if ($BuildDir.Equals($Core, [StringComparison]::OrdinalIgnoreCase) -or
    $BuildDir.StartsWith($Core.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Choose a build directory outside the core repository."
}
$utf8 = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = $utf8
function Invoke-Git {
    & git.exe -c "safe.directory=$($Core.Replace('\','/'))" -C $Core @args
    if ($LASTEXITCODE -ne 0) { throw "git $args failed" }
}

$commit = Invoke-Git rev-parse --verify "${Ref}^{commit}"
$src = Join-Path $BuildDir "src-$($commit.Substring(0,12))"
$tar = Join-Path $BuildDir "core.tar"
New-Item -ItemType Directory -Force $src | Out-Null
$reserved = @(Invoke-Git ls-tree -r --name-only $commit | Where-Object { $_ -match '(^|/)con\.rs$' })
Invoke-Git archive --format=tar -o $tar $commit
$exclude = $reserved | ForEach-Object { "--exclude=$_" }
& (Join-Path $env:SystemRoot "System32\tar.exe") -xf $tar -C $src @exclude
if ($LASTEXITCODE -ne 0) { throw "tar failed" }
Remove-Item -LiteralPath $tar
foreach ($file in $reserved) {
    $dir = Join-Path $src (Split-Path $file -Parent)
    $lines = Invoke-Git show "${commit}:$file"
    [IO.File]::WriteAllLines((Join-Path $dir 'con_win.rs'), [string[]]$lines, $utf8)
    foreach ($name in "lib.rs", "mod.rs", "main.rs") {
        $parent = Join-Path $dir $name
        if (-not (Test-Path $parent)) { continue }
        $contents = [IO.File]::ReadAllText($parent)
        $patched = [regex]::Replace($contents, '(?m)^([ \t]*)((pub(\([^)]*\))?\s+)?mod con;)', "`$1#[path = `"con_win.rs`"]`n`$1`$2")
        [IO.File]::WriteAllText($parent, $patched, $utf8)
    }
}

$target = Join-Path $BuildDir "target"
& cargo build --release --locked --lib --features modding --manifest-path (Join-Path $src "Cargo.toml") --target-dir $target
if ($LASTEXITCODE -ne 0) { throw "cargo build failed for $commit" }
Write-Host "Core $commit -> $(Join-Path $target 'release\dream_player.dll')"

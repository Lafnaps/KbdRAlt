#Requires -Version 7.0
# SPDX-License-Identifier: AGPL-3.0-or-later
# Copyright (c) 2026 Lafnaps
# Assemble the v0.3.3 preview from a clean public checkout and the original signed payload.
# Run on Windows x64 with the .NET 8 SDK and Windows SDK SignTool.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DriverDir,
    [Parameter(Mandatory)][string]$OutDir,
    [string]$SignTool = 'signtool.exe'
)
$ErrorActionPreference = 'Stop'
$driver = (Resolve-Path -LiteralPath $DriverDir).Path
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$tool = (Get-Command $SignTool -CommandType Application).Source
$hashes = [ordered]@{
    'kbdralt.sys' = '4E12B77359D64C1E56F29F9C4162D69289B6B4E00EF97C2C1B6011D03D9BC2F1'
    'kbdralt.inf' = '95E30361208CCF6FF128D42A6E4FE0405F5F805EB4C0526F54027AE83D81D779'
    'kbdralt.cat' = '2DE7A9C79478B4559B355A396A69B00088EB3EEAF8406329E44EACBB64C937A3'
}
function Assert-KbdPayload([string]$folder) {
    foreach ($name in $hashes.Keys) {
        $path = Join-Path $folder $name
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hashes[$name]) { throw "Unexpected file: $name" }
        if ($name -ne 'kbdralt.inf') {
            & $tool verify /kp $path
            if ($LASTEXITCODE) { throw "Kernel signature failure: $name" }
        }
        if ($name -ne 'kbdralt.cat') {
            & $tool verify /kp /c "$folder\kbdralt.cat" $path
            if ($LASTEXITCODE) { throw "Catalog verification failure: $name" }
        }
    }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    if ((Test-Path -LiteralPath $out) -or $out.StartsWith($PSScriptRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Choose a new directory outside the checkout.'
    }
    $commit = git rev-parse --verify HEAD
    if ($LASTEXITCODE -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'Expected a Git checkout.' }
    $top = git rev-parse --show-toplevel
    if ($LASTEXITCODE -or [IO.Path]::GetFullPath($top) -ne $PSScriptRoot) { throw 'Use the public repository root.' }
    $changes = git status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'Use a clean checkout.' }
    Assert-KbdPayload $driver
    $null = New-Item -ItemType Directory -Path $out
    $build = Join-Path $out 'publish'
    & dotnet publish gui/KbdRAlt.Config.csproj -c Release -r win-x64 --self-contained false --output $build -p:ContinuousIntegrationBuild=true
    if ($LASTEXITCODE) { throw 'Editor build failed.' }
    $app = Get-Item -LiteralPath "$build\KbdRAltConfig.exe"
    if ($app.VersionInfo.ProductVersion -ne "0.3.3-ui.6+$commit" -or $app.VersionInfo.FileVersion -ne '0.3.3.0') {
        throw "Unexpected editor version: $($app.VersionInfo.ProductVersion)"
    }
    $source = @"
KbdRAlt 0.3.3 for Windows x64
Copyright (c) 2026 Lafnaps. GNU AGPL version 3 or later. See LICENSE.
Complete corresponding source and build instructions
https://github.com/Lafnaps/KbdRAlt/tree/$commit
Rebuild with BUILDING.md. The Microsoft signature is separate from compilation.
"@
    $full = 'KbdRAlt-0.3.3-win-x64'
    $editor = 'KbdRAlt-Editor-0.3.3-ui.6-win-x64'
    $sums = foreach ($name in $full, $editor) {
        $stage = Join-Path $out $name
        $null = New-Item -ItemType Directory -Path $stage
        $files = @('LICENSE','SOURCE.txt','PROFILES-0.3.md','examples/caps-navigation.json',
                   'gui/KEY-PROBE.md','docs/images/light-new.png','KbdRAltConfig.exe')
        if ($name -eq $full) {
            $files += @('INSTALL.md','RECOVERY.md','THIRD-PARTY-NOTICES.txt',
                        'deploy.ps1','ScancodeMap.ps1','Set-KbdRAltRules.ps1','Set-KbdRAltProfile.ps1','uninstall.ps1')
        }
        foreach ($file in $files) {
            $dest = Join-Path $stage $file
            $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $dest))
            switch ($file) {
                'SOURCE.txt' { [IO.File]::WriteAllText($dest, $source + [Environment]::NewLine) }
                'KbdRAltConfig.exe' { Copy-Item -LiteralPath $app.FullName -Destination $dest }
                default { Copy-Item -LiteralPath $file -Destination $dest }
            }
        }
        if ($name -eq $full) {
            $null = New-Item -ItemType Directory -Path "$stage\package"
            foreach ($part in $hashes.Keys) { Copy-Item -LiteralPath "$driver\$part" -Destination "$stage\package" }
            Assert-KbdPayload "$stage\package" | Out-Host
        }
        $zip = "$stage.zip"
        [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
        (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant() + "  $name.zip"
    }
    [IO.File]::WriteAllLines("$out\SHA256SUMS.txt", [string[]]$sums)
    $sums
} finally {
    Pop-Location
}

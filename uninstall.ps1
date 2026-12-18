# SPDX-License-Identifier: AGPL-3.0-or-later
# Copyright (c) 2026 Lafnaps

<#
    uninstall.ps1 — remove kbdralt and put the keyboard class back the way it was.

    Two things have to be undone, and only one of them is pnputil's job. Removing the
    driver package does not necessarily clear the class-level UpperFilters value the INF
    wrote, and a stale kbdralt entry there is not harmless: the class filter is referenced
    for every keyboard, and a reference to a driver that is no longer installed is exactly
    the state you do not want a keyboard stack in. So this script checks afterwards and
    repairs the value if pnputil left it behind.

    Read the current filter list before removing the package. Preserve its other filters
    and merge saved Scancode Map entries with mappings configured since installation.

    Requires administrator rights. A reboot is required afterwards.

    IF THE KEYBOARD IS ALREADY DEAD you cannot type this in — read RECOVERY.md instead,
    which starts with how to get a usable session back.
#>
[CmdletBinding()]
param(
    # Also delete the driver's service key and its stored rule table. Off by default: with
    # the filter unhooked the service is inert, and keeping the rules means reinstalling
    # does not lose the configuration.
    [switch]$Purge,

    [switch]$WhatIfOnly
)
$ErrorActionPreference = 'Stop'

$KEYBOARD_CLASS = '{4D36E96B-E325-11CE-BFC1-08002BE10318}'
$classKey  = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$KEYBOARD_CLASS"
$serviceKey = 'HKLM:\SYSTEM\CurrentControlSet\Services\kbdralt'

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
      ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "administrator rights are required"
}

"current UpperFilters: " + (((Get-ItemProperty $classKey -ErrorAction SilentlyContinue).UpperFilters) -join ', ')

# --- 1. find the published name of our package ------------------------------
# pnputil renames third-party INFs to oemNN.inf in the Driver Store; the original name is
# only visible in the enumeration.
. (Join-Path $PSScriptRoot 'ScancodeMap.ps1')
$packages=@(Get-WindowsDriver -Online -ErrorAction Stop | Where-Object {
    [IO.Path]::GetFileName($_.OriginalFileName) -ieq 'kbdralt.inf' -and $_.Driver -match '^oem[0-9]+\.inf$' })
$before=@((Get-ItemProperty $classKey).UpperFilters | Where-Object {$_ -and $_ -ne 'kbdralt'})
if ($WhatIfOnly) { $packages.Driver; return }

foreach ($package in $packages) {
    & pnputil.exe /delete-driver $package.Driver /uninstall /force
    if ($LASTEXITCODE -notin 0,3010) {throw "Failed to remove $($package.Driver), exit $LASTEXITCODE"}
}
$after=@((Get-ItemProperty $classKey).UpperFilters | Where-Object {$_ -and $_ -ne 'kbdralt'})
if (!$after.Count) { $after=$before }
if ($after -notcontains 'kbdclass') {$after+= 'kbdclass'}
Set-ItemProperty -LiteralPath $classKey -Name UpperFilters -Type MultiString -Value $after
Move-KbdScanEntries 'HKLM:\SYSTEM\CurrentControlSet\Control\Keyboard Layout' 'HKLM:\SOFTWARE\Lafnaps\KbdRAlt\Recovery' -Restore

# --- 5. optional purge ------------------------------------------------------
if ($Purge -and (Test-Path $serviceKey)) {
    Remove-Item $serviceKey -Recurse -Force
    "service key and stored rules removed"
}

@"

Removed. REBOOT to unload the driver — it stays in memory until then, and the keyboard
stack is not rebuilt without it.

If you turned test signing on for this, turn it back off:
  bcdedit /set {current} testsigning off
and re-enable Secure Boot and Memory Integrity if you disabled them.
"@

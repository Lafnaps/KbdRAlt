# SPDX-License-Identifier: AGPL-3.0-or-later
# Copyright (c) 2026 Lafnaps

<#
    deploy.ps1 — install kbdralt on a machine.

    Installs the driver, writes the rule table and, on request, removes a now-redundant
    Scancode Map entry.

    IMPORTANT: the INF sets the Keyboard class UpperFilters WHOLESALE
    ("kbdralt","kbdclass"), because the filter must sit before kbdclass. That means any
    third-party keyboard filters would be overwritten. This script checks for them and
    refuses to continue without -Force.

    Requires administrator rights. The package must already be built and signed —
    package-and-sign.ps1 for a test-signed lab package, or the package returned from
    Microsoft attestation for testing.
#>
[CmdletBinding()]
param(
    # Left empty on purpose: the default is resolved below, because it differs between a
    # source tree and an unpacked release archive.
    [string]$PackageDir,

    # The rule set to install.
    #
    # The default is deliberately just the right-Alt rule, which is what the driver falls
    # back to on its own — so a default install changes nothing a user did not ask for.
    # Anything that takes a key AWAY, such as remapping CapsLock, has to be requested:
    #
    #   .\deploy.ps1 -Rules 'E0:38 = chord : 38,2A', '3A = remap : 29'
    [string[]]$Rules = @(
        'E0:38 = chord : 38,2A'    # right Alt -> LAlt+LShift chord (switch input language)
    ),

    # Remove the Scancode Map value after installing the driver. Without this switch the
    # script only warns: an old map does not interfere (the driver runs before it), but
    # keeping the same setting in two places is asking for confusion later.
    [switch]$RemoveScancodeMap,
    [switch]$RemoveCapsLockMap,

    [switch]$Force,
    [switch]$WhatIfOnly
)
$ErrorActionPreference = 'Stop'

$KEYBOARD_CLASS = '{4D36E96B-E325-11CE-BFC1-08002BE10318}'
$classKey = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$KEYBOARD_CLASS"
$kbdLayoutKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Keyboard Layout'

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
      ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "administrator rights are required"
}

# --- 0. find the package ---------------------------------------------------
# Candidates in order: the source-tree build output, the package folder produced by
# package-and-sign.ps1 next to an unpacked release, and finally the script's own folder.
if (-not $PackageDir) {
    $candidates = @(
        (Join-Path $PSScriptRoot 'x64\Release\package')
        (Join-Path $PSScriptRoot 'package')
        $PSScriptRoot
    )
    $PackageDir = $candidates | Where-Object { Test-Path (Join-Path $_ 'kbdralt.inf') } | Select-Object -First 1
    if (-not $PackageDir) {
        throw ("no signed package found. Looked in:`n  " + ($candidates -join "`n  ") +
               "`nRun package-and-sign.ps1 first, or pass -PackageDir.")
    }
    "package: $PackageDir"
}

$inf = Join-Path $PackageDir 'kbdralt.inf'
if (-not (Test-Path $inf)) { throw "$inf not found — build and sign the package first" }

# --- 1. signature ----------------------------------------------------------
# An unsigned lab build needs local signing, so there is no catalog until
# the user signs it themselves. Saying that outright beats an exception from
# Get-AuthenticodeSignature about a file that was never supposed to be there yet.
$cat = Join-Path $PackageDir 'kbdralt.cat'
if (-not (Test-Path $cat)) {
    throw ("no kbdralt.cat in $PackageDir — the package is unsigned and Windows will refuse to load it.`n" +
           "Sign it first with package-and-sign.ps1 (self-signed, for a test-signing lab machine),`n" +
           "or use a package returned from Microsoft attestation.")
}
$sig = Get-AuthenticodeSignature $cat
"catalog signature: $($sig.Status)  ($($sig.SignerCertificate.Subject))"
if ($sig.Status -ne 'Valid' -and -not $Force) {
    throw ("the catalog does not pass signature validation. On a throwaway test VM, import " +
           "the .cer YOU generated into Root and TrustedPublisher first — never do this on a " +
           "machine you care about, because that certificate then vouches for any code signed " +
           "with its key.")
}

# --- 1a. CAN THIS MACHINE ACTUALLY LOAD IT? --------------------------------
# The catalog validating only means Windows trusts the signer for user-mode purposes.
# Kernel code integrity is a separate gate, and a self-signed driver clears it only in
# test-signing mode with Secure Boot off and an appropriately signed binary. Installing without checking is the
# worst outcome available: pnputil succeeds, UpperFilters is rewritten, and the failure
# surfaces on the next boot as a keyboard that does not work.
#
# A Microsoft-signed catalog (attestation or WHQL) needs none of this, so that case skips
# the whole block.
$microsoftSigned = $false
if ($sig.Status -eq 'Valid' -and $sig.SignerCertificate) {
    try {
        $chain = New-Object Security.Cryptography.X509Certificates.X509Chain
        [void]$chain.Build($sig.SignerCertificate)
        $rootSubject = $chain.ChainElements[$chain.ChainElements.Count - 1].Certificate.Subject
        $microsoftSigned = $rootSubject -match 'Microsoft'
    } catch { $microsoftSigned = $false }
}

if ($microsoftSigned) {
    "catalog chains to a Microsoft root — no test-signing configuration needed"
} else {
    $problems = @()

    $testsigning = (bcdedit /enum '{current}') | Select-String -Pattern '^\s*testsigning\s+Yes' -Quiet
    if (-not $testsigning) {
        $problems += "test signing is OFF. Enable it:  bcdedit /set {current} testsigning on   (then reboot)"
    }

    # Confirm-SecureBootUEFI throws rather than returning False on legacy BIOS and Gen-1
    # VMs, where the concept does not exist — that is a pass, not a failure.
    try {
        if (Confirm-SecureBootUEFI) {
            $problems += "Secure Boot is ON. Test signing has no effect until it is disabled in firmware."
        }
    } catch { }

    # HVCI supports individually test-signed binaries in test mode.
    # Verify that the SYS itself is signed by the trusted package signer.
    $sysSig = Get-AuthenticodeSignature (Join-Path $PackageDir 'kbdralt.sys')
    if ($sysSig.Status -ne 'Valid' -or $sysSig.SignerCertificate.Thumbprint -ne $sig.SignerCertificate.Thumbprint) {
        $problems += "The SYS must have a valid embedded signature from the test package signer."
    }
    if ($problems) {
        Write-Warning "This machine cannot load a self-signed kernel driver as configured:"
        $problems | ForEach-Object { Write-Warning "  * $_" }
        Write-Warning "Installing anyway would rewrite the keyboard UpperFilters and leave you"
        Write-Warning "with a driver that never loads. See RECOVERY.md before using -Force."
        if (-not $Force) { throw "installation stopped: the driver could not load on this machine" }
    } else {
        "code integrity: test signing on, Secure Boot off, embedded signature validated — a self-signed driver can load"
    }
}

# --- 2. FOREIGN FILTERS — the important check ------------------------------
$current = @((Get-ItemProperty $classKey -ErrorAction SilentlyContinue).UpperFilters)
"current UpperFilters: " + $(if ($current) { $current -join ', ' } else { '<empty>' })

$foreign = $current | Where-Object { $_ -and $_ -notin @('kbdclass', 'kbdralt') }
if ($foreign) {
    Write-Warning "FOREIGN FILTERS DETECTED: $($foreign -join ', ')"
    if (-not $Force) { throw "Installation stopped to preserve foreign filters. Inspect their order before using -Force." }
}

$lower = (Get-ItemProperty $classKey -ErrorAction SilentlyContinue).LowerFilters
if ($lower) { Write-Warning "LowerFilters present: $($lower -join ', ') — we do not touch them, but be aware" }

# --- 3. which keyboards are around -----------------------------------------
"keyboard devices (the filter attaches to all of them):"
Get-PnpDevice -Class Keyboard | ForEach-Object { "  [$($_.Status)] $($_.FriendlyName)  $($_.InstanceId)" }

# --- 4. Scancode Map: what is there now ------------------------------------
# kbdclass applies the system map after this filter, including to its emitted keys.
$existingMap = (Get-ItemProperty $kbdLayoutKey -ErrorAction SilentlyContinue).'Scancode Map'
if ($existingMap) {
    Write-Warning "Scancode Map has entries ($($existingMap.Length) bytes)."
    Write-Warning "Windows applies this map to emitted keys as well. A Caps Lock entry may redirect the long action."
    Write-Warning "Re-run with -RemoveScancodeMap to migrate overlapping entries after installing."
}

$descriptor=(Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\kbdralt\Parameters' -Name ActiveGeneration -ErrorAction SilentlyContinue).ActiveGeneration
$keepGeneration=$descriptor -is [byte[]] -and $descriptor.Length -eq 32 -and [guid]::new([byte[]]$descriptor[0..15]) -ne [guid]::Empty
if ($keepGeneration -and ($PSBoundParameters.ContainsKey('Rules') -or $RemoveScancodeMap)) {
    throw 'A v2 set is active. Upgrade without -Rules or -RemoveScancodeMap to preserve it.'
}
if ($keepGeneration) { "Preserving the active v2 generation." }
else { "rules to be applied:"; $Rules | ForEach-Object { "  $_" } }

. (Join-Path $PSScriptRoot 'ScancodeMap.ps1')
$oldCapsEntry=(0x3a -shl 16) -bor 0x29
if ($existingMap -and $oldCapsEntry -in @(Read-ScanEntries $existingMap)) {
    Write-Warning 'Caps Lock is mapped to 0x29 in Windows. Use -RemoveCapsLockMap to back up and remove just this entry for tap/hold.'
}
$journal='HKLM:\SOFTWARE\Lafnaps\KbdRAlt\Recovery'
$ruleScript=Join-Path $PSScriptRoot 'Set-KbdRAltRules.ps1'
& $ruleScript -Rule $Rules -WhatIfOnly
if ($RemoveScancodeMap -and $existingMap) { $null=@(Read-ScanEntries $existingMap) }
if ($WhatIfOnly) { "--- check only, nothing installed ---"; return }

$filterBackup = Join-Path $env:ProgramData ("kbdralt-upperfilters-backup-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
$(if ($current) { $current -join "`n" } else { '' }) | Set-Content -LiteralPath $filterBackup -Encoding ASCII
"previous UpperFilters saved to $filterBackup"


# --- 5. install ------------------------------------------------------------
"=== pnputil /add-driver /install ==="
pnputil /add-driver $inf /install
if ($LASTEXITCODE -notin 0,3010) { throw "pnputil returned $LASTEXITCODE" }

if ($foreign) {
    $withDriver=[Collections.Generic.List[string]]::new()
    foreach ($filter in $current) {
        if ($filter -eq 'kbdralt') {continue}
        if ($filter -eq 'kbdclass') {$withDriver.Add('kbdralt')}
        $withDriver.Add($filter)
    }
    if (!$withDriver.Contains('kbdralt')) {$withDriver.Add('kbdralt');$withDriver.Add('kbdclass')}
    Set-ItemProperty -LiteralPath $classKey -Name UpperFilters -Type MultiString -Value $withDriver.ToArray()
}
"new UpperFilters: " + (((Get-ItemProperty $classKey).UpperFilters) -join ', ')

# --- 6. rule table ---------------------------------------------------------
$setRules = Join-Path $PSScriptRoot 'Set-KbdRAltRules.ps1'
if (-not (Test-Path $setRules)) { $setRules = Join-Path $PackageDir 'Set-KbdRAltRules.ps1' }
if ($keepGeneration) { "Existing v2 rules retained." } elseif (Test-Path $setRules) {
    "=== writing the rule table ==="
    & $setRules -Rule $Rules
} else {
    Write-Warning "Set-KbdRAltRules.ps1 not found — rules were NOT written."
    Write-Warning "The driver will run on its built-in right Alt -> Alt+Shift rule,"
    Write-Warning "and anything else will stay wherever it was configured before."
}

if ($RemoveScancodeMap -and $existingMap) {
    $sources=@(foreach ($line in $Rules) {
        $keyText=($line -split '=',2)[0].Trim()
        $extended=$keyText -match '^E0\s*:\s*'
        $code=[Convert]::ToInt32(($keyText -replace '^E0\s*:\s*',''),16)
        if ($extended) {$code=$code -bor 0xe000}
        $code
    })
    Move-KbdScanEntries $kbdLayoutKey $journal $sources
}

if ($RemoveCapsLockMap -and $existingMap) {
    Move-KbdScanEntries $kbdLayoutKey $journal @(0x3a) -ExpectedEntries @($oldCapsEntry)
}
"service: " + (Get-Service kbdralt -ErrorAction SilentlyContinue).Status

@"

Reboot after first installation or a binary upgrade. Later profile changes apply live.

AFTER REBOOT, verify the stack is kbdclass -> kbdralt -> <port driver>:
  Get-PnpDevice -Class Keyboard -Status OK | ForEach-Object {
      (Get-PnpDeviceProperty -InstanceId `$_.InstanceId -KeyName DEVPKEY_Device_Stack).Data -join ' -> ' }

If kbdralt appears BEFORE kbdclass in that output (i.e. above it), the UpperFilters
order is wrong: the driver will load and report Running, but stay completely inert.

ROLLBACK:
  .\uninstall.ps1
or by hand:
  pnputil /enum-drivers                       # find the oemNN.inf whose Original Name is kbdralt.inf
  pnputil /delete-driver <oemNN.inf> /uninstall /force
  restore UpperFilters from $filterBackup
  use uninstall.ps1 to restore saved Scancode Map entries

IF THE KEYBOARD IS DEAD AFTER THE REBOOT: read RECOVERY.md. A second keyboard will not
help — this is a class filter and it attaches to every keyboard in the machine.
"@

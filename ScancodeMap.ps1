# SPDX-License-Identifier: AGPL-3.0-or-later
# One four-byte entry contains the destination WORD, then the source WORD.
function Read-ScanEntries([byte[]]$Bytes) {
    if (!$Bytes) { return }
    if ($Bytes.Length -lt 16 -or [BitConverter]::ToInt64($Bytes,0) -ne 0) { throw 'Invalid Scancode Map header' }
    $count=[BitConverter]::ToUInt32($Bytes,8)
    if ($count -lt 1 -or 12 + 4L*$count -ne $Bytes.Length -or [BitConverter]::ToUInt32($Bytes,$Bytes.Length-4) -ne 0) { throw 'Invalid Scancode Map length' }
    for ($i=0; $i -lt $count-1; $i++) { [BitConverter]::ToUInt32($Bytes,12+4*$i) }
}
function ConvertTo-ScanMap([uint32[]]$Entries) {
    $bytes=New-Object byte[] (16+4*$Entries.Count)
    [BitConverter]::GetBytes([int]($Entries.Count+1)).CopyTo($bytes,8)
    for ($i=0; $i -lt $Entries.Count; $i++) { [BitConverter]::GetBytes($Entries[$i]).CopyTo($bytes,12+4*$i) }
    return ,$bytes
}
function Set-ScanEntries($Key,[uint32[]]$Entries) {
    if ($Entries.Count) { Set-ItemProperty -LiteralPath $Key -Name 'Scancode Map' -Type Binary -Value (ConvertTo-ScanMap $Entries) }
    elseif ((Get-Item -LiteralPath $Key).GetValueNames() -contains 'Scancode Map') { Remove-ItemProperty -LiteralPath $Key -Name 'Scancode Map' }
}
function Move-KbdScanEntries($Key,$Journal,[int[]]$Sources,[switch]$Restore,[int[]]$ExpectedEntries) {
    $current=@(Read-ScanEntries ((Get-Item -LiteralPath $Key).GetValue('Scancode Map')))
    $saved=@()
    if (Test-Path -LiteralPath $Journal) { $saved=@(Read-ScanEntries ((Get-Item -LiteralPath $Journal).GetValue('RemovedMap'))) }
    if ($Restore) {
        if (!$saved.Count) {return}
        $taken=@($current | ForEach-Object {$_ -shr 16})
        $restoreEntries=@($saved | Where-Object {($_ -shr 16) -notin $taken})
        if ($restoreEntries.Count) {Set-ScanEntries $Key ($current+$restoreEntries)}
        Remove-ItemProperty -LiteralPath $Journal -Name RemovedMap
        return
    }
    $removed=@($current | Where-Object {($_ -shr 16) -in $Sources -and (!$ExpectedEntries -or $_ -in $ExpectedEntries)})
    if (!$removed.Count) {return}
    $removedSources=@($removed | ForEach-Object {$_ -shr 16})
    $saved=@($saved | Where-Object {($_ -shr 16) -notin $removedSources})
    if (!(Test-Path $Journal)) {New-Item -Path $Journal -Force | Out-Null}
    Set-ItemProperty -LiteralPath $Journal -Name RemovedMap -Type Binary -Value (ConvertTo-ScanMap ($saved+$removed))
    Set-ScanEntries $Key @($current | Where-Object {$_ -notin $removed})
}

$ErrorActionPreference='Stop'
. "$PSScriptRoot\..\ScancodeMap.ps1"
$key="HKCU:\Software\KbdRAltLab-$([guid]::NewGuid())"
$j="$key\State"
$null=New-Item $key
try {
 [uint32]$caps=0x003a0029;[uint32]$f11=0x00570029;[uint32]$changedCaps=0x003a002a
 Set-ScanEntries $key @($caps,$f11)
 Move-KbdScanEntries $key $j @(0x3a)
 if ((@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map'))) -join ',') -ne "$f11"){throw 'Unrelated source changed'}
 Move-KbdScanEntries $key $j @(0x3a)
 Move-KbdScanEntries $key $j -Restore
 $a=@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map')))
 if($a.Count -ne 2 -or $a -notcontains $caps -or $a -notcontains $f11){throw 'Restore/retry mismatch'}
 Move-KbdScanEntries $key $j @(0x3a)
 Set-ScanEntries $key @($f11,$changedCaps)
 Move-KbdScanEntries $key $j -Restore
 $a=@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map')))
 if ($a.Count -ne 2 -or $a -notcontains $changedCaps){throw 'Replaced a newer owner change'}
 Set-ScanEntries $key @($caps)
 Move-KbdScanEntries $key $j @(0x3a)
 if ((Get-Item $key).GetValueNames() -contains 'Scancode Map'){throw 'Empty map persisted'}
 Move-KbdScanEntries $key $j -Restore
 if ((@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map'))) -join ',') -ne "$caps"){throw 'Failed to restore singleton'}
 'PASS selective removal, idempotent retry, merge, edited source, empty map, restore'
 Set-ScanEntries $key @($changedCaps,$f11)
 Move-KbdScanEntries $key $j @(0x3a) -ExpectedEntries @($caps)
 if ((@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map'))) -join ',') -ne "$changedCaps,$f11"){throw 'Different Caps mapping changed'}
 Set-ScanEntries $key @($caps,$f11)
 Move-KbdScanEntries $key $j @(0x3a) -ExpectedEntries @($caps)
 if ((@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map'))) -join ',') -ne "$f11"){throw 'Exact Caps conflict retained'}
 Move-KbdScanEntries $key $j -Restore
 if ((@(Read-ScanEntries ((Get-Item $key).GetValue('Scancode Map'))) -join ',') -ne "$f11,$caps"){throw 'Conflict backup did not restore'}
 'PASS exact Caps conflict and targeted restore'
}finally{if(Test-Path $j){Remove-Item -LiteralPath $j};Remove-Item -LiteralPath $key}

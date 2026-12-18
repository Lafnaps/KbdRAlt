#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(DefaultParameterSetName='Save')]
param(
    [Parameter(Mandatory,ParameterSetName='Save')]
    [Parameter(Mandatory,ParameterSetName='Preview')]
    [string]$Path,
    [Parameter(Mandatory,ParameterSetName='Preview')][switch]$Preview,
    [Parameter(Mandatory,ParameterSetName='Rollback')][switch]$Rollback,
    [string]$Editor = (Join-Path $PSScriptRoot 'KbdRAltConfig.exe'),
    [guid]$ExpectedRevision
)
$ErrorActionPreference='Stop'
$parameters='HKLM:\SYSTEM\CurrentControlSet\Services\kbdralt\Parameters'
if (!$PSBoundParameters.ContainsKey('ExpectedRevision')) {
    $value=(Get-Item -LiteralPath $parameters).GetValue('ActiveGeneration')
    if ($null -eq $value) { $ExpectedRevision=[guid]::Empty }
    elseif ($value -is [byte[]] -and $value.Length -eq 32) { $ExpectedRevision=[guid]::new([byte[]]$value[0..15]) }
    else { throw 'Invalid active generation descriptor.' }
}
$operation=if ($Rollback) {'rollback'} elseif ($Preview) {'preview'} else {'save'}
$file=if($Rollback){'-'}else{(Resolve-Path -LiteralPath $Path).ProviderPath}
$exe=(Resolve-Path -LiteralPath $Editor).ProviderPath
# Pipeline forces PowerShell to wait for this GUI-subsystem executable.
& $exe --generation $operation $ExpectedRevision.ToString('D') $file | Out-Null
if($LASTEXITCODE){throw "Profile $operation failed (exit $LASTEXITCODE)."}

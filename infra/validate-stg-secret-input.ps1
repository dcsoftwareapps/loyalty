#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'stg-secret-input.ps1')
$inputBundle = $null
try {
    $inputBundle = Read-StagingSecretInput -Path $Path
    Write-Host 'STG external inputs passed offline validation. No credentials displayed; no Azure operations performed.'
    Write-Host 'Issuer permissions, Apple revocation/trust, APNs authorization and live connectivity remain unverified.'
} finally {
    if ($null -ne $inputBundle) { $inputBundle.Secrets.Clear() }
    $inputBundle = $null
}

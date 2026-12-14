#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][guid]$TenantId,
    [string]$RunnerIp,
    [string]$Profile = 'C:\LoyaltyCloud-STG\profile.json',
    [switch]$ApplyMigrations,
    [switch]$SchemaUnchanged,
    [switch]$InitializeDemo
)
. "$PSScriptRoot/Staging.Common.ps1"
$work = $lock = $null
$stage = 'validación del destino'
Push-Location $script:Root
try {
    if ([bool]$ApplyMigrations -eq [bool]$SchemaUnchanged) {
        throw 'STG: Elige -ApplyMigrations o confirma compatibilidad del esquema con -SchemaUnchanged.'
    }
    Initialize-StgLocal $Profile
    $lock = Open-StgLock
    Initialize-StgSession $SubscriptionId $TenantId
    if ($ApplyMigrations -or $InitializeDemo) { Assert-StgIp $RunnerIp }
    Assert-StgTools ([bool]$ApplyMigrations) $false
    $inventory = Get-StgInventory
    $state = Read-StgState
    if (-not $inventory -or -not $inventory.Complete -or -not $state -or $state.Mode -ne 'Ready') {
        throw 'STG: Deploy exige infraestructura completa y un checkpoint DPAPI confirmado.'
    }
    Assert-StgVault
    $consentMode = Get-StgMarketingConsentMode
    if ($consentMode -ne 'habilitado') {
        throw "STG: ajuste del modo QA promocional $consentMode. Reconcilia la infraestructura Bicep antes de desplegar."
    }
    if ($state.PendingQa) { throw 'STG: Completa primero la actualización pendiente de credenciales QA.' }
    $stage = 'referencias y secretos existentes'
    $expected = Get-StgExpectedSecrets $state $null
    $walletNames = @('kbeauty-pass-certificate','kbeauty-pass-certificate-password','kbeauty-apn-private-key',
        'kbeauty-apn-key-id','kbeauty-apn-team-id','loyaltycloud-google-wallet-service-account-json')
    $current = Get-StgVaultValues (@($expected.Keys) + $walletNames + 'kbeauty-wwdr-certificate')
    if (-not (Test-StgSecrets $current $expected) -or ($walletNames | Where-Object { -not $current[$_] })) {
        throw 'STG: Los secretos existentes están incompletos o no coinciden con el checkpoint DPAPI.'
    }
    $stage = 'preparación de artefactos'
    $work = New-StgWork
    Publish-StgArtifacts $work ([bool]$ApplyMigrations) ([bool]$InitializeDemo)
    $stage = 'migraciones o despliegue'
    Invoke-StgRelease $work $state $RunnerIp ([bool]$ApplyMigrations) ([bool]$InitializeDemo)
    Write-StgUrls
    Write-Host 'STG actualizado y sondas HTTP verificadas. La validación funcional queda para QA.'
} catch {
    Write-StgError $_ $stage
    exit 1
} finally {
    try { Remove-StgWork $work }
    finally {
        if ($lock) { $lock.Dispose() }
        Pop-Location
    }
}

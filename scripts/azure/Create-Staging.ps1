#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][guid]$TenantId,
    [Parameter(Mandatory)][string]$RunnerIp,
    [string]$Profile = 'C:\LoyaltyCloud-STG\profile.json',
    [switch]$Rebuild,
    [switch]$RecoverDeletedVault,
    [securestring]$QaAdminPassword,
    [securestring]$QaCashierPassword
)
. "$PSScriptRoot/Staging.Common.ps1"
$work = $lock = $wallet = $null
$stage = 'preflight local'
Push-Location $script:Root
try {
    Initialize-StgLocal $Profile
    Assert-StgIp $RunnerIp
    $wallet = Read-StagingSecretInput -Path $Profile
    $lock = Open-StgLock
    $stage = 'identidad y disponibilidad STG'
    Initialize-StgSession $SubscriptionId $TenantId
    Assert-StgTools $true $true
    $inventory = Get-StgInventory
    $deleted = @(Get-StgDeletedVault)
    $state = Read-StgState
    if (-not $state -and (-not $QaAdminPassword -or -not $QaCashierPassword)) {
        throw 'STG: La primera creación requiere ambas contraseñas QA mediante SecureString.'
    }
    if ($state -and $state.PendingQa) { throw 'STG: Completa primero la actualización pendiente de credenciales QA.' }
    if ($state -and ($QaAdminPassword -or $QaCashierPassword)) { throw 'STG: Create conserva las credenciales QA del checkpoint existente.' }
    if ($Rebuild -and $state -and -not $state.QaAdminPassword) { throw 'STG: Actualiza las credenciales QA del ambiente anterior antes de reconstruirlo.' }
    if ($inventory -and -not $state) { throw 'STG: El grupo existente carece de checkpoint DPAPI. No se adoptará automáticamente.' }
    if ($deleted.Count -and (-not $state -or ($state.Mode -ne 'Ready' -and $state.Mode -ne 'Rebuild'))) {
        throw 'STG: No se acreditó el origen local del Key Vault eliminado.'
    }
    if ($deleted.Count -and -not $RecoverDeletedVault) {
        throw 'STG: El nombre del vault está reservado. La recuperación requiere -RecoverDeletedVault y una reconstrucción confirmada.'
    }
    if ($RecoverDeletedVault -and -not $deleted.Count -and -not ($state -and $state.Mode -eq 'Rebuild' -and $state.RecoverVault)) {
        throw 'STG: No hay un vault eliminado de STG pendiente de recuperación.'
    }
    if ($Rebuild -and ($inventory -or -not $state -or $state.Mode -ne 'Ready')) {
        throw 'STG: -Rebuild requiere que el grupo haya sido eliminado y que exista el almacén anterior confirmado.'
    }
    if ($state -and $state.Mode -eq 'Ready' -and -not $inventory -and -not $Rebuild) {
        throw 'STG: El grupo anterior ya no existe. Confirma la reconstrucción con -Rebuild.'
    }
    if ($state -and $state.Mode -eq 'Ready' -and $inventory -and -not $inventory.Complete) {
        throw 'STG: La infraestructura existente está incompleta. No se reconstruirá parcialmente.'
    }
    if ($deleted.Count -and $state.Mode -eq 'Ready' -and -not $Rebuild) {
        throw 'STG: Un vault eliminado requiere reconstrucción confirmada.'
    }
    $work = New-StgWork
    Assert-StgNames $inventory ([bool]$deleted.Count) $work
    $stage = 'preparación de artefactos'
    Publish-StgArtifacts $work $true $true

    $stage = 'checkpoint DPAPI'
    if (-not $state) {
        $state = @{ Version=1; Subscription=$script:Subscription; Tenant=$script:Tenant; Mode='New' }
        foreach ($key in 'SqlPassword','Shared','Signing') {
            Set-StgValue $state $key (New-StgPassword)
        }
        $qa = New-StgQaSettings $QaAdminPassword $QaCashierPassword
        foreach ($key in $qa.Keys) { $state[$key] = $qa[$key] }
        Set-StgValue $state SqlConnection (Get-StgSqlConnection $state)
        Save-StgState $state $work
    } elseif ($Rebuild) {
        $state.PreviousSql = $state.SqlConnection
        $state.PreviousStorage = $state.StorageConnection
        $state.Remove('StorageConnection')
        $state.Mode = 'Rebuild'
        $state.RecoverVault = [bool]$deleted.Count
        Set-StgValue $state SqlPassword (New-StgPassword)
        Set-StgValue $state SqlConnection (Get-StgSqlConnection $state)
        Save-StgState $state $work
    }

    $stage = 'infraestructura y recuperación'
    if ($deleted.Count) {
        if ($state.Mode -ne 'Rebuild' -or -not $state.RecoverVault) { throw 'STG: Checkpoint de recuperación inconsistente.' }
        if (-not $inventory) {
            $tags = @($script:Tags.Keys | ForEach-Object { "$_=$($script:Tags[$_])" })
            $null = Invoke-StgAz (@('group','create','--name',$script:RG,'--location',$script:Region,'--tags') + $tags) 'recreación del grupo STG para recuperar el vault'
            $inventory = Get-StgInventory
            if (-not $inventory) { throw 'STG: No se confirmó la recreación del grupo STG.' }
        }
        $null = Invoke-StgAz @('keyvault','recover','--name',$script:Vault,'--location',$script:Region,'--resource-group',$script:RG) 'recuperación explícita del vault STG'
    }
    if ($state.Mode -ne 'Ready') {
        $parametersPath = Join-Path $work 'deployment.parameters.json'
        try {
            $parameters = @{
                '$schema'='https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
                contentVersion='1.0.0.0'
                parameters=@{
                    sqlAdministratorLogin=@{ value='loyaltycloudstgadmin' }
                    sqlAdministratorPassword=@{ value=(ConvertFrom-StgProtectedValue $state SqlPassword) }
                    apple=@{ value=@{
                        passTypeIdentifier=$wallet.Apple.PassTypeIdentifier; teamIdentifier=$wallet.Apple.TeamIdentifier
                        organizationName=$wallet.Apple.OrganizationName
                    } }
                    googleWallet=@{ value=@{
                        issuerId=[string]$wallet.GoogleWallet.IssuerId; classSuffix=$wallet.GoogleWallet.ClassSuffix
                        objectIdPrefix=$wallet.GoogleWallet.ObjectIdPrefix; programName=$wallet.GoogleWallet.ProgramName
                        issuerName=$wallet.GoogleWallet.IssuerName; logoUri=$wallet.GoogleWallet.LogoUri
                    } }
                }
            }
            [IO.File]::WriteAllText($parametersPath,($parameters | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
            $null = Invoke-StgAz @('deployment','sub','create','--location',$script:Region,'--name','loyaltycloud-stg',
                '--template-file','infra/staging/main.bicep','--parameters',"@$parametersPath",'--query','properties.provisioningState') 'aprovisionamiento Bicep'
        } finally { [IO.File]::Delete($parametersPath) }
    }
    $inventory = Get-StgInventory
    if (-not $inventory -or -not $inventory.Complete) { throw 'STG: Infraestructura STG ausente o parcial después de Bicep.' }
    Assert-StgVault
    Assert-StgAppSettings $wallet

    $stage = 'conservación y carga de secretos'
    if (-not $state.ContainsKey('StorageConnection')) {
        $storageConnection = Invoke-StgAz @('storage','account','show-connection-string','-g',$script:RG,'-n',$script:Storage,
            '--query','connectionString') 'cadena exclusiva de Storage STG'
        if ($storageConnection -cnotmatch '(?:^|;)DefaultEndpointsProtocol=https(?:;|$)' -or
            $storageConnection -cnotmatch '(?:^|;)AccountName=stloyaltycloudstg01(?:;|$)' -or
            $storageConnection -cnotmatch '(?:^|;)AccountKey=[A-Za-z0-9+/]+={0,2}(?:;|$)') {
            throw 'STG: La cadena devuelta por Storage no corresponde a STG.'
        }
        Set-StgValue $state StorageConnection $storageConnection
        Save-StgState $state $work
    }
    $expected = Get-StgExpectedSecrets $state $wallet
    $current = Get-StgVaultValues @($expected.Keys)
    if (-not (Test-StgSecrets $current $expected -Exact)) {
        if ($current.Count -eq 0 -and ($state.Mode -eq 'New' -or ($state.Mode -eq 'Rebuild' -and -not $state.RecoverVault))) {
            foreach ($key in $expected.Keys) { Set-StgVaultValue $key $expected[$key] $work }
        } elseif ($state.Mode -eq 'Rebuild' -and $state.RecoverVault) {
            $prior = $expected.Clone()
            $prior[$script:SecretNames.SqlConnection] = ConvertFrom-StgProtectedValue $state PreviousSql
            $prior[$script:SecretNames.StorageConnection] = ConvertFrom-StgProtectedValue $state PreviousStorage
            if (-not (Test-StgSecrets $current $prior -Exact)) { throw 'STG: Vault recuperado parcial o inconsistente; se requiere reconciliación manual.' }
            foreach ($key in $script:SecretNames.SqlConnection,$script:SecretNames.StorageConnection) {
                Set-StgVaultValue $key $expected[$key] $work
            }
        } else {
            throw 'STG: El vault contiene una carga parcial o distinta. No se sobrescribirán secretos existentes.'
        }
        if (-not (Test-StgSecrets (Get-StgVaultValues @($expected.Keys)) $expected -Exact)) {
            throw 'STG: La verificación posterior de secretos no coincide con el checkpoint.'
        }
    }
    if ($state.Mode -ne 'Ready') {
        $state.Mode = 'Ready'
        foreach ($key in 'PreviousSql','PreviousStorage','RecoverVault') { $state.Remove($key) }
        Save-StgState $state $work
    }

    $stage = 'migraciones, demos y despliegue'
    Wait-StgApps -References
    Invoke-StgRelease $work $state $RunnerIp $true $true
    Write-StgUrls
    Write-Host 'STG publicado. Las sondas HTTP pasaron. La validación funcional queda para QA.'
} catch {
    Write-StgError $_ $stage
    exit 1
} finally {
    try { Remove-StgWork $work }
    finally {
        if ($wallet) { $wallet.Secrets.Clear() }
        if ($lock) { $lock.Dispose() }
        Pop-Location
    }
}

#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][guid]$TenantId,
    [Parameter(Mandatory)][string]$RunnerIp,
    [string]$Profile = 'C:\LoyaltyCloud-STG\profile.json',
    [securestring]$QaAdminPassword,
    [securestring]$QaCashierPassword
)
. "$PSScriptRoot/Staging.Common.ps1"
$work = $lock = $null
$stage = 'validación del destino'
Push-Location $script:Root
try {
    Initialize-StgLocal $Profile
    $lock = Open-StgLock
    Initialize-StgSession $SubscriptionId $TenantId
    Assert-StgIp $RunnerIp
    $inventory = Get-StgInventory
    $state = Read-StgState
    if (-not $inventory.Complete -or -not $state -or $state.Mode -ne 'Ready') {
        throw 'STG: Se requiere infraestructura completa y el checkpoint DPAPI confirmado.'
    }
    Assert-StgVault
    Assert-StgAppSettings
    $connection = Get-StgSqlConnection $state
    if ($connection -cne (ConvertFrom-StgProtectedValue $state SqlConnection)) {
        throw 'STG: La conexión SQL local difiere del destino autorizado.'
    }
    $stage = 'comparación de secretos y preparación del checkpoint'
    $expected = Get-StgExpectedSecrets $state $null
    $walletNames = @('kbeauty-pass-certificate','kbeauty-pass-certificate-password','kbeauty-apn-private-key',
        'kbeauty-apn-key-id','kbeauty-apn-team-id','loyaltycloud-google-wallet-service-account-json','kbeauty-wwdr-certificate')
    $current = Get-StgVaultValues (@($expected.Keys) + $walletNames)
    $pending = $state.PendingQa
    foreach ($key in $script:SecretNames.Keys) {
        $name = $script:SecretNames[$key]
        if ($current.ContainsKey($name) -and $current[$name] -ceq $expected[$name]) { continue }
        if ($pending -and $key -in @('SuperAdminUsername','SuperAdminHash') -and
            $current[$name] -ceq (ConvertFrom-StgProtectedValue $pending $key)) { continue }
        throw 'STG: Los secretos del vault difieren del checkpoint de esta operación.'
    }
    if ($pending -and ($QaAdminPassword -or $QaCashierPassword)) {
        throw 'STG: Hay una actualización pendiente. Reintenta sin parámetros de contraseña para usar el checkpoint.'
    }
    if (-not $pending -and (-not $QaAdminPassword -or -not $QaCashierPassword)) {
        throw 'STG: Indica ambas contraseñas QA mediante SecureString.'
    }
    $work = New-StgWork
    $null = Invoke-StgDotnet @('build','src/LoyaltyCloud.Tools','-c','Release') 'compilación local de Tools'
    if (-not $pending) {
        $pending = New-StgQaSettings $QaAdminPassword $QaCashierPassword
        $state.PendingQa = $pending
        Save-StgState $state $work
    }

    $stage = 'actualización de cuentas demo'
    $rule = 'stg-runner-' + [guid]::NewGuid().ToString('N')
    try {
        $null = Invoke-StgAz @('sql','server','firewall-rule','create','-g',$script:RG,'-s',$script:Sql,'-n',$rule,
            '--start-ip-address',$RunnerIp,'--end-ip-address',$RunnerIp) 'apertura SQL temporal para QA'
        Start-Sleep -Seconds 15
        Invoke-StgDemo $pending $connection -UpdatePasswords
    } finally {
        try {
            $rules = @(Invoke-StgAz @('sql','server','firewall-rule','list','-g',$script:RG,'-s',$script:Sql) 'localización de regla SQL temporal' 4)
            if ($rules.name -contains $rule) {
                $null = Invoke-StgAz @('sql','server','firewall-rule','delete','-g',$script:RG,'-s',$script:Sql,'-n',$rule) 'retiro de regla SQL temporal' 4
            }
        } catch {
            Write-Warning "No se confirmó el retiro de la regla temporal $rule en SQL STG."
            throw 'STG: Falló el cierre del acceso SQL temporal.'
        }
    }

    $stage = 'actualización de SuperAdmin'
    foreach ($key in 'SuperAdminHash','SuperAdminUsername') {
        $name = $script:SecretNames[$key]
        $value = ConvertFrom-StgProtectedValue $pending $key
        if ($current[$name] -cne $value) { Set-StgVaultValue $name $value $work }
    }
    Wait-StgApps -References
    $null = Invoke-StgAz @('webapp','restart','-g',$script:RG,'-n',$script:Apps.Admin) 'reinicio de Admin STG'
    Wait-StgApps

    foreach ($key in $pending.Keys) { $state[$key] = $pending[$key] }
    foreach ($key in 'PendingQa','SuperAdminPassword','PuntosAdmin','PuntosCashier','SellosAdmin','SellosCashier') {
        $state.Remove($key)
    }
    Save-StgState $state $work
    Write-Host 'Credenciales QA actualizadas. Verifica los cinco accesos.'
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

#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][guid]$TenantId,
    [string]$Profile = 'C:\LoyaltyCloud-STG\profile.json'
)
. "$PSScriptRoot/Staging.Common.ps1"
$lock = $null
try {
    Initialize-StgSession $SubscriptionId $TenantId
    Initialize-StgLocal $Profile
    $lock = Open-StgLock
    $inventory = Get-StgInventory
    if (-not $inventory) {
        Write-Host "Resource Group ausente: $script:RG"
        if (@(Get-StgDeletedVault).Count) { Write-Host 'El vault de STG está en soft-delete.' }
        return
    }
    if ($inventory.Resources.ContainsKey("Microsoft.KeyVault/vaults/$script:Vault")) { Assert-StgVault }
    Assert-StgChildren $inventory
    Write-Host "Grupo a eliminar: $script:GroupId"
    foreach ($resource in $inventory.Resources.Values | Sort-Object id) { Write-Host "  $($resource.id)" }
    if ($inventory.Resources.ContainsKey("Microsoft.Storage/storageAccounts/$script:Storage")) { Write-Host '  Blob service default y contenedor passes (si existe)' }
    if ($inventory.Resources.ContainsKey("Microsoft.Sql/servers/$script:Sql")) { Write-Host '  Reglas stg-app-* verificadas' }
    $confirmation = Read-Host 'Para eliminar estos recursos, escribe el identificador completo del grupo'
    if ($confirmation -cne $script:GroupId) { throw 'STG: No se confirmó la eliminación del grupo STG.' }
    $second = Get-StgInventory
    if (-not $second -or (Compare-StgInventory $inventory $second)) { throw 'STG: El inventario cambió después de la confirmación.' }
    if ($second.Resources.ContainsKey("Microsoft.KeyVault/vaults/$script:Vault")) { Assert-StgVault }
    Assert-StgChildren $second
    $null = Invoke-StgAz @('group','delete','--name',$script:RG,'--yes','--no-wait') 'solicitud de eliminación'
    for ($i=0; $i -lt 120; $i++) {
        if (-not (Invoke-StgAz @('group','exists','--name',$script:RG) 'verificación de eliminación')) {
            Write-Host 'El Resource Group fue eliminado.'
            if (@(Get-StgDeletedVault).Count) { Write-Host 'Key Vault en soft-delete, sujeto a su retención de 90 días.' }
            else { Write-Host 'El vault eliminado aún no aparece en el inventario de soft-delete.' }
            return
        }
        Start-Sleep -Seconds 10
    }
    throw 'STG: La eliminación no se confirmó dentro de 20 minutos. Consulta el estado antes de reintentar.'
} catch {
    Write-StgError $_ 'eliminación STG'
    exit 1
} finally {
    if ($lock) { $lock.Dispose() }
}

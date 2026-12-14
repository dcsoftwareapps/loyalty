#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][guid]$TenantId
)
. "$PSScriptRoot/Staging.Common.ps1"
try {
    Initialize-StgSession $SubscriptionId $TenantId
    $inventory = Get-StgInventory -Observe
    if (-not $inventory) {
        Write-Host "Resource Group ausente: $script:RG"
        if (@(Get-StgDeletedVault).Count) { Write-Host 'El Key Vault de STG está en soft-delete.' }
        return
    }
    Write-Host "Resource Group presente: $script:RG"
    Write-StgUrls
    if ($inventory.Resources.ContainsKey("Microsoft.Web/serverfarms/$script:Plan")) {
        $plan = Invoke-StgAz @('appservice','plan','show','-g',$script:RG,'-n',$script:Plan) 'estado del plan'
        Write-Host "Plan: $($plan.status) / $($plan.sku.name)"
    } else { Write-Host 'Plan ausente.' }
    if ($inventory.Resources.ContainsKey("Microsoft.Sql/servers/$script:Sql")) {
        $server = Invoke-StgAz @('sql','server','show','-g',$script:RG,'-n',$script:Sql) 'estado de SQL Server'
        Write-Host "SQL Server: $($server.state)"
        if ($inventory.Resources.ContainsKey("Microsoft.Sql/servers/$script:Sql/databases/$script:Db")) {
            $db = Invoke-StgAz @('sql','db','show','-g',$script:RG,'-s',$script:Sql,'-n',$script:Db) 'estado de la base'
            Write-Host "SQL Database: $($db.status) / $($db.sku.name) / $($db.sku.capacity) DTU"
        } else { Write-Host 'SQL Database ausente.' }
    } else { Write-Host 'SQL ausente.' }
    Write-Host "Storage presente: $($inventory.Resources.ContainsKey("Microsoft.Storage/storageAccounts/$script:Storage"))"
    Write-Host "Key Vault presente: $($inventory.Resources.ContainsKey("Microsoft.KeyVault/vaults/$script:Vault"))"
    foreach ($kind in $script:Apps.Keys) {
        $app = $script:Apps[$kind]
        if (-not $inventory.Resources.ContainsKey("Microsoft.Web/sites/$app")) { Write-Host "$kind ausente."; continue }
        $site = Invoke-StgAz @('webapp','show','-g',$script:RG,'-n',$app) 'estado de App Service'
        $probe = Get-StgHttp $kind
        $http = if ($probe.Code -eq 0) { 'sin respuesta' } else { "HTTP $($probe.Code), esperado $($probe.Expected)" }
        Write-Host "$kind : $($site.state) / $http"
        if ($kind -eq 'API') {
            $consentMode = Get-StgMarketingConsentMode
            Write-Host "  Ajuste del modo QA promocional: $consentMode."
        }
        try {
            $references = @(Get-StgReferences $app)
            $unresolved = @($references | Where-Object { -not $_.Resolved })
            Write-Host "  Referencias Key Vault: $($references.Count); sin resolver: $($unresolved.Count)."
            foreach ($reference in $unresolved) { Write-Host "    $($reference.Name)" }
        } catch { Write-Host '  Estado de referencias no disponible.' }
    }
    Write-Host 'Disponibilidad funcional, autenticación e integraciones Wallet pendientes de QA.'
} catch {
    Write-StgError $_ 'consulta de estado'
    exit 1
}

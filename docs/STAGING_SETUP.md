# LoyaltyCloud STG Setup

> 2026-12-01: historical infrastructure/runbook below. The source migration to
> .NET 10 backend Release and Android Debug compilation are developer-confirmed;
> tests/runtime/STG validation remain pending. Existing .NET 9 runtime
> commands/defaults must not be used for migrated binaries. See
> [NET10_MIGRATION.md](NET10_MIGRATION.md).
>
> Phase 3 defines the disposable STG infrastructure in Bicep. STG is currently
> absent. Phase 4 defines the demo initialization command. Application publication
> and live validation belong to later phases.

## Phase 3 — Bicep definition

**STG-001 — Promotional notification QA.** The canonical app module
`infra/staging/apps.bicep` sets `TargetedNotifications__AllowUnconsentedRecipientsInStaging=true`
on the STG API, which also hosts the notification worker. Both environment
variables remain `Staging`. Admin gets the effective mode from the API.
Use synthetic customers and authorized test devices only.

`Create-Staging.ps1` applies the Bicep settings and verifies them.
`Get-StagingStatus.ps1` reports whether the flag is enabled, absent or disabled.
`Deploy-Staging.ps1` checks the flag before publishing and preserves App Settings.
If the setting is missing, reconcile the environment through the canonical
Bicep procedure. The older `infra/create-stg.ps1`, `infra/stg.bicepparam` and
`scripts/deploy-stg.ps1` are separate legacy paths that do not guarantee this
setting. See the [QA checklist](features/targeted-wallet-notifications/stg-qa-checklist.md).

[infra/staging/main.bicep](../infra/staging/main.bicep) is the subscription-scope
entry point. It defines `rg-loyaltycloud-stg` in `westus3`, a shared Linux B1 plan
(`asp-loyaltycloud-stg-01`), `loyaltycloud-api-stg-01` and
`loyaltycloud-admin-linux-stg-01` on .NET 10, `sql-loyaltycloud-stg-01` with
`LoyaltyCloudStg` (provisioned Basic, 5 DTU, 2 GB),
`stloyaltycloudstg01` (Standard LRS, private `passes` container) and
`kv-loyaltycloud-stg-01` (Standard, RBAC). Tags identify the application,
environment, disposable lifecycle and Bicep ownership. App Service uses the
default Azure domains, HTTPS, TLS 1.2 minimum for the site and SCM, disabled FTPS
and Always On. Admin enables WebSockets and session affinity.

Required parameters: the STG SQL administrator login and a secure password
(`sqlAdministratorLogin`, `sqlAdministratorPassword`), the `apple` object
(`passTypeIdentifier`, `teamIdentifier`, `organizationName`) and the
`googleWallet` object (`issuerId`, `classSuffix`, `objectIdPrefix`,
`programName`, `issuerName`, `logoUri`). Use a public HTTPS image reachable by
Google for `GoogleWallet.LogoUri`. Take Wallet metadata from the profile validated by
[the offline preflight](STAGING_SECRET_INPUT.md). Pass the SQL password through
the future provisioning workflow's secure parameter handling and reuse it for an
existing environment. The future workflow must verify the intended subscription
and tenant, and confirm name availability or ownership as STG before deployment.

Both apps use Staging, real Wallet implementations, the STG API Apple callback,
and the Linux STG Admin origin for Google Wallet. Google identifiers come from
the preflight-validated STG prefixes. API uses that same Admin origin for CORS
and consumes `CashierAuth:SigningKey`. Admin uses the STG API and its own public
base URL, plus the SuperAdmin credentials. Stripe is disabled and SMTP credentials
are absent. Enabling QA payment or email tests requires explicit test settings.
Billing email additionally requires enablement in `BillingSettings`.

Both app identities are system-assigned and receive **Key Vault Secrets User**
on the dedicated vault. The .NET configuration provider enumerates secrets at
startup, and Apple reads its existing `kbeauty-*` secrets directly through the
SDK. Versionless App Service references cover SQL, Blob, the shared Admin API
secret, Google service-account JSON, the API Cashier key
(`loyaltycloud-cashier-auth-signing-key`) and Admin's SuperAdmin settings. Blob
keeps Shared Key support for the current connection-string/SAS contract. The
templates neither write secrets nor retrieve Storage keys. The later uploader
must populate the references and allow for RBAC propagation before publishing.

SQL uses the public endpoint with TLS 1.2 minimum and one firewall rule per
current outbound IP of either app. Rules use each IP as both endpoints.
An empty App Service IP list grants no access. The template excludes the broad
Azure-services exception. Reconcile obsolete
`stg-app-*` rules if the outbound IPs change, since incremental deployment does
not remove stale rules. For a later migration, add a temporary single-IP rule for
the approved runner's public egress and remove it immediately afterward,
including on failure. Verify the effective firewall and app connectivity before
running migrations or publishing.

Key Vault soft-delete retains its globally unique name for 90 days. Purge
protection prevents early purge. If the name is reserved by a deleted vault,
verify the deleted vault belongs to this STG environment and recover it
explicitly before deploying, or wait for retention to expire. Recovery does not
restore the former role assignments. Reapply Bicep RBAC to the current identities
and reconcile the secrets, refreshing any references to recreated SQL or
Storage. There is no automatic recovery or purge.

Local lint and compilation passed with Bicep CLI 0.45.15. Azure deployment,
default hostnames, runtime availability, effective permissions, the firewall and
Apple/Google integration remain to be validated during provisioning and QA.

## Phase 4 — Demo initialization

After STG is provisioned, the schema is migrated and the runner is temporarily
allowed through the SQL firewall, run the following from the repository root:

```powershell
$env:DOTNET_ENVIRONMENT = 'Staging'
dotnet run --project src/LoyaltyCloud.Tools -- initialize-stg-demo --confirm-stg
```

`--confirm-stg` is required and is the only command argument. The command rejects
environment values other than `Staging`, including a conflicting
`ASPNETCORE_ENVIRONMENT`. It reads SQL only from the process variable
`LOYALTYCLOUD_STG_SQL_CONNECTION_STRING`. The runner must inject the resolved STG
connection string for SQL authentication from the STG vault. The command accepts
only `sql-loyaltycloud-stg-01.database.windows.net` and `LoyaltyCloudStg`,
rebuilds the connection with TLS and certificate validation, and checks the
server and database reported by SQL before querying or writing demo data.
The command loads neither application settings files nor a Key Vault provider.

Inject the following secrets into the child process environment via the
automation runner's secret store. Keep them out of arguments, shell transcripts,
logs and checked-in files. Remove the process variables after use.

| Variable | Purpose |
| --- | --- |
| `LOYALTYCLOUD_STG_DEMO_PUNTOS_ADMIN_PASSWORD` | Create `admin` in `demo-puntos` |
| `LOYALTYCLOUD_STG_DEMO_PUNTOS_CASHIER_PASSWORD` | Create `cajero` in `demo-puntos` |
| `LOYALTYCLOUD_STG_DEMO_SELLOS_ADMIN_PASSWORD` | Create `admin` in `demo-sellos` |
| `LOYALTYCLOUD_STG_DEMO_SELLOS_CASHIER_PASSWORD` | Create `cajero` in `demo-sellos` |
| `SuperAdmin__Username`, `SuperAdmin__PasswordHash` | Resolved platform settings from the same STG vault secrets that Admin references |

New demo users require the existing minimum of eight password characters.
SuperAdmin remains configuration-backed. The command checks for both resolved
settings and leaves them and the Admin sign-in flow intact. Verify the actual
SuperAdmin login during QA.

The command provisions **Demo Puntos** (`demo-puntos`, Points) and
**Demo Sellos** (`demo-sellos`, Stamps) with the standard onboarding defaults.
Both get `admin` and `cajero` through the existing tenant provisioning and staff
services. Only normal initial configuration and levels are created, with no
sample customers, cards, transactions, rewards, gift cards or campaigns.
Demo Sellos is ready for staff sign-in and configuration. Activating its stamp
program later through Admin requires a final-stamp reward under the existing rules.

Both tenants are handled in one SQL transaction. Repeated runs create missing
tenants or users and preserve existing active matches, including their passwords,
settings and trial dates. Password variables for existing users are optional.
Conflicts in tenant name, slug, program, active status, or required username or
role abort the transaction with a sanitized diagnostic. Exit codes are `0` for
success, `1` for a conflict or operational failure, and `2` for rejected startup
inputs. Functional validation is pending until STG is available.

## Phase 5 — STG lifecycle scripts

Run from the repository root in PowerShell 7.4+ on Windows. Use the same
Windows account and machine that prepared the DPAPI profile. Sign in to
Azure CLI and select the approved AzureCloud subscription before running
these commands. Supply its subscription and tenant IDs explicitly. The
operator needs permissions for subscription-scope Bicep and app identity RBAC
assignments, STG resource administration, and secret list/get/set on the STG
vault. Use access scoped to STG. Install Bicep CLI, the .NET 10 SDK and `tar`,
and restore the repo's local `dotnet-ef` tool before provisioning.

```powershell
$subscription = '<approved STG subscription GUID>'
$tenant = '<approved STG tenant GUID>'
$runnerIp = '<operator public IPv4 egress>'

$qaAdmin = Read-Host 'QA admin password' -AsSecureString
$qaCashier = Read-Host 'QA cashier password' -AsSecureString
& ./scripts/azure/Create-Staging.ps1 -SubscriptionId $subscription -TenantId $tenant -RunnerIp $runnerIp -QaAdminPassword $qaAdmin -QaCashierPassword $qaCashier
pwsh -NoProfile -File ./scripts/azure/Get-StagingStatus.ps1 -SubscriptionId $subscription -TenantId $tenant
pwsh -NoProfile -File ./scripts/azure/Deploy-Staging.ps1 -SubscriptionId $subscription -TenantId $tenant -ApplyMigrations -RunnerIp $runnerIp
pwsh -NoProfile -File ./scripts/azure/Remove-Staging.ps1 -SubscriptionId $subscription -TenantId $tenant
```

Create, Deploy and Remove accept `-Profile`, which defaults to
`C:\LoyaltyCloud-STG\profile.json`. Use one operator/runner at a time.
The lock protects concurrent runs sharing the local protected directory.
Supply the two QA passwords only for a fresh Create. Resume or rebuild with
the existing checkpoint and omit the password arguments. Update a legacy
checkpoint in the live environment before deleting it for rebuild.

- **Create** runs the Wallet preflight before Azure writes, checks names,
  runtime and vault reservation, and applies the STG Bicep. It seeds the
  vault, waits for reference resolution, migrates, initializes both demos
  and publishes. A rerun reuses the local checkpoint and verifies the
  existing vault values. Existing infrastructure without the checkpoint
  is rejected.
- **Deploy** requires an existing, labeled STG and the confirmed checkpoint.
  Use `-SchemaUnchanged` for a release explicitly confirmed compatible with
  the current schema. Use `-ApplyMigrations` for pending migrations.
  `-InitializeDemo` can be combined with either mode. `-RunnerIp` is required
  for migrations or demo initialization. Build the Release .NET 10 Linux
  framework-dependent projects and package with `tar -a -c -f` before
  stopping both apps. Wait for both to stop before touching SQL. Upload both
  ZIPs through SCM with automatic restart disabled, then start the apps.
  A migration, seed or ZIP failure never triggers an automatic restart.
- **Status** reads ARM state and Key Vault reference resolution without
  reading secret values. The Admin login page and the expected method
  rejection on API's public join route are HTTP probes. They do not test
  database readiness, auth or Wallet integration.
- **Remove** lists and validates the full resource IDs, tags and approved
  inventory. Unexpected resources, SQL rules, databases, slots or Blob
  containers block removal. Confirm by typing the exact group ID shown.
  The script rechecks inventory, requests group deletion, waits for it and
  reports vault soft-delete. It leaves local credentials and external Wallet
  objects in place.

### Protected checkpoint and QA access

`qa-staging.clixml` lives beside the profile in its user-only directory.
The checkpoint binds values to the approved subscription and tenant and stores
secret fields as DPAPI `SecureString` values. SQL, Storage, the Admin API
secret and the Cashier signing key are generated or obtained once per required
resource lifecycle. The operator supplies two QA passwords: one for SuperAdmin
and both tenant admins, and one for both cashiers. SuperAdmin uses Tools'
`hash-password` command, and the demo initializer uses the normal staff hashes.
Wallet values come from the phase 2 reader. Vault writes use `--file` in a
user-only work directory. Bicep receives the SQL password in a protected local
parameter file. Both files are removed in `finally`. Credentials for EF and
Tools are passed via a temporary process environment, never command arguments.

To use one QA password, open a private PowerShell session with clipboard
history/sync and transcription disabled. Select only the needed field, paste
into the intended STG login, then clear the clipboard:

```powershell
$store = Import-Clixml -LiteralPath 'C:\LoyaltyCloud-STG\qa-staging.clixml'
$field = 'QaAdminPassword' # or QaCashierPassword
try {
    [Net.NetworkCredential]::new('', $store[$field]).Password | Set-Clipboard
    $null = Read-Host 'Paste into the STG login, then press Enter to clear the clipboard'
} finally {
    Set-Clipboard -Value ''
    Remove-Variable store
}
```

SuperAdmin and tenant admins use `admin`. Cashiers use
`cajero` in their respective demo tenant. Individual values can also be
passed as `SecureString` directly to a local consumer.

To update an existing STG explicitly, use the same prompts as above and run:

```powershell
& ./scripts/azure/Set-StagingQaCredentials.ps1 -SubscriptionId $subscription -TenantId $tenant -RunnerIp $runnerIp -QaAdminPassword $qaAdmin -QaCashierPassword $qaCashier
```

The script builds Tools locally, changes the four existing demo accounts in one
SQL transaction, and updates only the two SuperAdmin secrets. It refreshes the
Key Vault references and restarts Admin. There are no application deployments
or schema changes. A failed update retains its protected pending checkpoint.
Retry the same command without the two password parameters to resume. Normal
deployments never change existing passwords.

### Recovery and partial failure

The temporary single-IP SQL rule is removed in `finally`. If removal cannot
be confirmed, use the reported rule name to remove that exact rule in Azure
before retrying. After an interrupted credential upload, inspect only the
approved vault and reconcile missing values with the original checkpoint
and input profile. The scripts stop on a mixed, disabled or inconsistent
secret set. Never discard the checkpoint to force regeneration.

After confirmed group deletion, pass `-Rebuild` to Create with the prior
checkpoint. If the vault name is reserved, add `-RecoverDeletedVault`.
Recovery requires the deleted vault's original resource ID, region and STG
tags to match. Bicep reapplies RBAC. When the old vault is recovered, only the
connection strings for the recreated SQL and Storage are replaced. SQL gets a
new password. The remaining secrets are kept. An unknown deleted vault blocks
recovery. Wait for retention expiry or resolve its ownership separately.

If EF or demo initialization fails, the apps stay stopped and no schema
downgrade is attempted. Correct the cause and retry with the same release and
checkpoint. If Azure rejects ZIP deployment to a stopped site's SCM endpoint,
the scripts stop rather than starting old binaries against the new schema.
Confirm this path on the first live STG run. HTTP probes and reference
resolution are the automated gates. Full readiness would require an approved
application change and is deferred to QA.

## Historical runbook

The inventory and commands below describe the previous STG environment.

Este documento reconstruye el procedimiento real seguido para crear el ambiente STG de LoyaltyCloud. No es una guia generica: refleja los recursos, scripts, comandos finales, ajustes y problemas encontrados durante la preparacion del ambiente.

## 1. Objetivo

Crear un ambiente STG completamente separado de PROD para validar LoyaltyCloud antes de cambios productivos.

El ambiente STG debe tener recursos propios para:

- API.
- Admin.
- SQL Server y SQL Database.
- Storage.
- Key Vault.
- Managed Identities.
- RBAC.
- App Settings.
- Secrets.

El ambiente STG no debe reutilizar bases, Web Apps, Key Vault ni Storage de PROD.

## 2. Recursos Creados

Los recursos reales usados para STG son:

| Recurso | Nombre |
| --- | --- |
| Resource Group | `rg-loyaltycloud-stg` |
| API App Service Plan Linux | `asp-loyaltycloud-api-stg-01` |
| API Linux App Service | `loyaltycloud-api-stg-01` |
| Admin App Service Plan Windows | `asp-loyaltycloud-admin-stg-01` |
| Admin Windows App Service | `loyaltycloud-admin-stg-01` |
| SQL Server | `sql-loyaltycloud-stg-01` |
| SQL Database | `LoyaltyCloudStg` |
| Storage Account | `stloyaltycloudstg01` |
| Blob Container | `passes` |
| Key Vault | `kv-loyaltycloud-stg-01` |
| API Managed Identity | System-assigned identity de `loyaltycloud-api-stg-01` |
| Admin Managed Identity | System-assigned identity de `loyaltycloud-admin-stg-01` |
| API URL | `https://loyaltycloud-api-stg-01.azurewebsites.net` |
| Admin URL | `https://loyaltycloud-admin-stg-01.azurewebsites.net` |

RBAC configurado:

- `Key Vault Secrets User` para la Managed Identity de API sobre `kv-loyaltycloud-stg-01`.
- `Key Vault Secrets User` para la Managed Identity de Admin sobre `kv-loyaltycloud-stg-01`.

## 3. Comandos Azure CLI

El procedimiento final se ejecuta mediante scripts PowerShell del repositorio:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -Execute
```

Para permitir migraciones o validacion desde una IP local especifica:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -DeveloperIp <public-ip> -Execute
```

Para permitir conexiones desde servicios Azure:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -AllowAzureServices -Execute
```

Para configurar secretos manuales, ejecutar solo el bloque que corresponda.

Admin API:

```powershell
.\infra\configure-stg-secrets.ps1 -Suffix 01 -ConfigureAdminApi -Execute
```

SuperAdmin:

```powershell
.\infra\configure-stg-secrets.ps1 -Suffix 01 -ConfigureSuperAdmin -Execute
```

Apple Wallet:

```powershell
.\infra\configure-stg-secrets.ps1 -Suffix 01 -ConfigureAppleWallet -Execute
```

Google Wallet:

```powershell
.\infra\configure-stg-secrets.ps1 `
  -Suffix 01 `
  -ConfigureGoogleWallet `
  -GoogleWalletServiceAccountJsonPath "C:\secure\google-wallet-stg.json" `
  -Execute
```

Los comandos efectivos finales que ejecuta el script de infraestructura son:

```powershell
az group create --name rg-loyaltycloud-stg --location westus3 -o none
```

```powershell
az appservice plan create --resource-group rg-loyaltycloud-stg --name asp-loyaltycloud-api-stg-01 --location westus3 --sku B1 --is-linux -o none
```

```powershell
az appservice plan create --resource-group rg-loyaltycloud-stg --name asp-loyaltycloud-admin-stg-01 --location westus3 --sku B1 -o none
```

```powershell
az sql server create --resource-group rg-loyaltycloud-stg --name sql-loyaltycloud-stg-01 --location westus3 --admin-user loyaltysqladmin --admin-password <prompted-securely> -o none
```

```powershell
az sql db create --resource-group rg-loyaltycloud-stg --server sql-loyaltycloud-stg-01 --name LoyaltyCloudStg --edition GeneralPurpose --compute-model Serverless --family Gen5 --capacity 1 --min-capacity 0.5 --auto-pause-delay 60 --max-size 32GB --backup-storage-redundancy Local --zone-redundant false -o none
```

```powershell
az storage account create --resource-group rg-loyaltycloud-stg --name stloyaltycloudstg01 --location westus3 --sku Standard_LRS --kind StorageV2 --https-only true --min-tls-version TLS1_2 --allow-blob-public-access false -o none
```

```powershell
az storage container create --name passes --connection-string <stg-storage-connection-string> --public-access off -o none
```

```powershell
az keyvault create --resource-group rg-loyaltycloud-stg --name kv-loyaltycloud-stg-01 --location westus3 --enable-rbac-authorization true --retention-days 90 -o none
```

API Linux Web App:

```powershell
az webapp create --resource-group rg-loyaltycloud-stg --plan asp-loyaltycloud-api-stg-01 --name loyaltycloud-api-stg-01 --runtime "DOTNETCORE|9.0" -o none
```

Admin Windows Web App:

```powershell
az webapp create --resource-group rg-loyaltycloud-stg --plan asp-loyaltycloud-admin-stg-01 --name loyaltycloud-admin-stg-01 -o none
```

```powershell
az webapp config set --resource-group rg-loyaltycloud-stg --name loyaltycloud-admin-stg-01 --net-framework-version v9.0 -o none
```

Configuracion comun de Web Apps:

```powershell
az webapp update --resource-group rg-loyaltycloud-stg --name <web-app-name> --https-only true -o none
```

```powershell
az webapp config set --resource-group rg-loyaltycloud-stg --name <web-app-name> --ftps-state Disabled --always-on false -o none
```

Managed Identity:

```powershell
az webapp identity assign --resource-group rg-loyaltycloud-stg --name <web-app-name> -o json
```

RBAC de Key Vault:

```powershell
az role assignment create --assignee-object-id <principal-id> --assignee-principal-type ServicePrincipal --role "Key Vault Secrets User" --scope /subscriptions/<subscription-id>/resourceGroups/rg-loyaltycloud-stg/providers/Microsoft.KeyVault/vaults/kv-loyaltycloud-stg-01 -o none
```

Secrets automaticos:

```powershell
az keyvault secret set --vault-name kv-loyaltycloud-stg-01 --name loyaltycloud-sql-connection-string --value <stg-sql-connection-string> -o none
```

```powershell
az keyvault secret set --vault-name kv-loyaltycloud-stg-01 --name loyaltycloud-storage-connection-string --value <stg-storage-connection-string> -o none
```

App Settings:

```powershell
az webapp config appsettings set --resource-group rg-loyaltycloud-stg --name loyaltycloud-api-stg-01 --settings <settings> -o none
```

```powershell
az webapp config appsettings set --resource-group rg-loyaltycloud-stg --name loyaltycloud-admin-stg-01 --settings <settings> -o none
```

## 4. App Settings

### API

App Settings configurados para `loyaltycloud-api-stg-01`:

| Setting | Valor |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Staging` |
| `DOTNET_ENVIRONMENT` | `Staging` |
| `ConnectionStrings__DefaultConnection` | Key Vault reference a `loyaltycloud-sql-connection-string` |
| `Azure__KeyVaultUri` | `https://kv-loyaltycloud-stg-01.vault.azure.net/` |
| `Azure__BlobStorage__ConnectionString` | Key Vault reference a `loyaltycloud-storage-connection-string` |
| `Azure__BlobStorage__PassContainer` | `passes` |
| `Azure__BlobStorage__SasExpirationMinutes` | `15` |
| `AdminApi__SharedSecret` | Key Vault reference a `loyaltycloud-admin-api-shared-secret` |
| `Apple__WebServiceURL` | `https://loyaltycloud-api-stg-01.azurewebsites.net` |
| `Apple__PassTypeIdentifier` | `pass.com.kbeautymx.loyalty` |
| `Apple__TeamIdentifier` | `HS2XCFGQ75` |
| `Apple__OrganizationName` | `KBeauty MX` |
| `Apple__ApnHost` | `https://api.push.apple.com` |
| `Wallet__UseRealPassSigning` | `true` |
| `Wallet__UseRealApns` | `true` |
| `Cors__AllowedOrigins` | `https://loyaltycloud-admin-stg-01.azurewebsites.net` |
| `LoyaltyMaintenance__Enabled` | `true` |
| `LoyaltyMaintenance__RunOnStartup` | `false` |
| `LoyaltyMaintenance__IntervalHours` | `12` |
| `LoyaltyMaintenance__RunAtLocalTime` | `02:00` |
| `LoyaltyMaintenance__TimeZoneId` | `America/Tijuana` |
| `LoyaltyNotifications__Enabled` | `true` |
| `LoyaltyNotifications__RunOnStartup` | `false` |
| `LoyaltyNotifications__PollIntervalSeconds` | `43200` |
| `LoyaltyNotifications__BatchSize` | `25` |
| `LoyaltyNotifications__MaxAttempts` | `3` |
| `LoyaltyNotifications__VisibleEventPriorityHours` | `24` |
| `CustomNotificationCampaigns__BatchSize` | `50` |
| `GoogleWallet__Enabled` | `false` |
| `GoogleWallet__IssuerId` | empty |
| `GoogleWallet__ClassSuffix` | `loyalty` |
| `GoogleWallet__ObjectIdPrefix` | `member` |
| `GoogleWallet__ProgramName` | `KBeauty Loyalty` |
| `GoogleWallet__IssuerName` | `KBeauty MX` |
| `GoogleWallet__LogoUri` | empty |
| `GoogleWallet__WideLogoUri` | empty |
| `GoogleWallet__HeroImageUri` | empty |
| `GoogleWallet__HexBackgroundColor` | `#FFFFFF` |
| `GoogleWallet__ServiceAccountJson` | Key Vault reference a `loyaltycloud-google-wallet-service-account-json` |
| `Provisioning__TrialDays` | `14` |
| `Billing__GracePeriodDays` | `7` |

### Admin

App Settings configurados para `loyaltycloud-admin-stg-01`:

| Setting | Valor |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Staging` |
| `DOTNET_ENVIRONMENT` | `Staging` |
| `ConnectionStrings__DefaultConnection` | Key Vault reference a `loyaltycloud-sql-connection-string` |
| `Azure__KeyVaultUri` | `https://kv-loyaltycloud-stg-01.vault.azure.net/` |
| `Azure__BlobStorage__ConnectionString` | Key Vault reference a `loyaltycloud-storage-connection-string` |
| `Azure__BlobStorage__PassContainer` | `passes` |
| `Azure__BlobStorage__SasExpirationMinutes` | `15` |
| `Admin__ApiBaseUrl` | `https://loyaltycloud-api-stg-01.azurewebsites.net` |
| `Admin__Auth__SessionHours` | `168` |
| `AdminApi__SharedSecret` | Key Vault reference a `loyaltycloud-admin-api-shared-secret` |
| `SuperAdmin__Username` | Key Vault reference a `loyaltycloud-superadmin-username` |
| `SuperAdmin__PasswordHash` | Key Vault reference a `loyaltycloud-superadmin-password-hash` |
| `SuperAdmin__SessionHours` | `8` |
| `Apple__WebServiceURL` | `https://loyaltycloud-api-stg-01.azurewebsites.net` |
| `Apple__PassTypeIdentifier` | `pass.com.kbeautymx.loyalty` |
| `Apple__TeamIdentifier` | `HS2XCFGQ75` |
| `Apple__OrganizationName` | `KBeauty MX` |
| `Apple__ApnHost` | `https://api.push.apple.com` |
| `Wallet__UseRealPassSigning` | `true` |
| `Wallet__UseRealApns` | `true` |
| `GoogleWallet__Enabled` | `false` |
| `GoogleWallet__IssuerId` | empty |
| `GoogleWallet__ClassSuffix` | `loyalty` |
| `GoogleWallet__ObjectIdPrefix` | `member` |
| `GoogleWallet__ProgramName` | `KBeauty Loyalty` |
| `GoogleWallet__IssuerName` | `KBeauty MX` |
| `GoogleWallet__LogoUri` | empty |
| `GoogleWallet__WideLogoUri` | empty |
| `GoogleWallet__HeroImageUri` | empty |
| `GoogleWallet__HexBackgroundColor` | `#FFFFFF` |
| `GoogleWallet__ServiceAccountJson` | Key Vault reference a `loyaltycloud-google-wallet-service-account-json` |
| `Provisioning__TrialDays` | `14` |
| `Billing__GracePeriodDays` | `7` |

## 5. Key Vault

Key Vault STG:

```text
kv-loyaltycloud-stg-01
```

### Secretos Creados Automaticamente

| Secret | Contenido |
| --- | --- |
| `loyaltycloud-sql-connection-string` | Connection string completa hacia `sql-loyaltycloud-stg-01.database.windows.net`, DB `LoyaltyCloudStg` |
| `loyaltycloud-storage-connection-string` | Connection string del Storage Account `stloyaltycloudstg01` |

### Secretos Configurados Manualmente

| Secret | Contenido |
| --- | --- |
| `loyaltycloud-admin-api-shared-secret` | Secreto compartido para autenticacion HMAC Admin -> API |
| `loyaltycloud-superadmin-username` | Usuario de Platform Admin |
| `loyaltycloud-superadmin-password-hash` | Hash de password de Platform Admin |
| `kbeauty-pass-certificate` | Certificado Apple Wallet `.p12` codificado en Base64 |
| `kbeauty-pass-certificate-password` | Password del certificado `.p12` |
| `kbeauty-wwdr-certificate` | Certificado WWDR codificado en Base64, opcional; la implementacion actual primero usa el WWDR incluido en el `.p12` o el certificado bundleado `Certificates/AppleWWDRCAG4.cer` |
| `kbeauty-apn-private-key` | Contenido PEM de la llave APNs `.p8` |
| `kbeauty-apn-key-id` | Key ID de APNs |
| `kbeauty-apn-team-id` | Team ID de APNs |
| `loyaltycloud-google-wallet-service-account-json` | JSON de service account de Google Wallet, solo si se habilita Google Wallet |

Los secretos no se guardan en el repositorio. Las Web Apps los consumen mediante Key Vault references y Managed Identity.

## Copiar secretos Apple Wallet desde PROD hacia STG

Para STG se puede copiar exclusivamente la allowlist de secretos Apple Wallet desde PROD hacia STG con:

```powershell
.\infra\copy-apple-wallet-secrets-to-stg.ps1
```

Ese comando es dry-run. No lee valores sensibles y no modifica Azure. Solo valida Key Vaults, revisa que los secretos existan y muestra que copiaria o actualizaria.

Para ejecutar la copia real:

```powershell
.\infra\copy-apple-wallet-secrets-to-stg.ps1 -Execute
```

La ejecucion pide confirmacion exacta:

```text
COPY APPLE WALLET SECRETS TO STG
```

Secretos obligatorios incluidos:

- `kbeauty-pass-certificate`
- `kbeauty-pass-certificate-password`
- `kbeauty-apn-private-key`
- `kbeauty-apn-key-id`
- `kbeauty-apn-team-id`

Secretos opcionales:

- `kbeauty-wwdr-certificate`

`kbeauty-wwdr-certificate` no existe actualmente en `kv-loyaltycloud-894839` y PROD firma Apple Wallet passes correctamente sin ese secreto. En el codigo actual, `PassGeneratorService` busca el certificado WWDR G4 en este orden:

1. Dentro del `.p12`.
2. En el bundle de la aplicacion: `Certificates/AppleWWDRCAG4.cer`.
3. En `IAppleWalletSecretsProvider.GetWwdrCertificateBytesAsync`.

Por eso el script lo trata como opcional: solo lo copia si existe en origen y no aborta si falta.

El script no copia secretos SQL, Storage, SuperAdmin ni Admin API.

Advertencia:

STG reutiliza temporalmente los mismos certificados/APNs de PROD. `Apple__WebServiceURL` sigue apuntando al API STG:

```text
https://loyaltycloud-api-stg-01.azurewebsites.net
```

## 6. SQL

SQL Server STG:

```text
sql-loyaltycloud-stg-01.database.windows.net
```

Database STG:

```text
LoyaltyCloudStg
```

Creacion final:

```powershell
az sql server create --resource-group rg-loyaltycloud-stg --name sql-loyaltycloud-stg-01 --location westus3 --admin-user loyaltysqladmin --admin-password <prompted-securely> -o none
```

```powershell
az sql db create --resource-group rg-loyaltycloud-stg --server sql-loyaltycloud-stg-01 --name LoyaltyCloudStg --edition GeneralPurpose --compute-model Serverless --family Gen5 --capacity 1 --min-capacity 0.5 --auto-pause-delay 60 --max-size 32GB --backup-storage-redundancy Local --zone-redundant false -o none
```

Firewall para Azure services:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -AllowAzureServices -Execute
```

Firewall para IP local de migraciones:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -DeveloperIp <public-ip> -Execute
```

Migraciones EF:

```powershell
dotnet ef migrations list --project .\src\LoyaltyCloud.Infrastructure\LoyaltyCloud.Infrastructure.csproj --startup-project .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj
```

```powershell
dotnet ef database update --project .\src\LoyaltyCloud.Infrastructure\LoyaltyCloud.Infrastructure.csproj --startup-project .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj
```

El objetivo de STG es iniciar con una base separada y limpia. Las migraciones crean el esquema y dejan la base lista para provisionar tenants.

## 7. Deploy

### API

Publish:

```powershell
dotnet publish .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj -c Release -o .\artifacts\api
```

Empaquetado:

```powershell
tar -a -c -f .\artifacts\api.zip -C .\artifacts\api .
```

Deploy:

```powershell
az webapp deploy --resource-group rg-loyaltycloud-stg --name loyaltycloud-api-stg-01 --src-path .\artifacts\api.zip --type zip
```

### Admin

Publish:

```powershell
dotnet publish .\src\LoyaltyCloud.Admin\LoyaltyCloud.Admin.csproj -c Release -o .\artifacts\admin
```

Empaquetado:

```powershell
Compress-Archive -Path .\artifacts\admin\* -DestinationPath .\artifacts\admin.zip -Force
```

Deploy:

```powershell
az webapp deploy --resource-group rg-loyaltycloud-stg --name loyaltycloud-admin-stg-01 --src-path .\artifacts\admin.zip --type zip
```

Nota: ese bloque documenta el Admin Windows original creado durante el setup inicial de STG. Para deploys temporales de branches del Admin, usar `scripts/deploy-stg.ps1`, que apunta al Admin Linux STG `loyaltycloud-admin-linux-stg-01` y empaqueta con `tar -a -c -f`.

## 8. Validaciones

Validaciones realizadas o previstas para confirmar que STG quedo operativo:

### Platform Admin

Abrir:

```text
https://loyaltycloud-admin-stg-01.azurewebsites.net/platform/login
```

Validar:

- La pantalla carga en STG.
- Platform Admin puede iniciar sesion con las credenciales configuradas en Key Vault.
- `/platform/tenants` abre correctamente tras login.

### Conexion SQL

Validar:

```powershell
az sql db show --resource-group rg-loyaltycloud-stg --server sql-loyaltycloud-stg-01 --name LoyaltyCloudStg
```

Validar que las migraciones EF apuntan a `LoyaltyCloudStg` y no a PROD.

### Key Vault

Validar secretos:

```powershell
az keyvault secret list --vault-name kv-loyaltycloud-stg-01
```

Validar que API y Admin tienen Managed Identity y rol `Key Vault Secrets User`.

### App Settings

API:

```powershell
az webapp config appsettings list --resource-group rg-loyaltycloud-stg --name loyaltycloud-api-stg-01
```

Admin:

```powershell
az webapp config appsettings list --resource-group rg-loyaltycloud-stg --name loyaltycloud-admin-stg-01
```

Validar especialmente:

- `ASPNETCORE_ENVIRONMENT=Staging`
- `ConnectionStrings__DefaultConnection`
- `Azure__KeyVaultUri`
- `Admin__ApiBaseUrl`
- `Apple__WebServiceURL`
- `Wallet__UseRealPassSigning=true`
- `Wallet__UseRealApns=true`

### Web Apps

API:

```powershell
az webapp show --resource-group rg-loyaltycloud-stg --name loyaltycloud-api-stg-01
```

Admin:

```powershell
az webapp show --resource-group rg-loyaltycloud-stg --name loyaltycloud-admin-stg-01
```

Validar:

- HTTPS only.
- FTPS disabled.
- Managed Identity habilitada.
- API en Linux.
- Admin en Windows.

### Migraciones

```powershell
dotnet ef database update --project .\src\LoyaltyCloud.Infrastructure\LoyaltyCloud.Infrastructure.csproj --startup-project .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj
```

Confirmar que la base STG queda con el esquema vigente.

### Tenant Vacio

Validar desde Platform Admin que STG puede iniciar sin tenants operativos y que el flujo normal de provisioning crea tenants desde cero.

La base STG no debe copiar datos operativos de PROD.

## 9. Lessons Learned

### PowerShell 5.1 Incompatibilities

Problema:

El script fallo con:

```text
The property 'ArgumentList' cannot be found on this object.
```

Causa:

`ProcessStartInfo.ArgumentList` no existe en Windows PowerShell 5.1 porque corre sobre .NET Framework. El script se ejecuta desde Visual Studio Developer PowerShell / Windows PowerShell 5.1, no necesariamente PowerShell 7.

Solucion definitiva:

`Invoke-AzProcess` se ajusto para usar APIs compatibles con Windows PowerShell 5.1: `ProcessStartInfo.Arguments`, captura explicita de stdout/stderr/exit code y ejecucion compatible sin depender de `ArgumentList`.

### Azure CLI Warnings por stderr

Problema:

`configure-stg-secrets.ps1` trataba cualquier stderr de Azure CLI como error fatal. Azure CLI puede imprimir warnings como actualizaciones disponibles aunque `ExitCode=0`.

Causa:

El wrapper usaba un patron tipo `& az ... 2>&1`, mezclando stderr con errores reales.

Solucion definitiva:

El wrapper robusto captura stdout, stderr y exit code por separado. Solo falla si `ExitCode != 0`. Si `ExitCode == 0`, ignora stderr.

### ResourceGroupNotFound durante Dry Run

Problema:

El dry-run fallaba cuando el Resource Group `rg-loyaltycloud-stg` aun no existia.

Causa:

El script planeaba crear el Resource Group, pero luego intentaba consultar recursos hijos dentro de un Resource Group inexistente. Azure CLI devolvia `ResourceGroupNotFound`.

Solucion definitiva:

El dry-run reconoce `ResourceGroupNotFound` / `ResourceNotFound` / mensajes equivalentes como recurso inexistente esperado para comandos de lectura. Si el Resource Group no existe, los recursos hijos se reportan como `[PLAN] Will create ...` sin abortar.

### Key Vault Not Found

Problema:

Cuando ya existian varios recursos pero faltaba Key Vault, el script fallo en:

```text
ERROR: The Vault 'kv-loyaltycloud-stg-01' not found within subscription.
```

Causa:

La logica generica de not-found no reconocia el mensaje especifico de Key Vault.

Solucion definitiva:

Se agregaron patrones de not-found para Key Vault:

- `The Vault`
- `not found within subscription`
- `VaultNotFound`
- `vault was not found`

Solo se tratan como recurso inexistente esperado en comandos de lectura/show.

### Runtime Linux vs Windows

Problema:

La creacion del Admin fallo con:

```text
Linux Runtime 'dotnet|9' is not supported.
```

Causa:

Se estaba reutilizando la logica de creacion Linux para el Web App Windows. Azure CLI interpreto el comando con `--runtime dotnet|9` como runtime Linux incompatible.

Solucion definitiva:

La creacion quedo separada:

- API Linux: `az webapp create ... --runtime "DOTNETCORE|9.0"`
- Admin Windows: `az webapp create ...` sin runtime y luego `az webapp config set ... --net-framework-version v9.0`

### App Service Plan Linux por Default

Problema:

Azure CLI puede inferir comportamiento Linux/Windows segun plan y parametros. Mezclar runtime Linux/Windows produce errores confusos.

Causa:

El script no distinguia claramente la ruta de creacion para Web Apps Linux y Windows.

Solucion definitiva:

El script maneja explicitamente:

- Linux App Service Plan con `--is-linux`.
- Windows App Service Plan sin `--is-linux`.
- Web App Linux con runtime Linux.
- Web App Windows con configuracion posterior de framework.

### Caracter Pipe en Runtime

Problema:

Los runtimes de Azure CLI tienen valores como:

```text
DOTNETCORE|9.0
dotnet|9
```

Causa:

En shell, `|` puede interpretarse como pipe si no se pasa correctamente como argumento.

Solucion definitiva:

El wrapper de procesos quotea argumentos de forma segura para que `DOTNETCORE|9.0` y `dotnet|9` se pasen como identificadores completos, no como operadores de shell.

### SQL Firewall

Problema:

Las migraciones EF o validaciones locales no pueden conectarse a Azure SQL si la IP no esta permitida.

Causa:

Azure SQL bloquea conexiones externas salvo que exista regla de firewall.

Solucion definitiva:

El script soporta:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -DeveloperIp <public-ip> -Execute
```

Y para servicios Azure:

```powershell
.\infra\create-stg.ps1 -Suffix 01 -AllowAzureServices -Execute
```

### Idempotencia y Password SQL

Problema:

Una segunda ejecucion parcial no debe pedir ni resetear password SQL si el servidor ya existe.

Causa:

El password SQL solo debe solicitarse cuando se va a crear realmente el SQL Server.

Solucion definitiva:

El prompt de password SQL queda dentro del flujo de creacion del SQL Server. Si `sql-loyaltycloud-stg-01` ya existe, el script no pide password ni intenta recrearlo.

### Key Vault RBAC

Problema:

API/Admin necesitan leer secretos desde Key Vault usando Managed Identity.

Causa:

Crear la Managed Identity no concede acceso automaticamente al Key Vault.

Solucion definitiva:

El script asigna `Key Vault Secrets User` a cada Managed Identity sobre `kv-loyaltycloud-stg-01`, con logica idempotente.

### Bicep Reemplazado por PowerShell

Problema:

Se habia explorado Bicep, pero el flujo real elegido para STG fue PowerShell + Azure CLI.

Causa:

Para esta etapa se necesitaba un script operativo, incremental, dry-run first e idempotente.

Solucion definitiva:

El procedimiento oficial de STG usa:

```powershell
.\infra\create-stg.ps1
.\infra\configure-stg-secrets.ps1
```

El Bicep queda fuera del procedimiento real de STG.

## 10. No Modificar Codigo

Este documento describe el proceso real de creacion de STG.

Para esta documentacion:

- No se debe modificar codigo productivo.
- No se debe ejecutar build.
- No se debe ejecutar tests.
- No se debe ejecutar deploy.
- No se deben crear recursos Azure.
- No se debe ejecutar database update.
- No se debe hacer commit.

El unico archivo creado para esta tarea es:

```text
docs/STAGING_SETUP.md
```

# STG external credentials: local input only

Status: implemented input adapter/offline validator, NOT executed or runtime-validated.
No Azure resources, demo seed, Bicep automation or credential upload is implemented
by these new files. No Production access is needed or allowed. Credentials have
not been inspected. .NET 10 backend Release builds and Android Cashier Debug build
are developer-confirmed; tests and runtime/STG validation remain pending.

## Exact application contract

The Key Vault names below intentionally retain their existing kbeauty prefix;
do not rename them without changing the current application provider.

| Input | Existing consumer/configuration | Format |
| --- | --- | --- |
| Pass signing certificate | KeyVaultAppleWalletSecretsProvider: kbeauty-pass-certificate | Base64 of PKCS#12 (.p12/.pfx), with private key |
| Certificate password | kbeauty-pass-certificate-password | Actual PKCS#12 password, decrypted in memory only |
| Optional WWDR | kbeauty-wwdr-certificate | Base64 DER .cer; application first uses the P12 chain or bundled Certificates/AppleWWDRCAG4.cer |
| APNs key | kbeauty-apn-private-key | Unencrypted PKCS#8 EC P-256 PEM, protected on disk by DPAPI |
| APNs key/team identifiers | kbeauty-apn-key-id / kbeauty-apn-team-id | Apple-issued identifiers, 10 uppercase alphanumeric characters |
| Pass identity | Apple:PassTypeIdentifier / Apple:TeamIdentifier | Must match certificate UID/OU and Apple account |
| Pass callback/name/APNs | Apple:WebServiceURL / OrganizationName / ApnHost | STG API HTTPS URL, display name, https://api.push.apple.com |
| Google credential | GoogleWallet:ServiceAccountJson | Complete service-account JSON; store as loyaltycloud-google-wallet-service-account-json and use a KV reference |
| Google identity/display | GoogleWallet:Enabled, IssuerId, ClassSuffix, ObjectIdPrefix, ProgramName, IssuerName, Origins | Real integration enabled; authorized issuer, STG-specific prefixes and STG Admin origins |

GoogleWallet:ServiceAccountJsonPath is an existing local alternative, not the Azure
deployment contract. Google API/token/save endpoints already have defaults and
are not redirected to simulated services. The issuer must authorize the service
account and any required test users/origins; offline format checks cannot verify that.

Sources: Infrastructure/Services/KeyVaultAppleWalletSecretsProvider.cs,
Infrastructure/Configuration/ApplePassOptions.cs and GoogleWalletOptions.cs,
Services/GoogleWallet/GoogleWalletCredentialsProvider.cs, ApplePassPackageBuilder.cs
and PassGeneratorService.cs. Staging currently registers real Apple implementations
outside Development; false Wallet flags do not provide a simulated STG mode.

## Three categories and lifetime

1. External credentials, retained outside the disposable RG: Apple P12/password,
   APNs P8, optional WWDR and Google service-account key. Optional external QA
   integrations: Stripe test keys/webhook secret and SMTP credentials if those
   features are enabled. Never automatically source any of these from Production.
2. Generated ONCE for a newly provisioned STG: SQL password, Storage connection
   string from the newly created account, AdminApi:SharedSecret (same value in API
   and Admin), CashierAuth:SigningKey (at least 32 bytes), and SuperAdmin credentials
   with SuperAdmin:Username/PasswordHash. Existing vault names include
   loyaltycloud-sql-connection-string, loyaltycloud-storage-connection-string,
   loyaltycloud-admin-api-shared-secret and loyaltycloud-superadmin-username /
   loyaltycloud-superadmin-password-hash. A future Cashier KV secret name is an
   infrastructure mapping decision; the application key is CashierAuth:SigningKey.
   Deploy must reuse these values, not regenerate or reset them. This input reader
   generates NONE of them and cannot rotate existing secrets.
3. Non-secrets: Azure subscription/tenant/RG/region/resource names; URLs; Apple and
   Google identifiers; container passes; display settings; maintenance schedules.
   On Azure configure Azure:KeyVaultUri, ConnectionStrings:DefaultConnection,
   Azure:BlobStorage:ConnectionString/PassContainer, Admin:ApiBaseUrl/PublicBaseUrl,
   Cors:AllowedOrigins and the actual STG callbacks explicitly; do not retain
   placeholder/ngrok/Production defaults. These Azure settings belong to later provisioning.

Email is optional for startup: current Email options are SmtpHost, SmtpPort,
Username, Password; Resend is selected through the existing SMTP host, not an
invented API-key option. Billing email enablement/from/base URL is stored in
BillingSettings via existing application interfaces. Stripe options are Enabled,
SecretKey, PublishableKey, WebhookSecret; keep disabled unless QA explicitly needs
test-mode billing. No production payment/email credentials are prerequisites.

## Prepare local files (developer only)

Use Windows PowerShell 7.4+ (`pwsh`). No new PowerShell modules or secret-management
packages are required. DPAPI CLIXML can only be decrypted by the same Windows
user on the same machine. Keep a legitimate secure source for original external
credentials if the workstation changes; this is not an Azure persistence service.

Create a private folder OUTSIDE the repo, e.g. C:\LoyaltyCloud-STG. Do not use a
symlink/junction or a cloud-synchronized shared folder. The following commands
are preparation instructions only; the agent has NOT executed them:

```powershell
$folder = 'C:\LoyaltyCloud-STG'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$acl = [Security.AccessControl.DirectorySecurity]::new()
$acl.SetOwner($sid)
$acl.SetAccessRuleProtection($true, $false)
$rule = [Security.AccessControl.FileSystemAccessRule]::new(
    $sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
$acl.AddAccessRule($rule)
Set-Acl -LiteralPath $folder -AclObject $acl
```

Through Apple Developer, obtain/export a dedicated STG Pass Type certificate with
its private key as password-protected PKCS#12. Copy it to that folder as pass.p12.
Obtain an APNs P8 key authorized for that pass/team. Obtain Google service-account
JSON for an authorized STG issuer. Keep original key sources protected too.
Store the P8 and JSON as DPAPI SecureStrings; do not paste key material into commands:

```powershell
$p8Source = Read-Host 'Absolute path to the protected STG APNs P8 source'
$googleSource = Read-Host 'Absolute path to the protected STG Google JSON source'
$store = @{
    PassCertificatePassword = Read-Host 'STG P12 password' -AsSecureString
    ApnPrivateKeyPem = ConvertTo-SecureString -String ([IO.File]::ReadAllText($p8Source)) -AsPlainText -Force
    GoogleWalletServiceAccountJson = ConvertTo-SecureString -String ([IO.File]::ReadAllText($googleSource)) -AsPlainText -Force
}
try {
    $store | Export-Clixml -LiteralPath (Join-Path $folder 'wallet.clixml')
} finally {
    foreach ($value in $store.Values) { $value.Dispose() }
    $store = $null
}
```

Do not overwrite an existing credential store without intending to replace it.
Keep transcripts/debug tracing disabled during secret preparation/use. Local admin
access and a compromised user session remain trust boundaries; DPAPI is not a
replacement for endpoint security. BitLocker/device protection is recommended.

Create profile.json in the private folder using this SANITIZED example. Replace
identifiers with real STG metadata; this sample intentionally cannot pass validation:

```json
{
  "Environment": "Staging",
  "PassCertificatePath": "C:\\LoyaltyCloud-STG\\pass.p12",
  "SecretStorePath": "C:\\LoyaltyCloud-STG\\wallet.clixml",
  "WwdrCertificatePath": null,
  "Apple": {
    "PassTypeIdentifier": "pass.example.loyaltycloud.stg",
    "TeamIdentifier": "YOURTEAMID",
    "WebServiceURL": "https://loyaltycloud-api-stg-01.azurewebsites.net",
    "OrganizationName": "LoyaltyCloud STG",
    "ApnHost": "https://api.push.apple.com"
  },
  "Apns": { "KeyId": "YOURKEYID", "TeamId": "YOURTEAMID" },
  "GoogleWallet": {
    "Enabled": true,
    "IssuerId": "YOUR_ISSUER_ID",
    "ClassSuffix": "loyalty-stg",
    "ObjectIdPrefix": "member-stg",
    "ProgramName": "LoyaltyCloud STG",
    "IssuerName": "Core Digital Works",
    "Origins": ["https://loyaltycloud-admin-linux-stg-01.azurewebsites.net"]
  }
}
```

Environment, file-path fields and Apns are INPUT SCHEMA fields, not new application
configuration keys. Apple/GoogleWallet fields map to the existing application
options above; APNs identifiers map to existing Key Vault names. Optional WWDR
input must be a non-expired DER certificate; omit when the existing P12/bundle
fallback is sufficient. A complete trusted chain/revocation check remains a live
Wallet validation requirement, not a claim made by this offline adapter.

Run only the offline preflight when ready:

```powershell
pwsh -NoProfile -File .\infra\validate-stg-secret-input.ps1 `
  -Path 'C:\LoyaltyCloud-STG\profile.json'
```

It reads no Azure/Production resources, generates no secrets and prints no input
values. It checks external paths/no reparse points/restricted ACLs, DPAPI types,
P12 private key/validity/UID/OU, STG callback/origins/prefixes, PKCS#8 PEM/base64/DER
algorithm markers and Google JSON structure/token endpoint. PEM checks are
structural, NOT a cryptographic signing test. Issuer permissions, APNs authorization,
certificate revocation/chain trust and end-to-end behavior remain unverified.

Phase 2 passed the offline preflight on December 1, 2026 with the real Apple
Wallet and Google Wallet credentials selected for STG. The validator matched the
P12 subject UID and OU by OID directly from DER. Live integration with Apple and
Google remains unverified.

## Reuse in later provisioning

Dot-source infra/stg-secret-input.ps1 and ASSIGN Read-StagingSecretInput's result.
Its Secrets dictionary uses the exact names/formats already used by
configure-stg-secrets.ps1. It also returns the non-secret Apple/GoogleWallet options.
The result contains plaintext secrets in memory for the future uploader; NEVER
write/format/serialize it to console, logs, transcript or deployment outputs. Clear
the dictionary in finally after consumption. Immutable .NET strings cannot be
reliably zeroed; the adapter does not claim otherwise.

Existing configure-stg-secrets.ps1 remains the manual uploader, not the offline
preflight. It currently uses CLI --value and may include raw CLI errors; before
automatic reuse, replace secret arguments with restricted temporary --file inputs,
redact failure text and require explicit subscription/RG/vault guards. No uploader
changes or Azure calls are included in this input-only phase. Do not pass the
returned dictionary into command-line --value arguments.

copy-apple-wallet-secrets-to-stg.ps1 explicitly references Production as its source.
It is historical/manual only and MUST NOT be invoked by the new STG workflow,
even for its dry-run (which performs Azure checks). No automatic Production copy
is implemented or permitted. Dedicated external STG keys are preferred.

Sharing Apple Pass Type IDs/certificates/APNs keys risks common pass identity,
callback/update collisions, shared revocation and provider-token limits. Sharing
Google issuer/service account means common permissions/namespace and persistent
remote objects; prefixes/tenant IDs mitigate collisions but are not isolation of
authorization. Sharing must be explicitly reviewed; do not revoke shared keys or
delete shared issuer objects from STG scripts. Recreated DB means old test passes
must be replaced and Cashier sessions reauthenticated, even if the API hostname stays.

Key Vault soft-delete can reserve the old name (existing module: 90 days); purge
protection prevents early purge. Future Create must detect this before creation,
recover only a proven STG vault with approval/reapply RBAC and refresh generated
SQL/Storage secrets, or use an approved fresh vault name. Never auto-purge or access
PROD. External DPAPI inputs survive RG deletion independently; deployment must not
regenerate environment secrets. No permanent Azure vault is introduced for retention.

## Remaining gates

Confirm isolation, issuer authorization and hostname choice before live validation.
Uploader hardening, subscription/RG guards, Key Vault lifecycle, once-only generated
secrets, resource creation and demo seeding belong to later phases. Tests/runtime
validation of .NET 10, real signing/APNs/Google Wallet and ImageSharp security
remediation remain outstanding. No Azure command should run before input preflight succeeds.

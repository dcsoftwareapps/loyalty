# .NET 10 LTS migration

Date: 2026-12-01. Status: framework migration partially validated by developer;
all backend projects now compile in Release, including Admin after the final Scan
identifier correction. Cashier Android compiles in Debug. These are developer
results; the agent ran no builds. Changes committed/pushed to feature/dotnet10-upgrade
per developer; tests/runtime remain PENDING and PR awaits reconstructed STG QA.
The RZ1015/CS0103 and license failures below are historical migration iterations.
Developer confirmed restore success, resolved Azure.Identity conflict, a NuGet.org
audit with no vulnerable packages for the graph containing ImageSharp 3.2.0, and
successful net10.0 builds of Common, Domain and Application. Infrastructure failed
because ImageSharp 3.2.0 enforces a build-time license requirement; API/Admin are
consequently blocked. The developer explicitly chose to restore ImageSharp 3.1.11
and defer its security remediation to a separate feature. The earlier clean audit
does NOT apply after this rollback: all six known advisories are reintroduced.
The agent executed no restore/build/test/deployment. Migration is NOT fully validated.

## Admin Razor follow-up: RZ1015 and BL0008

The exact original Scan.razor directive was:

```razor
@inject LoyaltyCloud.Application.Common.Interfaces.IDashboardReadService _
```

It is now:

```razor
@inject LoyaltyCloud.Application.Common.Interfaces.IDashboardReadService DashboardReadService
```

The previous attempted correction used @_ and was incorrect: developer rebuild
still reported RZ1015 and CS0103 for _. The earlier claim that a C# escaped
identifier would disambiguate this Razor directive was not valid and is withdrawn.
The directive now uses the conventional property identifier DashboardReadService.
Before editing, Scan.razor was inspected: the injected _ had no references outside
the directive, so no use sites or discard expressions needed changing. The service
type and existing AddScoped<IDashboardReadService, DashboardReadService>
registration in Infrastructure/DependencyInjection.cs remain unchanged. Only the
injected property is renamed; the injection is retained and no page behavior is
refactored. Developer has now confirmed successful Admin Release compilation.

Non-blocking BL0008 warnings remain unchanged:

- Pages/Login.razor:61: [SupplyParameterFromForm] public LoginInput Input { get; set; } = new();
- Pages/PlatformLogin.razor:52: the same form-supplied Input initializer pattern.

The form binding can overwrite a non-default initializer with null on POST.
Both pages dereference Input.Username/Input.Password during POST processing, so
an absent/unmapped model can cause NullReferenceException. These pages use HTML
forms, so the relevant risk here is that dereference, not an EditForm Model error.
This is a potential runtime risk, not an observed login
failure. No login initialization, authentication, UI or warning suppression was
changed. A separate fix would require its own scope and GET/POST binding tests.
Reference: https://learn.microsoft.com/aspnet/core/diagnostics/bl0008?view=aspnetcore-10.0

## Developer restore follow-up

- NU1605: EFCore.SqlServer 10.0.15 -> Microsoft.Data.SqlClient 6.1.7 requires
  Azure.Identity >= 1.17.1, while Infrastructure directly pinned 1.13.1. Updated
  the existing reference to 1.17.1; no other direct Azure.Identity references were
  found. No redundant references added to API/Admin/Tools/Tests and no suppression.
- Azure authentication code/options are unchanged. Key Vault uses the existing
  DefaultAzureCredential/SecretClient configuration; Blob clients continue using
  their configured connection strings. Azure.Identity release history includes
  DefaultAzureCredential chain/cache changes between 1.13 and 1.17 and MSAL updates.
  Validate local CLI/VS credentials and App Service managed identity/Key Vault
  reads later; this change does not alter roles, identities, secrets or endpoints.
- NU1510: removed only Infrastructure's direct Configuration.Abstractions,
  Options.ConfigurationExtensions and Http 10.0.15 PackageReferences. The existing
  Microsoft.AspNetCore.App FrameworkReference guarantees these assemblies; their
  presence was verified in its installed net10.0 reference pack (10.0.15). API/Admin
  use the Web SDK, and Tools/Tests reference Infrastructure. No framework reference
  or registration (including AddHttpClient) was removed. Cashier's own Http
  reference is unaffected and must not be pruned on this basis.
- Historical attempt: ImageSharp 3.1.11 -> 3.2.0 removed the six advisories, but
  the developer's build exposed license enforcement. Current scope decision:
  revert ONLY ImageSharp to 3.1.11; keep all other migration corrections.

The initial restore failed with 5 errors/33 warnings; the developer subsequently
confirmed successful restore and resolution of the downgrade. Repeat restore after
the ImageSharp-only rollback; expected security warnings must remain visible.

## Scope and framework inventory

Common, Domain, Application, Infrastructure, API, Admin and Tests previously
inherited net9.0 from Directory.Build.props. They now inherit net10.0. Tools also
had an explicit net9.0 target, changed to net10.0. The dependency graph remains:
Common -> Domain -> Application -> Infrastructure, with API/Admin/Tools as hosts
and Tests referencing those hosts (Admin through its existing assembly alias).
Cashier references Common and already targets net10.0-android/net10.0-ios, or
net10.0-android/net10.0-windows10.0.19041.0 on Windows. Its project, branding,
versions, signing, platform files, URLs and environment selection are unchanged.

global.json selects stable SDK 10.0.100 or a later installed .NET 10 feature band
(latestFeature); it will not select SDK 11 or a preview. This is an SDK selection
policy, not a promise that the machine has the required SDK/runtime/workloads.
No Directory.Build.targets, Directory.Packages.props, prior global.json, local
EF tool manifest or repository CI workflow was found during this inventory.
The new local manifest pins dotnet-ef 10.0.15 without changing global tooling.

## Dependencies

All Microsoft packages previously pinned to 9.0.0 below move to 10.0.15:

- Application: Microsoft.Extensions.DependencyInjection.Abstractions and Logging.Abstractions.
- Infrastructure: EntityFrameworkCore, EntityFrameworkCore.SqlServer,
  EntityFrameworkCore.Design. The initial migration also updated three Extensions
  packages; the restore follow-up removes those explicit references because the
  existing Microsoft.AspNetCore.App framework supplies them.
- API: AspNetCore.OpenApi and EntityFrameworkCore.Design.
- Tests: AspNetCore.Mvc.Testing and EntityFrameworkCore.InMemory.

Additional focused changes:

- System.Security.Cryptography.Pkcs: 10.0.8 -> 10.0.15 (same major, security servicing).
- Swashbuckle.AspNetCore: 6.9.0 -> 10.3.1. ASP.NET Core OpenAPI 10 uses Microsoft.OpenApi
  2.x; Swashbuckle 6 uses the earlier API. Swashbuckle 10.3.1 supports Microsoft.OpenApi
  2.x. Existing AddSwaggerGen/UseSwagger/UseSwaggerUI, document name and routes remain.
- Microsoft.NET.Test.Sdk: 17.12.0 -> 18.0.1, the stable VSTest generation available
  with .NET 10. Existing xUnit v2, runner, Moq and coverlet remain unchanged.
- dotnet-ef: no local pin -> local 10.0.15, aligned with EF runtime/design/provider.

NuGet publication metadata was checked: these versions are stable and were
published before this assessment. Developer confirmed a successful restore for
the graph containing ImageSharp 3.2.0, before the current ImageSharp-only rollback.
MAUI's existing Microsoft.Extensions 10.0.2 references are
unchanged. Other Azure packages, MediatR, FluentValidation, MailKit, Stripe, QRCoder,
ZXing and other unrelated packages were not upgraded.

## Security findings

Both reported packages are DIRECT references in Infrastructure, and transitively
flow into API, Admin, Tools and Tests.

- Pkcs 10.0.8 is flagged by NuGet for GHSA-846f-f764-76mx (high) and
  GHSA-2fmv-rv2c-59x7 (moderate). 10.0.15 has no vulnerabilities listed in the
  consulted registration metadata; the direct reference is updated. This does
  not certify the complete restored dependency graph or deployed runtime.
- ImageSharp 3.1.11 is again the direct dependency, with six known advisories in
  NuGet metadata (four high, two moderate): GHSA-v76p-62qx-wwq2,
  GHSA-gwg2-r3hj-4w44, GHSA-j3p4-wp97-rph4, GHSA-j9gm-c75j-xc9q,
  GHSA-wmxv-xphr-5c9g and GHSA-jjfr-hcj7-qf5w.
  Downgrading 3.2.0 -> 3.1.11 intentionally reintroduces these known vulnerabilities
  and their warnings. Do not suppress them or describe the current graph as clean.
  All six affected ranges for the 3.x line end at < 3.2.0; 3.1.12 is insufficient.
  Remediation, legitimate licensing or an alternative library is a separate pending
  ROADMAP task; no alternative or image-processing changes are implemented here.

ImageSharp 3.2.0 targets net6.0 and is usable from net10.0. Current direct image
processing is in TenantBrandingLogoService, StampVisualService and StampStripRenderer.
TenantWalletAssetProvider and PassGeneratorService consume/package the resulting
assets, including those used by Points/Apple passes. The
registration QR currently uses QRCoder SVG in Admin/Services/QrCodeSvgGenerator,
not an ImageSharp compositor. No rendering implementation was changed: PNG
encoders, resizing Max/Crop, dimensions, RGBA/transparency, aspect ratio, muted
reward treatment and scale variants remain as configured. Same-major API review
does NOT prove identical decoded pixels or output bytes after decoder fixes;
image and QR regression validation remains mandatory. No API adaptation was found
necessary by source inspection, but developer compilation was blocked by licensing.

Licensing: compared upstream v3.1.11/LICENSE and v3.2.0/LICENSE; contents are
identical, Six Labors Split License v1.0. Identical license text did not establish
build compatibility: 3.2.0 introduced build-time license enforcement observed by
the developer. Returning to 3.1.11 does not remove existing licensing obligations.
For this direct dependency, closed-source for-profit use qualifies
for the Apache branch only when the license's applicable criteria are met (including
annual gross revenue below USD 1 million); otherwise a commercial license is needed.
The organization's eligibility/license entitlement is not evidenced by the repo
and must be confirmed by its owner. This existing obligation must not be inferred
away because hosts consume the dependency transitively. No license acceptance,
purchase, warning suppression or package replacement was performed.

Sources:
- https://api.nuget.org/v3/registration5-gz-semver2/sixlabors.imagesharp/3.1.11.json
- https://api.nuget.org/v3/registration5-gz-semver2/sixlabors.imagesharp/3.2.0.json
- https://api.nuget.org/v3/registration5-gz-semver2/system.security.cryptography.pkcs/10.0.8.json
- https://api.nuget.org/v3/registration5-gz-semver2/system.security.cryptography.pkcs/10.0.15.json
- https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-10.0
- https://raw.githubusercontent.com/SixLabors/ImageSharp/v3.1.11/LICENSE
- https://raw.githubusercontent.com/SixLabors/ImageSharp/v3.2.0/LICENSE
- https://raw.githubusercontent.com/Azure/azure-sdk-for-net/Azure.Identity_1.17.1/sdk/identity/Azure.Identity/CHANGELOG.md

## Behavior and EF compatibility

No application C# logic, entities, EF configurations, migrations or snapshot are
changed. The only Razor correction is Scan's conventional injection property name above; no
API/authentication/UI/worker/Wallet behavior changes are intended.
The existing cookie redirect callbacks remain in place; review redirects and API
401/403 behavior when validating ASP.NET Core 10. Swagger generation is a required
compatibility dependency change and must be checked in Development.

Existing EF migrations retain their historical ProductVersion annotations.
Do not rewrite them to 10.0.15. No migration is generated or applied by this work.
EF 10 model conventions, SQL translation and provider behavior still require
validation against SQL Server. A pending-model warning is a blocker to investigate,
not permission to suppress warnings, update the snapshot or generate a migration.
Do not use EnsureCreated in place of the existing migration history.

## Deployment boundary and later STG work

Production MUST have a compatible .NET 10 ASP.NET Core runtime before a migrated
framework-dependent API/Admin ZIP is deployed. Installing the runtime/SDK locally
does not update Azure. Do not deploy net10.0 binaries onto the historical .NET 9
App Service runtime, and do not assume .NET 11 implicitly runs them.

No Azure script or resource is changed in this phase. Outstanding infrastructure
references include infra/create-stg.ps1 defaults (DOTNETCORE:9.0, DOTNET:9.0), its
Resolve-WebAppRuntime .NET 9 matching and v9.0 fallback, and infra/main.bicep
apiRuntimeStack/adminRuntimeStack. scripts/deploy-stg.ps1 publishes in Release
and keeps tar -a -c -f; its runtime prerequisites must be updated in the next phase.

Historical two-plan/Windows Admin/serverless/F1 infrastructure documentation is
historical evidence, not the future STG specification. The approved FUTURE design
is one Linux B1 plan, separate Linux API/Admin, SQL Basic (5 DTU/2 GB), West US 3,
dedicated STG Storage/Key Vault, default Azure hostnames, demo-puntos and demo-sellos
with an administrator and cashier each, and one SuperAdmin. Application data is
disposable. No provisioning, demo initialization or infrastructure automation is
implemented in this framework phase; no Production resource is modified.

## Manual validation: prerequisites

The developer runs these commands, not the implementation agent. Use a stable
.NET 10 SDK and current serviced .NET 10 runtimes; .NET 10 Android/MAUI workload,
Android SDK 36 and JDK 21 for Android. SQL integration tests need Windows SQL
LocalDB and can create/delete their OWN test databases and apply migrations there.
Review test database settings first; never point tests at STG or Production.
Do not build the entire solution to validate the server migration: it includes
platform-specific MAUI targets. No iOS compilation on Windows is required.

Run from C:\repos\Loyalty\loyalty:

```powershell
dotnet --version
dotnet --list-runtimes
dotnet tool restore
dotnet ef --version
dotnet restore .\tests\LoyaltyCloud.Tests\LoyaltyCloud.Tests.csproj
```

### API

```powershell
dotnet build .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj -c Release
```

### Admin

```powershell
dotnet build .\src\LoyaltyCloud.Admin\LoyaltyCloud.Admin.csproj -c Release
```

### Tools

```powershell
dotnet build .\src\LoyaltyCloud.Tools\LoyaltyCloud.Tools.csproj -c Release
```

### Automated tests

```powershell
dotnet test .\tests\LoyaltyCloud.Tests\LoyaltyCloud.Tests.csproj -c Release
dotnet list .\tests\LoyaltyCloud.Tests\LoyaltyCloud.Tests.csproj package --vulnerable --include-transitive --no-restore
```

After repeating restore, verify Azure.Identity remains at least 1.17.1 without
NU1605, ImageSharp resolves to 3.1.11 and the six known security warnings are visible,
and the three Infrastructure NU1510 diagnostics remain absent. Investigate other
diagnostics individually. The prior clean NuGet.org audit is historical only.

Focused image/QR regressions, followed by the full suite above:

```powershell
dotnet test .\tests\LoyaltyCloud.Tests\LoyaltyCloud.Tests.csproj -c Release `
  --filter 'FullyQualifiedName~TenantBrandingTests|FullyQualifiedName~QuickHelpQrCodeTests|FullyQualifiedName~StampStripRendererTests|FullyQualifiedName~StampSignedPassTests'
```

Check logo/strip dimensions (including @2x/@3x), PNG format, RGBA/transparent
backgrounds, horizontal/vertical aspect ratios, crop placement, muted/check reward
states, Points pass assets and QR decode URLs. Encoder output byte hashes can
change after fixes; assess rendered pixels/geometry and readability, not only byte
identity. Validate Key Vault reads and Blob upload/download/SAS using authorized
local or later STG credentials, including system-assigned managed identity; never
use Production to validate this dependency fix.

### Android Cashier (Debug only; no AAB or upload signing)

```powershell
dotnet build .\src\LoyaltyCloud.Cashier\LoyaltyCloud.Cashier.csproj `
  -f net10.0-android -c Debug -r android-arm64 `
  -p:CashierEnvironment=Staging `
  -p:AndroidPackageFormats=apk `
  -p:AndroidBuildApplicationPackage=false
```

This validates the existing Android target and Common net10.0 reference. It does
not certify the Release AAB. If dependency restore requests another platform
workload, report that separately; do not retarget iOS/Windows or alter publication
configuration to make this check pass.

### EF model comparison (no database update)

Only after the API build succeeds. Scope configuration to a local design-time
context, restore the caller's environment afterwards and never run database update:

```powershell
$settings = @{
  DOTNET_ENVIRONMENT = 'Development'
  ASPNETCORE_ENVIRONMENT = 'Development'
  # Whitespace deliberately bypasses Key Vault; an empty process value can remove
  # the environment override on Windows and expose an underlying local setting.
  Azure__KeyVaultUri = ' '
  ConnectionStrings__DefaultConnection = 'Server=(localdb)\MSSQLLocalDB;Database=LoyaltyCloudNet10ModelCheck;Trusted_Connection=True;TrustServerCertificate=True;'
  Wallet__UseRealPassSigning = 'false'
  Wallet__UseRealApns = 'false'
  GoogleWallet__Enabled = 'false'
}
$previous = @{}
foreach ($key in $settings.Keys) {
  $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
  [Environment]::SetEnvironmentVariable($key, $settings[$key], 'Process')
}
try {
  dotnet ef migrations has-pending-model-changes `
    --project .\src\LoyaltyCloud.Infrastructure\LoyaltyCloud.Infrastructure.csproj `
    --startup-project .\src\LoyaltyCloud.API\LoyaltyCloud.API.csproj `
    --configuration Release --no-build
} finally {
  foreach ($key in $settings.Keys) {
    [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process')
  }
}
```

The model command must not apply migrations or create business data. Investigate
unexpected provider/startup errors instead of switching it to a remote database.

## Manual regressions and acceptance

Developer-confirmed before rollback: local EF tool and package restore succeeded;
Azure.Identity conflict resolved; NuGet.org audit clean for the 3.2.0 graph;
Common/Domain/Application built for .NET 10. The initial Infrastructure failure on
3.2.0 licensing is historical: AFTER rollback developer confirmed Release builds
of Common/Domain/Application/Infrastructure/API/Tools. Admin failed on RZ1015;
its final conventional-identifier correction is now developer-confirmed by a
successful Release build. All backend Release builds and Android Debug compilation
are confirmed. BL0008 login warnings are documented, not fixed. Post-rollback audit
(six ImageSharp warnings expected), tests, EF model comparison, Linux startup and
Android runtime behavior also remain pending. No automated test or runtime pass is claimed.

- Admin/SuperAdmin login, logout, tenant-aware redirects, cookie expiry and role restrictions.
- Cashier login, remembered session, token refresh, tenant isolation and logout confirmation.
- Public registration/recovery, Points earn/reversal/expiry/redemption and Stamps earn,
  intermediate/final reward redemption, rollover and retry/concurrency behavior.
- Gift Card issuance/partial redemption/email/links and subscription Trial/Billing Only access.
- Signed Apple passes, PKCS signing, APNs refresh and Google Wallet object updates.
- Branding/image/QR rendering, background workers and SQL Server transaction isolation.
- Development Swagger JSON/UI and representative routes/contracts.

Do not mark validation complete until the developer provides successful results.
Suggested commit: chore: migrate solution to .NET 10 LTS

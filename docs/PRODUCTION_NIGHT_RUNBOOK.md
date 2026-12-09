# Despliegue nocturno de producción

Android cerrado usa PROD. Conservar operativo el iOS de App Store. No recrear STG. El plan B1 Linux no tiene slots. Acordar la ventana, responsables, tenant de prueba y hora límite de rollback.

## 1. Preflight y SQL de solo lectura

```powershell
$ErrorActionPreference = 'Stop'
function Run([string]$Exe,[string[]]$Arguments) {
    & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Exe falló ($LASTEXITCODE)." }
}
$rg = 'rg-loyaltycloud-prod'
$api = 'loyaltycloud-api-894839'
$admin = 'loyaltycloud-admin-prod-01'
$sql = 'sql-loyaltycloud-894839'
$server = "tcp:$sql.database.windows.net,1433"
$db = 'LoyaltyCloudFree'
$sha = Run git @('rev-parse','HEAD')
$main = ((Run git @('ls-remote','origin','refs/heads/main')) -split '\s+')[0]
if ($sha -ne $main -or (Run git @('status','--porcelain'))) { throw 'Usar el SHA limpio y aprobado de main.' }
foreach ($app in @($api,$admin)) {
    Run az @('webapp','config','show','-g',$rg,'-n',$app,'--query','linuxFxVersion','-o','tsv')
    Run az @('webapp','log','deployment','list','-g',$rg,'-n',$app,'--query','[?active].{id:id,status:status,end:end_time}','-o','table')
    $settings = Run az @('webapp','config','appsettings','list','-g',$rg,'-n',$app,'-o','json') | ConvertFrom-Json
    if (($settings | Where-Object name -eq 'ASPNETCORE_ENVIRONMENT').value -ne 'Production' -or
        ($settings | Where-Object { $_.name -eq 'DOTNET_ENVIRONMENT' -and $_.value -ne 'Production' }) -or
        ($settings | Where-Object name -eq 'TargetedNotifications__AllowUnconsentedRecipientsInStaging')) {
        throw "Ambiente o QA inesperados en $app."
    }
}
Remove-Variable settings
Run az @('sql','db','show','-g',$rg,'-s',$sql,'-n',$db,'--query','{status:status,earliest:earliestRestoreDate}','-o','json')
Run az @('sql','db','str-policy','show','-g',$rg,'-s',$sql,'-n',$db,'--query','retentionDays','-o','tsv')
```

La identidad Entra de auditoría recibió 18456 y Azure no enumeró un administrador Entra de SQL. La referencia SQL de Key Vault resolvió, pero el firewall rechazó la conexión desde esta estación (40615). Usar el equipo ya autorizado y la cuenta SQL habitual mediante su prompt seguro. Los datos que siguen son agregados y los estados son cadenas.

```powershell
$sqlUser = Read-Host 'Usuario SQL autorizado'
$read = @('-S',$server,'-d',$db,'-U',$sqlUser,'-b','-l','15')
Run sqlcmd ($read + @('-Q',@'
SET NOCOUNT ON;
SELECT DB_NAME() AS TargetDatabase;
SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
SELECT AudienceType, Status, COUNT_BIG(*) AS Total, MIN(ScheduledAtUtc) AS FirstScheduledUtc
FROM dbo.CustomNotificationCampaigns GROUP BY AudienceType,Status;
SELECT Type, Status, COUNT_BIG(*) AS Total, MIN(ProcessingStartedAt) AS OldestClaim,
 SUM(CASE WHEN Status='Processing' AND ProcessingStartedAt<=DATEADD(minute,-15,SYSUTCDATETIME())
 THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END) AS Stale
FROM dbo.LoyaltyNotifications WHERE Status IN ('Pending','Processing') GROUP BY Type,Status;
SELECT n.Type,d.Channel,d.Status,COUNT_BIG(*) AS Total FROM dbo.NotificationDeliveries d
JOIN dbo.LoyaltyNotifications n ON n.Id=d.LoyaltyNotificationId AND n.TenantId=d.TenantId
WHERE d.Status IN ('Pending','Processing') GROUP BY n.Type,d.Channel,d.Status;
'@))
```

**GO de preparación:** historial SQL es un prefijo de la secuencia versionada, cola reconciliada, reglas de consentimiento aplicables al flujo existente confirmadas, identidad y referencias de Key Vault correctas y configuración original preservada. En Production continúan los envíos personalizados existentes, inmediatos y programados, y su historial. La selección manual y los filtros nuevos quedan fuera de Production hasta resolver FUNC-001. Un rechazo registrado excluye al destinatario. La ausencia de una fila nueva conserva la elegibilidad histórica del flujo existente, sin registrar consentimiento ni acreditar un permiso. Si una audiencia requiere opt-in explícito y no existe evidencia vigente, resolverla con el responsable antes de abrir el corte. Mantener Stripe LIVE, claves de Cashier, Data Protection, identidades de Wallet y configuración SQL existentes.

## 2. Preparar rollback y validar el runtime

Inventario del 7 de diciembre de 2026. API OneDeploy `df50ffca-b2a1-43a8-871a-3c78f898943f`, SHA `c4a4017d3131d6c0d3e04f1807a929935eddcd35`. Admin OneDeploy `cedaa324-b757-4885-9762-aaf77e2373f7`, SHA `770486430ae24d1aab8590fb50aff92079d90c06`. Ambos DLL activos son net9.0. Si cambian los IDs o los DLL, refrescar las copias.

```powershell
$rb = Read-Host 'Directorio protegido de rollback'
New-Item -ItemType Directory -Path $rb | Out-Null
$token = Run az @('account','get-access-token','--resource','https://management.azure.com/','--query','accessToken','-o','tsv')
$curlConfig = 'header = "Authorization: Bearer ' + $token + '"'
foreach ($h in @(@{App=$api;Part='API'},@{App=$admin;Part='Admin'})) {
    $scm = "https://$($h.App).scm.azurewebsites.net"
    $zip = Join-Path $rb "$($h.Part)-active.zip"
    $dll = "LoyaltyCloud.$($h.Part).dll"
    $live = Join-Path $rb $dll
    $curlConfig | curl.exe -fsS --config - --max-time 120 -o $zip "$scm/api/zip/site/wwwroot/"
    if ($LASTEXITCODE) { throw 'Falló la exportación SCM.' }
    $curlConfig | curl.exe -fsS --config - --max-time 30 -o $live "$scm/api/vfs/site/wwwroot/$dll"
    if ($LASTEXITCODE) { throw 'Falló la lectura del DLL activo.' }
    $dest = Join-Path $rb $h.Part
    Expand-Archive -LiteralPath $zip -DestinationPath $dest
    if ((Get-FileHash $live).Hash -ne (Get-FileHash (Join-Path $dest $dll)).Hash) { throw 'DLL diferente.' }
    (Get-Item $live).VersionInfo.ProductVersion
    Get-FileHash $zip
}
Remove-Variable token,curlConfig
```

La copia incluye contenido servido desde wwwroot. Revisar .deps.json, runtimeconfig y arranque. Azure lista .NET 10 y omite .NET 9. Preparar el fallback por host desde su SHA activo con `dotnet publish <proyecto> -c Release -r linux-x64 --self-contained true -p:RuntimeFrameworkVersion=9.0.23 -o <directorio>` y empaquetar con tar. Ensayar en Linux equivalente, con settings aislados. Arranque self-contained bajo el stack ensayado: `/bin/sh -c 'chmod +x /home/site/wwwroot/LoyaltyCloud.API && exec /home/site/wwwroot/LoyaltyCloud.API'`, o el mismo comando con `LoyaltyCloud.Admin`. Registrar y preservar el startup anterior. **NO-GO si no se ha demostrado un rollback arrancable y no hay confirmación de recuperación a .NET 9.**

En un Linux ya disponible, extraer cada fallback en su directorio y ejecutar lo siguiente desde ese directorio. Inyectar la conexión del SQL **aislado** mediante el mecanismo seguro habitual. Repetir para Admin con `part=Admin`, `port=5082` y la URL de API apuntando al smoke local.

```sh
part=API
port=5081
app="./LoyaltyCloud.$part"
chmod +x "$app"
test -x "$app"
ldd "$app"
ldd ./libcoreclr.so
ldd ./libhostpolicy.so
ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development \
ASPNETCORE_URLS="http://127.0.0.1:$port" Azure__KeyVaultUri=' ' \
Azure__BlobStorage__ConnectionString=UseDevelopmentStorage=true \
Wallet__UseRealApns=false Wallet__UseRealPassSigning=false GoogleWallet__Enabled=false \
Stripe__Enabled=false LoyaltyNotifications__Enabled=false LoyaltyMaintenance__Enabled=false \
Admin__ApiBaseUrl=http://127.0.0.1:5081 /bin/sh -c 'exec "$0"' "$app"
```

Rechazar dependencias `not found`. Comprobar el HTTP local con `curl -i http://127.0.0.1:5081/api/customers/audit-readonly-invalid` y `curl -i http://127.0.0.1:5082/privacy`. Si se ensaya contra el esquema nuevo, migrar únicamente el SQL aislado. Un arranque Linux válido acredita el artefacto y sus dependencias en ese entorno. La recuperación en App Service también depende del startup y sus settings efectivos.

## 3. Publicación y empaquetado Release

```powershell
$out = Join-Path (Get-Location) ("artifacts\prod-" + $sha.Substring(0,12))
New-Item -ItemType Directory -Path $out | Out-Null
foreach ($part in @('API','Admin')) {
    $dir = Join-Path $out $part
    $zip = Join-Path $out "$part.zip"
    Run dotnet @('publish',".\src\LoyaltyCloud.$part\LoyaltyCloud.$part.csproj",'-c','Release','--self-contained','false','-o',$dir)
    foreach ($envName in @('Development','Staging')) {
        $envFile = Join-Path $dir "appsettings.$envName.json"
        if (Test-Path -LiteralPath $envFile) { Remove-Item -LiteralPath $envFile }
    }
    $runtime = Get-Content (Join-Path $dir "LoyaltyCloud.$part.runtimeconfig.json") -Raw | ConvertFrom-Json
    if ($runtime.runtimeOptions.tfm -ne 'net10.0') { throw 'TFM inesperado.' }
    Run tar @('-a','-c','-f',$zip,'-C',$dir,'.')
    $entries = @(Run tar @('-t','-f',$zip) | ForEach-Object { $_ -replace '^\./','' })
    foreach ($ext in @('dll','deps.json','runtimeconfig.json')) {
        if ("LoyaltyCloud.$part.$ext" -notin $entries) { throw "ZIP incompleto en $part." }
    }
    Get-FileHash $zip
}
```

Revisar settings base y Production del publish, sin secretos ni overrides de QA. Registrar SHA, ZIP y hashes. **GO:** ambos artefactos corresponden al SHA definitivo.

## 4. Migrar, actualizar runtime y desplegar API

Generar SQL desde la última migración corroborada hasta el último ID del SHA definitivo. Si ya está aplicada toda la cadena, omitir el DDL. El comando compara el historial con todos los IDs del checkout.

```powershell
$script = Join-Path $out 'migration-reviewed.sql'
function Get-MigrationHistory {
    Run sqlcmd ($read + @('-h','-1','-W','-Q','SET NOCOUNT ON; SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;')) |
        ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^\d{14}_' }
}
$applied = @(Get-MigrationHistory)
$expected = @(Get-ChildItem .\src\LoyaltyCloud.Infrastructure\Persistence\Migrations -File |
    Where-Object { $_.Name -match '^\d{14}_.+\.cs$' -and $_.Name -notmatch '\.Designer\.cs$' } |
    Sort-Object Name | ForEach-Object BaseName)
if ($applied.Count -eq 0 -or $applied.Count -gt $expected.Count) { throw 'Historial SQL inesperado.' }
if (Compare-Object $applied $expected[0..($applied.Count - 1)] -SyncWindow 0) { throw 'Historial SQL divergente.' }
$pending = @($expected | Select-Object -Skip $applied.Count)
$pending
if ($pending.Count -gt 0) {
Run dotnet @('tool','restore')
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'
$env:Azure__KeyVaultUri = ' '
$env:ConnectionStrings__DefaultConnection = 'Server=(localdb)\MSSQLLocalDB;Database=LoyaltyCloudScriptOnly;Trusted_Connection=True;TrustServerCertificate=True;'
Run dotnet @('ef','migrations','script',$applied[-1],$pending[-1],'--idempotent',
 '--project','src/LoyaltyCloud.Infrastructure','--startup-project','src/LoyaltyCloud.API',
 '--configuration','Release','--output',$script)
Remove-Item Env:ASPNETCORE_ENVIRONMENT,Env:DOTNET_ENVIRONMENT,Env:Azure__KeyVaultUri,Env:ConnectionStrings__DefaultConnection
Get-FileHash $script
}
```

**GO para interrumpir:** DDL y rollback aprobados, PITR disponible, cola revisada y responsables listos. Coordinar pausa de escritores y reintentos de webhooks. Si faltan migraciones previas, regenerar desde la última confirmada y revisar individualmente.

```powershell
Run az @('webapp','stop','-g',$rg,'-n',$admin,'-o','none')
Run az @('webapp','stop','-g',$rg,'-n',$api,'-o','none')
foreach ($app in @($api,$admin)) {
    if ((Run az @('webapp','show','-g',$rg,'-n',$app,'--query','state','-o','tsv')) -ne 'Stopped') { throw "$app sigue activo." }
}
$restoreUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss'Z'")
$restoreUtc
if (Compare-Object $applied @(Get-MigrationHistory) -SyncWindow 0) { throw 'El historial cambió durante la preparación.' }
if ($pending.Count -gt 0) {
    $ddlUser = Read-Host 'Usuario SQL con DDL aprobado'
    Run sqlcmd @('-S',$server,'-d',$db,'-U',$ddlUser,'-b','-l','15','-t','300','-i',$script)
}
if (Compare-Object $expected @(Get-MigrationHistory) -SyncWindow 0) { throw 'Historial posterior inesperado.' }
```

**GO para runtime:** la cadena SQL coincide con el SHA definitivo. Ante un error, mantener el corte y comprobar historial y objetos creados antes de reintentar.

```powershell
foreach ($app in @($api,$admin)) {
    Run az @('webapp','config','set','-g',$rg,'-n',$app,'--linux-fx-version','DOTNETCORE|10.0','-o','none')
    if ((Run az @('webapp','config','show','-g',$rg,'-n',$app,'--query','linuxFxVersion','-o','tsv')) -ne 'DOTNETCORE|10.0') { throw 'Stack inesperado.' }
}
function DeployZip([string]$app,[string]$zip) {
    Run az @('webapp','deploy','-g',$rg,'-n',$app,'--src-path',$zip,'--type','zip','--clean','true','--restart','true','-o','none')
    Run az @('webapp','start','-g',$rg,'-n',$app,'-o','none')
    Run az @('webapp','log','deployment','list','-g',$rg,'-n',$app,'--query','[?active].{id:id,status:status,complete:complete}','-o','table')
}
DeployZip $api (Join-Path $out 'API.zip')
$status = Run curl.exe @('-sS','-o','NUL','--max-time','15','-w','%{http_code}',
 'https://api.loyaltycloud.net/api/customers/audit-readonly-invalid')
if ($status -ne '401') { throw "API devolvió $status sin token." }
```

**GO API:** OneDeploy exitoso, login y lectura autenticada de tenant de prueba, Key Vault y SQL operativos y worker sin errores. Comprobar cola y ausencia de QA antes de abrir Admin.

## 5. Admin, iOS y Wallet

```powershell
DeployZip $admin (Join-Path $out 'Admin.zip')
$status = Run curl.exe @('-sS','-o','NUL','--max-time','15','-w','%{http_code}','https://admin.loyaltycloud.net/privacy')
if ($status -ne '200') { throw "Admin devolvió $status en /privacy." }
```

**GO para reabrir:** login Admin, tenant y permisos correctos. En el iOS de App Store probar primero refresh de la sesión previa, después login nuevo, búsqueda, puntos, canjes, sellos y Gift Cards habilitadas. Contrastar balances e historial. Actualizar pases Apple y Google ya instalados mediante una operación del tenant de prueba. Con destinatarios autorizados, comprobar un mensaje personalizado existente inmediato y otro programado, su historial y la ausencia de controles de segmentación nuevos en PROD. Revisar cola operativa y tasas de error antes de reabrir y etiquetar.

La ficha pública iOS era 1.0.1 al preparar este corte. El repo tiene `07e67fa` como preparación de iOS 1.0.1 build 2. Esta correspondencia orienta la revisión estática de contratos. El registro de App Store Connect o el archivo de distribución debe acreditar el SHA publicado.

## 6. Rollback parcial o completo

Para .NET 9, usar los exportados verificados solo si se acreditó recuperación del stack. Para el fallback ensayado, usar `az webapp config set -g $rg -n $app --startup-file $startup` con el comando validado y el stack Linux probado, y llamar a DeployZip con el self-contained. Preservar las configuraciones vigentes.

```powershell
function Restore9([string]$app,[string]$zip) {
    Run az @('webapp','stop','-g',$rg,'-n',$app,'-o','none')
    Run az @('webapp','config','set','-g',$rg,'-n',$app,'--linux-fx-version','DOTNETCORE|9.0','-o','none')
    if ((Run az @('webapp','config','show','-g',$rg,'-n',$app,'--query','linuxFxVersion','-o','tsv')) -ne 'DOTNETCORE|9.0') { throw 'Stack anterior no disponible.' }
    DeployZip $app $zip
}
# Admin aislado, cuando el Admin anterior se haya validado contra API candidata.
# Restore9 $admin (Join-Path $rb 'Admin-active.zip')
# Rollback completo, cuando falle API, iOS o Wallet.
# Run az @('webapp','stop','-g',$rg,'-n',$admin,'-o','none')
# Restore9 $api (Join-Path $rb 'API-active.zip')
# Restore9 $admin (Join-Path $rb 'Admin-active.zip')
```

Antes de arrancar un worker anterior, comprobar que no haya entregas segmentadas ni entregas para clientes con un rechazo registrado que el binario anterior pueda recoger. Si las hay, resolver con el responsable cómo aislarlas durante la recuperación. Conservar el esquema aditivo tras validar compatibilidad. Si SQL requiere recuperación, restaurar a una base nueva y conciliar escrituras posteriores antes de redirigir.

```powershell
$restoreName = Read-Host 'Nombre aprobado de la nueva base restaurada'
Run az @('sql','db','restore','-g',$rg,'-s',$sql,'-n',$db,'--dest-name',$restoreName,'--time',$restoreUtc,'-o','none')
Run az @('sql','db','show','-g',$rg,'-s',$sql,'-n',$restoreName,'--query','status','-o','tsv')
```

## 7. Firmar y publicar Android después de aceptar PROD

SDK .NET 10, MAUI Android, JDK 21 y Android SDK 36. Confirmar certificado de subida y versionCode disponible en Play Console. Usar el keystore existente y archivos de contraseña protegidos fuera de Git.

```powershell
$keystore = Read-Host 'Ruta al keystore de subida existente'
$alias = Read-Host 'Alias'
$keyPassFile = Read-Host 'Ruta protegida a la contraseña de clave'
$storePassFile = Read-Host 'Ruta protegida a la contraseña del almacén'
$androidOut = Join-Path $out 'android-signed'
Run dotnet @('publish','src/LoyaltyCloud.Cashier/LoyaltyCloud.Cashier.csproj',
 '-f','net10.0-android','-c','Release','-r','android-arm64','-o',$androidOut,
 '-p:CashierEnvironment=Production','-p:AndroidPackageFormats=aab','-p:AndroidKeyStore=true',
 "-p:AndroidSigningKeyStore=$keystore","-p:AndroidSigningKeyAlias=$alias",
 "-p:AndroidSigningKeyPass=file:$keyPassFile","-p:AndroidSigningStorePass=file:$storePassFile")
$aab = Join-Path $androidOut 'com.dcsoftware.loyaltycloud-Signed.aab'
Run jarsigner @('-verify',$aab)
Run keytool @('-printcert','-jarfile',$aab)
Get-FileHash $aab
```

Inspeccionar manifiesto con bundletool: paquete, API objetivo 36, versionCode y versionName. Comprobar SHA y destino PROD, instalar el Release y hacer smoke con tenant autorizado. Subir exclusivamente a Prueba cerrada.

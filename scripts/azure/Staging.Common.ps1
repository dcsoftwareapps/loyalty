#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$script:Root = (Resolve-Path "$PSScriptRoot/../..").Path
$script:RG = 'rg-loyaltycloud-stg'
$script:Region = 'westus3'
$script:Vault = 'kv-loyaltycloud-stg-01'
$script:Sql = 'sql-loyaltycloud-stg-01'
$script:Db = 'LoyaltyCloudStg'
$script:Storage = 'stloyaltycloudstg01'
$script:Plan = 'asp-loyaltycloud-stg-01'
$script:Apps = [ordered]@{ API = 'loyaltycloud-api-stg-01'; Admin = 'loyaltycloud-admin-linux-stg-01' }
$script:Tags = @{ application='LoyaltyCloud'; environment='stg'; lifecycle='disposable'; managedBy='bicep-stg' }
$script:SecretNames = @{
    SqlConnection='loyaltycloud-sql-connection-string'
    StorageConnection='loyaltycloud-storage-connection-string'
    Shared='loyaltycloud-admin-api-shared-secret'
    Signing='loyaltycloud-cashier-auth-signing-key'
    SuperAdminUsername='loyaltycloud-superadmin-username'
    SuperAdminHash='loyaltycloud-superadmin-password-hash'
}
. "$script:Root/infra/stg-secret-input.ps1"

function Invoke-StgAz([string[]]$Arguments, [string]$Stage, [int]$Attempts = 1) {
    for ($i = 0; $i -lt $Attempts; $i++) {
        $result = & az @Arguments --subscription $script:Subscription --only-show-errors --output json 2>$null
        if ($LASTEXITCODE -eq 0) {
            try { if ($result) { return ConvertFrom-Json ($result -join [Environment]::NewLine) -AsHashtable } }
            catch { throw "STG: Respuesta de Azure inválida ($Stage)." }
            return
        }
        if ($i + 1 -lt $Attempts) { Start-Sleep -Seconds 5 }
    }
    throw "STG: Falló Azure CLI ($Stage)."
}

function Initialize-StgSession([guid]$SubscriptionId, [guid]$TenantId) {
    if ($SubscriptionId -eq [guid]::Empty -or $TenantId -eq [guid]::Empty) { throw 'STG: Indica la suscripción y tenant aprobados.' }
    $null = Get-Command az
    $script:Subscription = $SubscriptionId.ToString()
    $script:Tenant = $TenantId.ToString()
    $active = & az account show --only-show-errors --output json 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'STG: Falta una sesión activa de Azure CLI.' }
    $account = ConvertFrom-Json ($active -join [Environment]::NewLine) -AsHashtable
    if ($account.id -ne $script:Subscription -or $account.tenantId -ne $script:Tenant -or
        $account.environmentName -ne 'AzureCloud' -or $account.state -ne 'Enabled') {
        throw 'STG: La sesión activa no coincide con el destino STG aprobado.'
    }
    $script:GroupId = "/subscriptions/$script:Subscription/resourceGroups/$script:RG"
    $script:VaultId = "$script:GroupId/providers/Microsoft.KeyVault/vaults/$script:Vault"
}

function Test-StgTags($Actual) {
    foreach ($key in $script:Tags.Keys) {
        if (-not $Actual -or $Actual[$key] -cne $script:Tags[$key]) { return $false }
    }
    return $true
}

function Get-StgInventory([switch]$Observe) {
    if (-not (Invoke-StgAz @('group','exists','-n',$script:RG) 'existencia del grupo')) { return }
    $group = Invoke-StgAz @('group','show','-n',$script:RG) 'identidad del grupo'
    if ($group.id -ine $script:GroupId -or $group.location -ne $script:Region -or -not (Test-StgTags $group.tags)) {
        throw 'STG: El grupo no coincide con el identificador, región y etiquetas STG.'
    }
    $approved = @(
        "Microsoft.Web/serverfarms/$script:Plan", "Microsoft.Web/sites/$($script:Apps.API)",
        "Microsoft.Web/sites/$($script:Apps.Admin)", "Microsoft.Sql/servers/$script:Sql",
        "Microsoft.Sql/servers/$script:Sql/databases/$script:Db", "Microsoft.Storage/storageAccounts/$script:Storage",
        "Microsoft.KeyVault/vaults/$script:Vault"
    )
    $resources = @(Invoke-StgAz @('resource','list','-g',$script:RG) 'inventario RG')
    $sqlServerId = "$script:GroupId/providers/Microsoft.Sql/servers/$script:Sql"
    $hasSqlServer = $resources.id -contains $sqlServerId
    if ($hasSqlServer) {
        $resources += @(Invoke-StgAz @('sql','db','list','-g',$script:RG,'-s',$script:Sql) 'inventario SQL')
        if (-not $Observe) {
            $rules = @(Invoke-StgAz @('sql','server','firewall-rule','list','-g',$script:RG,'-s',$script:Sql) 'firewall SQL')
            foreach ($rule in $rules) {
                if ($rule.name -ne "stg-app-$($rule.startIpAddress -replace '\.','-')" -or
                    $rule.startIpAddress -ne $rule.endIpAddress -or $rule.startIpAddress -eq '0.0.0.0') {
                    throw 'STG: SQL tiene una regla inesperada. Revisa el firewall STG antes de continuar.'
                }
            }
        }
    }
    $owned = @{}
    foreach ($resource in $resources) {
        if ($hasSqlServer -and $resource.id -ieq "$sqlServerId/databases/master" -and
            $resource.type -ieq 'Microsoft.Sql/servers/databases' -and $resource.location -eq $script:Region) {
            continue
        }
        $relative = $approved | Where-Object { $resource.id -ieq "$script:GroupId/providers/$_" }
        if (-not $relative -or $resource.location -ne $script:Region -or -not (Test-StgTags $resource.tags)) {
            throw 'STG: Se encontraron recursos inesperados, fuera de región o sin etiquetas STG.'
        }
        $owned[$relative] = $resource
    }
    return @{ Resources=$owned; Complete=($owned.Count -eq $approved.Count) }
}

function Get-StgDeletedVault {
    $result = @(Invoke-StgAz @('keyvault','list-deleted','--resource-type','vault','--query',"[?name=='$script:Vault']") 'soft-delete de Key Vault')
    if ($result.Count -gt 1 -or ($result.Count -eq 1 -and
        ($result[0].properties.vaultId -ine $script:VaultId -or $result[0].properties.location -ne $script:Region -or
         -not (Test-StgTags $result[0].properties.tags)))) {
        throw 'STG: El vault eliminado no acredita su identidad, región y etiquetas STG.'
    }
    return $result
}

function Assert-StgNames($Inventory, [bool]$DeletedVault, [string]$Work) {
    $owned = if ($Inventory) { $Inventory.Resources } else { @{} }
    $arm = "https://management.azure.com/subscriptions/$script:Subscription/providers"
    $checks = @(
        @{ Name=$script:Apps.API; Type='Microsoft.Web/sites'; Route='Microsoft.Web/checknameavailability?api-version=2025-03-01'; Field='nameAvailable' }
        @{ Name=$script:Apps.Admin; Type='Microsoft.Web/sites'; Route='Microsoft.Web/checknameavailability?api-version=2025-03-01'; Field='nameAvailable' }
        @{ Name=$script:Sql; Type='Microsoft.Sql/servers'; Route='Microsoft.Sql/checkNameAvailability?api-version=2023-08-01'; Field='available' }
    )
    foreach ($check in $checks) {
        if ($owned.ContainsKey("$($check.Type)/$($check.Name)")) { continue }
        $body = Join-Path $Work 'name-check.json'
        @{ name=$check.Name; type=$check.Type } | ConvertTo-Json -Compress | Set-Content -LiteralPath $body
        $response = Invoke-StgAz @('rest','--method','post','--url',"$arm/$($check.Route)",'--body',"@$body") "disponibilidad de $($check.Type)"
        if (-not $response[$check.Field]) { throw "STG: Nombre STG no disponible ($($check.Type))." }
    }
    if (-not $owned.ContainsKey("Microsoft.Storage/storageAccounts/$script:Storage") -and
        -not (Invoke-StgAz @('storage','account','check-name','--name',$script:Storage) 'nombre de Storage').nameAvailable) {
        throw 'STG: Nombre de Storage STG no disponible.'
    }
    if (-not $DeletedVault -and -not $owned.ContainsKey("Microsoft.KeyVault/vaults/$script:Vault") -and
        -not (Invoke-StgAz @('keyvault','check-name','--name',$script:Vault) 'nombre de Key Vault').nameAvailable) {
        throw 'STG: Nombre de Key Vault STG no disponible.'
    }
}

function Invoke-StgNative([string]$Tool, [string[]]$Arguments, [string]$Stage) {
    $output = & $Tool @Arguments 2>$null
    if ($LASTEXITCODE -ne 0) { throw "STG: Falló $Stage." }
    return $output
}

function Assert-StgTools([bool]$Migrate, [bool]$Bicep) {
    $null = Get-Command tar,dotnet
    if ((Invoke-StgNative dotnet @('--version') 'SDK .NET' | Select-Object -Last 1) -notmatch '^10\.') { throw 'STG: Se requiere SDK .NET 10.' }
    if ($Migrate) { $null = Invoke-StgNative dotnet @('ef','--version') 'dotnet-ef local (dotnet tool restore)' }
    if ($Bicep) {
        $null = Invoke-StgNative az @('bicep','version','--only-show-errors') 'Bicep CLI'
        $runtimes = @(Invoke-StgAz @('webapp','list-runtimes','--os','linux') 'runtimes Linux')
        $runtimeIds = foreach ($runtime in $runtimes) {
            if ($runtime -is [string]) { $runtime } else { $runtime.config }
        }
        if ('DOTNETCORE:10.0' -notin $runtimeIds -and 'DOTNETCORE|10.0' -notin $runtimeIds) { throw 'STG: Azure no anuncia .NET 10 Linux.' }
    }
}

function Initialize-StgLocal([string]$Profile) {
    if (-not $IsWindows) { throw 'STG: Se requiere Windows para DPAPI.' }
    try {
        $file = Resolve-StgPrivateInputFile $Profile $script:Root
        $script:PrivateDir = [IO.Path]::GetDirectoryName($file)
        $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $rules = (Get-Acl -LiteralPath $script:PrivateDir).Access
        if ($rules | Where-Object { $_.AccessControlType -eq 'Allow' -and
            $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -ne $sid.Value }) {
            throw 'STG: ACL incorrecta.'
        }
        $script:StateFile = Join-Path $script:PrivateDir 'qa-staging.clixml'
    } catch { throw 'STG: No se pudo validar la carpeta protegida de STG.' }
}

function New-StgWork {
    $path = Join-Path $script:PrivateDir ("stg-work-" + [guid]::NewGuid().ToString('N'))
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    [IO.FileSystemAclExtensions]::Create([IO.DirectoryInfo]::new($path),$acl)
    return $path
}

function Remove-StgWork([string]$Work) {
    if (-not $Work) { return }
    $directory = Get-Item -LiteralPath $Work
    if ($directory.Parent.FullName -ine $script:PrivateDir -or $directory.Name -notmatch '^stg-work-[0-9a-f]{32}$' -or
        $directory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'STG: Ruta de limpieza temporal inesperada.' }
    Remove-Item -LiteralPath $directory.FullName -Recurse -Force
}

function Open-StgLock {
    try {
        $path = Join-Path $script:PrivateDir 'staging.lock'
        if (Test-Path -LiteralPath $path) { $path = Resolve-StgPrivateInputFile $path $script:Root }
        return [IO.File]::Open($path,'OpenOrCreate','ReadWrite','None')
    } catch { throw 'STG: No se pudo adquirir el bloqueo local STG.' }
}

function Read-StgState {
    if (-not (Test-Path -LiteralPath $script:StateFile)) { return }
    try {
        $path = Resolve-StgPrivateInputFile $script:StateFile $script:Root
        $state = Import-Clixml -LiteralPath $path -ErrorAction Stop
        if ($state.Version -eq 1 -and $state.Subscription -eq $script:Subscription -and $state.Tenant -eq $script:Tenant -and
            $state.Mode -in @('New','Rebuild','Ready')) { return $state }
    } catch { throw 'STG: No se pudo abrir el almacén protegido STG.' }
    throw 'STG: El almacén local no corresponde al destino STG.'
}

function Save-StgState($State,[string]$Work) {
    $path = Join-Path $Work 'qa-staging.clixml'
    $State | Export-Clixml -LiteralPath $path
    [IO.File]::Move($path,$script:StateFile,$true)
}

function Set-StgValue($State,[string]$Name,[string]$Value) {
    $State[$Name] = ConvertTo-SecureString $Value -AsPlainText -Force
}

function New-StgPassword {
    $bytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    try { return 'Aa1!' + [Convert]::ToHexString($bytes) }
    finally { [Array]::Clear($bytes) }
}

function Invoke-StgDotnet([string[]]$Arguments,[string]$Stage,[hashtable]$Variables=@{}) {
    $previous = @{}
    try {
        if ($Variables.Count) {
            foreach ($item in Get-ChildItem Env:) {
                if ($item.Name -match '^(ConnectionStrings|Azure|Wallet)[:_]|^(SQLCONNSTR|SQLAZURECONNSTR|CUSTOMCONNSTR|MYSQLCONNSTR|POSTGRESQLCONNSTR)_') {
                    $previous[$item.Name] = $item.Value
                    [Environment]::SetEnvironmentVariable($item.Name,$null)
                }
            }
        }
        foreach ($key in $Variables.Keys) {
            if (-not $previous.ContainsKey($key)) { $previous[$key] = [Environment]::GetEnvironmentVariable($key) }
            [Environment]::SetEnvironmentVariable($key,$Variables[$key])
        }
        Invoke-StgNative dotnet $Arguments $Stage
    } finally {
        foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    }
}

function Publish-StgArtifacts([string]$Work,[bool]$Migrate,[bool]$Seed) {
    foreach ($kind in $script:Apps.Keys) {
        $directory = Join-Path $Work $kind
        $project = "src/LoyaltyCloud.$kind/LoyaltyCloud.$kind.csproj"
        $null = Invoke-StgDotnet @('publish',$project,'-c','Release','-f','net10.0','-r','linux-x64',
            '--self-contained','false','-o',$directory) "publicación $kind"
        $null = Invoke-StgNative tar @('-a','-c','-f',(Join-Path $Work "$kind.zip"),'-C',$directory,'.') "ZIP $kind"
    }
    if ($Migrate) { $null = Invoke-StgDotnet @('build','src/LoyaltyCloud.API','-c','Release') 'build local para EF' }
    if ($Seed) { $null = Invoke-StgDotnet @('build','src/LoyaltyCloud.Tools','-c','Release') 'build local para Tools' }
}

function Get-StgSqlConnection($State) {
    $password = ConvertFrom-StgProtectedValue $State SqlPassword
    if ($password -cnotmatch '^Aa1![A-F0-9]{64}$') { throw 'STG: Formato inesperado de contraseña SQL local.' }
    return "Server=tcp:$script:Sql.database.windows.net,1433;Database=$script:Db;User ID=loyaltycloudstgadmin;Password=$password;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;"
}

function Get-StgExpectedSecrets($State,$Wallet) {
    $expected = @{}
    foreach ($key in $script:SecretNames.Keys) {
        $expected[$script:SecretNames[$key]] = ConvertFrom-StgProtectedValue $State $key
    }
    if ($Wallet) { foreach ($key in $Wallet.Secrets.Keys) { $expected[$key] = $Wallet.Secrets[$key] } }
    return $expected
}

function Get-StgVaultValues([string[]]$ExpectedNames) {
    $current = @{}
    $entries = @(Invoke-StgAz @('keyvault','secret','list','--vault-name',$script:Vault) 'metadatos de secretos STG' 24)
    foreach ($entry in $entries) {
        if ($entry.name -notin $ExpectedNames -or $entry.attributes.enabled -ne $true) { throw 'STG: El vault contiene un secreto inesperado o inactivo.' }
        $current[$entry.name] = Invoke-StgAz @('keyvault','secret','show','--vault-name',$script:Vault,
            '--name',$entry.name,'--query','value') 'lectura comparativa de secretos STG' 24
    }
    return $current
}

function Test-StgSecrets($Current,$Expected,[switch]$Exact) {
    if ($Exact -and $Current.Count -ne $Expected.Count) { return $false }
    foreach ($key in $Expected.Keys) {
        if (-not $Current.ContainsKey($key) -or $Current[$key] -cne $Expected[$key]) { return $false }
    }
    return $true
}

function Set-StgVaultValue([string]$Name,[string]$Value,[string]$Work) {
    $path = Join-Path $Work 'vault-secret.txt'
    try {
        [IO.File]::WriteAllText($path,$Value,[Text.UTF8Encoding]::new($false))
        $null = Invoke-StgAz @('keyvault','secret','set','--vault-name',$script:Vault,'--name',$Name,
            '--file',$path,'--encoding','utf-8','--query','id') "carga protegida de $Name"
    } finally { [IO.File]::Delete($path) }
}

function Get-StgReferences([string]$Name,[switch]$Refresh) {
    $endpoint = "https://management.azure.com$script:GroupId/providers/Microsoft.Web/sites/$Name/config/configreferences/appsettings"
    if ($Refresh) { $null = Invoke-StgAz @('rest','--method','post','--url',"$endpoint/refresh?api-version=2022-03-01") 'actualización de referencias' }
    $result = Invoke-StgAz @('rest','--method','get','--url',"$($endpoint)?api-version=2024-11-01") 'estado de referencias'
    if ($result.nextLink) { throw 'STG: El estado de referencias está paginado inesperadamente.' }
    $allowed = @('ConnectionStrings__DefaultConnection','Azure__BlobStorage__ConnectionString','AdminApi__SharedSecret',
        'GoogleWallet__ServiceAccountJson','CashierAuth__SigningKey','SuperAdmin__Username','SuperAdmin__PasswordHash')
    foreach ($entry in $result.value) {
        $key = ([string]$entry.id -split '/')[-1]
        [pscustomobject]@{
            Name = if ($key -in $allowed) { $key } else { 'referencia no reconocida' }
            Resolved = ($key -in $allowed -and $entry.properties.status -eq 'Resolved')
        }
    }
}

function Get-StgHttp([string]$Kind) {
    $path = if ($Kind -eq 'API') { '/api/public/demo-puntos/join' } else { '/platform/login' }
    $expected = if ($Kind -eq 'API') { 405 } else { 200 }
    try {
        $uri = "https://$($script:Apps[$Kind]).azurewebsites.net$path"
        $response = Invoke-WebRequest -Uri $uri -Method Get -MaximumRedirection 0 -TimeoutSec 12 -SkipHttpErrorCheck
        return @{ Code=[int]$response.StatusCode; Expected=$expected }
    } catch { return @{ Code=0; Expected=$expected } }
}

function Wait-StgApps([switch]$References) {
    foreach ($kind in $script:Apps.Keys) {
        $ready = $false
        for ($i=0; $i -lt 36; $i++) {
            try {
                if ($References) {
                    $refs = @(Get-StgReferences $script:Apps[$kind] -Refresh:($i % 6 -eq 0))
                    $count = if ($kind -eq 'API') { 5 } else { 6 }
                    $ready = $refs.Count -eq $count -and -not ($refs | Where-Object { -not $_.Resolved })
                } else {
                    $probe = Get-StgHttp $kind
                    $ready = $probe.Code -eq $probe.Expected
                }
                if ($ready) { break }
            } catch { }
            Start-Sleep -Seconds 5
        }
        if (-not $ready) {
            $stage = if ($References) { 'referencias Key Vault' } else { 'sonda HTTP' }
            throw "STG: $kind no superó la comprobación de $stage."
        }
    }
}

function Write-StgUrls {
    Write-Host "API   https://$($script:Apps.API).azurewebsites.net"
    Write-Host "Admin https://$($script:Apps.Admin).azurewebsites.net"
}


function Assert-StgIp([string]$RunnerIp) {
    $parsed = $null
    if (-not [Net.IPAddress]::TryParse($RunnerIp,[ref]$parsed) -or
        $parsed.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or $parsed.ToString() -cne $RunnerIp -or
        $RunnerIp -match '^(0|10|127|169\.254|172\.(1[6-9]|2[0-9]|3[01])|192\.168|22[4-9]|23\d|24\d|25[0-5])\.') {
        throw 'STG: Se requiere una IPv4 pública individual de egreso del operador.'
    }
}

function Get-StgMarketingConsentMode {
    $key = 'TargetedNotifications__AllowUnconsentedRecipientsInStaging'
    $settings = @{}
    $filter = "[?name=='$key' || name=='ASPNETCORE_ENVIRONMENT' || name=='DOTNET_ENVIRONMENT'].{name:name,value:value}"
    foreach ($item in @(Invoke-StgAz @('webapp','config','appsettings','list','-g',$script:RG,'-n',$script:Apps.API,
        '--query',$filter) 'modo QA promocional STG')) {
        $settings[$item.name] = $item.value
    }
    if (-not $settings.ContainsKey($key)) { return 'ausente' }
    if ($settings[$key] -ine 'true') { return 'deshabilitado o inválido' }
    if ($settings.ASPNETCORE_ENVIRONMENT -cne 'Staging' -or $settings.DOTNET_ENVIRONMENT -cne 'Staging') {
        return 'entorno distinto de Staging'
    }
    return 'habilitado'
}

function Assert-StgAppSettings($Wallet) {
    $vaultUri = "https://$script:Vault.vault.azure.net/"
    $apiUri = "https://$($script:Apps.API).azurewebsites.net"
    $adminUri = "https://$($script:Apps.Admin).azurewebsites.net"
    foreach ($kind in $script:Apps.Keys) {
        $app = $script:Apps[$kind]
        $actual = @{}
        foreach ($item in @(Invoke-StgAz @('webapp','config','appsettings','list','-g',$script:RG,'-n',$app) 'configuración efectiva STG')) {
            $actual[$item.name] = $item.value
        }
        $required = @{
            ASPNETCORE_ENVIRONMENT='Staging'; DOTNET_ENVIRONMENT='Staging'; Azure__KeyVaultUri=$vaultUri
            Apple__WebServiceURL=$apiUri; Apple__ApnHost='https://api.push.apple.com'
            GoogleWallet__Enabled='true'; GoogleWallet__Origins__0=$adminUri
            Wallet__UseRealPassSigning='true'; Wallet__UseRealApns='true'
            Azure__BlobStorage__PassContainer='passes'; Stripe__Enabled='false'
        }
        $refs = @{
            ConnectionStrings__DefaultConnection=$script:SecretNames.SqlConnection
            Azure__BlobStorage__ConnectionString=$script:SecretNames.StorageConnection
            AdminApi__SharedSecret=$script:SecretNames.Shared
            GoogleWallet__ServiceAccountJson='loyaltycloud-google-wallet-service-account-json'
        }
        if ($kind -eq 'API') {
            $required.Cors__AllowedOrigins = $adminUri
            $required.TargetedNotifications__AllowUnconsentedRecipientsInStaging = 'true'
            $refs.CashierAuth__SigningKey = $script:SecretNames.Signing
        } else {
            $required.Admin__ApiBaseUrl = $apiUri
            $required.Admin__PublicBaseUrl = $adminUri
            $refs.SuperAdmin__Username = $script:SecretNames.SuperAdminUsername
            $refs.SuperAdmin__PasswordHash = $script:SecretNames.SuperAdminHash
        }
        foreach ($key in $refs.Keys) { $required[$key] = "@Microsoft.KeyVault(SecretUri=$($vaultUri)secrets/$($refs[$key]))" }
        if ($Wallet) {
            foreach ($key in 'PassTypeIdentifier','TeamIdentifier','OrganizationName') {
                $required["Apple__$key"] = [string]$Wallet.Apple[$key]
            }
            foreach ($key in 'IssuerId','ClassSuffix','ObjectIdPrefix','ProgramName','IssuerName','LogoUri') {
                $required["GoogleWallet__$key"] = [string]$Wallet.GoogleWallet[$key]
            }
        }
        foreach ($key in $required.Keys) {
            if ($actual[$key] -cne $required[$key]) { throw "STG: Configuración STG incompatible ($kind / $key)." }
        }
        foreach ($key in 'GoogleWallet__ClassSuffix','GoogleWallet__ObjectIdPrefix') {
            if ($actual[$key] -notmatch '^[A-Za-z0-9._-]+$' -or $actual[$key] -notmatch 'stg') {
                throw "STG: Identificador de Wallet sin ámbito STG ($kind / $key)."
            }
        }
        foreach ($key in 'Email__SmtpHost','Email__Username','Email__Password','WEBSITE_RUN_FROM_PACKAGE','WEBSITE_RUN_FROM_ZIP') {
            if (-not [string]::IsNullOrWhiteSpace($actual[$key])) { throw "STG: Configuración STG incompatible ($kind / $key)." }
        }
        if ($actual.Keys | Where-Object { $_ -match '^(ConnectionStrings:|Azure:|Stripe:|Email:|GoogleWallet:|GoogleWallet__Origins__(?!0$))' }) {
            throw "STG: Configuración STG con claves alternativas ($kind)."
        }
        $connections = Invoke-StgAz @('webapp','config','connection-string','list','-g',$script:RG,'-n',$app) 'overrides SQL de App Service'
        if ($connections.Count) { throw "STG: Hay cadenas de conexión alternativas configuradas ($kind)." }
        $site = Invoke-StgAz @('webapp','show','-g',$script:RG,'-n',$app) 'host y plan STG'
        $config = Invoke-StgAz @('webapp','config','show','-g',$script:RG,'-n',$app) 'runtime y SCM STG'
        if ($site.defaultHostName -ne "$app.azurewebsites.net" -or
            $site.serverFarmId -ine "$script:GroupId/providers/Microsoft.Web/serverfarms/$script:Plan" -or
            $config.linuxFxVersion -ne 'DOTNETCORE|10.0' -or $config.scmSiteAlsoStopped -eq $true) {
            throw "STG: Host, plan, runtime o SCM incompatibles ($kind)."
        }
    }
}

function New-StgQaSettings([securestring]$AdminPassword,[securestring]$CashierPassword) {
    $settings = @{ QaAdminPassword=$AdminPassword; QaCashierPassword=$CashierPassword }
    foreach ($key in 'QaAdminPassword','QaCashierPassword') {
        if (-not $settings[$key] -or $settings[$key].Length -lt 8 -or
            [string]::IsNullOrWhiteSpace([Net.NetworkCredential]::new('', $settings[$key]).Password)) {
            throw 'STG: Se requieren dos contraseñas QA de al menos ocho caracteres.'
        }
    }
    $hash = Invoke-StgDotnet @('run','--project','src/LoyaltyCloud.Tools','-c','Release','--no-build','--','hash-password') 'hash de SuperAdmin' @{
        LOYALTYCLOUD_PASSWORD=(ConvertFrom-StgProtectedValue $settings QaAdminPassword)
    } | Select-Object -Last 1
    if ($hash -cnotmatch '^[A-Za-z0-9+/]+={0,2}$' -or $hash.Length -lt 40) { throw 'STG: Salida inesperada del mecanismo de hashing.' }
    Set-StgValue $settings SuperAdminUsername 'admin'
    Set-StgValue $settings SuperAdminHash $hash
    return $settings
}

function Invoke-StgDemo($State,[string]$Connection,[switch]$UpdatePasswords) {
    $variables = @{
        DOTNET_ENVIRONMENT='Staging'; ASPNETCORE_ENVIRONMENT='Staging'; LOYALTYCLOUD_STG_SQL_CONNECTION_STRING=$Connection
        SuperAdmin__Username=(ConvertFrom-StgProtectedValue $State SuperAdminUsername)
        SuperAdmin__PasswordHash=(ConvertFrom-StgProtectedValue $State SuperAdminHash)
    }
    foreach ($tenant in @(@{ Prefix='PUNTOS'; Key='Puntos' }, @{ Prefix='SELLOS'; Key='Sellos' })) {
        foreach ($role in 'Admin','Cashier') {
            $key = if ($State.ContainsKey("Qa${role}Password")) { "Qa${role}Password" } else { "$($tenant.Key)$role" }
            $variables["LOYALTYCLOUD_STG_DEMO_$($tenant.Prefix)_$($role.ToUpperInvariant())_PASSWORD"] = ConvertFrom-StgProtectedValue $State $key
        }
    }
    $arguments = @('run','--project','src/LoyaltyCloud.Tools','-c','Release','--no-build','--','initialize-stg-demo','--confirm-stg')
    if ($UpdatePasswords) { $arguments += '--update-qa-passwords' }
    $null = Invoke-StgDotnet $arguments 'cuentas de demostración STG' $variables
}

function Invoke-StgRelease([string]$Work,$State,[string]$RunnerIp,[bool]$Migrate,[bool]$Seed) {
    Assert-StgAppSettings
    $connection = Get-StgSqlConnection $State
    if ($connection -cne (ConvertFrom-StgProtectedValue $State SqlConnection)) { throw 'STG: La conexión SQL local difiere del destino autorizado.' }
    $rule = $null
    $releaseFailed = $false
    try {
        foreach ($app in $script:Apps.Values) {
            $null = Invoke-StgAz @('webapp','stop','-g',$script:RG,'-n',$app) 'detención de App Service'
            $stopped = $false
            for ($i=0; $i -lt 24; $i++) {
                $stateName = Invoke-StgAz @('webapp','show','-g',$script:RG,'-n',$app,'--query','state') 'confirmación de detención'
                if ($stateName -eq 'Stopped') { $stopped = $true; break }
                Start-Sleep -Seconds 5
            }
            if (-not $stopped) { throw 'STG: No se confirmó la detención de ambos servicios.' }
        }
        if ($Migrate -or $Seed) {
            $rule = 'stg-runner-' + [guid]::NewGuid().ToString('N')
            $null = Invoke-StgAz @('sql','server','firewall-rule','create','-g',$script:RG,'-s',$script:Sql,'-n',$rule,
                '--start-ip-address',$RunnerIp,'--end-ip-address',$RunnerIp) 'apertura SQL temporal'
            Start-Sleep -Seconds 15
        }
        if ($Migrate) {
            $project = 'src/LoyaltyCloud.Infrastructure/LoyaltyCloud.Infrastructure.csproj'
            $startup = 'src/LoyaltyCloud.API/LoyaltyCloud.API.csproj'
            $variables = @{
                DOTNET_ENVIRONMENT='Development'; ASPNETCORE_ENVIRONMENT='Development'
                ConnectionStrings__DefaultConnection=$connection; Azure__KeyVaultUri=' '
                Wallet__UseRealPassSigning='false'; Wallet__UseRealApns='false'
            }
            $null = Invoke-StgDotnet @('ef','database','update','--project',$project,'--startup-project',$startup,
                '--context','AppDbContext','--configuration','Release','--no-build') 'migraciones EF; las aplicaciones quedaron detenidas' $variables
        }
        if ($Seed) {
            Invoke-StgDemo $State $connection
        }
        foreach ($kind in $script:Apps.Keys) {
            $archive = Join-Path $Work "$kind.zip"
            $null = Invoke-StgAz @('webapp','deploy','-g',$script:RG,'-n',$script:Apps[$kind],'--src-path',$archive,
                '--type','zip','--clean','true','--restart','false','--track-status','false') "despliegue ZIP $kind"
        }
        foreach ($app in $script:Apps.Values) {
            $null = Invoke-StgAz @('webapp','start','-g',$script:RG,'-n',$app) 'inicio de App Service'
        }
        Wait-StgApps -References
        Wait-StgApps
    } catch {
        $releaseFailed = $true
        throw
    } finally {
        if ($rule) {
            try {
                $rules = @(Invoke-StgAz @('sql','server','firewall-rule','list','-g',$script:RG,'-s',$script:Sql) 'localización de regla SQL temporal' 4)
                if ($rules.name -contains $rule) {
                    $null = Invoke-StgAz @('sql','server','firewall-rule','delete','-g',$script:RG,'-s',$script:Sql,'-n',$rule) 'retiro de regla SQL temporal' 4
                }
            } catch {
                Write-Warning "No se confirmó el retiro de la regla temporal $rule en SQL STG."
                if (-not $releaseFailed) { throw 'STG: Falló el cierre del acceso SQL temporal.' }
            }
        }
    }
}

function Write-StgError($Failure,[string]$Stage) {
    $message = $Failure.Exception.Message
    if ($message.StartsWith('STG: ',[StringComparison]::Ordinal)) { [Console]::Error.WriteLine($message) }
    else { [Console]::Error.WriteLine("Falló STG en $Stage. Los detalles de entrada y errores externos se mantuvieron privados.") }
}


function Assert-StgVault {
    $vault = Invoke-StgAz @('keyvault','show','-g',$script:RG,'-n',$script:Vault) 'identidad del Key Vault activo'
    if ($vault.id -ine $script:VaultId -or $vault.properties.tenantId -ne $script:Tenant -or
        $vault.properties.vaultUri -ne "https://$script:Vault.vault.azure.net/" -or
        $vault.properties.enableRbacAuthorization -ne $true -or $vault.properties.enablePurgeProtection -ne $true -or
        -not (Test-StgTags $vault.tags)) { throw 'STG: El Key Vault activo no coincide con el contrato STG.' }
}

function Assert-StgChildren($Inventory) {
    foreach ($name in $script:Apps.Values) {
        if ($Inventory.Resources.ContainsKey("Microsoft.Web/sites/$name")) {
            $slots = @(Invoke-StgAz @('webapp','deployment','slot','list','-g',$script:RG,'-n',$name) 'inventario de slots')
            if ($slots.Count) { throw 'STG: Hay slots de App Service inesperados.' }
        }
    }
    if ($Inventory.Resources.ContainsKey("Microsoft.Storage/storageAccounts/$script:Storage")) {
        $account = "https://management.azure.com$script:GroupId/providers/Microsoft.Storage/storageAccounts/$script:Storage"
        foreach ($suffix in 'blobServices/default/containers','fileServices/default/shares','queueServices/default/queues','tableServices/default/tables') {
            $children = Invoke-StgAz @('rest','--method','get','--url',"$account/${suffix}?api-version=2023-05-01") 'inventario secundario de Storage'
            $allowed = if ($suffix -like 'blobServices/*') { "$script:GroupId/providers/Microsoft.Storage/storageAccounts/$script:Storage/blobServices/default/containers/passes" }
            if ($children.nextLink -or ($children.value | Where-Object { -not $allowed -or $_.id -ine $allowed })) {
                throw 'STG: Hay recursos secundarios inesperados en Storage.'
            }
        }
    }
}

function Compare-StgInventory($Before,$After) {
    if ($Before.Resources.Count -ne $After.Resources.Count) { return $true }
    foreach ($key in $Before.Resources.Keys) {
        if (-not $After.Resources.ContainsKey($key)) { return $true }
    }
    return $false
}


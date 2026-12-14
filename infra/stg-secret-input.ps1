#requires -Version 7.4
# Offline input adapter only: no Azure calls, uploads or environment-secret generation.
# The returned object contains secrets. Callers must assign it, never format/log it.

function Resolve-StgPrivateInputFile {
    param([string]$Path, [string]$RepositoryRoot)
    if (-not [IO.Path]::IsPathFullyQualified($Path)) { throw 'STG input paths must be absolute.' }
    $file = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($file.PSIsContainer) { throw 'STG input must reference a file.' }
    $root = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\', '/')
    if ($file.FullName.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
        $file.FullName.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'External STG inputs must be outside the repository.'
    }
    # Reject symlinks/junctions, including parent paths, rather than following them into the repo.
    $entry = $file
    while ($null -ne $entry) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'STG input paths cannot contain reparse points.' }
        $entry = if ($entry -is [IO.FileInfo]) { $entry.Directory } else { $entry.Parent }
    }
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    foreach ($rule in (Get-Acl -LiteralPath $file.FullName).Access) {
        if ($rule.AccessControlType -eq 'Allow' -and
            $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin @($sid, 'S-1-5-18', 'S-1-5-32-544')) {
            throw 'Restrict STG input file permissions to the current user, SYSTEM and Administrators.'
        }
    }
    if ($file.Length -gt 4MB) { throw 'STG input exceeds the 4 MB limit.' }
    return $file.FullName
}

function Get-StgRequiredText {
    param($Object, [string]$Name)
    if ($null -eq $Object -or -not $Object.Contains($Name) -or
        [string]::IsNullOrWhiteSpace([string]$Object[$Name])) { throw "Missing STG input field: $Name" }
    return [string]$Object[$Name]
}

function ConvertFrom-StgProtectedValue {
    param($Store, [string]$Name)
    if ($null -eq $Store -or -not $Store.Contains($Name) -or
        $Store[$Name] -isnot [Security.SecureString]) { throw "Missing DPAPI SecureString field: $Name" }
    $value = [Net.NetworkCredential]::new('', $Store[$Name]).Password
    if ([string]::IsNullOrWhiteSpace($value)) { throw "Empty protected STG input field: $Name" }
    return $value
}

function Test-StgPrivateKeyPem {
    param([string]$Pem, [string]$Algorithm)
    if ($Pem -notmatch '(?s)^\s*-----BEGIN PRIVATE KEY-----\s*([A-Za-z0-9+/=\s]+)\s*-----END PRIVATE KEY-----\s*$') {
        throw 'Expected an unencrypted PKCS#8 PRIVATE KEY PEM in the protected store.'
    }
    try { $der = [Convert]::FromBase64String(($Matches[1] -replace '\s', '')) }
    catch { throw 'Private key PEM contains invalid base64.' }
    try {
        $hex = [Convert]::ToHexString($der)
        if ($der.Length -lt 64 -or $der[0] -ne 0x30) { throw 'Invalid private key DER structure.' }
        if ($Algorithm -eq 'EC' -and ($hex -notmatch '06072A8648CE3D0201' -or $hex -notmatch '06082A8648CE3D030107')) {
            throw 'APNs requires an EC P-256 PKCS#8 key.'
        }
        if ($Algorithm -eq 'RSA' -and $hex -notmatch '06092A864886F70D010101') { throw 'Google service account requires an RSA PKCS#8 key.' }
    } finally { [Array]::Clear($der, 0, $der.Length) }
}

function Test-StgCertificateSubjectAttribute {
    param([byte[]]$SubjectDer, [string]$Oid, [string]$ExpectedValue)

    $reader = [System.Formats.Asn1.AsnReader]::new(
        [ReadOnlyMemory[byte]]::new($SubjectDer), [System.Formats.Asn1.AsnEncodingRules]::DER)
    $subject = $reader.ReadSequence()
    $reader.ThrowIfNotEmpty()
    while ($subject.HasData) {
        $rdn = $subject.ReadSetOf()
        while ($rdn.HasData) {
            $attribute = $rdn.ReadSequence()
            if ($attribute.ReadObjectIdentifier() -ceq $Oid) {
                $stringType = [System.Formats.Asn1.UniversalTagNumber]$attribute.PeekTag().TagValue
                $value = $attribute.ReadCharacterString($stringType)
                $attribute.ThrowIfNotEmpty()
                if ([string]::Equals($value, $ExpectedValue, [StringComparison]::Ordinal)) { return $true }
            }
        }
    }
    return $false
}

function Read-StagingSecretInput {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)
    if (-not $IsWindows) { throw 'This local DPAPI adapter requires Windows and the account that exported the store.' }
    $repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $certificates = $null
    $pfx = $null
    $store = $null
    $validationStage = 'profile file path or permissions'
    try {
        $profilePath = Resolve-StgPrivateInputFile $Path $repo
        $validationStage = 'profile JSON or configuration'
        $profile = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json -AsHashtable -ErrorAction Stop
        foreach ($key in $profile.Keys) {
            if ($key -notin @('Environment','PassCertificatePath','SecretStorePath','WwdrCertificatePath','Apple','Apns','GoogleWallet')) { throw 'Unknown STG profile field.' }
        }
        if ($profile.Environment -cne 'Staging') { throw 'Profile Environment must be Staging.' }
        if ($profile.Apple -isnot [Collections.IDictionary] -or $profile.Apns -isnot [Collections.IDictionary] -or
            $profile.GoogleWallet -isnot [Collections.IDictionary]) { throw 'Apple, Apns and GoogleWallet sections are required.' }
        foreach ($key in $profile.Apple.Keys) {
            if ($key -notin @('PassTypeIdentifier','TeamIdentifier','OrganizationName','WebServiceURL','ApnHost')) { throw 'Unknown Apple option.' }
        }
        foreach ($key in $profile.GoogleWallet.Keys) {
            if ($key -notin @('Enabled','IssuerId','ClassSuffix','ObjectIdPrefix','ProgramName','IssuerName','LogoUri','Origins')) { throw 'Unknown Google Wallet option.' }
        }
        foreach ($key in $profile.Apns.Keys) { if ($key -notin @('KeyId','TeamId')) { throw 'Unknown APNs metadata field.' } }
        $passId = Get-StgRequiredText $profile.Apple 'PassTypeIdentifier'
        if ((Get-StgRequiredText $profile.Apple 'WebServiceURL').TrimEnd('/') -cne 'https://loyaltycloud-api-stg-01.azurewebsites.net') {
            throw 'Apple callback must point to the approved STG API.'
        }
        $team = Get-StgRequiredText $profile.Apple 'TeamIdentifier'
        $organization = Get-StgRequiredText $profile.Apple 'OrganizationName'
        $kid = Get-StgRequiredText $profile.Apns 'KeyId'
        if ($passId -notmatch '^pass\.[A-Za-z0-9.-]+$' -or $team -cnotmatch '^[A-Z0-9]{10}$' -or $kid -cnotmatch '^[A-Z0-9]{10}$') {
            throw 'Invalid Apple Pass Type ID, Team ID or APNs Key ID format.'
        }
        if ((Get-StgRequiredText $profile.Apns 'TeamId') -cne $team) { throw 'APNs and pass signing must use the configured Apple team.' }
        if ((Get-StgRequiredText $profile.Apple 'ApnHost') -cne 'https://api.push.apple.com') { throw 'Wallet passes require the production APNs endpoint, even in STG.' }
        $google = $profile.GoogleWallet
        if ($google.Enabled -isnot [bool] -or -not $google.Enabled -or
            (Get-StgRequiredText $google 'IssuerId') -notmatch '^\d+$') { throw 'Real Google Wallet and its issuer are required.' }
        foreach ($key in @('ClassSuffix', 'ObjectIdPrefix', 'ProgramName', 'IssuerName')) { $null = Get-StgRequiredText $google $key }
        $validationStage = 'Google Wallet public HTTPS logo URL'
        $logoUri = $null
        if (-not [uri]::TryCreate((Get-StgRequiredText $google 'LogoUri'), [UriKind]::Absolute, [ref]$logoUri) -or
            $logoUri.Scheme -ne 'https' -or $logoUri.IsLoopback) {
            throw 'Google Wallet requires a public HTTPS logo URL.'
        }
        $validationStage = 'profile JSON or configuration'
        foreach ($key in @('ClassSuffix', 'ObjectIdPrefix')) {
            if ($google[$key] -notmatch '^[A-Za-z0-9._-]+$' -or $google[$key] -notmatch '(?i)stg') { throw 'Google identifier prefixes must be valid and explicitly STG-specific.' }
        }
        if (@($google.Origins).Count -eq 0) { throw 'GoogleWallet Origins are required.' }
        foreach ($origin in $google.Origins) {
            $uri = [uri]$origin
            if (-not $uri.IsAbsoluteUri -or $uri.Scheme -ne 'https' -or $uri.Host -notmatch '^loyaltycloud-admin(?:-linux)?-stg-01\.azurewebsites\.net$' -or
                $uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment -or $uri.UserInfo -or -not $uri.IsDefaultPort) {
                throw 'Google origins must be an approved default STG Admin HTTPS origin.'
            }
        }
        $validationStage = 'protected store path or permissions'
        $storePath = Resolve-StgPrivateInputFile (Get-StgRequiredText $profile 'SecretStorePath') $repo
        $validationStage = 'protected store import or DPAPI'
        $store = Import-Clixml -LiteralPath $storePath -ErrorAction Stop
        $validationStage = 'protected store field format'
        $password = ConvertFrom-StgProtectedValue $store 'PassCertificatePassword'
        $apnPem = ConvertFrom-StgProtectedValue $store 'ApnPrivateKeyPem'
        $googleJson = ConvertFrom-StgProtectedValue $store 'GoogleWalletServiceAccountJson'
        $validationStage = 'APNs private key format'
        Test-StgPrivateKeyPem $apnPem 'EC'
        $validationStage = 'Google Wallet service account format'
        $account = $googleJson | ConvertFrom-Json -AsHashtable -ErrorAction Stop
        if ($account.type -ne 'service_account' -or
            (Get-StgRequiredText $account 'client_email') -notmatch '^[^\s@]+@[^\s@]+\.iam\.gserviceaccount\.com$' -or
            (Get-StgRequiredText $account 'token_uri') -cne 'https://oauth2.googleapis.com/token') { throw 'Invalid Google service account format or token endpoint.' }
        $validationStage = 'Google Wallet private key format'
        Test-StgPrivateKeyPem (Get-StgRequiredText $account 'private_key') 'RSA'
        $validationStage = 'pass certificate path or permissions'
        $certificatePath = Resolve-StgPrivateInputFile (Get-StgRequiredText $profile 'PassCertificatePath') $repo
        $validationStage = 'pass certificate file read'
        $pfx = [IO.File]::ReadAllBytes($certificatePath)
        $certificates = [Security.Cryptography.X509Certificates.X509Certificate2Collection]::new()
        $validationStage = 'P12 import or password'
        $certificates.Import($pfx, $password, [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        $validationStage = 'pass certificate private key count'
        $leaf = @($certificates | Where-Object HasPrivateKey)
        if ($leaf.Count -ne 1) { throw 'Expected one pass certificate with a private key.' }
        $validationStage = 'pass certificate expired'
        if ($leaf[0].NotAfter.ToUniversalTime() -le [DateTime]::UtcNow) { throw 'Pass certificate expired.' }
        $validationStage = 'pass certificate not yet valid'
        if ($leaf[0].NotBefore.ToUniversalTime() -gt [DateTime]::UtcNow) { throw 'Pass certificate is not yet valid.' }
        $validationStage = 'pass certificate subject UID / Pass Type ID mismatch'
        $subjectDer = $leaf[0].SubjectName.RawData
        # X.500 subject attribute OIDs for userId (UID) and organizationalUnitName (OU).
        if (-not (Test-StgCertificateSubjectAttribute $subjectDer '0.9.2342.19200300.100.1.1' $passId)) {
            throw 'Pass certificate subject UID must match Pass Type ID.'
        }
        $validationStage = 'pass certificate subject OU / Team ID mismatch'
        if (-not (Test-StgCertificateSubjectAttribute $subjectDer '2.5.4.11' $team)) {
            throw 'Pass certificate subject OU must match Team ID.'
        }
        $validationStage = 'validated input preparation'
        $secrets = [ordered]@{
            'kbeauty-pass-certificate' = [Convert]::ToBase64String($pfx)
            'kbeauty-pass-certificate-password' = $password
            'kbeauty-apn-private-key' = $apnPem
            'kbeauty-apn-key-id' = $kid
            'kbeauty-apn-team-id' = $team
            'loyaltycloud-google-wallet-service-account-json' = $googleJson
        }
        if (-not [string]::IsNullOrWhiteSpace($profile.WwdrCertificatePath)) {
            $validationStage = 'WWDR certificate path or permissions'
            $wwdr = Resolve-StgPrivateInputFile $profile.WwdrCertificatePath $repo
            $validationStage = 'WWDR certificate read or format'
            $wwdrBytes = [IO.File]::ReadAllBytes($wwdr)
            $chainCert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($wwdrBytes)
            try {
                $validationStage = 'WWDR certificate validity or issuer match'
                if ($chainCert.NotAfter.ToUniversalTime() -le [DateTime]::UtcNow -or
                    $chainCert.Subject -notmatch 'Worldwide Developer Relations' -or
                    $leaf[0].Issuer -cne $chainCert.Subject) { throw 'WWDR must be current and match the pass certificate issuer.' }
                $secrets['kbeauty-wwdr-certificate'] = [Convert]::ToBase64String($wwdrBytes)
            } finally { $chainCert.Dispose() }
        }
        return [pscustomobject]@{ Secrets = $secrets; Apple = $profile.Apple; GoogleWallet = $google }
    } catch {
        # Never surface parser/crypto exception text, input lines, key material or passwords.
        throw "STG external input validation failed ($validationStage). No Azure operation was performed."
    } finally {
        if ($null -ne $pfx) { [Array]::Clear($pfx, 0, $pfx.Length) }
        if ($null -ne $certificates) { foreach ($cert in $certificates) { $cert.Dispose() } }
        if ($null -ne $store) { foreach ($value in $store.Values) { if ($value -is [IDisposable]) { $value.Dispose() } } }
        $password = $apnPem = $googleJson = $account = $store = $null
    }
}

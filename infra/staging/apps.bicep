param location string
param tags object
param apiName string
param adminName string
param vaultUri string
param passContainerName string
param apple object
param googleWallet object

var apiUrl = 'https://${apiName}.azurewebsites.net'
var adminUrl = 'https://${adminName}.azurewebsites.net'

func secretRef(vaultUri string, secretName string) string => '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/${secretName})'

var sharedSettings = {
  ASPNETCORE_ENVIRONMENT: 'Staging'
  DOTNET_ENVIRONMENT: 'Staging'
  ConnectionStrings__DefaultConnection: secretRef(vaultUri, 'loyaltycloud-sql-connection-string')
  Azure__KeyVaultUri: vaultUri
  Azure__BlobStorage__ConnectionString: secretRef(vaultUri, 'loyaltycloud-storage-connection-string')
  Azure__BlobStorage__PassContainer: passContainerName
  Azure__BlobStorage__SasExpirationMinutes: '15'
  AdminApi__SharedSecret: secretRef(vaultUri, 'loyaltycloud-admin-api-shared-secret')
  Apple__WebServiceURL: apiUrl
  Apple__PassTypeIdentifier: apple.passTypeIdentifier
  Apple__TeamIdentifier: apple.teamIdentifier
  Apple__OrganizationName: apple.organizationName
  Apple__ApnHost: 'https://api.push.apple.com'
  Wallet__UseRealPassSigning: 'true'
  Wallet__UseRealApns: 'true'
  GoogleWallet__Enabled: 'true'
  GoogleWallet__IssuerId: googleWallet.issuerId
  GoogleWallet__ClassSuffix: googleWallet.classSuffix
  GoogleWallet__ObjectIdPrefix: googleWallet.objectIdPrefix
  GoogleWallet__ProgramName: googleWallet.programName
  GoogleWallet__IssuerName: googleWallet.issuerName
  GoogleWallet__LogoUri: googleWallet.logoUri
  GoogleWallet__Origins__0: adminUrl
  GoogleWallet__ServiceAccountJson: secretRef(vaultUri, 'loyaltycloud-google-wallet-service-account-json')
  Stripe__Enabled: 'false'
  Email__SmtpHost: ''
  Email__Username: ''
  Email__Password: ''
}

var apps = [
  {
    name: apiName
    webSockets: false
    affinity: false
    settings: union(sharedSettings, {
      Cors__AllowedOrigins: adminUrl
      CashierAuth__SigningKey: secretRef(vaultUri, 'loyaltycloud-cashier-auth-signing-key')
      LoyaltyMaintenance__RunOnStartup: 'false'
      LoyaltyNotifications__RunOnStartup: 'false'
      TargetedNotifications__AllowUnconsentedRecipientsInStaging: 'true'
    })
  }
  {
    name: adminName
    webSockets: true
    affinity: true
    settings: union(sharedSettings, {
      Admin__ApiBaseUrl: apiUrl
      Admin__PublicBaseUrl: adminUrl
      SuperAdmin__Username: secretRef(vaultUri, 'loyaltycloud-superadmin-username')
      SuperAdmin__PasswordHash: secretRef(vaultUri, 'loyaltycloud-superadmin-password-hash')
    })
  }
]

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'asp-loyaltycloud-stg-01'
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: 'B1'
    tier: 'Basic'
    capacity: 1
  }
  properties: {
    reserved: true
  }
}

resource sites 'Microsoft.Web/sites@2023-12-01' = [for app in apps: {
  name: app.name
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: app.affinity
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      webSocketsEnabled: app.webSockets
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      http20Enabled: true
      appSettings: [for setting in items(app.settings): {
        name: setting.key
        value: setting.value
      }]
    }
  }
}]

output apiPrincipalId string = sites[0].identity.principalId
output adminPrincipalId string = sites[1].identity.principalId
output apiOutboundIps array = split(sites[0].properties.outboundIpAddresses ?? '', ',')
output adminOutboundIps array = split(sites[1].properties.outboundIpAddresses ?? '', ',')

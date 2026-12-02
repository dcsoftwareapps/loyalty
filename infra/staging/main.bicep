targetScope = 'subscription'

@minLength(1)
param sqlAdministratorLogin string

@secure()
@minLength(8)
param sqlAdministratorPassword string

@description('Apple metadata from the validated STG profile.')
param apple {
  passTypeIdentifier: string
  teamIdentifier: string
  organizationName: string
}

@description('Google Wallet metadata from the validated STG profile. Both identifiers must be STG-specific.')
param googleWallet {
  issuerId: string
  classSuffix: string
  objectIdPrefix: string
  programName: string
  issuerName: string
  logoUri: string
}

var location = 'westus3'
var apiName = 'loyaltycloud-api-stg-01'
var adminName = 'loyaltycloud-admin-linux-stg-01'
var vaultName = 'kv-loyaltycloud-stg-01'
var sqlServerName = 'sql-loyaltycloud-stg-01'
var passContainerName = 'passes'
var tags = {
  application: 'LoyaltyCloud'
  environment: 'stg'
  lifecycle: 'disposable'
  managedBy: 'bicep-stg'
}

resource staging 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-loyaltycloud-stg'
  location: location
  tags: tags
}

module data './data.bicep' = {
  scope: staging
  name: 'stg-data'
  params: {
    location: location
    tags: tags
    sqlServerName: sqlServerName
    databaseName: 'LoyaltyCloudStg'
    sqlAdministratorLogin: sqlAdministratorLogin
    sqlAdministratorPassword: sqlAdministratorPassword
    storageName: 'stloyaltycloudstg01'
    passContainerName: passContainerName
    vaultName: vaultName
  }
}

module apps './apps.bicep' = {
  scope: staging
  name: 'stg-apps'
  params: {
    location: location
    tags: tags
    apiName: apiName
    adminName: adminName
    vaultUri: data.outputs.vaultUri
    passContainerName: passContainerName
    apple: apple
    googleWallet: googleWallet
  }
}

module apiVaultAccess '../modules/keyvault-access.bicep' = {
  scope: staging
  name: 'stg-api-vault-access'
  params: {
    keyVaultName: vaultName
    principalId: apps.outputs.apiPrincipalId
  }
}

module adminVaultAccess '../modules/keyvault-access.bicep' = {
  scope: staging
  name: 'stg-admin-vault-access'
  params: {
    keyVaultName: vaultName
    principalId: apps.outputs.adminPrincipalId
  }
}

module sqlFirewall './sql-firewall.bicep' = {
  scope: staging
  name: 'stg-sql-firewall'
  params: {
    sqlServerName: data.outputs.sqlServerName
    appOutboundIps: union(apps.outputs.apiOutboundIps, apps.outputs.adminOutboundIps)
  }
}

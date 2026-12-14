param sqlServerName string
param appOutboundIps array

resource sqlServer 'Microsoft.Sql/servers@2023-08-01' existing = {
  name: sqlServerName
}

var allowedIps = filter(map(appOutboundIps, ip => trim(ip)), ip => !empty(ip) && ip != '0.0.0.0')

resource appRules 'Microsoft.Sql/servers/firewallRules@2023-08-01' = [for ip in allowedIps: {
  parent: sqlServer
  name: 'stg-app-${replace(ip, '.', '-')}'
  properties: {
    startIpAddress: ip
    endIpAddress: ip
  }
}]

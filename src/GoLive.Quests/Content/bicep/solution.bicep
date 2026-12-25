@description('Azure region for every resource.')
param location string = resourceGroup().location

@description('Object id of the Entra group that administers the database.')
param sqlAdminGroupId string

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'kestrel-plan'
  location: location
  sku: {
    name: 'P1v3'
    capacity: 2
  }
  kind: 'linux'
  properties: {
    reserved: true
  }
}

resource api 'Microsoft.Web/sites@2023-12-01' = {
  name: 'kestrel-bank-api'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      healthCheckPath: '/health'
      alwaysOn: true
    }
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'kestrel-bank-sql'
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Disabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'Group'
      login: 'kestrel-dba'
      sid: sqlAdminGroupId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sql
  name: 'bank'
  location: location
  sku: {
    name: 'GP_S_Gen5_2'
    tier: 'GeneralPurpose'
  }
}

output apiIdentity string = api.identity.principalId

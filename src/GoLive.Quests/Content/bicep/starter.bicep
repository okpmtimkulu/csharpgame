resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'kestrel-plan'
  location: 'southafricanorth'
  sku: {
    name: 'P1v3'
    capacity: 1
  }
  kind: 'linux'
  properties: {
    reserved: true
  }
}

resource api 'Microsoft.Web/sites@2023-12-01' = {
  name: 'kestrel-bank-api'
  location: 'southafricanorth'
  properties: {
    serverFarmId: plan.id
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
    }
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'kestrel-bank-sql'
  location: 'southafricanorth'
  properties: {
    administratorLogin: 'sa_kestrel'
    administratorLoginPassword: 'Kestrel123!'
  }
}

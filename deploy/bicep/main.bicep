// A registry, a cluster that may pull from it, and a place for the logs.
// az deployment group create -g golive -f deploy/bicep/main.bicep -p clusterAdminGroupId=<Entra group>

@description('Azure region for every resource.')
param location string = resourceGroup().location

@description('Short name that the other names start with. Letters and digits.')
@minLength(3)
@maxLength(12)
param name string = 'golive'

@description('Object id of the Entra group that may administer the cluster.')
param clusterAdminGroupId string

@description('Size of the nodes. The studio needs 2 CPUs to compile at a pleasant speed.')
param nodeSize string = 'Standard_D2as_v5'

var suffix = uniqueString(resourceGroup().id)
var acrPull = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: '${name}${suffix}'
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource cluster 'Microsoft.ContainerService/managedClusters@2024-09-01' = {
  name: '${name}-aks'
  location: location
  sku: {
    name: 'Base'
    tier: 'Free'
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    dnsPrefix: name
    // Sign in with Entra ID. There is no shared admin certificate to lose.
    disableLocalAccounts: true
    aadProfile: {
      managed: true
      enableAzureRBAC: true
      adminGroupObjectIDs: [
        clusterAdminGroupId
      ]
    }
    agentPoolProfiles: [
      {
        name: 'system'
        mode: 'System'
        count: 1
        vmSize: nodeSize
        osSKU: 'AzureLinux'
      }
    ]
    // Cilium enforces deploy/k8s/network.yaml. Without a policy engine that file would do nothing.
    networkProfile: {
      networkPlugin: 'azure'
      networkPluginMode: 'overlay'
      networkPolicy: 'cilium'
      networkDataplane: 'cilium'
    }
    autoUpgradeProfile: {
      upgradeChannel: 'patch'
      nodeOSUpgradeChannel: 'NodeImage'
    }
    addonProfiles: {
      omsagent: {
        enabled: true
        config: {
          logAnalyticsWorkspaceResourceID: logs.id
          useAADAuth: 'true'
        }
      }
    }
  }
}

resource pull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, cluster.id, acrPull)
  scope: registry
  properties: {
    roleDefinitionId: acrPull
    principalId: cluster.properties.identityProfile.kubeletidentity.objectId
    principalType: 'ServicePrincipal'
  }
}

output registry string = registry.properties.loginServer
output cluster string = cluster.name

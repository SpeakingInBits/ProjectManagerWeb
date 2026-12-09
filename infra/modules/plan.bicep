// A Linux App Service plan that several web apps can share.
param location string
param planName string
param sku string

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: planName
  location: location
  kind: 'linux'
  sku: {
    name: sku
  }
  properties: {
    reserved: true // Linux
  }
}

output id string = plan.id

provider "azurerm" {
  features {}
}

resource "azurerm_servicebus_namespace" "bank" {
  name                = "kestrel-bank-bus"
  location            = "southafricanorth"
  resource_group_name = "kestrel-bank"
  sku                 = "Basic"
}

data "azurerm_client_config" "current" {}

resource "azurerm_key_vault" "bank" {
  name                = "kestrel-bank-kv"
  location            = "southafricanorth"
  resource_group_name = "kestrel-bank"
  tenant_id           = data.azurerm_client_config.current.tenant_id
  sku_name            = "standard"
}

terraform {
  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }

  backend "azurerm" {
    resource_group_name  = "kestrel-state"
    storage_account_name = "kestreltfstate"
    container_name       = "state"
    key                  = "messaging.tfstate"
    use_azuread_auth     = true
  }
}

provider "azurerm" {
  features {}
}

variable "location" {
  type        = string
  description = "Azure region for every resource."
  default     = "southafricanorth"
}

data "azurerm_client_config" "current" {}

resource "azurerm_servicebus_namespace" "bank" {
  name                = "kestrel-bank-bus"
  location            = var.location
  resource_group_name = "kestrel-bank"
  sku                 = "Standard"
  minimum_tls_version = "1.2"
  local_auth_enabled  = false
}

resource "azurerm_servicebus_topic" "card_transactions" {
  name         = "card-transactions"
  namespace_id = azurerm_servicebus_namespace.bank.id
}

resource "azurerm_servicebus_subscription" "rewards" {
  name                                 = "rewards"
  topic_id                             = azurerm_servicebus_topic.card_transactions.id
  max_delivery_count                   = 5
  dead_lettering_on_message_expiration = true
}

resource "azurerm_key_vault" "bank" {
  name                       = "kestrel-bank-kv"
  location                   = var.location
  resource_group_name        = "kestrel-bank"
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  purge_protection_enabled   = true
  rbac_authorization_enabled = true
}

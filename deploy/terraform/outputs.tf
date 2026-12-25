output "registry" {
  value = azurerm_container_registry.main.login_server
}

output "cluster" {
  value = azurerm_kubernetes_cluster.main.name
}

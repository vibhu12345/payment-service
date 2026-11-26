output "api_url" {
  value = "https://${azurerm_container_app.api.ingress[0].fqdn}"
}

output "resource_group_name" {
  value = azurerm_resource_group.main.name
}

output "container_app_name" {
  value = azurerm_container_app.api.name
}

output "acr_name" {
  value = azurerm_container_registry.main.name
}

output "acr_login_server" {
  value = azurerm_container_registry.main.login_server
}

output "sql_server_fqdn" {
  value = azurerm_mssql_server.main.fully_qualified_domain_name
}

output "api_identity_name" {
  description = "Use this name in the one-time CREATE USER step on the database"
  value       = azurerm_user_assigned_identity.api.name
}

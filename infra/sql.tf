resource "azurerm_mssql_server" "main" {
  name                = "sql-${local.name}-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  version             = "12.0"
  minimum_tls_version = "1.2"

  # Entra ID only: no SQL logins or passwords exist on this server
  azuread_administrator {
    login_username              = var.sql_admin_group_name
    object_id                   = var.sql_admin_group_object_id
    azuread_authentication_only = true
  }

  tags = local.tags
}

# Lets Azure services, such as Container Apps, reach the server.
# For production, prefer a private endpoint and turn public access off.
resource "azurerm_mssql_firewall_rule" "azure_services" {
  name             = "AllowAzureServices"
  server_id        = azurerm_mssql_server.main.id
  start_ip_address = "0.0.0.0"
  end_ip_address   = "0.0.0.0"
}

resource "azurerm_mssql_database" "payments" {
  name      = "Payments"
  server_id = azurerm_mssql_server.main.id
  sku_name  = var.sql_sku
  tags      = local.tags

  lifecycle {
    prevent_destroy = true   # the payments data must never be deleted by a plan
  }
}

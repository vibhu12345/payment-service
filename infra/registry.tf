resource "azurerm_container_registry" "main" {
  name                = "crpayments${var.env}${random_string.suffix.result}"   # letters and digits only
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "Basic"
  admin_enabled       = false   # pull with the managed identity, not an admin password
  tags                = local.tags
}

resource "azurerm_role_assignment" "api_pulls_images" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_user_assigned_identity.api.principal_id
}

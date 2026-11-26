resource "azurerm_servicebus_namespace" "main" {
  name                = "sb-${local.name}-${random_string.suffix.result}"
  resource_group_name = azurerm_resource_group.main.name
  location            = azurerm_resource_group.main.location
  sku                 = "Standard"   # topics need Standard or Premium
  local_auth_enabled  = false        # no shared access keys: Entra ID only
  tags                = local.tags
}

resource "azurerm_servicebus_topic" "payments" {
  name         = "payments"
  namespace_id = azurerm_servicebus_namespace.main.id

  # The outbox may send a message twice. Service Bus drops a repeat with the same MessageId
  # within this window.
  requires_duplicate_detection            = true
  duplicate_detection_history_time_window = "PT10M"
}

# The API may only send to this one topic
resource "azurerm_role_assignment" "api_sends_events" {
  scope                = azurerm_servicebus_topic.payments.id
  role_definition_name = "Azure Service Bus Data Sender"
  principal_id         = azurerm_user_assigned_identity.api.principal_id
}

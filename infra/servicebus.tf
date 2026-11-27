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

# The second entry point: payment commands from callers that do not wait for an answer
# (batch jobs, saga orchestrators). Commands go to a queue: exactly one consumer handles each one.
resource "azurerm_servicebus_queue" "payment_commands" {
  name         = "payment-commands"
  namespace_id = azurerm_servicebus_namespace.main.id

  requires_duplicate_detection            = true      # a sender's retry with the same MessageId is dropped
  duplicate_detection_history_time_window = "PT10M"
  max_delivery_count                      = 10        # then the message moves to the dead-letter queue
  lock_duration                           = "PT1M"
  dead_lettering_on_message_expiration    = true
}

# The API may only receive from this one queue
resource "azurerm_role_assignment" "api_receives_commands" {
  scope                = azurerm_servicebus_queue.payment_commands.id
  role_definition_name = "Azure Service Bus Data Receiver"
  principal_id         = azurerm_user_assigned_identity.api.principal_id
}

# Webhooks read the same events as every other consumer, from their own subscription on the topic
resource "azurerm_servicebus_subscription" "webhooks" {
  name               = "webhooks"
  topic_id           = azurerm_servicebus_topic.payments.id
  max_delivery_count = 10
}

resource "azurerm_role_assignment" "api_receives_webhook_events" {
  scope                = azurerm_servicebus_subscription.webhooks.id
  role_definition_name = "Azure Service Bus Data Receiver"
  principal_id         = azurerm_user_assigned_identity.api.principal_id
}

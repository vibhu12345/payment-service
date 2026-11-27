resource "azurerm_container_app_environment" "main" {
  name                       = "cae-${local.name}"
  resource_group_name        = azurerm_resource_group.main.name
  location                   = azurerm_resource_group.main.location
  log_analytics_workspace_id = azurerm_log_analytics_workspace.main.id
  tags                       = local.tags
}

locals {
  # Settings the API reads. "__" becomes ":" in .NET configuration.
  api_settings = {
    ASPNETCORE_ENVIRONMENT              = var.env == "prod" ? "Production" : "Staging"
    ConnectionStrings__Payments         = "Server=tcp:${azurerm_mssql_server.main.fully_qualified_domain_name},1433;Database=${azurerm_mssql_database.payments.name};Authentication=Active Directory Managed Identity;User Id=${azurerm_user_assigned_identity.api.client_id};Encrypt=True"
    ServiceBus__FullyQualifiedNamespace = "${azurerm_servicebus_namespace.main.name}.servicebus.windows.net"
    ServiceBus__TopicName               = azurerm_servicebus_topic.payments.name
    PaymentCommands__Enabled            = "true"
    PaymentCommands__QueueName          = azurerm_servicebus_queue.payment_commands.name
    Webhooks__Enabled                   = "true"
    Webhooks__TopicSubscription         = azurerm_servicebus_subscription.webhooks.name
    AZURE_CLIENT_ID                     = azurerm_user_assigned_identity.api.client_id   # tells DefaultAzureCredential which identity to use
    Auth__Authority                     = var.auth_authority
    Auth__Audience                      = var.auth_audience
    CustomerService__BaseUrl            = var.customer_service_url
    Database__EnsureCreated             = tostring(var.ensure_database_created)
  }

  # Demo customers as configuration keys, e.g. LocalCustomers__Customers__C-1001__AccountType
  demo_customer_settings = merge({}, [
    for id, c in var.demo_customers : {
      "LocalCustomers__Customers__${id}__AccountType"         = c.account_type
      "LocalCustomers__Customers__${id}__PerTransactionLimit" = tostring(c.per_transaction_limit)
    }
  ]...)
}

resource "azurerm_container_app" "api" {
  name                         = "ca-${local.name}-api"
  resource_group_name          = azurerm_resource_group.main.name
  container_app_environment_id = azurerm_container_app_environment.main.id
  revision_mode                = "Single"
  tags                         = local.tags

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.api.id]
  }

  registry {
    server   = azurerm_container_registry.main.login_server
    identity = azurerm_user_assigned_identity.api.id
  }

  ingress {
    external_enabled = true
    target_port      = 8080

    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = var.min_replicas
    max_replicas = var.max_replicas

    container {
      name   = "payments-api"
      image  = var.container_image
      cpu    = var.cpu
      memory = var.memory

      dynamic "env" {
        for_each = merge(local.api_settings, local.demo_customer_settings)
        content {
          name  = env.key
          value = env.value
        }
      }

      liveness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/health/live"
      }

      readiness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/health/ready"
      }
    }

    http_scale_rule {
      name                = "http"
      concurrent_requests = "50"
    }
  }

  lifecycle {
    # The deploy pipeline sets the image on every release. Terraform must not reset it.
    ignore_changes = [template[0].container[0].image]
  }

  # The identity must be able to pull images before the first revision starts
  depends_on = [azurerm_role_assignment.api_pulls_images]
}

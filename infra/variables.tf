variable "subscription_id" {
  type        = string
  description = "Azure subscription to deploy into"
}

variable "env" {
  type        = string
  description = "Environment name, used in resource names and tags"

  validation {
    condition     = contains(["dev", "test", "prod"], var.env)
    error_message = "env must be dev, test or prod."
  }
}

variable "location" {
  type    = string
  default = "centralindia"
}

# ---------- Azure SQL ----------
variable "sql_admin_group_name" {
  type        = string
  description = "Display name of the Entra ID group that administers the SQL server"
}

variable "sql_admin_group_object_id" {
  type        = string
  description = "Object ID of that Entra ID group"
}

variable "sql_sku" {
  type        = string
  default     = "Basic"
  description = "Database SKU, for example Basic, S0 or GP_S_Gen5_1 (serverless)"
}

variable "ensure_database_created" {
  type        = bool
  default     = false
  description = "Let the app create its tables at startup. Only for dev; use EF Core migrations elsewhere"
}

# ---------- API ----------
variable "auth_authority" {
  type        = string
  description = "Token issuer, for example https://login.microsoftonline.com/<tenant-id>/v2.0"
}

variable "auth_audience" {
  type        = string
  description = "The API's client ID (a GUID). Entra v2.0 tokens carry it in the aud claim"
}

variable "customer_service_url" {
  type        = string
  default     = ""
  description = "Base URL of the Customer service. When empty, demo_customers is used"
}

variable "demo_customers" {
  type = map(object({
    account_type           = string
    per_transaction_limit  = number
  }))
  default     = {}
  description = "Customers served from configuration when there is no Customer service (dev only)"
}

variable "container_image" {
  type        = string
  default     = "mcr.microsoft.com/k8se/quickstart:latest"
  description = "Image used on first creation only; the deploy pipeline sets the real image afterwards"
}

variable "cpu" {
  type    = number
  default = 0.5
}

variable "memory" {
  type    = string
  default = "1Gi"
}

variable "min_replicas" {
  type    = number
  default = 1
}

variable "max_replicas" {
  type    = number
  default = 3
}

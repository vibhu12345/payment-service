subscription_id           = "00000000-0000-0000-0000-000000000000"
env                       = "dev"
sql_admin_group_name      = "sg-payments-sql-admins"
sql_admin_group_object_id = "00000000-0000-0000-0000-000000000000"
sql_sku                   = "Basic"
ensure_database_created   = true

auth_authority = "https://login.microsoftonline.com/<tenant-id>/v2.0"
auth_audience  = "api://payments-api"

demo_customers = {
  "C-1001" = { account_type = "Premium", per_transaction_limit = 100000 }
  "C-2001" = { account_type = "Standard", per_transaction_limit = 25000 }
}

min_replicas = 0   # scale to zero when idle, to save cost
max_replicas = 2

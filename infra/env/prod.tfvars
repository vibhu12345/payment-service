subscription_id           = "11111111-1111-1111-1111-111111111111"
env                       = "prod"
sql_admin_group_name      = "sg-payments-sql-admins"
sql_admin_group_object_id = "00000000-0000-0000-0000-000000000000"
sql_sku                   = "S1"

auth_authority       = "https://login.microsoftonline.com/<tenant-id>/v2.0"
auth_audience        = "api://payments-api"
customer_service_url = "https://customers.internal.example.com"

cpu          = 1
memory       = "2Gi"
min_replicas = 2   # always at least two, so one can fail without downtime
max_replicas = 10

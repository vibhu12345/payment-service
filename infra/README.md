# Infrastructure (Terraform)

This folder creates everything the Payment Service needs in Azure:

| Resource | Why |
|---|---|
| Resource group, Log Analytics workspace | A home for the service, and its container logs |
| User-assigned managed identity | The API's identity. It pulls images, uses the database and sends events, with no secrets |
| Container registry (ACR) | Stores the API's images. The identity has `AcrPull` |
| Azure SQL server and `Payments` database | Entra ID authentication only: no SQL passwords exist |
| Service Bus namespace and `payments` topic | Duplicate detection on, so a message the outbox sends twice is dropped. The identity can send to this topic, and it can receive only from the `payment-commands` queue and the `webhooks` subscription |
| `payment-commands` queue | The second entry point, for callers that don't wait. Duplicate detection on, 10 deliveries before dead-lettering. The identity can only receive from this queue |
| `webhooks` subscription on the topic | Feeds the webhook dispatcher the same events every other consumer gets. The identity can only receive from it |
| Container Apps environment and app | Runs the API with health probes and HTTP-based scaling |

## Where this Terraform belongs

This folder holds only what **this service owns**: its database, its topic, its container app. It lives next to the code, so a change that needs both (a new setting, a new queue) goes in one pull request and is reviewed together.

Shared resources (the network, a shared Container Apps environment, DNS, the Terraform state storage itself) belong in a separate platform repository, owned by the platform team. A service reads them with `data` sources instead of creating them. This sample is standalone, so it creates its own environment and registry.

## First-time setup

1. **Create the state storage** (once per organisation; usually done by the platform team):
   ```bash
   az group create -n rg-tfstate -l centralindia
   az storage account create -n sttfstatepayments -g rg-tfstate --sku Standard_LRS \
     --allow-blob-public-access false --min-tls-version TLS1_2
   az storage container create -n tfstate --account-name sttfstatepayments --auth-mode login
   ```
   Give yourself and the pipeline identity the **Storage Blob Data Contributor** role on this account.

2. **Fill in `env/dev.tfvars`**: subscription ID, the Entra ID group that administers SQL, and your tenant in `auth_authority`.

3. **Plan and apply**:
   ```bash
   cd infra
   terraform init -backend-config=env/dev.backend.hcl
   terraform plan -var-file=env/dev.tfvars -out=tfplan
   terraform apply tfplan
   ```

4. **Give the API's identity access to the database** (one time per environment). Terraform cannot create users inside a database. Connect to the database as a member of the SQL admin group (Azure Data Studio, SSMS or the portal's query editor) and run, using the `api_identity_name` output:
   ```sql
   CREATE USER [id-payments-dev-api] FROM EXTERNAL PROVIDER;
   ALTER ROLE db_datareader ADD MEMBER [id-payments-dev-api];
   ALTER ROLE db_datawriter ADD MEMBER [id-payments-dev-api];
   -- dev only, so the app can create its tables (ensure_database_created = true):
   ALTER ROLE db_ddladmin ADD MEMBER [id-payments-dev-api];
   ```

5. **Deploy the API image.** The first apply runs a placeholder image. The `deploy` workflow builds the real image, pushes it to the registry and updates the container app. Terraform ignores the image after that (`ignore_changes`), so the two never fight.

## Notes

- `prevent_destroy` protects the database. To delete a dev environment completely, remove that line first.
- In production, apply EF Core migrations from the pipeline instead of `ensure_database_created`, and use a private endpoint for SQL instead of the "allow Azure services" firewall rule.
- Redis is not created. The API works with the cache's in-memory level alone; add Azure Managed Redis when several replicas should share the cache. Redis also carries the FusionCache backplane, so a removed entry is dropped from every replica's memory.

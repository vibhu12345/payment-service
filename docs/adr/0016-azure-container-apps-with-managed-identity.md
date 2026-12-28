# ADR 0016: Azure Container Apps with managed identity

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 16](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-16-azure-container-apps-with-managed-identity)

## Context and decision

I run the service as a container on Azure Container Apps (a managed platform that runs containers and scales them on demand). A user-assigned managed identity (an identity Azure gives the app) lets it pull images, connect to SQL and send to Service Bus, with no passwords anywhere.

## Why

- Containers run the same locally (Docker Compose), in tests and in Azure.
- Container Apps gives scaling, revisions and health probes without running Kubernetes yourself.
- No secrets to store, rotate or leak: SQL accepts Entra ID logins only, and Service Bus has key-based access turned off.
- The identity gets only the permissions that it needs (least privilege). It can send to the `payments` topic, and it can receive only from the `payment-commands` queue and the `webhooks` subscription.

## Consequences

- Less control than AKS (Azure Kubernetes Service) for advanced networking or custom operators; more moving parts than App Service for a simple web app.
- Managed identity needs a one-time database step (`CREATE USER ... FROM EXTERNAL PROVIDER`) that Terraform cannot do.
- Local development uses a SQL login and a development sign-in handler, so local and cloud differ a little.

## Further reading

[Lesson 14: Azure Services for .NET](https://www.immortalbrains.com/fullstack-azure-services).

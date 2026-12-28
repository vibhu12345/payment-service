# ADR 0017: Terraform and pipelines for every change

- Status: Accepted
- Date: 2026-11-27
- Explained in: [Lesson 0, ADR 17](https://www.immortalbrains.com/fullstack-sample-payment-service#adr-17-terraform-and-pipelines-for-every-change)

## Context and decision

I describe every Azure resource in Terraform, in `infra/`, next to the code. GitHub Actions workflows build and test every pull request, plan and apply Terraform, and build one image per commit, deploy it and smoke-test `/health/ready`.

## Why

- I can rebuild every environment from code, and every change goes through a pull request.
- Resources only this service uses live in its own repository, so a change that needs code and infrastructure is one pull request. Shared foundations (networks, DNS, state storage) live in a platform repository.
- OIDC sign-in (a short-lived token instead of a stored secret) means no Azure credentials in GitHub.
- The pipeline builds one image per commit, tags it with the commit, and promotes that same image, so what ran in the tests is what runs in production.

## Consequences

- Terraform state needs safe storage and protection, because it holds secrets in plain text.
- Bicep is simpler for an Azure-only team and needs no state file; Terraform wins when the system spans several clouds or SaaS products.
- Pipelines are code too, and need the same care: approvals, concurrency limits and their own reviews.

## Details

The identity and its permissions, in Terraform:

- [`infra/main.tf`](../../infra/main.tf)

The app uses the identity with no secret in the code:

- [`src/Payments.Infrastructure/DependencyInjection.cs`](../../src/Payments.Infrastructure/DependencyInjection.cs)

The container app. Terraform hands the image over to the deploy pipeline:

- [`infra/containerapp.tf`](../../infra/containerapp.tf)

The deploy workflow builds one image per commit and rolls it out:

- [`.github/workflows/deploy.yml`](../../.github/workflows/deploy.yml)

The other two workflows build and test the code, and plan and apply Terraform. In this sample, `infra` and `deploy` run only by hand, because they need an Azure subscription:

- [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml)
- [`.github/workflows/infra.yml`](../../.github/workflows/infra.yml)

## Further reading

[Lesson 15: DevOps: Containers, Infrastructure as Code and CI/CD](https://www.immortalbrains.com/fullstack-devops).

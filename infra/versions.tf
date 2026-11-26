terraform {
  required_version = ">= 1.11"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }

  # Partial configuration: each environment passes its own settings at init, for example
  #   terraform init -backend-config=env/dev.backend.hcl
  backend "azurerm" {
    use_azuread_auth = true   # sign in with Entra ID, not a storage account key
  }
}

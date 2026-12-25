# The public-data platform's cloud side (docs/feature/system-overview.md#infrastructure-definitions). Definitions only:
# validated and planned against a mocked provider in CI, never applied by this repository. The files follow the layers of
# docs/plan/cloud-platform.md: collection, extraction and facts, bank-api, governance; under them foundation and identity.
terraform {
  required_version = ">= 1.9.0, < 2.0.0" # OpenTofu

  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 6.0"
    }
  }

  # The bucket is named at init (deploy.sh). Never a local file: the state holds the VPN's shared secrets.
  backend "gcs" {
    prefix = "aml-platform"
  }
}

provider "google" {
  project = var.project_id
  region  = local.region
}

locals {
  region = "asia-east1" # GCP Taiwan, decided with the split
}

# The public-data platform's cloud side (docs/feature/system-overview.md#infrastructure-definitions). Definitions only:
# validated for syntax in CI, never applied by this repository.
terraform {
  required_version = ">= 1.9.0, < 2.0.0" # OpenTofu

  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 6.0"
    }
  }

  # State stays local: whoever applies this chooses a remote backend (a Cloud Storage bucket with versioning) and adds it here.
}

provider "google" {
  project = var.project_id
  region  = local.region
}

locals {
  region = "asia-east1" # GCP Taiwan, decided with the split
}

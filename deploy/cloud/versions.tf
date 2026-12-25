terraform {
  required_version = ">= 1.9.0, < 2.0.0"

  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 6.0"
    }
  }

  backend "gcs" {
    prefix = "aml-platform"
  }
}

provider "google" {
  project = var.project_id
  region  = local.region
}

locals {
  region = "asia-east1"
}

output "platform_url" {
  description = "The bank host's Platform__Url and Platform__Audience."
  value       = local.platform_url
}

output "platform_address" {
  description = "The load balancer's address: what the bank's DNS answers for platform_host and the bank's network policy allows."
  value       = google_compute_address.platform.address
}

output "federation_audience" {
  description = "The bank host's GoogleCloud__Federation__Audience, and the audience of its projected token."
  value       = "//iam.googleapis.com/${google_iam_workload_identity_pool_provider.bank.name}"
}

output "federation_service_account" {
  description = "The bank host's GoogleCloud__Federation__ServiceAccount."
  value       = local.emails["bank-host"]
}

output "vpn_addresses" {
  description = "The platform's two VPN gateway addresses, for the bank's end."
  value       = google_compute_ha_vpn_gateway.bank.vpn_interfaces[*].ip_address
}

output "egress_address" {
  description = "The one address the platform's page fetches leave from."
  value       = google_compute_address.egress.address
}

output "models_bucket" {
  description = "Where the operator uploads the model files, a folder a version."
  value       = google_storage_bucket.models.url
}

output "repository_path" {
  description = "Where the platform and Ollama images are pushed."
  value       = "${local.region}-docker.pkg.dev/${var.project_id}/${google_artifact_registry_repository.aml.repository_id}"
}

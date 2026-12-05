output "platform_url" {
  description = "The platform's URL, the bank host's Platform__Url."
  value       = google_cloud_run_v2_service.platform.uri
}

output "egress_address" {
  description = "The one address the platform's page fetches leave from."
  value       = google_compute_address.egress.address
}

output "repository_path" {
  description = "Where the platform image is pushed."
  value       = "${local.region}-docker.pkg.dev/${var.project_id}/${google_artifact_registry_repository.aml.repository_id}"
}

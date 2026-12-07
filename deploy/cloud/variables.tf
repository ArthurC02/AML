variable "project_id" {
  description = "The GCP project the platform runs in."
  type        = string
}

variable "platform_image" {
  description = "The platform image (deploy/Dockerfile, target platform), pushed to the repository this creates, as <repository path>/platform:<tag> or by digest."
  type        = string
}

variable "bank_invoker" {
  description = "The bank side's identity, the only member allowed to invoke the platform, e.g. serviceAccount:<name>@<project>.iam.gserviceaccount.com."
  type        = string

  validation {
    condition     = !contains(["allUsers", "allAuthenticatedUsers"], var.bank_invoker)
    error_message = "bank_invoker must be one identity, never allUsers or allAuthenticatedUsers: the platform is not public."
  }
}

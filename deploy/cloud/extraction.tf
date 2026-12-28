locals {
  models_path = "/models"

  models_env = merge([for version in var.models_version[*] : {
    StageModels__ClassifierDirectory = "${local.models_path}/${version}/classifier"
    StageModels__EmbeddingDirectory  = "${local.models_path}/${version}/embedding"
    NewsModels__Directory            = "${local.models_path}/${version}/news"
  }]...)

  reader_limits = var.models_version == null ? { cpu = "1", memory = "1Gi" } : { cpu = "8", memory = "4Gi" }
}

resource "google_storage_bucket" "models" {
  name                        = "${var.project_id}-aml-models"
  location                    = upper(local.region)
  uniform_bucket_level_access = true
  public_access_prevention    = "enforced"

  encryption {
    default_kms_key_name = google_kms_crypto_key.keys["storage"].id
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

resource "google_storage_bucket_iam_member" "models" {
  for_each = toset(["evidence-api", "acquisition"])

  bucket = google_storage_bucket.models.name
  role   = "roles/storage.objectViewer"
  member = "serviceAccount:${local.emails[each.key]}"
}

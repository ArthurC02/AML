locals {
  gemma_port   = 11434
  gemma_client = "aml-gemma-client"
  gemma_server = "aml-gemma"
}

resource "google_compute_subnetwork" "gemma" {
  name                     = "aml-platform-gemma"
  region                   = local.region
  network                  = google_compute_network.platform.id
  ip_cidr_range            = cidrsubnet(var.network_range, 7, 32)
  private_ip_google_access = true
}

resource "google_compute_address" "gemma" {
  name         = "aml-gemma"
  region       = local.region
  address_type = "INTERNAL"
  subnetwork   = google_compute_subnetwork.gemma.id
}

resource "google_compute_firewall" "allow_gemma_ingress" {
  name          = "aml-platform-allow-gemma-ingress"
  network       = google_compute_network.platform.id
  direction     = "INGRESS"
  source_ranges = [google_compute_subnetwork.platform.ip_cidr_range]
  target_tags   = [local.gemma_server]

  allow {
    protocol = "tcp"
    ports    = [local.gemma_port]
  }
}

resource "google_compute_disk" "gemma_weights" {
  name     = "aml-gemma-weights"
  zone     = var.gemma_zone
  type     = "pd-balanced"
  snapshot = var.gemma_weights_snapshot

  disk_encryption_key {
    kms_key_self_link = google_kms_crypto_key.keys["disk"].id
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

resource "google_compute_instance" "gemma" {
  name         = "aml-gemma"
  zone         = var.gemma_zone
  machine_type = "g2-standard-8"
  tags         = [local.gemma_server]

  boot_disk {
    kms_key_self_link = google_kms_crypto_key.keys["disk"].id
    initialize_params {
      image = "projects/cos-cloud/global/images/family/cos-stable"
      size  = 50
      type  = "pd-balanced"
    }
  }

  attached_disk {
    source            = google_compute_disk.gemma_weights.self_link
    device_name       = "weights"
    mode              = "READ_ONLY"
    kms_key_self_link = google_kms_crypto_key.keys["disk"].id
  }

  network_interface {
    subnetwork = google_compute_subnetwork.gemma.id
    network_ip = google_compute_address.gemma.address
  }

  service_account {
    email  = local.emails["gemma"]
    scopes = ["cloud-platform"]
  }

  shielded_instance_config {
    enable_secure_boot          = true
    enable_vtpm                 = true
    enable_integrity_monitoring = true
  }

  scheduling {
    on_host_maintenance = "TERMINATE"
    automatic_restart   = true
  }

  metadata = {
    google-logging-enabled = "true"
    user-data = replace(templatefile("${path.module}/gemma.yaml.tftpl", {
      image    = var.gemma_image
      port     = local.gemma_port
      registry = "${local.region}-docker.pkg.dev"
    }), "\r", "")
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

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

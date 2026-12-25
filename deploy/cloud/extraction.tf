# Extraction and evidence, the model: Gemma on one GPU instance, answering Ollama's API to evidence-api and acquisition.
# The instance has no way to the internet: no external address, and its subnet is not in Cloud NAT. It takes its image from
# this project's repository and its GPU driver from Google, both through Private Google Access, and its weights from a disk.

locals {
  gemma_port   = 11434
  gemma_client = "aml-gemma-client" # on the services that call Gemma
  gemma_server = "aml-gemma"        # on the instance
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

# The network's implied rule denies every other ingress, SSH included. Cloud Run's tags cannot be matched as a source, so
# this names its subnet; that search does not call Gemma is held by the egress rules (foundation.tf).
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

# The weights, made from a snapshot the operator prepares (deploy/README.md): whatever Ollama's model directory holds, at the
# disk's root. Attached read-only, so the running server cannot change its model; another model is another snapshot.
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
  machine_type = "g2-standard-8" # one L4 (24 GB), attached by the machine type; to be measured with the model chosen
  tags         = [local.gemma_server]

  boot_disk {
    kms_key_self_link = google_kms_crypto_key.keys["disk"].id
    initialize_params {
      # Container-Optimized OS: its GPU drivers are signed for its own kernel, so Secure Boot stays on.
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

  # No access_config: no external address.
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

  # A GPU instance cannot be moved while it runs: host maintenance stops it, and it starts again.
  scheduling {
    on_host_maintenance = "TERMINATE"
    automatic_restart   = true
  }

  metadata = {
    google-logging-enabled = "true"
    # Line feeds only, whatever the checkout wrote: systemd reads a carriage return as part of the line.
    user-data = replace(templatefile("${path.module}/gemma.yaml.tftpl", {
      image    = var.gemma_image
      port     = local.gemma_port
      registry = "${local.region}-docker.pkg.dev"
    }), "\r", "")
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

# ---- The model files of the services that read text: the stage classifier, the second look's embedding, the news models ----
# A folder a version in a bucket of their own, mounted read-only. Not baked into an image: the one image stays free of model
# files and search would carry them too, a new model would be a new build, and either way the files are read in full at start.

locals {
  models_path = "/models"

  # Unset, none of it: the rules and Gemma alone read, as with no setting.
  models_env = merge([for version in var.models_version[*] : {
    StageModels__ClassifierDirectory = "${local.models_path}/${version}/classifier"
    StageModels__EmbeddingDirectory  = "${local.models_path}/${version}/embedding"
    NewsModels__Directory            = "${local.models_path}/${version}/news"
  }]...)

  # Placeholders, to be measured; the loaded models are held in memory.
  reader_limits = var.models_version == null ? { cpu = "1", memory = "1Gi" } : { cpu = "2", memory = "4Gi" }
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

# Reading only, for the two services that load them; the operator uploads (deploy/README.md).
resource "google_storage_bucket_iam_member" "models" {
  for_each = toset(["evidence-api", "acquisition"])

  bucket = google_storage_bucket.models.name
  role   = "roles/storage.objectViewer"
  member = "serviceAccount:${local.emails[each.key]}"
}

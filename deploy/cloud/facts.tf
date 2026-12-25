# Extraction and evidence, the stores: the page objects (Cloud Storage) and the facts of kept pages (BigQuery), as
# docs/plan/cloud-platform.md#state designs them. Who may do what to them is in identity.tf.

# No versioning and no soft delete: a withdrawn text (a takedown) must be gone when its object is deleted, not kept as a
# noncurrent version or for the service's default 7-day soft-delete window.
resource "google_storage_bucket" "documents" {
  name                        = "${var.project_id}-aml-documents"
  location                    = upper(local.region)
  uniform_bucket_level_access = true
  public_access_prevention    = "enforced"

  encryption {
    default_kms_key_name = google_kms_crypto_key.keys["storage"].id
  }

  versioning {
    enabled = false
  }

  soft_delete_policy {
    retention_duration_seconds = 0
  }

  # The backstop of a search's pages' bound, which the code keeps by the transient/ markers. Kept and transient
  # pages share the prefix pages/, so age alone would delete both: this rule matches only an object carrying a Custom-Time,
  # which a transient page has (its latest request) and a kept one has not. Two days, so that the code's bound comes first and
  # no page still waiting for its fetch is deleted. It is also the only cleanup of the sites' turns, whose Custom-Time is
  # the last turn's and which mean nothing once a site's delay (a minute at most) has passed.
  lifecycle_rule {
    condition {
      days_since_custom_time = 2
      matches_prefix         = ["pages/", "sites/"]
    }
    action {
      type = "Delete"
    }
  }

  # How long kept pages are held is the user's open decision (docs/plan/open-questions.md#external-sources). Unset, no rule.
  dynamic "lifecycle_rule" {
    for_each = var.kept_page_retention_days[*]
    content {
      condition {
        age            = lifecycle_rule.value
        matches_prefix = ["pages/"]
      }
      action {
        type = "Delete"
      }
    }
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

resource "google_bigquery_dataset" "facts" {
  dataset_id = "aml_public"
  location   = local.region

  default_encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

# The six tables of docs/feature/platform-contract.md#the-fact-store-bigquery: the same columns in the same order, with the
# types, modes, partitioning and clustering the contract states; what each column holds is said there, not here. No
# default value and no policy tag: whether the name and stated-value columns get one is open in the contract. Not yet
# columns, as the contract says: extraction.status and the status of person.stage_readers (no field holds them). A query of
# a partitioned table must name the days it reads (require_partition_filter), so none scans a whole table by accident. Each
# names the key itself: the provider reads a table with none beside an encrypted one as a difference that replaces it.

resource "google_bigquery_table" "document" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "document"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "fetched_at"
  }

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "kind", type = "STRING", mode = "NULLABLE" },
    { name = "url", type = "STRING", mode = "NULLABLE" },
    { name = "final_url", type = "STRING", mode = "NULLABLE" },
    { name = "publisher", type = "STRING", mode = "NULLABLE" },
    { name = "title", type = "STRING", mode = "NULLABLE" },
    { name = "fetched_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "content_hash", type = "STRING", mode = "NULLABLE" },
    { name = "text_uri", type = "STRING", mode = "NULLABLE" },
    { name = "published_on", type = "STRING", mode = "NULLABLE" },
    { name = "published_on_precision", type = "STRING", mode = "NULLABLE" },
    { name = "published_on_source", type = "STRING", mode = "NULLABLE" },
    { name = "status", type = "STRING", mode = "REQUIRED" },
    { name = "problem", type = "STRING", mode = "NULLABLE" },
  ])
}

resource "google_bigquery_table" "extraction" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "extraction"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "content_hash", type = "STRING", mode = "REQUIRED" },
    { name = "schema_version", type = "INTEGER", mode = "REQUIRED" },
    { name = "pipeline_version", type = "STRING", mode = "NULLABLE" },
    { name = "rules_version", type = "STRING", mode = "NULLABLE" },
    {
      name = "models"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "name", type = "STRING", mode = "NULLABLE" },
        { name = "version", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "prompt_hash", type = "STRING", mode = "NULLABLE" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "findings", type = "STRING", mode = "REPEATED" },
  ])
}

resource "google_bigquery_table" "person" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "person"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "person_n", type = "INTEGER", mode = "REQUIRED" },
    { name = "name", type = "STRING", mode = "REQUIRED" },
    { name = "forms", type = "STRING", mode = "REPEATED" },
    { name = "masked", type = "BOOLEAN", mode = "NULLABLE" },
    { name = "roles", type = "STRING", mode = "REPEATED" },
    { name = "party", type = "STRING", mode = "NULLABLE" },
    { name = "read_by", type = "STRING", mode = "REQUIRED" },
    { name = "stated_age", type = "INTEGER", mode = "NULLABLE" },
    {
      name = "stated_birth_dates"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "value", type = "STRING", mode = "REQUIRED" },
        { name = "precision", type = "STRING", mode = "REQUIRED" },
      ]
    },
    { name = "stated_gender", type = "STRING", mode = "NULLABLE" },
    {
      name = "identifiers"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "kind", type = "STRING", mode = "REQUIRED" },
        { name = "value", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "residence", type = "STRING", mode = "REPEATED" },
    { name = "occupation", type = "STRING", mode = "REPEATED" },
    { name = "stage", type = "STRING", mode = "REQUIRED" },
    { name = "stage_basis", type = "STRING", mode = "NULLABLE" },
    { name = "stage_reason_codes", type = "STRING", mode = "REPEATED" },
    {
      name = "stage_readers"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "reader", type = "STRING", mode = "REQUIRED" },
        { name = "stage", type = "STRING", mode = "NULLABLE" },
        { name = "quote", type = "STRING", mode = "NULLABLE" },
      ]
    },
    {
      name = "evidence"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "field", type = "STRING", mode = "NULLABLE" },
        { name = "quote", type = "STRING", mode = "NULLABLE" },
        { name = "offset", type = "INTEGER", mode = "NULLABLE" },
        { name = "length", type = "INTEGER", mode = "NULLABLE" },
      ]
    },
  ])
}

resource "google_bigquery_table" "event" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "event"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "event_n", type = "INTEGER", mode = "REQUIRED" },
    { name = "person_n", type = "INTEGER", mode = "NULLABLE" },
    { name = "step", type = "STRING", mode = "REQUIRED" },
    { name = "offence_category", type = "STRING", mode = "REPEATED" },
    { name = "court", type = "STRING", mode = "NULLABLE" },
    { name = "case_number", type = "STRING", mode = "NULLABLE" },
    {
      name = "dates"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "text", type = "STRING", mode = "NULLABLE" },
        { name = "value", type = "STRING", mode = "NULLABLE" },
        { name = "precision", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "certainty", type = "STRING", mode = "REQUIRED" },
    { name = "quote", type = "STRING", mode = "REQUIRED" },
    { name = "offset", type = "INTEGER", mode = "NULLABLE" },
    { name = "length", type = "INTEGER", mode = "NULLABLE" },
  ])
}

# No partition: the contract states none for name_key, which a lookup's index reads whole.
resource "google_bigquery_table" "name_key" {
  dataset_id          = google_bigquery_dataset.facts.dataset_id
  table_id            = "name_key"
  deletion_protection = true
  clustering          = ["name_key"]

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "name_key", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
  ])
}

# No partition and no clustering: the contract states none for tombstone.
resource "google_bigquery_table" "tombstone" {
  dataset_id          = google_bigquery_dataset.facts.dataset_id
  table_id            = "tombstone"
  deletion_protection = true

  encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  schema = jsonencode([
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "removed_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "reason", type = "STRING", mode = "NULLABLE" },
  ])
}

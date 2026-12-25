# Offline: the google provider is mocked, so no account is needed and nothing is created. It shows that the definitions
# resolve with example values and who may do what (tests/access.sh: that no other resource gives a right); it does not show that Google accepts them.
#   tofu -chdir=deploy/cloud init -backend=false && tofu -chdir=deploy/cloud test

mock_provider "google" {
  mock_data "google_project" {
    defaults = { number = "123456789012" }
  }
}

variables {
  project_id             = "example-project"
  platform_image         = "example/platform:test"
  vertex_model           = "example-model"
  vertex_location        = "example-location"
  search_allowed_hosts   = ["news.example"]
  gemma_zone             = "asia-east1-a"
  gemma_image            = "example/ollama:test"
  gemma_model            = "example-gemma"
  gemma_weights_snapshot = "example-snapshot"
  platform_host          = "platform.bank.example"
  platform_certificate   = "projects/example-project/locations/asia-east1/certificates/example"
  bank_cluster_issuer    = "https://cluster.bank.example"
  bank_vpn = {
    peer_addresses = ["192.0.2.10", "192.0.2.11"]
    peer_asn       = 64520
    platform_asn   = 64514
    tunnels = [
      { platform_range = "169.254.10.1/30", peer_address = "169.254.10.2" },
      { platform_range = "169.254.10.5/30", peer_address = "169.254.10.6" },
    ]
  }
  bank_vpn_shared_secrets = ["example-a", "example-b"]
  alert_channels          = ["projects/example-project/notificationChannels/1"]
}

run "platform" {
  command = plan # never apply: the mocked keys, which nothing may destroy, would be left in a state file

  assert {
    condition = {
      for s in [google_cloud_run_v2_service.evidence_api, google_cloud_run_v2_service.search, google_cloud_run_v2_service.acquisition] :
      s.name => [
        one([for e in s.template[0].containers[0].env : e.value if e.name == "Platform__Role"]), s.template[0].service_account, s.ingress
      ]
      } == {
      aml-evidence-api = ["evidence-api", "aml-evidence-api@example-project.iam.gserviceaccount.com", "INGRESS_TRAFFIC_INTERNAL_ONLY"]
      aml-search       = ["search", "aml-search@example-project.iam.gserviceaccount.com", "INGRESS_TRAFFIC_INTERNAL_ONLY"]
      aml-acquisition  = ["acquisition", "aml-acquisition@example-project.iam.gserviceaccount.com", "INGRESS_TRAFFIC_INTERNAL_ONLY"]
    }
    error_message = "Each service runs its own role as its own account, and none takes traffic from the internet."
  }

  assert {
    condition = { for k, m in google_cloud_run_v2_service_iam_member.invokers : k => [m.role, m.member, m.name] } == {
      bank-host    = ["roles/run.invoker", "serviceAccount:aml-bank-host@example-project.iam.gserviceaccount.com", "aml-evidence-api"]
      evidence-api = ["roles/run.invoker", "serviceAccount:aml-evidence-api@example-project.iam.gserviceaccount.com", "aml-search"]
      schedule     = ["roles/run.invoker", "serviceAccount:aml-schedule@example-project.iam.gserviceaccount.com", "aml-search"]
      task         = ["roles/run.invoker", "serviceAccount:aml-task@example-project.iam.gserviceaccount.com", "aml-acquisition"]
    }
    error_message = "The four invokers, and no other."
  }

  assert {
    condition = (
      google_cloud_run_v2_service.acquisition.template[0].scaling[0].max_instance_count == 3
      && google_cloud_run_v2_service.acquisition.template[0].max_instance_request_concurrency == 4
      && google_cloud_tasks_queue.pages.rate_limits[0].max_concurrent_dispatches == 8
      && google_cloud_tasks_queue.judgments.rate_limits[0].max_concurrent_dispatches == 4
      && google_cloud_tasks_queue.judgments.retry_config[0].max_attempts == 100
    )
    error_message = "acquisition scales out, the two queues send as many tasks at once as its instances take, and a judgment has the attempts the code counts."
  }

  assert {
    condition = (
      google_cloud_run_v2_service.search.template[0].vpc_access[0].network_interfaces[0].tags == null
      && toset(google_compute_firewall.allow_gemma_egress.target_tags) == toset(google_cloud_run_v2_service.evidence_api.template[0].vpc_access[0].network_interfaces[0].tags)
      && toset(google_compute_firewall.allow_gemma_egress.target_tags) == toset(google_cloud_run_v2_service.acquisition.template[0].vpc_access[0].network_interfaces[0].tags)
      && google_compute_firewall.allow_gemma_egress.priority < google_compute_firewall.deny_private_egress.priority
      && length(google_compute_instance.gemma.network_interface[0].access_config) == 0
    )
    error_message = "Gemma is reached by evidence-api and acquisition only and has no external address."
  }

  # ---- What each account may do ----

  assert {
    condition = { for k, m in google_storage_bucket_iam_member.objects : k => [m.role, m.member, m.condition[0].expression] } == {
      evidence-api = ["roles/storage.objectViewer", "serviceAccount:aml-evidence-api@example-project.iam.gserviceaccount.com",
      "resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/pages/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/judgments/\")"]
      search = ["roles/storage.objectUser", "serviceAccount:aml-search@example-project.iam.gserviceaccount.com",
      "resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/pages/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/pending/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/transient/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/judgments/\")"]
      acquisition = ["roles/storage.objectUser", "serviceAccount:aml-acquisition@example-project.iam.gserviceaccount.com",
      "resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/pages/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/pending/\") || resource.name.startsWith(\"projects/_/buckets/example-project-aml-documents/objects/sites/\")"]
    }
    error_message = "evidence-api only reads page objects and how far the collection has come; the two others write pages/ and pending/, search also transient/ and judgments/, acquisition sites/, and nothing else."
  }

  assert {
    condition = (
      toset(google_project_iam_custom_role.object_lister.permissions) == toset(["storage.objects.list"])
      && toset(google_project_iam_custom_role.fact_writer.permissions) == toset(["bigquery.tables.get", "bigquery.tables.getData", "bigquery.tables.updateData"])
      && { for k, m in google_storage_bucket_iam_member.list : k => [m.role, m.member] } == {
        for k in ["evidence-api", "search", "acquisition"] :
        k => ["projects/example-project/roles/amlObjectLister", "serviceAccount:aml-${k}@example-project.iam.gserviceaccount.com"]
      }
    )
    error_message = "The two custom roles hold these permissions, and the lister goes to the three services."
  }

  assert {
    condition = (
      { for k, m in google_bigquery_table_iam_member.write : k => [m.table_id, m.role, m.member] } == {
        for t in ["document", "extraction", "person", "event", "name_key", "tombstone"] :
        t => [t, "projects/example-project/roles/amlFactWriter", "serviceAccount:aml-acquisition@example-project.iam.gserviceaccount.com"]
      }
      && google_bigquery_dataset_iam_member.read.role == "roles/bigquery.dataViewer"
      && google_bigquery_dataset_iam_member.read.member == "serviceAccount:aml-evidence-api@example-project.iam.gserviceaccount.com"
    )
    error_message = "acquisition writes six tables, evidence-api reads."
  }

  assert {
    condition     = google_compute_region_target_https_proxy.platform.certificate_manager_certificates == tolist(["//certificatemanager.googleapis.com/projects/example-project/locations/asia-east1/certificates/example"])
    error_message = "The certificate is named with the API's namespace, else every later plan shows a change."
  }

  assert {
    condition     = google_cloud_run_v2_service.search.deletion_protection && google_cloud_run_v2_service.acquisition.deletion_protection && google_cloud_run_v2_service.evidence_api.deletion_protection
    error_message = "The three services are protected unless deploy.sh says otherwise."
  }

  assert {
    condition = { for k, m in google_project_iam_member.project_roles : k => [m.role, m.member] } == {
      acquisition = ["roles/bigquery.jobUser", "serviceAccount:aml-acquisition@example-project.iam.gserviceaccount.com"]
      search      = ["roles/aiplatform.user", "serviceAccount:aml-search@example-project.iam.gserviceaccount.com"]
      gemma       = ["roles/logging.logWriter", "serviceAccount:aml-gemma@example-project.iam.gserviceaccount.com"]
    }
    error_message = "One role on the project for each of the three, and no other: evidence-api runs no BigQuery job."
  }

  assert {
    condition = (
      [google_service_account_iam_member.bank_host_federation.service_account_id, google_service_account_iam_member.bank_host_federation.role, google_service_account_iam_member.bank_host_federation.member] == [
        "projects/example-project/serviceAccounts/aml-bank-host@example-project.iam.gserviceaccount.com", "roles/iam.workloadIdentityUser",
        "principal://iam.googleapis.com/projects/123456789012/locations/global/workloadIdentityPools/aml-bank/subject/system:serviceaccount:aml:aml-bank"
      ]
      && [google_service_account_iam_member.search_as_task.service_account_id, google_service_account_iam_member.search_as_task.role, google_service_account_iam_member.search_as_task.member] == [
        "projects/example-project/serviceAccounts/aml-task@example-project.iam.gserviceaccount.com", "roles/iam.serviceAccountUser",
        "serviceAccount:aml-search@example-project.iam.gserviceaccount.com"
      ]
    )
    error_message = "The bank host's Kubernetes account becomes aml-bank-host only, and search may give a task aml-task only."
  }

  # ---- What the network lets through ----

  assert {
    condition = (
      toset(google_compute_firewall.deny_private_egress.destination_ranges) == toset(["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "169.254.0.0/16"])
      && toset(google_compute_firewall.deny_other_egress.destination_ranges) == toset(["0.0.0.0/0"])
      && alltrue([for f in [google_compute_firewall.deny_private_egress, google_compute_firewall.deny_other_egress] :
      f.direction == "EGRESS" && f.target_tags == null && f.disabled != true && length(f.allow) == 0 && [for d in f.deny : d.protocol] == ["all"]])
      && google_compute_firewall.deny_private_egress.priority < google_compute_firewall.allow_web_egress.priority
      && google_compute_firewall.allow_web_egress.priority < google_compute_firewall.deny_other_egress.priority
    )
    error_message = "Every private range is denied before the web is allowed, and everything else after it."
  }

  assert {
    condition = {
      for f in [google_compute_firewall.allow_gemma_egress, google_compute_firewall.allow_web_egress, google_compute_firewall.allow_gemma_ingress] :
      f.name => flatten([f.direction, [for a in f.allow : concat([a.protocol], a.ports)]])
      } == {
      aml-platform-allow-gemma-egress  = ["EGRESS", "tcp", "11434"]
      aml-platform-allow-web-egress    = ["EGRESS", "tcp", "80", "443"]
      aml-platform-allow-gemma-ingress = ["INGRESS", "tcp", "11434"]
    }
    error_message = "The three allow rules, and what each opens."
  }

  assert {
    condition = (
      toset(google_compute_firewall.allow_gemma_ingress.source_ranges) == toset([google_compute_subnetwork.platform.ip_cidr_range])
      && toset(google_compute_firewall.allow_gemma_ingress.target_tags) == toset(google_compute_instance.gemma.tags)
    )
    error_message = "Only the services' subnet reaches the Gemma instance."
  }

  assert {
    condition = (
      google_compute_forwarding_rule.platform.load_balancing_scheme == "INTERNAL_MANAGED"
      && google_compute_region_backend_service.evidence_api.load_balancing_scheme == "INTERNAL_MANAGED"
      && google_compute_address.platform.address_type == "INTERNAL"
      && google_compute_region_network_endpoint_group.evidence_api.cloud_run[0].service == "aml-evidence-api"
    )
    error_message = "The load balancer is internal and leads to evidence-api."
  }

  assert {
    # Each key is the last part of its path, /internal/<key> on search.
    condition     = toset(keys(google_cloud_scheduler_job.schedules)) == toset(["sweep", "collection"])
    error_message = "The two scheduled calls."
  }

  assert {
    condition = (
      google_cloud_scheduler_job.schedules["collection"].schedule == "15 0-6 * * *" && google_cloud_scheduler_job.schedules["collection"].time_zone == "Asia/Taipei"
      && { for e in google_cloud_run_v2_service.search.template[0].containers[0].env : e.name => e.value if startswith(e.name, "Judgments__") } == { Judgments__Kinds__0 = "M" }
      && length([for e in google_cloud_run_v2_service.acquisition.template[0].containers[0].env : e if startswith(e.name, "Judgments__")]) == 0
    )
    error_message = "Judgments are asked for within their source's hours, criminal ones of every court; and before the secrets have a value no service is given one."
  }

  assert {
    condition = { for k, m in google_secret_manager_secret_iam_member.judgments : k => [m.secret_id, m.role, m.member] } == {
      for pair in [["user", "search"], ["user", "acquisition"], ["password", "search"], ["password", "acquisition"]] :
      "${pair[0]}-${pair[1]}" => ["aml-judgments-${pair[0]}", "roles/secretmanager.secretAccessor", "serviceAccount:aml-${pair[1]}@example-project.iam.gserviceaccount.com"]
    }
    error_message = "The judgment source's account is read by search and acquisition, and by no other."
  }

  assert {
    condition = { for k, m in google_cloud_tasks_queue_iam_member.enqueue : k => [m.name, m.role, m.member] } == {
      for q in ["pages", "judgments"] : q => ["aml-${q}", "roles/cloudtasks.enqueuer", "serviceAccount:aml-search@example-project.iam.gserviceaccount.com"]
    }
    error_message = "search alone makes tasks, in the two queues."
  }


  assert {
    # The longest wait of the contract, 300 s, comes after search's own answer.
    condition = tonumber(trimsuffix(google_cloud_run_v2_service.evidence_api.template[0].timeout, "s")) > 300 + tonumber(
      one([for e in google_cloud_run_v2_service.evidence_api.template[0].containers[0].env : e.value if e.name == "Platform__TimeoutSeconds"])
    )
    error_message = "evidence-api may answer as long as the longest wait asks."
  }

  assert {
    condition     = google_iam_workload_identity_pool_provider.bank.attribute_condition == "assertion.sub == 'system:serviceaccount:aml:aml-bank'"
    error_message = "Only the bank host's own Kubernetes service account is accepted."
  }

  assert {
    condition = (
      length(google_storage_bucket.documents.lifecycle_rule) == 1
      && one(google_storage_bucket.documents.lifecycle_rule[0].condition).days_since_custom_time == 2
      && toset(one(google_storage_bucket.documents.lifecycle_rule[0].condition).matches_prefix) == toset(["pages/", "sites/"])
    )
    error_message = "With no retention set, nothing deletes a kept page by age, the backstop comes after the code's own bound, and a site's stale turn goes with it."
  }

  assert {
    condition = {
      for s in [google_cloud_run_v2_service.evidence_api, google_cloud_run_v2_service.search, google_cloud_run_v2_service.acquisition] :
      s.name => {
        folders = { for e in s.template[0].containers[0].env : e.name => e.value if endswith(e.name, "Directory") }
        mounts  = [for v in s.template[0].volumes : [v.gcs[0].bucket, tostring(v.gcs[0].read_only)]]
        paths   = [for m in s.template[0].containers[0].volume_mounts : m.mount_path]
      }
      } == {
      for name in ["aml-evidence-api", "aml-search", "aml-acquisition"] : name => {
        folders = { for key, folder in tomap({}) : key => folder if name != "aml-search" }
        mounts  = [for bucket in [] : [bucket, "true"] if name != "aml-search"]
        paths   = [for path in [] : path if name != "aml-search"]
      }
    }
    error_message = "With no version named, no service has a model file or a setting for one."
  }

  assert {
    condition = { for k, m in google_storage_bucket_iam_member.models : k => [m.bucket, m.role, m.member] } == {
      for k in ["evidence-api", "acquisition"] :
      k => ["example-project-aml-models", "roles/storage.objectViewer", "serviceAccount:aml-${k}@example-project.iam.gserviceaccount.com"]
    }
    error_message = "The two services that read text may read the models bucket, and no other account may touch it."
  }
}

run "first_start" {
  command = plan

  variables {
    services_deletion_protection = false
  }

  assert {
    condition     = !(google_cloud_run_v2_service.search.deletion_protection || google_cloud_run_v2_service.acquisition.deletion_protection || google_cloud_run_v2_service.evidence_api.deletion_protection)
    error_message = "A service whose first start fails can be replaced."
  }
}

run "with_models" {
  command = plan

  variables {
    models_version = "v1"
  }

  assert {
    condition = {
      for s in [google_cloud_run_v2_service.evidence_api, google_cloud_run_v2_service.search, google_cloud_run_v2_service.acquisition] :
      s.name => {
        folders = { for e in s.template[0].containers[0].env : e.name => e.value if endswith(e.name, "Directory") }
        mounts  = [for v in s.template[0].volumes : [v.gcs[0].bucket, tostring(v.gcs[0].read_only)]]
        paths   = [for m in s.template[0].containers[0].volume_mounts : m.mount_path]
      }
      } == {
      for name in ["aml-evidence-api", "aml-search", "aml-acquisition"] : name => {
        folders = { for key, folder in {
          StageModels__ClassifierDirectory = "/models/v1/classifier"
          StageModels__EmbeddingDirectory  = "/models/v1/embedding"
          NewsModels__Directory            = "/models/v1/news"
        } : key => folder if name != "aml-search" }
        mounts = [for bucket in ["example-project-aml-models"] : [bucket, "true"] if name != "aml-search"]
        paths  = [for path in ["/models"] : path if name != "aml-search"]
      }
    }
    error_message = "The two services that read text load the named version, read-only; search has none of it."
  }
}

run "a_moving_models_version" {
  command = plan

  variables {
    models_version = "latest1"
  }

  expect_failures = [var.models_version]
}

run "allowed_hosts" {
  command = plan

  variables {
    search_allowed_hosts = ["news.example", ".court.example"]
  }

  assert {
    condition = { for e in google_cloud_run_v2_service.search.template[0].containers[0].env : e.name => e.value if startswith(e.name, "Search__AllowedHosts__") } == {
      Search__AllowedHosts__0 = "news.example"
      Search__AllowedHosts__1 = ".court.example"
    }
    error_message = "search is given each allowed host as one numbered setting."
  }
}

run "no_allowed_host" {
  command = plan

  variables {
    search_allowed_hosts = []
  }

  expect_failures = [var.search_allowed_hosts]
}

run "judgments" {
  command = plan

  variables {
    judgments_account = true
    judgment_kinds    = ["M", "V"]
    judgment_courts   = ["TPD"]
  }

  assert {
    condition = { for e in google_cloud_run_v2_service.search.template[0].containers[0].env : e.name => e.value if startswith(e.name, "Judgments__") && length(e.value_source) == 0 } == {
      Judgments__Kinds__0  = "M"
      Judgments__Kinds__1  = "V"
      Judgments__Courts__0 = "TPD"
    }
    error_message = "search is given each kind and court as one numbered setting."
  }

  assert {
    condition = alltrue([for s in [google_cloud_run_v2_service.search, google_cloud_run_v2_service.acquisition] :
      { for e in s.template[0].containers[0].env : e.name => e.value_source[0].secret_key_ref[0].secret if length(e.value_source) > 0 } == {
        Judgments__User     = "aml-judgments-user"
        Judgments__Password = "aml-judgments-password"
    }]) && length([for e in google_cloud_run_v2_service.evidence_api.template[0].containers[0].env : e if startswith(e.name, "Judgments__")]) == 0
    error_message = "The two services take the account from its secrets, and evidence-api has none of it."
  }
}

run "a_court_misspelt" {
  command = plan

  variables {
    judgment_courts = ["TPDM"]
  }

  expect_failures = [var.judgment_courts]
}

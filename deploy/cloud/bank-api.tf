locals {
  platform_url = "https://${var.platform_host}"
}

resource "google_cloud_run_v2_service" "evidence_api" {
  name                = "aml-evidence-api"
  location            = local.region
  deletion_protection = var.services_deletion_protection

  ingress = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  custom_audiences = [local.platform_url]

  template {
    service_account = local.emails["evidence-api"]
    encryption_key  = google_kms_crypto_key.keys["run"].id

    timeout = "450s"

    scaling {
      min_instance_count = var.evidence_api_instances.min
      max_instance_count = var.evidence_api_instances.max
    }

    vpc_access {
      egress = "ALL_TRAFFIC"
      network_interfaces {
        network    = google_compute_network.platform.id
        subnetwork = google_compute_subnetwork.platform.id
      }
    }

    containers {
      image = var.platform_image

      ports {
        container_port = 8080
      }

      resources {
        limits = local.reader_limits
      }

      dynamic "env" {
        for_each = merge(local.store_env, local.reader_env, local.caller_env, {
          Platform__Role           = "evidence-api"
          Platform__SearchUrl      = google_cloud_run_v2_service.search.uri
          Platform__Audience       = google_cloud_run_v2_service.search.uri
          Platform__TimeoutSeconds = "90"
        })
        content {
          name  = env.key
          value = env.value
        }
      }

      env {
        name = "StageModels__LlmApiKey"
        value_source {
          secret_key_ref {
            secret  = google_secret_manager_secret.llm.secret_id
            version = "latest"
          }
        }
      }

      dynamic "volume_mounts" {
        for_each = var.models_version[*]
        content {
          name       = "models"
          mount_path = local.models_path
        }
      }

      startup_probe {
        failure_threshold = 24
        http_get {
          path = "/health"
        }
      }
      liveness_probe {
        http_get {
          path = "/health"
        }
      }
    }

    dynamic "volumes" {
      for_each = var.models_version[*]
      content {
        name = "models"
        gcs {
          bucket    = google_storage_bucket.models.name
          read_only = true
        }
      }
    }
  }

  depends_on = [google_kms_crypto_key_iam_member.agents, google_storage_bucket_iam_member.models, google_secret_manager_secret_iam_member.llm]
}

resource "google_compute_subnetwork" "proxies" {
  name          = "aml-platform-proxies"
  region        = local.region
  network       = google_compute_network.platform.id
  ip_cidr_range = cidrsubnet(var.network_range, 3, 1)
  purpose       = "REGIONAL_MANAGED_PROXY"
  role          = "ACTIVE"
}

resource "google_compute_subnetwork" "bank" {
  name          = "aml-platform-bank"
  region        = local.region
  network       = google_compute_network.platform.id
  ip_cidr_range = cidrsubnet(var.network_range, 7, 33)
}

resource "google_compute_address" "platform" {
  name         = "aml-platform"
  region       = local.region
  address_type = "INTERNAL"
  subnetwork   = google_compute_subnetwork.bank.id
}

resource "google_compute_region_network_endpoint_group" "evidence_api" {
  name                  = "aml-evidence-api"
  region                = local.region
  network_endpoint_type = "SERVERLESS"

  cloud_run {
    service = google_cloud_run_v2_service.evidence_api.name
  }
}

resource "google_compute_region_backend_service" "evidence_api" {
  name                  = "aml-evidence-api"
  region                = local.region
  load_balancing_scheme = "INTERNAL_MANAGED"
  protocol              = "HTTPS"

  backend {
    group           = google_compute_region_network_endpoint_group.evidence_api.id
    balancing_mode  = "UTILIZATION"
    capacity_scaler = 1
  }
}

resource "google_compute_region_url_map" "platform" {
  name            = "aml-platform"
  region          = local.region
  default_service = google_compute_region_backend_service.evidence_api.id
}

resource "google_compute_region_ssl_policy" "platform" {
  name            = "aml-platform"
  region          = local.region
  profile         = "MODERN"
  min_tls_version = "TLS_1_2"
  depends_on      = [google_project_service.apis]
}

resource "google_compute_region_target_https_proxy" "platform" {
  name                             = "aml-platform"
  region                           = local.region
  url_map                          = google_compute_region_url_map.platform.id
  ssl_policy                       = google_compute_region_ssl_policy.platform.id
  certificate_manager_certificates = ["//certificatemanager.googleapis.com/${var.platform_certificate}"]
}

resource "google_compute_forwarding_rule" "platform" {
  name                  = "aml-platform"
  region                = local.region
  load_balancing_scheme = "INTERNAL_MANAGED"
  network               = google_compute_network.platform.id
  subnetwork            = google_compute_subnetwork.bank.id
  ip_address            = google_compute_address.platform.id
  ip_protocol           = "TCP"
  port_range            = "443"
  target                = google_compute_region_target_https_proxy.platform.id
  depends_on            = [google_compute_subnetwork.proxies]
}

resource "google_compute_ha_vpn_gateway" "bank" {
  name    = "aml-bank"
  region  = local.region
  network = google_compute_network.platform.id
}

resource "google_compute_external_vpn_gateway" "bank" {
  name            = "aml-bank"
  redundancy_type = length(var.bank_vpn.peer_addresses) == 2 ? "TWO_IPS_REDUNDANCY" : "SINGLE_IP_INTERNALLY_REDUNDANT"

  dynamic "interface" {
    for_each = var.bank_vpn.peer_addresses
    content {
      id         = interface.key
      ip_address = interface.value
    }
  }

  depends_on = [google_project_service.apis]
}

resource "google_compute_router" "bank" {
  name    = "aml-bank"
  region  = local.region
  network = google_compute_network.platform.id

  bgp {
    asn            = var.bank_vpn.platform_asn
    advertise_mode = "CUSTOM"

    advertised_ip_ranges {
      range       = "${google_compute_address.platform.address}/32"
      description = "The platform's address"
    }

    advertised_ip_ranges {
      range       = "199.36.153.8/30"
      description = "private.googleapis.com, the bank's way to the token endpoints"
    }
  }
}

resource "google_compute_vpn_tunnel" "bank" {
  count                           = 2
  name                            = "aml-bank-${count.index}"
  region                          = local.region
  vpn_gateway                     = google_compute_ha_vpn_gateway.bank.id
  vpn_gateway_interface           = count.index
  peer_external_gateway           = google_compute_external_vpn_gateway.bank.id
  peer_external_gateway_interface = count.index % length(var.bank_vpn.peer_addresses)
  shared_secret                   = var.bank_vpn_shared_secrets[count.index]
  router                          = google_compute_router.bank.id
  ike_version                     = 2
}

resource "google_compute_router_interface" "bank" {
  count      = 2
  name       = "aml-bank-${count.index}"
  region     = local.region
  router     = google_compute_router.bank.name
  ip_range   = var.bank_vpn.tunnels[count.index].platform_range
  vpn_tunnel = google_compute_vpn_tunnel.bank[count.index].name
}

resource "google_compute_router_peer" "bank" {
  count           = 2
  name            = "aml-bank-${count.index}"
  region          = local.region
  router          = google_compute_router.bank.name
  interface       = google_compute_router_interface.bank[count.index].name
  peer_ip_address = var.bank_vpn.tunnels[count.index].peer_address
  peer_asn        = var.bank_vpn.peer_asn
}

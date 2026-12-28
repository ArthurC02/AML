variable "project_id" {
  description = "The GCP project the platform runs in."
  type        = string
}

variable "platform_image" {
  description = "The platform image (deploy/Dockerfile, target platform), pushed to the repository this creates, as <repository path>/platform:<tag> or by digest."
  type        = string
}

variable "network_range" {
  description = "The /21 the platform's subnets are cut from. It must not overlap a range the bank's callers come from."
  type        = string
  default     = "10.8.0.0/21"

  validation {
    condition     = can(cidrsubnet(var.network_range, 0, 0)) && endswith(var.network_range, "/21")
    error_message = "network_range must be a /21."
  }
}

variable "acquisition_max_instances" {
  description = "The most instances of acquisition the pages' queue fills, sending as many tasks at once as they take. One more is made for the judgments' queue, and all share the one language model's rate limit. More of them contend more for the turns of one site; a fetch that gets none is tried again by its task. A placeholder, to be measured."
  type        = number
  default     = 2

  validation {
    condition     = var.acquisition_max_instances >= 1 && floor(var.acquisition_max_instances) == var.acquisition_max_instances
    error_message = "acquisition_max_instances must be a whole number of at least 1."
  }
}

variable "vertex_model" {
  description = "The Gemini model searchWeb asks on Vertex AI."
  type        = string
}

variable "vertex_location" {
  description = "The Vertex AI location a query is sent to. A query holds a customer's name: where it may be processed is open (docs/plan/cloud-platform.md)."
  type        = string
}

variable "search_allowed_hosts" {
  description = "The hosts whose pages a grounding search keeps: an exact host, or .example.com for every host under it (docs/feature/external-sources.md#grounding-search-source-3). Which ones is open (docs/plan/open-questions.md#external-sources); there is no default, since search does not start without one."
  type        = list(string)

  validation {
    condition     = length(var.search_allowed_hosts) > 0
    error_message = "search_allowed_hosts must name at least one host: with none every search would be paid for and find nothing, and the search service does not start."
  }
}

variable "judgments_account" {
  description = "Whether both secrets of the judgment source's account have a value (deploy/README.md). False, the services start without the account, the collection says it is not configured, and lookups say judgments are not collected."
  type        = bool
  default     = false
}

variable "judgment_kinds" {
  description = "The kinds of court judgment collected: V civil, M criminal, A administrative, P disciplinary, C constitutional. Changed, what was collected before no longer counts as covered."
  type        = list(string)
  default     = ["M"]

  validation {
    condition     = length(var.judgment_kinds) > 0 && alltrue([for k in var.judgment_kinds : can(regex("^[A-Z]$", k))])
    error_message = "judgment_kinds is at least one kind, each one capital letter."
  }
}

variable "judgment_courts" {
  description = "The courts whose judgments are collected, each by the three letters its judgment ids begin with (TPD). Empty: every court."
  type        = list(string)
  default     = []

  validation {
    condition     = alltrue([for c in var.judgment_courts : can(regex("^[A-Z]{3}$", c))])
    error_message = "Each court is three capital letters."
  }
}

variable "llm_model" {
  description = "The Gemini model that reads news and assesses pages, asked through the Gemini API with the key in the secret aml-llm-key (deploy/README.md)."
  type        = string
  default     = "gemini-3.5-flash-lite"
}

variable "models_version" {
  description = "The folder of the models bucket whose classifier/, embedding/ and news/ the reading services load (deploy/README.md). Unset, none: the rules and the language model alone read."
  type        = string
  default     = null

  validation {
    condition     = var.models_version == null || (can(regex("^[a-z0-9][a-z0-9.-]*[0-9][a-z0-9.-]*$", var.models_version)) && !strcontains(coalesce(var.models_version, "-"), "latest"))
    error_message = "models_version names one fixed version, in small letters, digits, dots and hyphens with at least one digit; never a moving name such as latest."
  }
}

variable "evidence_api_instances" {
  description = "The least and most instances of evidence-api. A least of 1 or more bills with no traffic. Placeholders, to be measured."
  type        = object({ min = number, max = number })
  default     = { min = 1, max = 4 }
}

variable "platform_host" {
  description = "The host name the bank calls the platform by: the certificate's name, resolved to the load balancer's address by the bank's DNS. Also the identity token's audience, as https://<host>."
  type        = string
}

variable "platform_certificate" {
  description = "A regional Certificate Manager certificate for platform_host (projects/<project>/locations/asia-east1/certificates/<name>): the bank CA's, uploaded, or one Certificate Manager issues. Its key never passes through here."
  type        = string
}

variable "bank_cluster_issuer" {
  description = "The issuer of the bank cluster's service account tokens (kubectl get --raw /.well-known/openid-configuration)."
  type        = string
}

variable "bank_cluster_jwks" {
  description = "The cluster's public signing keys (kubectl get --raw /openid/v1/jwks), needed when Google cannot reach the issuer; set again when the cluster changes its keys."
  type        = string
  default     = null
}

variable "bank_vpn" {
  description = "The bank's end of the VPN: its gateway's one or two public addresses, both AS numbers, and for each of the two tunnels the platform's BGP address with its /30 and the bank's."
  type = object({
    peer_addresses = list(string)
    peer_asn       = number
    platform_asn   = number
    tunnels        = list(object({ platform_range = string, peer_address = string }))
  })

  validation {
    condition     = contains([1, 2], length(var.bank_vpn.peer_addresses)) && length(var.bank_vpn.tunnels) == 2
    error_message = "bank_vpn needs one or two peer addresses and exactly two tunnels."
  }
}

variable "bank_vpn_shared_secrets" {
  description = "The two tunnels' shared secrets. Give them in the environment (TF_VAR_bank_vpn_shared_secrets), never in a file; they are kept in the state."
  type        = list(string)
  sensitive   = true

  validation {
    condition     = length(var.bank_vpn_shared_secrets) == 2
    error_message = "Two shared secrets, one a tunnel."
  }
}

variable "services_deletion_protection" {
  description = "Whether the three Cloud Run services refuse to be destroyed. deploy.sh gives false until all three have started once, because a service whose first start fails has to be replaced, and a protected one cannot be."
  type        = bool
  default     = true
}

variable "alert_channels" {
  description = "The Cloud Monitoring notification channels the alerts go to (projects/<project>/notificationChannels/<id>)."
  type        = list(string)
}

variable "kept_document_retention_days" {
  description = "Days after its last write a document object is deleted. Unset, nothing expires. It covers the document objects only, not the BigQuery facts."
  type        = number
  default     = null
}

variable "other_callers" {
  description = "The other systems of the bank, and an Agent, that may call the platform, each by a name of 1 to 20 small letters that stands in the usage records: its own service account, the operations it may call, and whether it may ask for the pages' texts. The bank host has its entry already. lookupPersons and searchWeb carry a person's name out of the caller's system: give either only by a decision of the bank for that caller. Nothing limits how much a caller asks for."
  type = map(object({
    account    = string
    operations = list(string)
    page_text  = optional(bool, false)
  }))
  default = {}

  validation {
    condition     = alltrue([for name in keys(var.other_callers) : can(regex("^[a-z]{1,20}$", name)) && name != "bank"])
    error_message = "A caller's name is 1 to 20 small letters, and bank is taken by the bank host."
  }

  validation {
    condition = (
      alltrue([for c in values(var.other_callers) : can(regex("^[a-z0-9-]+@[a-z0-9.-]+\\.iam\\.gserviceaccount\\.com$", c.account)) && !startswith(c.account, "aml-bank-host@")])
      && length(distinct([for c in values(var.other_callers) : c.account])) == length(var.other_callers)
    )
    error_message = "Each caller has a service account of its own, never the bank host's."
  }

  validation {
    condition = alltrue([for c in values(var.other_callers) : length(c.operations) > 0
    && length(setsubtract(c.operations, ["readUrls", "getDocument", "getDocuments", "searchWeb", "readText", "lookupPersons"])) == 0])
    error_message = "Each caller has at least one operation, by its name in the platform contract."
  }
}

variable "usage_retention_days" {
  description = "Days a day's usage lines are kept in BigQuery (the dataset aml_usage). Unset, nothing expires."
  type        = number
  default     = null

  validation {
    condition     = var.usage_retention_days == null || try(var.usage_retention_days >= 1 && floor(var.usage_retention_days) == var.usage_retention_days, false)
    error_message = "usage_retention_days must be a whole number of at least 1."
  }
}

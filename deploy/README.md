# deploy

The images, a local run of both hosts, and how the platform is applied to Google Cloud.
What the cloud is made of and why: [on GCP](../docs/feature/platform/on-gcp.md). The settings: [platform settings](../docs/feature/platform/operations.md#platform-settings).
**None of it has been applied to a real environment**; CI checks it offline only. Who applies it, and when, is the user's decision.

| Path | What |
|---|---|
| `Dockerfile`, `compose.yaml` | the two images (`bank`, `platform`) and both hosts on one machine |
| `cloud/` | the platform on GCP (OpenTofu), a file a layer |
| `onprem/` | the bank host on the bank's Kubernetes cluster (Kustomize): [its README](onprem/README.md) |
| `observability/` | Prometheus alerting rules: [its README](observability/README.md) |

## Images and the local run

- Both images are built from the repository root (`docker build -f deploy/Dockerfile --target bank -t aml-bank .`, or `--target platform`).
- **`samples/` is supplied personal data and must never enter an image**: the build context (`.dockerignore`) admits the product's sources only. The test project's file is in it because the build's own checks refuse a repository without it; `global.json` is left out on purpose, so the image's own SDK builds.
- **The runtime image must carry the time-zone database** (tzdata): the bank host resolves `Analysis:TimeZone` at its start and does not start without it.
- The base image tags float: a build takes the current 10.0 patch release. Rebuild to take its security fixes; nothing here does so on a schedule.
- **`docker compose -f deploy/compose.yaml up --build`** joins the hosts as in the split, the platform not published. It does not deny the bank host the internet: a container on an internal network alone cannot publish a port, so the bank is also on the ordinary network `published`; denying its egress is the cluster's job (`onprem/networkpolicy.yaml`).
- The image has no curl or wget, so the health check sends its request through bash's `/dev/tcp`.
- `compose.yaml` passes each `Search__*` setting through from the shell only when it is set there. None of them, the key least of all, is written in this repository. In the cloud there is no search key: `search` asks Vertex AI as its own service account.

## Validate (offline, as CI does)

```bash
tofu fmt -check -recursive deploy/cloud
tofu -chdir=deploy/cloud init -backend=false && tofu -chdir=deploy/cloud validate   # init downloads the google provider
tofu -chdir=deploy/cloud test   # plans with example values against a mocked provider: no account, nothing created
bash deploy/cloud/tests/access.sh   # no public member, and no resource giving a right that is not on its list
sh deploy/cloud/tests/scripts.sh   # the three scripts against canned gcloud, tofu and curl; one alone: preflight, deploy or smoke
kubectl kustomize deploy/onprem
powershell -File harness/verify-split.ps1 -Compose   # both hosts in containers, needs docker; removes what it made
```

- `tofu test` runs only plan, never apply: the mocked keys, which nothing may destroy, would be left in a state file.
- `access.sh` holds the whole list of the resources that let someone in, give a right or open a way through the network; one more or one less fails until it is written there.
- The lock file `deploy/cloud/.terraform.lock.hcl` is made by `tofu init` and committed.

## Before the first apply

From `deploy/cloud/`, copy `terraform.tfvars.example` to `terraform.tfvars`; what each variable means is its description in `variables.tf`. The example leaves out the five that are unset by default: `other_callers`, `usage_retention_days`, `models_version`, `kept_document_retention_days` and `bank_cluster_jwks` (`export TF_VAR_bank_cluster_jwks="$(cat cluster-jwks.json)"`). Who answers those that are not a matter of measuring:

| Variables | Who answers |
|---|---|
| `vertex_model`, `vertex_location` | the user or the architect: a query holds a customer's name, and where it may be processed is [open](../docs/open/questions.md) |
| `search_allowed_hosts` | [open](../docs/open/questions.md); at least one, or nothing is planned |
| `judgments_account`, `judgment_kinds`, `judgment_courts` | who registers with the judgment source is open; `judgments_account` stays false until step 9 |
| `platform_host`, `platform_certificate` | the bank: a host name, and its certificate uploaded to Certificate Manager in `asia-east1` (`gcloud certificate-manager certificates create`) or issued there |
| `network_range`, `bank_vpn`, `bank_vpn_shared_secrets` | the bank's network team: a /21 its callers do not use, its VPN gateway and BGP values, two shared secrets |
| `bank_cluster_issuer`, `bank_cluster_jwks` | the bank's cluster; the keys only when Google cannot reach the issuer, and set again when the cluster changes them |
| `alert_channels` | notification channels made in Cloud Monitoring |
| `kept_document_retention_days`, `usage_retention_days` | open; unset, nothing expires |
| `other_callers` | nobody but the bank host until another system asks; its operations are the bank's to decide ([callers](../docs/feature/platform/operations.md#callers)) |

- **The state holds the VPN's shared secrets** (this provider version has no argument that keeps them out), so its store must be encrypted and closed to everyone but who applies. So does the plan file, which `deploy.sh` deletes when it ends. The judgment source's account and the language model's key are not in it: the definitions make their three secrets without a value.
- **What bills with no traffic, from the apply**: the VPN's two tunnels, the load balancer, `evidence-api`'s least instances (1 by default), Cloud NAT and the reserved address, the keys. `search` and `acquisition` go to no instance, though the sweep wakes `search` every five minutes.
- **Who applies.** Owner on the project is simplest. Otherwise the administrator role of each service whose API [`foundation.tf`](cloud/foundation.tf) enables, `roles/resourcemanager.projectIamAdmin`, `roles/iam.serviceAccountAdmin`, `roles/iam.roleAdmin`, `roles/iam.workloadIdentityPoolAdmin`, `roles/iam.serviceAccountUser`, and writing to the state bucket. No right on the organization is needed.
- **What the organization may forbid.** `preflight.sh` does not read organization policies; ask whether any of these is set for the project: `gcp.resourceLocations`, `gcp.restrictServiceUsage`, `gcp.restrictNonCmekServices` (the image repository, the task queues and the three secrets have no customer-managed key), `gcp.restrictCmekCryptoKeyProjects`, `iam.managed.disableServiceAccountCreation`, `iam.managed.workloadIdentityPoolProviders`, `iam.allowedPolicyMemberDomains`, `run.allowedIngress`, `run.allowedVPCEgress`, `compute.restrictVpnPeerIPs`, `compute.restrictLoadBalancerCreationForTypes`, `compute.trustedImageProjects`.
- **On the machine**, a Linux shell (WSL on Windows; the scripts use GNU `date` and `sed`): `tofu` 1.9 or later, `gcloud` signed in twice (`gcloud auth login`, `gcloud auth application-default login`), `docker`.

## Apply (for the person who applies it)

1. **The Gemini API's [rate limits](https://ai.google.dev/gemini-api/docs/rate-limits)** of the project for `llm_model`: a text whose calls stay over them goes without the language model's answer. The project must have billing, since the terms of the unpaid tier let Google use what is sent.
2. **The state bucket**, once: `gcloud storage buckets create gs://<bucket> --location=asia-east1 --uniform-bucket-level-access --public-access-prevention`, then `gcloud storage buckets update gs://<bucket> --versioning`. Only who applies may read it.
3. **`terraform.tfvars` in full**, naming the image and the certificate as they will be called. Then `export STATE_BUCKET=<bucket> TF_VAR_bank_vpn_shared_secrets='["<first>","<second>"]'` and `sh deploy/cloud/deploy.sh`. It checks first what can be checked (`preflight.sh`, which changes nothing and can be run alone), then plans each stage, shows it and applies it only when you type `yes`. It stops after the APIs, the image repository, the accounts, the keys' rights and the language model's secret, because the next step is by hand.
4. **The image and the language model's key**, by hand, after `gcloud auth configure-docker asia-east1-docker.pkg.dev`:
   - `docker build -f deploy/Dockerfile --target platform -t <repository>/platform:<tag> .` and push it, `<repository>` being `asia-east1-docker.pkg.dev/<project>/aml`.
   - An API key of the project, restricted to the Gemini API (`generativelanguage.googleapis.com`), added from a terminal, not a file and not the command line: `read -rs v; printf %s "$v" | gcloud secrets versions add aml-llm-key --data-file=-; unset v`.
5. **`deploy.sh` again**: everything else.
6. **If a stage fails, run `deploy.sh` again**: a finished stage is skipped. A right or an account made minutes ago may not hold yet (usually 2 minutes, sometimes 7 or longer), and the provider does not retry that. **Do not kill it while it applies**: what it had just made would be missing from the state and would have to be imported. **The first apply is `deploy.sh`'s, never a plain `tofu apply`**: it makes the three services without `deletion_protection` and gives it once all have started, because a service whose first start fails has to be replaced and a protected one cannot be.
7. **The bank's end of the VPN**, with the output `vpn_addresses`; the bank's DNS answers `platform_host` with `platform_address`. The bank should advertise only its callers' ranges, never a default route, which could draw the page fetches into the bank.
8. **The stage classifier and news models**, when they are to be used; which to take: [model training](../docs/models/training.md). The files are kept outside this repository. Under one new folder of the output `models_bucket`, named for the version, upload all three with `gcloud storage cp --recursive --no-clobber <folder> <models_bucket>/<version>/`:
   - `classifier/`, the exported stage classifier: `labels.json`, `vocab.txt`, `model.onnx`;
   - `embedding/`, the second look's: `tokenizer.json` and `onnx/` with its two files;
   - `news/`, the pair `ner/` and `ev/`.

   Then set `models_version` to the folder's name and run `deploy.sh`. **Never change a folder a service was given**: a changed model is a new folder, and going back is naming the old one.
9. **The court judgments' source**, when its account exists. Add each value from a terminal: `read -rs v; printf %s "$v" | gcloud secrets versions add aml-judgments-user --data-file=-; unset v`, and the same for `aml-judgments-password`. Then set `judgments_account = true` and run `deploy.sh`, which checks that both have a value.
10. **`SMOKE_PAGE_URL=<a public page you control that names 張文華> sh deploy/cloud/smoke.sh`**, in the folder `deploy.sh` ran in, from a machine that reaches `platform_address`: each service, a call refused without an identity, one page received, read and found by name, a text read by the language model, the alerts and the log.
    - The page's facts stay in BigQuery.
    - The page is looked up among web pages alone, since an answer about judgments is incomplete until their first collection has completed.
    - Reading the log needs `roles/logging.privateLogViewer`. The identity token of `aml-bank-host` is given as `SMOKE_TOKEN`, or got by impersonating that account, which needs `roles/iam.serviceAccountTokenCreator` on it: a right outside the definitions, to be removed afterwards.

Then the bank host: [on-premises](onprem/README.md).

## A changed key or password

**An instance reads a secret only when it starts, and nothing here starts new ones**: `deploy.sh` sees no change. After adding the new version, make a new revision of the services that read it: `for s in <services>; do gcloud run services update $s --region=asia-east1 --update-labels=<label>=$(date +%s); done` (the next `deploy.sh` may plan the label away, which is harmless).

- The language model's key: `aml-evidence-api` and `aml-acquisition`.
- The judgment source's password: `aml-search` and `aml-acquisition`. Change it while the source is closed (after 06:00 in Taipei) and make the new revisions before midnight. An instance with an old password tries it once an hour at most, but the source may still lock the account. The sign is `JUDGMENT_ACCOUNT_REFUSED` in the log of either service. Nothing more is needed after: the queued judgments go on, and those given up meanwhile are submitted again a day later.

## Changing and removing

- To replace a service or a fact table, set its `deletion_protection` false (`services_deletion_protection` for the services) and apply first.
- **Removing everything and applying again in the same project does not work as it stands**: the keys refuse to be destroyed, because what they encrypted goes with them, and Google never frees a key ring's or a key's name (import them), nor a deleted identity pool's for 30 days (undelete it).
- **Every size, instance count, limit, queue rate, probe, key rotation period and alert threshold in `cloud/` is a placeholder**, to be measured.

What the definitions do not say of themselves:

- Private Google Access on the services' subnet is also what makes `evidence-api`'s call to `search` count as internal traffic.
- The backend service's `protocol` is required and ignored, since its backend is serverless.
- Account addresses are written out, not read back, so that a plan names every member and the offline test can tell them apart. The bank's identity provider has no `allowed_audiences`: a token must name the provider itself.
- Each fact table names the encryption key itself: the provider reads a table with none beside an encrypted one as a difference that replaces it.
- `acquisition` may read the fact tables because its insert reads its own table to skip a repeat.

## What only the first real apply shows

- Whether Google names the fields and permissions the scripts read as they do.
- Whether Cloud Tasks needs `roles/iam.serviceAccountUser` for its own agent on `aml-task` (Google's pages disagree; the sign is a page that stays `PENDING`).
- The [usage lines' way to BigQuery](../docs/feature/platform/operations.md#usage-lines): after the smoke test, the dataset `aml_usage` has a table with a line for each call and one for the page's fetch, each with its caller's name.
- Which token header Cloud Run hands on: [the check to make](../docs/feature/platform/operations.md#request-id) before a second system calls.
- The rest: [what only a real project shows](../docs/feature/platform/on-gcp.md#what-only-a-real-project-shows).

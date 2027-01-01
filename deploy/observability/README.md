# deploy/observability

How the hosts' metrics reach Prometheus, and what the alerting rules can miss.
Start: `alerts.yaml`, the rules of the bank's side, which state what each fires on. The cloud's own alerts are `deploy/cloud/governance.tf`.
The metrics are set up in `Aml.Hosting/Host/HostSetup.cs`. Every threshold and window is a placeholder, to be measured, and no tool here checks the rules' expressions.

## Getting the metrics to Prometheus

- The hosts export OTLP over gRPC to port 4317, traces, metrics and logs together, so `OTEL_EXPORTER_OTLP_ENDPOINT` must be an OpenTelemetry Collector, not Prometheus, whose own OTLP receiver takes metrics only and over HTTP. Then load `alerts.yaml` as a rule file.
- **Names** follow the OpenTelemetry-Prometheus convention (`UnderscoreEscapingWithSuffixes`): dots become underscores, the unit is appended as a word, a counter gets `_total`. So `aml.job.attempts` is `aml_job_attempts_total`, and `aml.analysis.duration` (ms) `aml_analysis_duration_milliseconds_bucket`.
- **The `job` label must hold `service.name`** (`aml-api`, `aml-platform`), or every `{job="aml-api"}` selector matches nothing. Either the collector sends the metrics to Prometheus's OTLP receiver over HTTP, which sets `job` from `service.name`, or Prometheus scrapes the collector's Prometheus exporter with `honor_labels: true` and the exporter's resource-to-telemetry conversion, or a relabeling that sets `job`.

## What a rule can miss, or say besides

- **`AmlPlatformUnavailable`**: one Case can count more than once (its pages, its news, each deferral). A platform that hangs inside a job counts only while `Platform__TimeoutSeconds` is below `Batch:Timeout` and the call starts early enough in the job (the first 20 s by the defaults); otherwise it is a `TIMEOUT`.
- **`AmlStageAnswersMissing`**: the second look after the vote is not counted. It can fire on after the failures stopped, while the hour holds them. It reads the platform's calls only once the platform exports too.
- **`AmlJobsReclaimed`**: a job whose attempts are spent is `AmlJobsDeadLettered`'s. The process that reclaims is often the one started after the crash, so its count starts again: a crash within 15 minutes of an equal count before it can go unseen.
- **`AmlJobRoundsFailing`**: no job starts, and no job's own outcome shows it.
- **`AmlJobsWaiting`** fires on waiting whatever the cause, a large batch or an outage's backlog included, and sees only jobs that are claimed: a worker that claims none is `AmlJobRoundsFailing`'s.
- **No alert** probes the platform's health; Cloud Run restarts it when `/health` fails. None says that the language model refuses calls (a wrong key, the rate limit): it shows as readings without an answer.
- **In the cloud**, the callers' `4xx` are counted at the load balancer, because Cloud Run's own count leaves out a caller it refuses. The queue alerts watch the pages' queue only, since the judgments' queue waits out the source's closed hours.

## Writing an expression

- A counter appears only once it has been incremented, so a sum over one that may be absent is taken `or vector(0)`.
- `increase()` over a series that first appears already at 1 is 0, so the first event of a series after a process start is not counted by it; `AmlJobsDeadLettered` and `AmlJobsReclaimed` therefore have a second part, a series that did not exist 15 minutes ago.
- A window keeps a rule firing after the condition has passed.
- A bucket bound is matched as both `10000` and `10000.0`, since Prometheus 3 normalises `le` values to floats.
- The SDK's default histogram buckets end at 10000, so a rule on milliseconds can only tell "over 10 s" apart, not by how much.

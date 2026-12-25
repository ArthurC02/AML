#!/bin/sh
# After the apply, from a machine that reaches the platform address, in the folder deploy.sh ran in (terraform.tfvars and the
# initialised state). Reading the log needs roles/logging.privateLogViewer. Exit 1 if any FAIL.
#   SMOKE_PAGE_URL=<a public page you control that names 張文華>  [SMOKE_TOKEN=<identity token of aml-bank-host>]  sh smoke.sh
# The page stays: a kept page's facts are append-only (README). Without SMOKE_TOKEN the token comes from impersonating
# aml-bank-host (needs roles/iam.serviceAccountTokenCreator on it; a right outside the definitions, remove it after).
cd "$(dirname "$0")" || exit 1
bad=0
ok() { echo "OK   $1"; }
fail() { echo "FAIL $1"; bad=1; }
P=$(sed -n 's/^project_id[[:space:]]*=[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' terraform.tfvars)
Z=$(sed -n 's/^gemma_zone[[:space:]]*=[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' terraform.tfvars)
U=$(tofu output -raw platform_url) A=$(tofu output -raw platform_address) H=${U#https://}
BH="aml-bank-host@$P.iam.gserviceaccount.com"
[ -n "$P" ] && [ -n "$U" ] && [ -n "$A" ] || { fail "no project_id in terraform.tfvars, or no outputs (tofu init)"; exit 1; }
TOKEN=${SMOKE_TOKEN:-$(gcloud auth print-identity-token --impersonate-service-account="$BH" --audiences="$U" 2>/dev/null)}
# api METHOD PATH [BODY] [TOKEN]: prints the body, then the status on the last line
api() { curl -s -w '\n%{http_code}' --resolve "$H:443:$A" -X "$1" -H "${4:+Authorization: Bearer $4}" -H 'Content-Type: application/json' ${3:+-d "$3"} "$U$2"; }
code() { printf '%s\n' "$1" | tail -n 1; }

[ -n "$TOKEN" ] || { fail "token: set SMOKE_TOKEN, or get the right to impersonate $BH"; exit 1; }
[ "$(code "$(api GET /health '' "$TOKEN")")" = 200 ] && ok "evidence-api /health 200 through the load balancer" || fail "evidence-api /health not 200"
for s in search acquisition evidence-api; do
  [ "$(gcloud run services describe "aml-$s" --region=asia-east1 --project="$P" --format='value(status.conditions[0].type,status.conditions[0].status)')" = "$(printf 'Ready\tTrue')" ] && ok "aml-$s Ready" || fail "aml-$s not Ready (search and acquisition answer no call from here; the page below goes through both)"; done

c=$(code "$(api GET /health)"); case $c in 401|403) ok "no credentials refused ($c)";; *) fail "no credentials answered $c";; esac

r=$(api POST /v1/documents "{\"urls\":[\"${SMOKE_PAGE_URL:-}\"],\"waitSeconds\":60}" "$TOKEN"); id=$(printf '%s\n' "$r" | grep -o '"pageId":"[0-9a-f]\{64\}"' | head -1 | cut -d'"' -f4)
[ -n "$id" ] && ok "page received ($id)" || { fail "readUrls: no page id (SMOKE_PAGE_URL set? status $(code "$r"))"; exit 1; }
i=0; while [ $i -lt 5 ] && ! printf '%s\n' "$r" | grep -q '"complete":true'; do r=$(api POST /v1/documents/lookup "{\"pageIds\":[\"$id\"],\"waitSeconds\":60}" "$TOKEN"); i=$((i+1)); done
printf '%s\n' "$r" | grep -q '"status":"READ"' && ok "page READ" || fail "page not READ: $(printf '%s\n' "$r" | grep -o '"status":"[A-Z]*"\|"problem":"[^"]*"' | head -2 | tr '\n' ' ')"
printf '%s\n' "$r" | grep -qE '張文華|[\]u5F35[\]u6587[\]u83EF' && ok "page names the person" || fail "page reading does not name 張文華"
# Web pages alone: an answer about judgments is incomplete until their first collection has completed.
i=0; f=; while [ $i -lt 16 ] && [ -z "$f" ]; do r=$(api POST /v1/lookups '{"nameForms":["張文華"],"subjectKind":"NATURAL_PERSON","sources":["WEB_PAGE"]}' "$TOKEN"); printf '%s\n' "$r" | grep '"complete":true' | grep -q "$id" && f=1 || { i=$((i+1)); sleep "${POLL:-30}"; }; done
[ -n "$f" ] && ok "lookupPersons finds the page" || fail "lookupPersons does not find the page in a complete answer after $i polls (the name index reloads every 5 minutes; last incomplete: $(printf '%s\n' "$r" | grep -o '"incomplete":\[[^]]*\]' | head -1))"

[ "$(gcloud compute instances describe aml-gemma --zone="$Z" --project="$P" --format='value(status)')" = RUNNING ] && ok "Gemma instance RUNNING" || fail "Gemma instance not RUNNING"
t=$(api POST /v1/readings '{"items":[{"texts":["張文華被檢察官起訴。"],"names":["張文華"]}]}' "$TOKEN")
[ "$(code "$t")" = 200 ] && printf '%s\n' "$t" | grep -q '"reader":"llm"' && ! printf '%s\n' "$t" | grep -q STAGE_READER_NO_ANSWER && ok "Gemma read a text" || fail "readText: Gemma gave no answer (status $(code "$t"))"

n=$(gcloud monitoring policies list --project="$P" --filter='displayName:"AML platform"' --format='value(enabled)' | grep -c True)
[ "$n" = 5 ] && ok "5 alert policies enabled" || fail "alert policies enabled: $n of 5"
i=0; w=; while [ $i -lt 6 ] && [ -z "$w" ]; do w=$(gcloud logging read "protoPayload.serviceName=\"storage.googleapis.com\" AND protoPayload.methodName=\"storage.objects.create\" AND protoPayload.resourceName:\"pages/$id\"" --project="$P" --freshness=30d --limit=1 --format='value(protoPayload.authenticationInfo.principalEmail)'); [ -z "$w" ] && { i=$((i+1)); sleep "${POLL:-30}"; }; done
[ -n "$w" ] && ok "audit log received the page write by $w" || fail "no audit log entry for the page write"

for s in search acquisition evidence-api; do
  u=$(gcloud run services describe "aml-$s" --region=asia-east1 --project="$P" --format='value(status.url)')
  c=$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $TOKEN" "$u/health"); case $c in 401|403|404) ok "aml-$s run.app URL refused from here ($c)";; *) fail "aml-$s run.app URL answered $c";; esac
  m=$(gcloud run services get-iam-policy "aml-$s" --region=asia-east1 --project="$P" --format='value(bindings.members)')
  case $m in *allUsers*|*allAuthenticatedUsers*) fail "aml-$s has a public invoker";; *serviceAccount:*) ok "aml-$s has no public invoker";; *) fail "aml-$s: cannot read its invokers";; esac
done
x=$(gcloud compute instances describe aml-gemma --zone="$Z" --project="$P" --format='value(networkInterfaces[0].accessConfigs)') && [ -z "$x" ] && ok "Gemma has no external address" || fail "Gemma has an external address, or cannot be read"
echo "also from OUTSIDE the network (a phone, not the VPN): curl $U/health and each run.app URL must time out or be refused"
exit $bad

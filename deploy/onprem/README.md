# deploy/onprem

How the bank host is applied to the bank's Kubernetes cluster (Kustomize), and what its network policy does not cover.
Start: `kustomization.yaml`; the pod and its settings are in `bank.yaml`, the traffic allowed in `networkpolicy.yaml`.
The cloud side comes first, since its outputs are filled in here: [deploy](../README.md). What the settings mean: [platform settings](../../docs/feature/platform/operations.md#platform-settings). Every resource request is a placeholder, to be measured.

## Apply

From the repository root, by the person who applies it:

1. **Fill the values.** In `bank.yaml`: the platform's URL twice (`Platform__Url`, `Platform__Audience`: the output `platform_url`), the identity provider twice (`GoogleCloud__Federation__Audience` and the `google-token` volume's `audience`: `federation_audience`), `GoogleCloud__Federation__ServiceAccount` (`federation_service_account`) and the collector's address. In `networkpolicy.yaml`: the platform's address (`platform_address`), the proxy where one is the [way to Google's token endpoints](#the-way-to-googles-token-endpoints), the cluster resolver's labels (kube-dns in `kube-system`; OpenShift's in `openshift-dns`, on port 5353) and the collector's labels. **The Kubernetes service account must stay `aml-bank` in the namespace `aml`**: Google accepts that one only.
2. **Set the image**: edit `images:` in `kustomization.yaml` (`newName` the registry path, `newTag` the tag), or, where the standalone `kustomize` tool is installed, `cd deploy/onprem && kustomize edit set image aml-bank=<registry>/aml-bank:<tag>` (`kubectl` has no `edit`). Then `kubectl kustomize deploy/onprem | grep -nE 'invalid|000000000000|your-project-id|to-be-set|192\.0\.2\.'` must print nothing: the host starts and reports ready with a placeholder address in place, and only its first call to the platform fails.
3. **Check that the cluster enforces NetworkPolicy.** Its network plugin must (Calico, Cilium, OVN-Kubernetes do; one that does not accepts the policies and ignores them, and nothing is limited). One way: from a pod in the namespace `aml`, a connection to an address the policy does not allow must fail.
4. **Label each namespace allowed to call the API**: `kubectl label namespace <caller> aml.bank/caller=true`
5. **When the platform's certificate is the bank CA's**: `kubectl create namespace aml` if it is not there, then `kubectl create configmap aml-platform-ca -n aml --from-file=ca.crt=<the bank's root certificate, PEM>`. The pod trusts it beside the public roots (`SSL_CERT_DIR`) and reads it when it starts. Without it every call fails as `PLATFORM_UNAVAILABLE` while the host reports ready. A publicly trusted certificate needs none of this.
6. `kubectl apply -k deploy/onprem`. After a change of settings alone, also `kubectl rollout restart statefulset/aml-bank -n aml`: a running pod does not read them again. A pod that a wrong setting keeps from starting may stay so after the setting is corrected; then `kubectl delete pod aml-bank-0 -n aml`.

## The pod

- **One pod, never more**: the next starts only when the old one is gone, since both would write one SQLite file.
- **The volume holds the Cases and nothing here backs it up**: choose a storage class whose reclaim policy is `Retain`, and take snapshots of the volume.
- It runs as the .NET image's own user (1654), who owns the volume through `fsGroup`.
- `/tmp` is in memory, because uploads over 5 MB are buffered there and are customer data. One request is at most `Api:MaxRequestBytes` (100 MB by default), so 256 MiB holds two at once, and past it the write fails, not the node. It counts against the pod's memory limit, which is 2 GiB for the process and those 256 MiB.
- `terminationGracePeriodSeconds` (180) must stay above `Batch:ShutdownTimeout` (150 s).

## The way to Google's token endpoints

The bank host exchanges its cluster's token at `sts.googleapis.com` and `iamcredentials.googleapis.com`, by one of two ways:

- **Over the VPN by Private Google Access** (as written here): the bank's DNS answers both names with the four addresses of `199.36.153.8/30` (`private.googleapis.com`), a range the router `aml-bank` advertises and `networkpolicy.yaml` allows.
- **Through the bank's egress proxy**: put the proxy's address and port there instead, set `HTTPS_PROXY`, and **name `platform_host` in `NO_PROXY`**: the call to the platform would otherwise go to the proxy too, which the policy refuses.

## What the network policy does not cover

It denies all traffic by default and limits addresses and ports, nothing more. That customer data leaves only as the [personal data boundary](../../docs/domain/contexts-and-boundaries.md#personal-data-boundary) lists is the code's rule.

- **DNS.** Queries go to the cluster resolver, which forwards any name outward, and a name can carry data. Closing this needs the network plugin's DNS policy or an egress gateway.
- **What lies behind the way to the token endpoints.** The proxy or Google's shared address leads to every Google API or further; the policy allows the first hop only. The two hosts alone must be allowlisted at the proxy, by an FQDN policy or an egress gateway.
- **Telemetry.** The bank host exports over plain OTLP/gRPC inside the cluster and the spans carry Case ids (`url.path`, `aml.case_id`): readable on that path and by the collector, and where the collector sends them next is its own configuration.

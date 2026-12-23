# SolarWinds read-only integration

Argus imports inventory/status using the SWIS JSON Query endpoint. The only upstream operation implemented is a fixed SELECT query; no Create, Update, Delete or Invoke path exists. Local grouping and annotations never change upstream identity fields.

## Endpoint and credentials

Configure an absolute HTTPS query URL, for example:

```text
SolarWinds__Endpoint=https://solarwinds.example.com:17774/SolarWinds/InformationService/v3/Json/Query
SolarWinds__ApprovedOrigins__0=https://solarwinds.example.com:17774
SolarWinds__Enabled=true
```

An environment/configuration endpoint overrides the database endpoint. Its exact HTTPS origin is implicitly trusted as host-owned configuration. For browser/database endpoint selection, the host must configure `SolarWinds:ApprovedOrigins` (an array of exact HTTPS scheme/host/port origins, with no paths, wildcards, user info, query or fragment). A browser cannot expand this allowlist. Without a host endpoint override or an explicit approved origin, sync is denied before any request, default-credential use or protected password-file read. Changing a port or selecting another hostname requires host approval; there is no HTTP fallback.

Administrators can save a database endpoint and a 15–86400 second poll interval in Settings, or request **Sync now**. Scheduled polling is disabled unless `SolarWinds__Enabled=true`; manual sync is available regardless. Manual and scheduled scoped services share a process-wide singleton gate covering endpoint selection, fetch, import, transaction and terminal-status recovery. Waiting is cancellable and bounded to two minutes; the gate is released on all exit paths. This is not a distributed scheduler/lock: deploy one app instance and exactly one IIS worker, with no overlapping workers during recycling, for this MVP.

Choose one credential strategy:

- Dedicated least-privilege SolarWinds read account: `SolarWinds__Username` plus `SolarWinds__PasswordFile`, pointing to an ACL-protected text file outside the web root. The password is used only in the HTTPS Basic authorization header and is not stored in Argus SQL, UI or reports.
- Hosting service identity: `SolarWinds__UseDefaultCredentials=true`, with Username/PasswordFile unset. Validate SWIS acceptance of the IIS application-pool domain identity on the target deployment; do not assume end-user impersonation or delegated credentials.

TLS certificate validation is enabled, redirects are disabled, requests have a 30-second timeout and a 16 MiB response-buffer limit. Install the issuing CA on the Argus host and use the certificate hostname. No certificate-bypass option is provided. URLs containing user information, query strings or fragments are rejected. For a large inventory, measure response size/time and plan paging before exceeding this initial import boundary.

SolarWinds' official SDK REST documentation identifies port 17774 for 2023.1 onward and the earlier 17778 endpoint as deprecated. Use the actual configured port on the target instance, not an assumed version default. Primary reference: <https://solarwinds.github.io/OrionSDK/docs/rest/>.

## Imported schema

```sql
SELECT NodeID, Caption, IPAddress, Status, Vendor, MachineType, LastSync FROM Orion.Nodes
```

Node ID, caption, IP, status, vendor/model, upstream `LastSync` and Argus import timestamp are stored. `LastSync` is the upstream synchronization/poll metadata, not an Argus-generated poll time; absent metadata is NULL. Confirm the installed SWIS schema and timestamp meaning with SWQL Studio before enabling production polling. Custom properties and suggested grouping are deferred.

Status mapping is conservative: 1 Up, 2 Down, 3 Warning, 9 Unmanaged, all other values Unknown. Verify the installed platform's status definitions before rollout. Warning counts as reachable for the current WAN rollup. Empty/all-unknown locations are Unknown; all Down is Red; all reachable is Green; mixed status is Yellow.

## Administrator-only node links

In **Settings → Integration → Administrator node links**, save the SolarWinds web-console HTTPS origin, for example `https://solarwinds.example.com` or `https://solarwinds.example.com:8443`. This is a separate database setting (`SolarWinds:WebConsoleUrl`), not the SWIS API endpoint or its port. Only a scheme, host and optional port are accepted; embedded credentials, paths, query strings and fragments are rejected. Leave it blank to disable links (the default).

With this setting enabled, Administrators see **Open in SolarWinds ↗** beside nodes in Node Inventory. Node Inventory itself is Administrator-only; View and User cannot open it or its legacy aliases. Their other HTML/API responses contain no console destinations or link actions, and opening a copied link is also blocked server-side. A link opens a new tab using an administrator-policy-protected Argus redirect that rechecks the role, verifies the imported node exists, and sets a no-referrer policy.

Destinations use the configured origin plus the fixed standard node-details path `/Orion/NetPerfMon/NodeDetails.aspx?NetObject=N:{NodeID}`. This implementation uses the already imported numeric node ID rather than importing or trusting arbitrary upstream `DetailsUrl` values. No schema upgrade or extra SWIS calls are needed. The link never includes SWIS credentials or Argus authentication tokens, and SolarWinds still enforces its own authentication and authorization. This does not prevent someone from independently accessing SolarWinds if they already know its address and have permission there.

Validate the node-details path and resulting node IDs against the actual SolarWinds installation before rollout; the development preview does not connect to a real SolarWinds web console. Custom reverse-proxy path prefixes are not supported by this origin-only setting.

## Failure behavior

Each run records Running, Succeeded, Failed or OutcomeUnknown with timestamps and node count. Validate the entire response before writing. SQL inventory writes use a transaction: failures before commit are rolled back where possible. Provider/begin/write/commit failures are sanitized; rollback is best effort and cannot mask the original error. Terminal status persistence is attempted with a fresh database context and a separate bounded cancellation budget. If the database remains unavailable, the returned operator-safe result explicitly says terminal status could not be persisted (an existing Running row may need recovery).

A commit error is conservatively recorded as **OutcomeUnknown**: the database may already have committed even if acknowledgement failed. Do not assume cached inventory is unchanged or blindly retry; reconcile inventory/status after database recovery. Local assignments and annotations are preserved on refresh. Messages never include upstream response bodies or exception/credential strings. The dashboard continues displaying available inventory; cached health is not silently relabeled as freshly polled. Missing nodes are retained, not deleted. Operator review of stale data is required.

## Deployment validation gate

Allow the Argus service identity outbound access to the approved SWIS host/port. Validate DNS, CA chain, read-only account rights, schema fields, nonempty inventory, status semantics, timestamps and recovery after an outage. Unit tests use deterministic handlers; the HTTPS integration test uses a controlled local SWIS-shaped endpoint. Neither constitutes a connection to a real SolarWinds installation. Live SolarWinds acceptance remains pending until a real endpoint/read account is supplied.

# Argus SWIS simulator — lab only

This separate Python standard-library service supplies **synthetic** inventory through the exact read-only SWIS JSON query currently used by Argus. It is not SolarWinds software, a complete SWQL engine, or proof of compatibility with a real SolarWinds installation. It never discovers, pings, or contacts the simulated devices.

## Inventory

- 240 stable synthetic devices: 20 sample city sites, 12 devices per site.
- Every caption begins `SIM-`; addresses use `10.250.<site>.<device>` solely as example data.
- Stable node IDs follow `900000 + site_number * 100 + device_number`. Check for collisions before importing into any existing database.
- Routers, switches, firewalls, Windows/Linux servers, access points, UPS and edge devices.
- Fields: NodeID, Caption, IPAddress, Status, Vendor, MachineType, LastSync. LastSync is regenerated in UTC on each response.
- Status codes: 1 Up, 2 Down, 3 Warning, 9 Unmanaged, 0 Unknown.
- The site catalogue supplies approximate city-center coordinates for optional **Argus-owned** sample locations. The API does not create groups, assignments, users, or annotations in Argus.

Create any optional `SIM — <city>` locations and assignments explicitly in a disposable evaluation database. These are not automatic production data or part of the simulator query response. New imports retain Argus-owned assignments and friendly names; an operator chooses which devices remain intentionally unassigned.

## Access and credentials

Deploy the control panel as a separate private HTTPS service. Keep its deployment-specific URL and generated operator login in protected runtime storage outside this repository. Simulator access is separate from Argus administrator access.

Two distinct credentials are required; no default passwords are shipped:

- `sim-reader`: Argus API access only. Cannot read or change operator controls.
- `sim-operator`: operator control panel and scenarios. Keep it out of the Argus integration configuration.

Keep credential/state files outside the repository and web root in an owner-only runtime directory. On Windows, apply equivalent explicit ACLs. The control panel uses HTTP Basic authentication over HTTPS; the browser may cache the login until the browser context closes. Control changes additionally require same-origin JSON requests with a custom header. The service must not be published through Funnel or opened to the public Internet.

## Scenarios

| Scenario | Behavior |
| --- | --- |
| Mixed health | Repeatable Up, Down, Warning, Unknown and Unmanaged inventory across sites |
| All nodes healthy | Every node Up |
| Selected site outage | All 12 nodes at the selected site Down; other sites retain mixed health |
| Selected site recovery | All 12 nodes at the selected site Up; other sites retain mixed health |
| All nodes unknown | Every node Unknown |
| All nodes unmanaged | Every node Unmanaged |
| Selected site changes each minute | Selected site cycles Up → Down → Up → Warning against UTC time |
| API unavailable | Query requests return HTTP 503; operator controls remain accessible |
| Authentication failure | Query requests return HTTP 401, even with correct API credentials; controls remain accessible |

Choose a scenario/site and select **Apply scenario**. The panel confirms the save; it does not directly call Argus. Allow Argus's configured polling interval to elapse. Alternatively, select **Settings → Integration → Sync now** in Argus, then refresh its dashboard/map. HTTP failures should record failed syncs while preserving cached inventory. Switch back to **Mixed health** when finished. Scenario choice survives service restart.

## Run separately

Python 3.10+ is sufficient; there are no third-party runtime dependencies. Create distinct reader/operator password files securely, then supply protected file paths, a valid certificate for the endpoint hostname, and its private key:

```sh
python3 simulator.py --port 5590 \
  --state-file /protected/runtime/state.json \
  --reader-password-file /protected/runtime/reader-password \
  --operator-password-file /protected/runtime/operator-password \
  --tls-cert /protected/runtime/server.crt \
  --tls-key /protected/runtime/server.key
```

The listener is fixed to `127.0.0.1`; use a separately approved private TLS-preserving route if remote access is needed. Use a persistent service manager rather than leaving a terminal process running. Fail closed if credential files or certificates are missing/invalid; do not bypass TLS validation in Argus.

Configure Argus's host-approved HTTPS origin, `SolarWinds__Username=sim-reader`, and `SolarWinds__PasswordFile=<reader password path>`. Save the full endpoint in Argus Settings and opt into polling with `SolarWinds__Enabled=true`:

```text
https://<approved-host>:<private-port>/SolarWinds/InformationService/v3/Json/Query
```

The endpoint accepts only a POST JSON object containing this query:

```sql
SELECT NodeID, Caption, IPAddress, Status, Vendor, MachineType, LastSync FROM Orion.Nodes
```

Both ordinary length-delimited bodies and bounded HTTP chunked bodies are supported, including .NET's streamed `JsonContent`. Requests are capped at 16 KiB. There are no Create/Update/Delete/Invoke upstream operations, Windows-integrated authentication, schema discovery, or arbitrary SWQL support.

## Test

From the repository root:

```sh
python3 -m unittest discover -s lab/swis-simulator -v
```

Tests cover stable synthetic inventory, site outage/recovery, durable validated scenario state, API authentication, operator separation, CSRF header enforcement, simulated failures, and the actual chunked transport shape used by .NET.

## Switching to real SolarWinds

Do not point real SolarWinds tests at the synthetic inventory database without a deliberate cleanup/migration plan. Argus retains missing upstream nodes, and a real SolarWinds instance could reuse the synthetic numeric IDs. Prefer a separate clean evaluation database for the first real integration test.

Back up SQL, keys and private configuration first. Disable polling before removing the simulator host override/allowlist and its reader credentials; configure the real approved origin, certificate trust and least-privilege SolarWinds account. Neither the operator login nor a synthetic successful import establishes real SolarWinds permissions/schema compatibility. Native deployment and real-instance acceptance remain separate gates.

# Argus architecture notes

## Purpose

Argus should simplify WAN status presentation by importing individual node status from SolarWinds and allowing Argus users to define the location groupings locally. This avoids requiring SolarWinds administrators to create and maintain complex SolarWinds groups just to support a user-facing dashboard.

## Core concepts

### SolarWinds node

A monitored object imported from SolarWinds. Argus should preserve the SolarWinds identity fields for traceability:

- SolarWinds node ID
- Caption/name
- IP address
- Status
- Vendor/model when available
- Last polled/last status change when available

### Argus node fields

Fields owned by Argus and safe to edit in Argus:

- Friendly display name
- Notes/description
- Location assignment
- Optional map/location metadata
- Tags or criticality in a future release

### Argus location

A WAN site grouping created and maintained in Argus. Locations own the rollup status shown on dashboards and maps.

Initial map behavior:

- Initial zoom level: 3
- Maximum zoom level: 8
- Location focus zoom: 8
- Leaflet-based offline map with local tile URL `/map-tiles/{z}/{x}/{y}.png`
- Marker clustering so broad zoom levels summarize nearby WAN locations and closer zoom levels split locations into individual markers
- Offline/local map assets only; no internet tile dependency

## Persistence model

Use SQL Server for production. The recommended pattern is a separate Argus database on the same SQL Server platform used by SolarWinds, not direct writes to the SolarWinds database.

`ConnectionStrings:DefaultConnection` or the protected `ConnectionStrings:DefaultConnectionFile` selects SQL Server behind `IArgusRepository`. Only Development permits an absent connection and an in-memory/demo fallback. Production fails startup without SQL and never seeds demo inventory. An explicit Development `Demo:SeedData=true` can seed a dedicated persistent review database.

Current tables/entities:

- SolarWindsNodes
- Locations
- NodeLocationAssignments
- NodeAnnotations
- Users
- Roles
- SyncRuns
- Settings

### Important persistence boundaries

- `SolarWindsNodes` stores imported SolarWinds-owned identity/status fields.
- `NodeAnnotations` stores Argus-owned friendly names and notes so SolarWinds refreshes do not overwrite local presentation fields.
- `NodeLocationAssignments` stores Argus-owned grouping, avoiding a dependency on SolarWinds groups.
- `Locations` stores location names, descriptions, status rollup membership, and latitude/longitude.
- `Roles` seeds Viewer, Location Manager, and Administrator application roles.
- `Settings` seeds map zoom defaults and SolarWinds integration placeholders.

Initial schema creation uses the controlled `--initialize-database` setup command, which creates an empty database schema and seeds reference roles/settings before runtime admission. Production startup does not create/patch schema. The package emits an EF-model SQL schema for DBA review. EnsureCreated is not an incremental upgrade engine: existing installations still need DBA-reviewed schema changes and backup/rollback, or a future versioned migration path.

## Authentication direction

Production targets IIS Windows Integrated Authentication. IIS/ANCM supplies the authenticated principal; request headers and Windows group role claims are not role authorities. Active stored users map to Viewer, Location Manager or Administrator on every request. Unknown/inactive identities are denied, without self-provisioning. Development alone registers cookie-based demo role sign-in. Native Windows/IIS acceptance remains a target-host verification gate; Linux tests verify application admission/role logic and controlled HTTP workflows, not a Windows token exchange.

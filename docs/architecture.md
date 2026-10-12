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
- `Roles` retains IDs 1/2/3 and seeds View, User, and Administrator application roles.
- `Settings` seeds map zoom defaults and SolarWinds integration placeholders.

Initial schema creation uses the controlled `--initialize-database` setup command, which creates an empty database schema and seeds reference roles/settings before runtime admission. Production startup does not create/patch schema. The package emits an EF-model SQL schema for DBA review. EnsureCreated is not an incremental upgrade engine. Existing installations apply the privileged, transactional, idempotent `docs/sql/002-credential-access.sql` plus scoped runtime grants with backup/rollback; runtime never patches an old schema.

## Credential authentication and directory admission

Production and Development use the same standalone credential login and cookie admission model; there is no role selector, Windows/header bypass or arbitrary LDAP self-provisioning. Local hashes use the ASP.NET Identity PasswordHasher. Every request revalidates active state, stored role ID and security stamp in SQL. Settings has searchable local/directory user management, profile/role activation controls and local password reset; Account has password change. The initial local admin is created only if missing, never reset/reactivated on restart.

Directory configuration and Data-Protection-encrypted bind credentials use Settings; keyrings persist outside app/source paths. The actual Microsoft LDAP connector enforces trusted LDAPS/StartTLS in Production, refuses referrals, bounds paged searches, maps stable IDs and authenticates only already-imported active identities. Imports start disabled View, preserve roles/activation and apply missing/disabled deactivation only after complete successful search. See [credential access](credential-access.md) for semantics, limits and operational boundaries. Native Windows/IIS and real enterprise AD acceptance remain pending target-host gates.

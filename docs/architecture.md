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
- Offline/local map assets only; no internet tile dependency

## Persistence direction

Use SQL Server for production. The recommended pattern is a separate Argus database on the same SQL Server platform used by SolarWinds, not direct writes to the SolarWinds database.

Suggested tables:

- SolarWindsNodes
- Locations
- NodeLocationAssignments
- NodeAnnotations
- LocationCoordinates
- Users
- Roles
- SyncRuns
- Settings

## Authentication direction

Argus will run in IIS on Windows Server. The preferred production direction is Windows Integrated Authentication or another internal SSO method, with application roles stored in Argus. Most users should be read-only Viewers; Location Managers can edit grouping/friendly fields; Administrators can manage integration and system settings.

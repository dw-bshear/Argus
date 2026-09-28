# SolarWinds integration plan

Argus should treat SolarWinds as the source of truth for monitored nodes and node status, while Argus owns user-facing groupings, friendly names, and map metadata.

## Imported fields

Initial imports should target:

- Node ID
- Caption/name
- IP address
- Status
- Vendor
- Machine type/model
- Last polled
- Custom properties that may help suggest groupings

## Grouping philosophy

Argus should not require SolarWinds groups. Instead:

1. Pull individual monitored nodes and statuses from SolarWinds.
2. Display imported nodes in an Argus inventory.
3. Allow Location Managers to create Argus locations.
4. Allow Location Managers to assign nodes to locations.
5. Roll up location health inside Argus.

## Future grouping assists

Argus can later suggest groupings based on:

- Hostname prefixes
- IP subnets
- SolarWinds custom properties
- Existing location fields
- Regex/pattern rules

## Status handling

The initial rollup contract is:

- Green: all assigned nodes up
- Yellow: some assigned nodes down but at least one node up
- Red: all assigned nodes down
- Unknown: no assigned nodes, stale API data, or insufficient status data

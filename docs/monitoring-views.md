# Dashboard and Map views

Configure the shared default banner under **Settings → General → Banners**. Manage dashboards under **Settings → Dashboards** and maps under **Settings → Maps**. Each view tab includes creation, editing, location selection, AD security-group visibility and per-view banner overrides. Login-default rule editors are not displayed in Settings; existing persisted rules remain unchanged. Offline tile management is under Maps. Installed defaults cannot be deleted; their names, locations, visibility and banner can be changed. Successful saves and validation errors retain the relevant tab.

## Dashboard switching

Choosing a Dashboard in the permitted-view dropdown opens it immediately without an Open button. A submit fallback is available only when JavaScript is disabled. The redundant Dashboard hero and aggregate Total/Assigned/Unassigned boxes are omitted; location cards, their health/count details and the status-sync timestamp remain. Map selection retains its existing Open button. Selection still uses the existing authorized GET route and per-kind remembered-view cookie.

## Dashboard location selection

Dashboard editors show individual location checkboxes when **All active locations, including future additions** is unchecked. The complete picker is hidden when that option is checked, both on initial load and while editing. Toggling it preserves the checked locations, including across a save/reload in all-locations mode. With the option off, saving no checked locations leaves that dashboard empty rather than falling back to all locations. Map editors retain their existing location selector.

## Restricting a map

Map grants are independent of Dashboard grants and ordinary Argus roles. Under **Settings → Maps**, edit each restricted map, clear **All signed-in users**, select its approved **AD security groups**, and save. Apply this to **Default Map** as well if it must be restricted; installed defaults initially allow all signed-in users. A map with neither Everyone nor group grants is administrator-only. Administrators retain access to every map.

Only permitted maps appear in the map selector. Users with no permitted maps have no Map menu item, and the Dashboard has no separate Open map shortcut. Direct map URLs and the location-data feed enforce the same permissions and server-side location scope; Dashboard access does not confer Map access. Existing live grants are not changed by presentation updates.

## Access boundary

- The top menu shows Dashboard or Map only when the signed-in user can open at least one view of that kind. It uses the same current native group-membership checks as the view routes. Administrators retain both links and administrator-only tools; Account and Sign out remain available to signed-in users. The Argus logo links to an accessible Dashboard, otherwise Map, otherwise Account. Hiding menu items does not replace direct-route/feed authorization.
- Administrators always see and can open **all** views. View grants do not grant administrator privileges.
- **All signed-in users** (stored as `Everyone`) means every authenticated, admitted Argus account, including local accounts—not anonymous access. New named views default to administrator-only visibility and no locations.
- AD group grants use canonical security-group SIDs previously validated under **Settings → User Management → Windows security groups**. This reuses the native domain group validator; these are not local application groups. Add/validate a group there before selecting it for a view. Configuring its admission role also affects Windows sign-in.
- Native membership is checked through the verified Windows token's `IsInGroup` delegate on each request, including deny-only-aware native checks. Cookie claims, usernames and local role names do not establish AD membership. A local recovery user receives no AD memberships. AD membership changes may need a Windows token refresh.
- Admission groups and view grants are distinct: removing an admission mapping prevents admission through that mapping, but does not erase its saved view grants. A user still admitted through another mapping can continue to use a view if their native token still belongs to the view's saved AD group. Remove the view grant as well when revoking that view access. Retained groups without an admission mapping are labelled by SID in Settings. They can still be removed independently without blocking unrelated forms.
- Explicit `?view=<id>` requests never fall back when the view is missing or unauthorized. Dashboard, Map and `/api/map/locations` authorize server-side, before building responses. The feed accepts only **Map** IDs and filters by stable persisted location IDs, including names, descriptions, coordinates and down-node names. Dashboard work-queue counts are scoped to selected locations; administrators retain the legacy global work queue for all-location views.
- There are currently no ordinary-user location-detail routes. `/Inventory`, legacy `/Locations` and `/Nodes`, and the SolarWinds node redirect remain administrator-only; view grants do not unlock these routes. Future detail/data endpoints must resolve and apply the same view scope before returning data.
- Basemap source/archive endpoints contain shared offline geographic data, not location/node inventory; their existing authenticated boundary is unchanged.

## Defaults and selection

Dashboard and Map have separate ordered AD group default lists. Lower priority numbers win; equal numbers preserve displayed row order. For a fresh selection:

1. Use the first matching group rule whose target is accessible and of the correct kind.
2. Otherwise use the installed default **only if accessible**.
3. Otherwise choose the first accessible view ordered by name (ordinal), then stable ID.
4. With no accessible view, deny access; never open an unauthorized default.

Each kind has a separate session cookie containing only its selected view ID. Sign-out, the Windows sign-in entry point and successful local sign-in clear both selections so the next landing uses configured defaults rather than a previous login's choices. Membership/visibility is rechecked on every request; the cookie grants nothing. An inaccessible/deleted remembered selection is discarded and the authorized default algorithm runs. Explicit invalid IDs still deny. Map markup carries the selected ID into asynchronous feed requests, preventing a second tab's remembered selection from changing an already rendered map's data scope.

## Banners

The global banner is off initially. Enable it, set plain text (up to 240 characters), and choose background/text colors from the basic palette. Every view inherits it unless configured with a custom banner; a disabled custom banner explicitly hides the global banner on that view. Preview updates without saving. Choose contrasting colors.

The marking spans the viewport under the menu. The combined menu/banner stays visible while scrolling Dashboard and Map. Settings, inventory, login and other pages do not show a marking. Text is HTML-encoded, and colors are allowlisted.

**A banner is a display marking only. It is not certification, an authorization boundary or a statement of compliance.**

## Persistence and upgrade

No schema/grant change is required. Existing installations with no monitoring configuration expose **Default Dashboard** and **Default Map**, with Everyone and All active locations enabled, preserving their current location content and access. Administrators should explicitly restrict these defaults when introducing restricted views. All active locations includes future active locations; disable it to use only selected IDs. Disabled locations remain selectable for later re-enablement but are never displayed while disabled.

Defaults are synthesized deterministically until the first successful monitoring save. That save installs the complete configuration durably; unrelated Settings saves do not initialize or modify it. Metadata (`Monitoring:Configuration`) and individual `Monitoring:View:<id>` JSON records have schema version 1, size/cap validation and a shared revision. Save uses a process gate plus a serializable transaction on relational providers, checks a persisted active administrator and the posted revision, and updates all affected rows atomically. Stale forms must reload. Deletion clears row values, respecting runtime Settings SELECT/INSERT/UPDATE permissions without DELETE. Back up Settings with the database. Invalid persisted configuration fails closed instead of silently granting default access.

If metadata is missing but any persisted view records remain (including deletion tombstones), reads fail closed for administrator review. Restore the complete monitoring Settings snapshot; incomplete persisted state never reinstates unrestricted installation defaults.

Bounds: 32 total views, 32 combined default rules, 100 AD groups and 400 selected location IDs per view, and 4000 UTF-16 characters per persisted record. The serialized-record bound can be reached before an individual list cap. New group SIDs must be validated under User Management. Already persisted SIDs remain recognized when editing independent sections, so removing an admission mapping does not lock view-grant cleanup or unrelated banner forms.

## Verification

- `dotnet test Argus.sln`: domain, validation, page boundaries, synthetic native-token routed HTTP, and existing regression tests.
- `node tools/test-monitoring-views.cjs`: shipped live-preview controller.
- `python3 tools/test-monitoring-views.py`: starts/stops the actual application on a random loopback port, using disposable Development/InMemory state and temporary external keys/maps. Exercises real login, Razor binding, antiforgery, independent forms, view CRUD, readback, encoded banners, static assets, location scoping, selected map feed, direct URL/data denial, admin-all access, stale revisions and invalid palette rejection. Never targets the persistent lab.

- Optional browser gate: set `ARGUS_TEST_CHROME` to a working Chromium executable and `ARGUS_TEST_ARTIFACT_DIR` to an external screenshot directory, then run the same Python harness. It passes only disposable fixture authentication to the browser and checks desktop/mobile banner geometry, scroll visibility, overflow and live preview. A successful HTTP harness alone is not visual verification.

Portable tests do not establish native Windows/IIS/Kerberos/AD group classification or SQL Server transaction/least-privilege acceptance. Run these target gates separately against an explicitly disposable environment before deployment. No existing lab service is restarted by these tests.

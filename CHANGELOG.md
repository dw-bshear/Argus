# Argus changelog

Argus uses MAJOR.MINOR.PATCH. See the versioning policy in README.md.

## Unreleased

- Apply the owner-selected Apache-2.0 project-code license, retain third-party terms, and record owner-approved redistribution/provenance of the AI-generated branding without asserting copyrightability or trademark rights.
- Remove the shared Development administrator bootstrap password. Fresh web startup in every environment requires explicit initial-password provisioning; interactive database setup and preservation of existing accounts remain unchanged. Review already-provisioned preview accounts separately.
- Generalize installation-specific lab/provenance documentation, require protected explicit administrator input for disposable HTTP probes, and document source-publication/security-reporting gates without claiming target deployment acceptance or redistribution rights.
- Open permitted dashboards immediately on dropdown selection, remove the redundant Dashboard hero/count boxes and Open map shortcut, and show navigation only for accessible view types.
- Show one concise description for each access level in User Management; View and User currently share permitted-view portal access, while Administrator retains management access.
- Remove Login defaults editors from Dashboard/Map Settings without deleting existing persisted rules. Preserve independent per-map AD-group visibility and direct-route/location-feed authorization.
- Known unresolved: markers can drift while panning at the fully zoomed-out setting (reported zoom level 0) and realign after zooming. No verified fix is included in this source update.
- Use individual location checkboxes in Dashboard editors, shown only when all-locations mode is off. Preserve explicit selections across toggles and save/reload; keep Map selection and server-side scoping unchanged.
- Simplify all Settings tabs to controls and concise status/warnings. Keep three short access descriptions visible in User Management; move other optional setup/visibility explanations into closed Help disclosures and collapse sync history into an on-demand table. Preserve existing form fields, handlers, permissions and saved values.
- Replace LDAP sign-in/import with automatic native Windows/IIS authentication and explicit domain security-group role mappings; resolve the highest matching role each request, deny unmatched users without provisioning, and key Windows users by SID without linking existing accounts by username/email.
- Keep separate local recovery login and a signed-out landing page; preserve retired Directory accounts/history as read-only and unavailable for sign-in. Windows roles are group-managed; profile edits and local enable/disable remain available.
- Order Settings tabs General, Dashboards, Maps, Integration, User Management; keep shared Banners in General, give each view kind its own management tab, and retain the relevant tab after saves and validation errors. Offline map data controls are under Maps.
- Show Windows host availability in General and group-mapping controls under User Management, with native Windows/Kerberos/NTLM/browser acceptance explicitly separate from Linux tests.
- Add administrator-only, host-approved SQL connection testing and protected-file Save for restart controls, with schema/runtime readiness checks and explicit no-migration/no-live-switch behavior.
- Make gMSA support explicit in the Windows service identity SQL option, with contextual host/DBA setup guidance, disabled SQL credential inputs in integrated mode and native Windows acceptance boundaries. Preserve existing authentication values and connection-staging safeguards; do not change host identities or the current SQL connection from this UI update.
- Make Node Inventory administrator-only and combine location status and edit controls in a single-column list with location creation first.
- Preserve per-location dashboard health/counts and show only the last completed successful status-sync timestamp, preserving it across failed attempts.
- Prompt for a masked initial administrator password and confirmation during first-time database setup, retaining `admin` as the username. Reject invalid/mismatched input, preserve existing administrator credentials without prompting, and retain protected-file provisioning for unattended setup.

## 1.1.0

- Correct map opening/framing and prevent repeated world geography.
- Add a Friendly Name column after Display name in Network Inventory, with Unassigned for names not configured.
- Separate integration settings and actions for clearer button spacing.
- Move Directory / LDAP settings into General.
- Add a top-level Create local user button and visible access-level guidance in User Management.
- Add combinable Role, Source, and Status user filters alongside search.
- Leave the dashboard unchanged.

## 1.0.0

- Establish the existing testing/evaluation build as the versioned baseline.
- Use one product version for application assembly metadata, Windows package names, and package manifests.
- Preserve the existing functionality and testing/evaluation status; this baseline does not claim production or native Windows/IIS acceptance.

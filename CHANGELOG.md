# Argus changelog

Argus uses MAJOR.MINOR.PATCH. See the versioning policy in README.md.

## Unreleased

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

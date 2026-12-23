# Native Windows authentication and security-group access

## Supported boundary

Argus uses native Windows Server/IIS **in-process** authentication for domain browser sign-in, with explicit domain security-group mappings for application admission. This is not LDAP password login, directory import, Linux Negotiate, or a trusted-header scheme. Linux supports local login only. Existing LDAP settings are inert and are not read for authentication; existing Directory accounts and their history remain stored but cannot sign in.

`Authentication:WindowsEnabled` defaults to **true on Windows** and **false on Linux**. Set `Authentication__WindowsEnabled=false` at the host to turn off Windows sign-in intentionally. A true setting on Linux does not supply native Windows authentication. General Settings reports host availability, not proof of a Kerberos ticket or successful browser SSO.

## IIS and domain prerequisites

1. Use the intended domain-connected Windows Server, matching ASP.NET Core Hosting Bundle, an x64 single-worker IIS app pool and the SDK-generated in-process `web.config`. Do not expose a separate Kestrel listener as a Windows identity ingress.
2. Install the IIS Windows Authentication role service. Enable **both Anonymous Authentication and Windows Authentication** for the Argus application. Anonymous transport is intentional: `/LocalLogin`, `/SignedOut` and the app's admission decisions must remain reachable without an IIS-wide challenge. Do **not** copy an all-Windows-only site's instruction to disable anonymous access.
3. The app sets `AutomaticAuthentication=false` on `IISServerOptions`, explicitly requests the native Windows scheme and converts only an authenticated, verified `WindowsPrincipal`. Do not re-enable automatic principal assignment or substitute a forwarded username, process identity, arbitrary claims identity or cookie for a verified native principal. Microsoft's [IIS in-process options](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/in-process-hosting?view=aspnetcore-9.0#application-configuration) describe the explicit-authentication behavior; [Windows authentication guidance](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/windowsauth?view=aspnetcore-9.0) supplies the underlying hosting constraints. Argus deliberately retains anonymous transport for its separate recovery lane.
4. Require trusted HTTPS using the **direct intranet host name** users will actually visit. Have the domain/IIS administrator verify the HTTP service principal name (SPN) is registered exactly once to the identity selected by the deployment's IIS Kerberos configuration. Do not blindly register duplicate SPNs or change kernel-mode/app-pool credential settings to suppress errors. Confirm domain trust, DNS, time synchronization and approved domain-controller connectivity.
5. Approve that exact host in the managed browser's intranet zone/Windows integrated sign-in policy. A browser outside the accepted domain/policy may prompt or fail rather than silently sign in. Direct host SPN/browser zone/domain acceptance is mandatory for the intended SSO experience.
6. **Tailscale** connectivity does not supply a Windows identity. Do not trust identity headers or call a proxy-preview local login a Windows SSO test. A TCP pass-through preserves the transport but still needs the correct IIS/domain, HTTPS hostname, SPN and browser configuration; an HTTP reverse proxy introduces additional integrated-authentication connection/delegation constraints. Direct domain-reachable routing to IIS is the supported acceptance baseline. Merely being connected through Tailscale does not establish SSO.

IIS/provider and domain policy determine Kerberos versus NTLM behavior. This app does not prove Kerberos by seeing a successful Windows login. Validate actual tickets on the target and apply the organization's NTLM policy; if NTLM is forbidden, a successful fallback is not acceptance. See Microsoft's [IIS Kerberos troubleshooting](https://learn.microsoft.com/en-us/troubleshoot/developer/webapps/iis/www-authentication-authorization/troubleshoot-kerberos-failures-ie).

## Map domain security groups

First verify a password-backed local recovery administrator at `/LocalLogin`. Keep at least one enabled and test its password before changing Windows mappings or IIS policy.

In **Settings → User Management → Windows security-group access**, enter `DOMAIN\group` or a domain security-group SID and select:

| Role ID | Access level |
| --- | --- |
| 1 | View |
| 2 | User |
| 3 | Administrator |

The Windows server resolves the group and stores its SID, not a mutable name as the admission key. Only domain `S-1-5-21-...` group SIDs are allowed. Native `LookupAccountSid` validation requires `SidTypeGroup` or `SidTypeAlias`; user SIDs, unresolved identities, well-known and built-in groups are rejected. A display name or SID-shaped string alone is not validation. Microsoft documents the [LookupAccountSid account-type output](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-lookupaccountsidw) and [SID_NAME_USE values](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ne-winnt-sid_name_use). Group lookup must be exercised on the intended Windows domain target.

Each mapping is one existing `Settings` row: `Settings.Key="Windows:Group:<SID>"`, with JSONValue containing `Sid`, `Name` and `RoleId`. No new DDL/schema migration is required for mappings. Existing installations still need the documented credential schema/runtime grants if not previously applied. Add/remove actions are independent antiforgery-protected POSTs returning to `#settings-users`. To change a mapping's role, remove it and add the same group with the intended role.

Removing a mapping clears its value rather than deleting the Settings row. Empty values are revoked grants, ignored before the 100-active-mapping bound; adding the same SID again updates that existing row. This preserves the existing SELECT/INSERT/UPDATE-only runtime Settings permissions without granting DELETE. No live schema/grant provisioning is needed for this feature.

## Admission and identity lifecycle

- Windows group membership is resolved from the verified native identity and compared with the latest stored mappings **on every request**. The highest role among matching groups wins (Administrator > User > View). No match means denied access and **no user creation**.
- A permitted first sign-in provisions a Windows-sourced user keyed by the **Windows user SID**. Name/email are not identity keys. A matching local or retired LDAP username never automatically links, converts or overwrites that account; resolve collisions explicitly rather than granting inherited access.
- No application cookie is issued for Windows SSO. Removing a group mapping or disabling a Windows app account affects the next request, without waiting for a cookie expiry. Domain membership changes may require the user's Windows token/tickets to be refreshed; do not promise instantaneous AD token revocation.
- Windows users have group-managed roles. User Management permits profile (display name/email) edits and local enabled/disabled control, not a manual Windows role override. The stored/listed role is not an independent grant.
- Directory-source rows are retired, read-only and unavailable for login. Do not delete their history or reinterpret them as Windows/local accounts. Old LDAP configuration and secrets are not used for sign-in or admission.
- Local recovery users remain password-backed and separate. Keep the last active password-backed local administrator; Windows Administrator mappings are not a substitute for recovery credentials.

## Login, local recovery and sign-out

`/Login` automatically challenges the native scheme on a supported Windows/IIS host; it is not a username/password form. Without host support (including Linux) it redirects to `/LocalLogin`. The separate `/LocalLogin` form authenticates **Local** accounts only and uses database-revalidated application cookies. It does not bind LDAP passwords or convert a successful Windows account into a cookie session.

Sign-out lands on `/SignedOut` to avoid immediate automatic re-entry. Windows sign-out does not end the workstation's domain session or erase its tickets; returning intentionally to `/Login` can authenticate the same Windows user again. See [credential and recovery controls](credential-access.md).

## Target acceptance — not established by Linux tests

- [ ] With anonymous and Windows enabled, mapped domain users enter automatically through the direct HTTPS intranet name, without a local password form.
- [ ] Capture actual Kerberos ticket/SPN evidence; test the approved NTLM allow/deny policy, managed browser zone and trusted-domain behavior. Do not label NTLM or a local cookie as Kerberos.
- [ ] Resolve a domain group by name and SID; reject a user SID, built-in/well-known group, malformed SID and unresolved group. Check nested/domain membership behavior required by the site.
- [ ] Unknown/no-matching-group users are denied with no user row; matching users receive the highest mapped role. Verify View/User cannot reach administrator GET/POST/API routes.
- [ ] Remove/reduce a mapping and disable an app account; confirm the next native request loses the former access. Test domain membership refresh separately with a fresh token.
- [ ] Confirm user-SID continuity across a rename and no account linking to an existing local/LDAP username; preserve old records and history.
- [ ] Verify Windows roles cannot be changed through a forged edit POST; display/email edits and app enable/disable still work.
- [ ] Confirm `/LocalLogin` and recovery administrator work with Windows sign-in disabled/unavailable and in a browser without domain credentials. Retired Directory accounts cannot sign in.
- [ ] Confirm one-click sign-out reaches `/SignedOut` without a challenge loop; intentional sign-in returns through `/Login`.

Portable source/service/HTTP tests cannot establish native Windows group lookup, Kerberos/NTLM policy, IIS challenges, SPN registration, browser SSO or operational-domain acceptance. Record those results on the target before promotion.

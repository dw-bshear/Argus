# Publication readiness

This checklist separates publishing source from accepting an operational deployment. A checklist entry is not evidence that the gate has passed. Do not change repository visibility, rewrite history, remove external records or claim redistribution rights solely because the source builds.

## Current source and credentials

- [ ] Identify the exact candidate commit and verify a clean tracked-tree inventory.
- [ ] Verify fresh startup has no shared/default administrator credential in any environment; explicit setup prompts and existing-account preservation must still work.
- [ ] Review existing Development installations separately for retained preview credentials. Source cleanup does not change an existing account.
- [ ] Scan the current tracked tree and all intended branches/tags/history with a redacted secret scanner and manually review executable defaults, connection strings, private paths, internal addresses, customer information and documentation.
- [ ] Keep synthetic test/demo data labeled as such. Do not silently treat a private-address literal as either proven customer data or proven harmless data without tracing its origin.
- [ ] Exclude runtime databases, keyrings, credentials, private certificate material, map/customer data, private backups and assessment raw evidence from source, packages and web-root assets.

## History and external GitHub surfaces

- [ ] Obtain explicit approval for any history rewrite. Preserve an access-controlled backup outside the repository; never push backup refs to the publication remote.
- [ ] Resolve contributor-contact metadata and personal-path disclosures for every intended publication ref. Current-file edits, mailmaps and new Git configuration do not remove old commit values.
- [ ] Inventory all open/closed issues and comments, pull-request/review content, attachments, discussions, Actions runs/logs/artifacts, releases/assets, packages, Pages and deployment metadata that are available. Record unavailable/expired content as a scope gap, not a clean scan.
- [ ] Sanitize or remove only specifically identified sensitive external records with owner authorization; preserve useful non-sensitive development history.
- [ ] Check whether old commits remain accessible through pull-request refs, forks, caches, tags or attachments after any rewrite. Coordinate provider-side removal when actual sensitive data requires it; a force-push alone is not a global deletion guarantee.

## Rights and policy

The current repository owner has selected the root Apache-2.0 license for Argus-authored code and approved public redistribution of the supplied generative-AI branding. See the root README and THIRD-PARTY-NOTICES.md for scope; these approvals do not replace the third-party checks below or authorize a visibility change.

- [ ] The repository owner explicitly chooses a project license for code they have the right to license. Until a project-level license is approved and added, do not describe the code as open source or imply a reuse grant.
- [ ] Retain third-party licenses, copyright notices and required attribution for vendored libraries, fonts/glyphs, sprites and other assets; a project license does not override those terms.
- [ ] Confirm public redistribution permission for supplied branding/artwork. Remove or replace unapproved assets from the publication set rather than asserting ownership without evidence; assess historical copies as well.
- [ ] Review [SECURITY.md](../SECURITY.md), configure an actual confidential reporting channel as available, and avoid publishing sensitive security evidence in public issues.

## Verification and publication

- [ ] Run the complete .NET suite, portable publication checks, affected real HTTP/terminal probes and the final current/history secret scan against the same immutable candidate.
- [ ] Verify public-contribution workflows run on isolated hosted runners with read-only source access and no lab credentials, deployment privileges or internal-network access.
- [ ] Independently review the final source/history/surface findings and document unresolved gates without treating scanner silence as certification.
- [ ] Obtain a separate owner decision to change repository visibility. Cleanup work by itself is not permission to make the repository public.

## Separate release/deployment gates

Real SolarWinds permissions/schema/certificate behavior, native IIS/domain/Kerberos/NTLM acceptance, actual SQL grants and upgrade/restore procedures, offline tile coverage and final release-package byte inspection remain separate gates. They must not be marked complete solely because a repository is ready to share. Preserve known limitations and evaluation status in the README and release notes.

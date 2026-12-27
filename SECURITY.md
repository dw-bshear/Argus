# Security

## Reporting a vulnerability

Do not put passwords, tokens, connection strings, customer information, internal addresses, authentication cookies, database exports or exploit details in public issues, pull requests, Actions output or attachments.

Use GitHub's **Security → Report a vulnerability** option for a private report when that option is available on this repository. If no confidential reporting option is shown, contact the repository owner through a privately agreed channel. If you do not yet have such a channel, request private contact without including the vulnerability details. This document does not claim that private reporting is enabled or that a public issue is confidential.

Include the affected commit/version, a minimal reproduction using synthetic data, expected/actual behavior and the relevant permission boundary. Do not test systems you are not authorized to assess. Do not attach operational databases, keyrings or protected runtime configuration. Coordinate disclosure privately before sharing security-sensitive details publicly.

## Automated source analysis

The [CodeQL workflow](.github/workflows/codeql.yml) runs GitHub's `security-extended` query suite for C#, JavaScript/TypeScript, Python and GitHub Actions. It runs on pushes and pull requests targeting `main`, weekly on Tuesday at 04:23 UTC, and on manual dispatch. The C# job uses `global.json`, locked dependency restore and an explicit fresh Release build of `Argus.sln`; interpreted-language jobs do not build or run the application.

Actions are pinned to commit IDs, and `tools: linked` selects the CodeQL bundle linked to the pinned action. Jobs use standard GitHub-hosted Ubuntu runners without lab credentials or internal-network access. Results are uploaded to **Security → Code scanning** with a separate category per language. Scanner/build/upload failures fail the workflow; findings form a report-only baseline for triage, not an automatically enabled severity-based merge policy. No findings are automatically dismissed or suppressed.

This configuration does not upload CodeQL databases or create additional Actions artifact archives. It leaves the existing functional tests and Gitleaks checks in place. CodeQL coverage does not include standalone PowerShell or SQL scripts, dependency-advisory analysis or deployment-specific security acceptance. A passing analysis job means the analysis completed, not that the application is vulnerability-free.

## Support and verification boundaries

Argus is an evaluation build. A public source repository, a successful scanner run or passing portable tests is not a production-security certification or a promise of support for every historical version. Report against the current development branch or identify the exact older release affected.

Native Windows Server/IIS authentication, domain policy, target SQL permissions, real SolarWinds integration, upgrade/recovery and actual offline tile coverage require deployment-specific acceptance. See [the README](README.md), [credential handling](docs/credential-access.md), [Windows deployment](docs/windows-server-iis.md) and [publication gates](docs/publication-readiness.md).

## Credentials and deployment

There is no shared administrator bootstrap password, including in Development. Use unique initial-password provisioning outside the repository. Interactive database setup masks password entry; ordinary web startup does not prompt. Existing administrator credentials are never reset by startup, so removing a source default does not rotate credentials in an already-provisioned installation.

Keep SQL/SWIS passwords, Data Protection keys, certificates/private keys and simulator operator files outside the checkout and web root with explicit owner/service ACLs. Do not commit runtime map/customer data or enable request-body/provider logging that captures secrets. Use placeholder/example domains in public reproductions and verify that archives and screenshots contain no operational information.

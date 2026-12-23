# SQL connection settings

Administrators can open **Settings → General → SQL Server** to inspect the active server/database, test a proposed connection, and save a tested connection for the next application restart. Settings tabs are ordered **General → Dashboards → Maps → Integration → User Management**, with General selected by default. Existing section links and form-error panel selection are retained.

## What the controls do

- Enter SQL server/instance, database and authentication method. SQL authentication requires a username and password. **Windows service identity (including gMSA)** uses the **application service identity**, not the administrator's browser identity. The stored authentication value remains `Windows` for compatibility with existing integrated connections.
- SQL transport encryption is required. Trust server certificate is a separate explicit option for approved private/self-signed environments; it is not the default for a new configuration. Prefer a trusted server certificate.
- Blank SQL password reuses a saved password only for the same server, exact database name and exact SQL username. Re-enter it when changing any of those values. Passwords are never populated back into the form.
- **Test connection** opens the proposed connection without changing the running connection or saving configuration. It checks expected Argus table/column types, nullability and configured lengths/precision; required runtime grants; initialized reference roles; and an active password-backed local recovery administrator. Retired LDAP secrets are not read or required by the Windows authentication implementation.
- Setup/database-owner/SQL administrator identities are rejected as runtime candidates. The test is not a schema installer, migration, grant-management tool, proof of every enterprise SQL policy, or a guarantee that the operator knows a target user's password.
- **Save for restart** repeats the checks. Only a successful test can replace the configured connection file. A protected `.previous` backup is created alongside it, and the page distinguishes the still-active connection from saved settings pending restart.
- Saving **does not** restart the application, copy inventory, migrate accounts/settings, create a database, alter SQL users/logins or change the live connection. A controlled app-pool/service restart is required to load the saved connection.
- The target database has its own accounts/passwords and application state. Confirm recovery access and retain the matching keyring before switching. Existing cookies are revalidated against the target database after restart.

## Use a gMSA for SQL access

This is the Windows integrated-security path, not a separate SQL authentication protocol. Argus does not retrieve, store or ask for a gMSA password, impersonate a typed account, or change the host's service identity. The SQL username/password controls are hidden and disabled when Windows service identity is selected; the server-side builder also omits SQL credentials in integrated mode, even if fields are posted manually.

1. Have the domain/server administrators provision an approved gMSA (for example `DOMAIN\ArgusSvc$`) and authorize the Windows Server host to retrieve its managed credentials. Verify the account is usable on that host using the approved AD administration procedure.
2. Configure the Argus IIS application pool or Windows service to run as that gMSA through the host's approved management tools. Do not enter a password in Argus. Preserve read/execute access to the app, access to the protected connection file, and required write access to the persistent keyring and enabled offline-map imports. Do not grant write access to the entire published site.
3. Have the DBA provision the gMSA's Windows login and user in the initialized Argus database, with membership in the application-specific `argus_runtime` database role. Do not grant `sysadmin`, `db_owner` or schema-creation rights. Preserve a usable Argus local recovery administrator; that app account is separate from the SQL service identity.
4. Approve the exact SQL server/instance on the host, configure SQL TLS trust and any required DNS/SPN/Kerberos infrastructure, and start Argus under the new identity. The existing connection must remain usable during a staged change; coordinate the host and SQL changes rather than locking the app out of its current database.
5. In **Settings → General → SQL Server**, select **Windows service identity (including gMSA)**. Expand **SQL help** for a brief identity reminder; this document holds the full setup checklist. Enter only server/database and certificate options, then **Test connection** and **Save for restart**. Testing uses the identity running Argus at that moment, not an intended future account.
6. Restart through the approved host workflow. Confirm the active target, actual SQL login identity and least-privilege application operations, then verify after another app-pool recycle/service restart. Preserve rollback access to the previous identity/configuration and matching keyring.

The integrated connection contains `Integrated Security=True` and no `User ID` or `Password`; transport encryption stays required. Existing SQL-authentication credentials can remain in protected rollback backups and must retain their ACLs. Selecting this option does not convert or delete a SQL login. SQL service identity and Argus browser Windows sign-in/group admission are independent configuration choices.

Native gMSA hosting requires an appropriately configured Windows/AD environment. The Linux review host displays this boundary and does not claim native gMSA authentication. Portable tests prove connection construction, credential omission, host-approval enforcement, staging and UI behavior, not actual AD credential retrieval or SQL integrated authentication.

Microsoft references: [gMSA management and supported IIS application pools](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/manage/group-managed-service-accounts/group-managed-service-accounts/manage-group-managed-service-accounts), [SqlClient Windows authentication](https://learn.microsoft.com/en-us/sql/connect/ado-net/connection-string-syntax?view=sql-server-ver17).

## Host prerequisites and approval boundary

Settings saves to the existing `ConnectionStrings:DefaultConnectionFile` source; it does not introduce another configuration store or put connection credentials in Argus SQL. The file and its parent directory must be outside the published site/source repository, non-symlink at the final file, and private to the app service and approved recovery administrators. The service needs read and modify/create/replace permission there. Inline-only `ConnectionStrings:DefaultConnection` still works, but saving from Settings stays disabled until an external connection file is configured.

The connection file contains SQL credentials when SQL authentication is used. Protect **both it and its backups** with host ACLs/encrypted storage and include them in protected backups. On Linux new/replacement files are mode 0600. On Windows use a dedicated directory with explicit service/recovery-administrator ACLs; replacement retains existing file metadata or fails rather than ignoring metadata errors. Windows/IIS ACL and integrated-auth acceptance must be checked on the native target.

The active SQL server is automatically approved. Other destinations must be explicitly added to host-owned configuration as exact server/instance values, for example:

```text
Database__ApprovedServers__0=sql.example.com
Database__ApprovedServers__1=sql.example.com,1433
```

Use only the entries actually needed; aliases, named instances and ports are distinct approval values. A browser administrator cannot expand this allowlist. This protects the application service's database credentials/Windows identity from being sent to an arbitrary browser-supplied SQL destination. A new host approval requires the normal host configuration/restart workflow.

Use a separate initialized Argus database and the versioned least-privilege [runtime grants](sql/002-runtime-grants.sql). Schema creation and upgrades remain setup/DBA operations. There is no grant to create databases or alter schema in the Settings workflow.

## Application and recovery procedure

1. Back up the current database, keyring and private server configuration.
2. Initialize/upgrade the target separately and provision its runtime identity/grants and a usable local recovery administrator.
3. Approve the exact SQL destination on the host if it differs from the active one.
4. Test the proposed connection, then select **Save for restart**. Verify the saved target and pending-restart message; the active database must still show the original one.
5. Restart through the approved IIS/service process and verify the active target, login and required data. Saving alone is not verification of a completed switch.
6. If recovery is needed, stop the app, restore the known-good protected connection-file backup through a host/DBA operation, and restart. Do not restore an entire database merely to undo a connection setting.

If the database is unavailable, Settings itself may be unavailable because authentication and application state are database-backed. Keep host-side access to the connection file and its backups; the web form is not an out-of-band recovery console.

## Verification boundary

Unit tests cover administrator checks, target approval, secret reuse/redaction, no-write testing, failed-test save prevention, backup/file permissions, pending state and reload behavior. A disposable real SQL Server/HTTPS browser exercise verifies successful read-only testing, rejected credentials/schema/privileged identities, actual staged file persistence, and loading a different initialized database only after restarting that disposable app. Native Windows integrated authentication, target filesystem ACL behavior and IIS restart acceptance remain target-environment gates.

-- Privileged, controlled setup only. Back up and select the intended Argus database first.
-- Stop app workers during upgrade. Never run with the runtime SQL identity.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL OR OBJECT_ID(N'dbo.Roles', N'U') IS NULL
    THROW 51000, 'Initialize the base Argus schema before applying upgrade 002.', 1;
IF OBJECT_ID(N'dbo.ArgusSchemaVersions', N'U') IS NULL
    CREATE TABLE dbo.ArgusSchemaVersions (Version int NOT NULL PRIMARY KEY, AppliedUtc datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET());
IF NOT EXISTS (SELECT 1 FROM dbo.ArgusSchemaVersions WHERE Version = 2)
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.Users GROUP BY UPPER(LTRIM(RTRIM(UserKey))) HAVING COUNT(*) > 1)
        THROW 51001, 'Duplicate normalized usernames require DBA review; no users were changed.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Roles WHERE Id NOT IN (1, 2, 3))
        THROW 51002, 'Unexpected role IDs require DBA review; no roles were changed.', 1;
    IF COL_LENGTH('dbo.Users', 'NormalizedUsername') IS NULL
    BEGIN
        ALTER TABLE dbo.Users ADD NormalizedUsername nvarchar(256) NOT NULL CONSTRAINT DF_Users_NormalizedUsername DEFAULT N'';
        EXEC(N'UPDATE dbo.Users SET NormalizedUsername = UPPER(LTRIM(RTRIM(UserKey)))');
    END;
    IF COL_LENGTH('dbo.Users', 'Source') IS NULL
        ALTER TABLE dbo.Users ADD Source nvarchar(32) NOT NULL CONSTRAINT DF_Users_Source DEFAULT N'Local';
    IF COL_LENGTH('dbo.Users', 'PasswordHash') IS NULL
        ALTER TABLE dbo.Users ADD PasswordHash nvarchar(1024) NULL;
    IF COL_LENGTH('dbo.Users', 'SecurityStamp') IS NULL
        ALTER TABLE dbo.Users ADD SecurityStamp nvarchar(64) NOT NULL CONSTRAINT DF_Users_SecurityStamp DEFAULT CONVERT(nvarchar(64), NEWID());
    IF COL_LENGTH('dbo.Users', 'FailedLoginCount') IS NULL
        ALTER TABLE dbo.Users ADD FailedLoginCount int NOT NULL CONSTRAINT DF_Users_FailedLoginCount DEFAULT 0;
    IF COL_LENGTH('dbo.Users', 'LockoutUntilUtc') IS NULL
        ALTER TABLE dbo.Users ADD LockoutUntilUtc datetimeoffset NULL;
    IF COL_LENGTH('dbo.Users', 'DirectorySourceId') IS NULL
        ALTER TABLE dbo.Users ADD DirectorySourceId nvarchar(64) NULL;
    IF COL_LENGTH('dbo.Users', 'DirectoryObjectId') IS NULL
        ALTER TABLE dbo.Users ADD DirectoryObjectId nvarchar(256) NULL;
    IF COL_LENGTH('dbo.Users', 'DirectoryDn') IS NULL
        ALTER TABLE dbo.Users ADD DirectoryDn nvarchar(2048) NULL;
    IF COL_LENGTH('dbo.Users', 'DirectoryUpn') IS NULL
        ALTER TABLE dbo.Users ADD DirectoryUpn nvarchar(256) NULL;
    IF COL_LENGTH('dbo.Users', 'DirectoryDisabled') IS NULL
        ALTER TABLE dbo.Users ADD DirectoryDisabled bit NOT NULL CONSTRAINT DF_Users_DirectoryDisabled DEFAULT 0;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Users') AND name = 'IX_Users_NormalizedUsername')
        EXEC(N'CREATE UNIQUE INDEX IX_Users_NormalizedUsername ON dbo.Users(NormalizedUsername)');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Users') AND name = 'IX_Users_DirectorySourceId_DirectoryObjectId')
        EXEC(N'CREATE UNIQUE INDEX IX_Users_DirectorySourceId_DirectoryObjectId ON dbo.Users(DirectorySourceId,DirectoryObjectId) WHERE DirectorySourceId IS NOT NULL AND DirectoryObjectId IS NOT NULL');
    -- Role IDs and Users.RoleId assignments remain unchanged.
    UPDATE dbo.Roles SET Name=N'View', CanManageLocations=0, CanManageSettings=0 WHERE Id=1;
    UPDATE dbo.Roles SET Name=N'User', CanManageLocations=1, CanManageSettings=0 WHERE Id=2;
    UPDATE dbo.Roles SET Name=N'Administrator', CanManageLocations=1, CanManageSettings=1 WHERE Id=3;
    INSERT dbo.ArgusSchemaVersions(Version) VALUES(2);
END;
COMMIT TRANSACTION;
PRINT 'Argus credential schema upgrade 002 complete. No passwords seeded or accounts reactivated.';

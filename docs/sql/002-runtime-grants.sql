-- Run as DBA against the selected Argus database. Add the existing runtime database
-- user to this application role separately: ALTER ROLE argus_runtime ADD MEMBER [your_runtime_user].
IF DATABASE_PRINCIPAL_ID(N'argus_runtime') IS NULL CREATE ROLE argus_runtime;
GRANT SELECT ON dbo.Roles TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.Users TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.Settings TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.SyncRuns TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.SolarWindsNodes TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.Locations TO argus_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.NodeLocationAssignments TO argus_runtime;
GRANT SELECT, INSERT, UPDATE ON dbo.NodeAnnotations TO argus_runtime;
-- No schema creation/ALTER, user/role administration, broad built-in roles, or Users DELETE.

# Upgrading the database

New releases of `Resourcefull.SqlServer` can add to the database's schema. This page covers bringing a
database up to date.

## Upgrading the schema

New releases can add migrations. To upgrade in production:

1. Read the release's notes in the [changelog](../../CHANGELOG.md).
2. In your project, update every Resourcefull package to the same version, since each expects the `Resourcefull` package
   from its own release.
3. Back up the database.
4. Apply the migrations, with `MigrateResourcefullDatabaseAsync` or the scripts, during a maintenance window if the notes
   say a migration needs one.

To apply the scripts step by step, run the ones under `scripts/Migrations/` that the database is missing, oldest
first, with `sqlcmd -b` (or SSMS in SQLCMD mode with `:on error exit` at the top; otherwise SSMS carries on after an
error). Each script applies one migration, skips itself when `__EFMigrationsHistory` already records it, and is safe to
run again if it's interrupted. `Resourcefull.sql` applies all of them in one go.

With the tables in a [schema](sql-server.md#choosing-a-schema), the packaged scripts won't work, since they're
written for tables in the default schema; generate a script with `GenerateResourcefullScript` from the upgraded
application instead. Like `Resourcefull.sql`, it applies whatever the
database is missing.

## Upgrading a running application

With several instances, upgrade without downtime by changing the database first:

1. **Upgrade the database** while the old release runs. Within a major version, the database only gains columns and
   indexes an older release ignores, so the old release keeps working against it. Its
   [health check](../health-checks.md) reports Degraded meanwhile, meaning "a newer release upgraded the database", which
   is expected.
2. **Roll out the new release,** instance by instance. Each reports Healthy once it's running.

## Rolling back

- **The application only,** within a major version: redeploy the earlier release. It works against the upgraded
  database, as during a rollout. Features of the newer release stop, but nothing is lost; the newer release picks up
  where it left off.
- **The database too:** restore a backup from before the upgrade (see [Backups and recovery](../backups-and-recovery.md)).
  Anything stored since is lost, so roll back the application only, unless the upgrade itself went wrong.

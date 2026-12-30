# PostgreSQL troubleshooting — Windows and macOS

This guide covers local PostgreSQL startup and connectivity failures in the PcHouseStore development environment. It assumes PostgreSQL listens on port 5432 and the development database is pchousestore_dev.

> **Data safety:** never delete or recreate the PostgreSQL data directory, run initdb, or remove postmaster.pid until you have confirmed that no PostgreSQL server is using that data directory. Preserve a backup before changing files.

## 1. Common symptoms

Typical errors include:

~~~text
Npgsql.NpgsqlException: Failed to connect to 127.0.0.1:5432
~~~

or:

~~~text
FATAL: lock file "postmaster.pid" already exists
HINT: Is another postmaster running?
~~~

First establish whether the server is running, whether port 5432 is listening, and what the PostgreSQL log reports.

## 2. Windows

Open PowerShell. Use the actual service name and data directory configured on the machine; the examples below use PostgreSQL 16.

### Check service and port

~~~powershell
Get-Service *postgres*
Get-Process postgres -ErrorAction SilentlyContinue
Test-NetConnection localhost -Port 5432
Get-NetTCPConnection -LocalPort 5432 -State Listen -ErrorAction SilentlyContinue
~~~

### Inspect logs

The log directory depends on the PostgreSQL configuration. A common default is:

~~~text
C:\Program Files\PostgreSQL\16\data\log
~~~

You can also inspect **Event Viewer → Windows Logs → Application** for PostgreSQL startup errors.

### Restart the service

After checking the logs and confirming the data directory is not being used by another server:

~~~powershell
Get-Service postgresql-x64-16
Restart-Service postgresql-x64-16
# If the service is stopped:
Start-Service postgresql-x64-16
~~~

Replace postgresql-x64-16 with the actual service name returned by Get-Service *postgres*.

### Investigate a stale PID file

Read the first line of postmaster.pid in the configured data directory and check whether that PID belongs to a PostgreSQL process:

~~~powershell
$dataDir = "C:\Program Files\PostgreSQL\16\data"
$pidPostgres = [int](Get-Content "$dataDir\postmaster.pid" | Select-Object -First 1)
Get-Process -Id $pidPostgres -ErrorAction SilentlyContinue
~~~

Only if the PostgreSQL service is stopped, no PostgreSQL process is using that data directory, the configured port is free, and the logs confirm the stale lock is the startup blocker, preserve and remove the file:

~~~powershell
Copy-Item "$dataDir\postmaster.pid" "$dataDir\postmaster.pid.backup"
Remove-Item "$dataDir\postmaster.pid"
Start-Service postgresql-x64-16
~~~

Do not remove the file if the PID belongs to a running PostgreSQL process.

## 3. macOS (Homebrew)

These examples use Homebrew PostgreSQL 16. The Homebrew prefix and data directory can differ between Intel and Apple Silicon installations.

### Check installation and service

~~~bash
brew list --versions | grep postgresql
brew services list
brew services info postgresql@16
~~~

### Check processes and port

~~~bash
pg_isready -h localhost -p 5432
pgrep -alf 'postgres|postmaster'
lsof -nP -iTCP:5432 -sTCP:LISTEN
~~~

### Locate data directory and logs

For the Intel Homebrew installation used in the PcHouseStore recovery:

~~~bash
ls -lah /usr/local/var/postgresql@16
tail -n 120 /usr/local/var/log/postgresql@16.log
~~~

For other installations, inspect the Homebrew prefix and the LaunchAgent configuration:

~~~bash
brew --prefix postgresql@16
cat ~/Library/LaunchAgents/sh.brew.postgresql@16.plist
~~~

The LaunchAgent's StandardOutPath and StandardErrorPath identify the configured log file. The service label can be inspected with:

~~~bash
launchctl print gui/$(id -u)/sh.brew.postgresql@16
~~~

### Recover a confirmed stale PID file

Check the PID file and process:

~~~bash
cat /usr/local/var/postgresql@16/postmaster.pid
PID=$(head -n 1 /usr/local/var/postgresql@16/postmaster.pid)
ps -p "$PID" -o pid,ppid,user,stat,command
~~~

Also confirm no PostgreSQL process is active and the port is not listening:

~~~bash
pgrep -alf 'postgres|postmaster'
lsof -nP -iTCP:5432 -sTCP:LISTEN
~~~

Only after confirming the PID is stale and no server is using the data directory:

~~~bash
brew services stop postgresql@16
cd /usr/local/var/postgresql@16
cp -p postmaster.pid "postmaster.pid.backup-$(date +%Y%m%d)"
rm postmaster.pid
brew services start postgresql@16
pg_isready -h localhost -p 5432
brew services list
~~~

Expected readiness response:

~~~text
localhost:5432 - accepting connections
~~~

Review the PostgreSQL log after startup. Do not run initdb or delete any other files in the data directory to resolve a stale PID.

## 4. Verify database connectivity

Once PostgreSQL reports that it is accepting connections, verify the PcHouseStore development database:

~~~bash
psql -h localhost -p 5432 -d pchousestore_dev \
  -c "SELECT current_database(), version();"
~~~

If authentication fails, investigate the configured credentials and pg_hba.conf; do not recreate the database as a workaround.

## 5. Verify Entity Framework Core migrations

Run these commands from the repository root.

List migrations and identify pending migrations:

~~~bash
dotnet ef migrations list \
  --project src/PcHouseStore.Infrastructure \
  --startup-project src/PcHouseStore.Api
~~~

Check whether the EF model has changed since the last migration:

~~~bash
dotnet ef migrations has-pending-model-changes \
  --project src/PcHouseStore.Infrastructure \
  --startup-project src/PcHouseStore.Api
~~~

Expected result when the model and snapshot are synchronized:

~~~text
No changes have been made to the model since the last migration.
~~~

Only after confirming model synchronization and reviewing the pending migration list, apply migrations:

~~~bash
dotnet ef database update \
  --project src/PcHouseStore.Infrastructure \
  --startup-project src/PcHouseStore.Api
~~~

Run dotnet ef migrations list again to confirm that the expected migration is no longer marked (Pending).

## 6. Recovery checklist

- [ ] Identify the installed PostgreSQL version and service name.
- [ ] Check service status, active PostgreSQL processes, and port 5432.
- [ ] Read the PostgreSQL startup log.
- [ ] Inspect postmaster.pid only if the log reports a lock-file error.
- [ ] Confirm no PostgreSQL process is using the data directory before treating the PID as stale.
- [ ] Preserve a copy before removing a confirmed stale PID file.
- [ ] Restart PostgreSQL and confirm readiness.
- [ ] Verify connectivity to pchousestore_dev.
- [ ] List EF Core migrations and check pending model changes.
- [ ] Apply migrations only after reviewing the state.

## 7. Safety rules

1. Never run initdb as a generic fix for a service startup failure; it initializes a database cluster and is not a repair operation for an existing cluster.
2. Never remove postmaster.pid while a PostgreSQL server may be using the data directory.
3. Never kill an unrelated operating-system process just because its PID matches the PID file.
4. Never delete PostgreSQL internal directories such as base, global, or pg_wal.
5. Do not reinstall PostgreSQL or recreate the database before investigating the existing data directory and logs.
6. Back up important data before performing recovery or schema changes.

**Recommended order:** diagnose the service → inspect logs → recover the service safely → verify database connectivity → inspect and apply EF Core migrations.

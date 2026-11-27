# Deploying CraterNet to IIS

This is a framework-dependent ASP.NET Core 10 app: the server needs the **.NET 10 Hosting Bundle**
(which installs both the runtime and the ASP.NET Core Module V2 that IIS uses), plus a **MariaDB 11**
server it can reach.

---

## 0. Build the package

From the repository root:

```powershell
dotnet publish src\CraterNet.Web\CraterNet.Web.csproj -c Release -o publish\iis -p:UseAppHost=false
Compress-Archive publish\iis\* publish\craternet-iis.zip -Force
```

Or use the pre-built `craternet-iis-*.zip` handed over with this repo. It contains everything except
the runtime — about 2 MB.

---

## 1. Install the .NET 10 Hosting Bundle

Download **ASP.NET Core Runtime 10 → Hosting Bundle**:
<https://dotnet.microsoft.com/download/dotnet/10.0>

Then restart IIS so the module is loaded:

```powershell
net stop was /y
net start w3svc
```

Verify:

```powershell
dotnet --list-runtimes        # expect Microsoft.AspNetCore.App 10.0.x
```

> Without the Hosting Bundle you get **HTTP 500.31** (runtime missing) or **500.19** (module missing).

---

## 2. Prepare MariaDB

Use the MariaDB/MySQL server on the same machine or a remote one. The app creates the database and
tables on first start **if** the login may create them; otherwise create them yourself:

```sql
CREATE DATABASE craternet CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
CREATE USER 'craternet'@'localhost' IDENTIFIED BY 'change-me';
GRANT ALL PRIVILEGES ON craternet.* TO 'craternet'@'localhost';
FLUSH PRIVILEGES;
```

The app needs `SELECT/INSERT/UPDATE/DELETE`, plus `CREATE/DROP/ALTER` on that schema — the
**Backup → Restore** page drops and recreates every table.

---

## 3. Copy the files

Extract the package to the site folder, for example `C:\inetpub\craternet`, so that
`web.config` sits directly in that folder.

---

## 4. Configure the connection string

Edit `appsettings.json` next to `CraterNet.Web.dll`:

```json
"ConnectionStrings": {
  "Default": "Server=127.0.0.1;Port=3306;User ID=craternet;Password=change-me;Database=craternet;ConvertZeroDateTime=True;DefaultCommandTimeout=60"
}
```

Use separate keys for host and port (`Server=127.0.0.1;Port=3306`). The inline form
`Server=127.0.0.1:3306` is accepted too — the app rewrites it and logs a warning — but the driver does not
parse it on its own, and the raw form fails with *"Unable to connect to any of the specified MySQL hosts"*.

Prefer environment variables? Add them to `web.config` inside `<aspNetCore>`:

```xml
<environmentVariables>
  <environmentVariable name="ConnectionStrings__Default" value="Server=...;Database=craternet;..." />
  <environmentVariable name="App__DefaultAdminPassword" value="a-strong-password" />
</environmentVariables>
```

`"Urls"` in `appsettings.json` is ignored by IIS in-process hosting — the site binding decides the
address.

---

## 5. Create the application pool and site

| Setting | Value |
| --- | --- |
| .NET CLR version | **No Managed Code** |
| Managed pipeline | Integrated |
| Identity | `ApplicationPoolIdentity` (default) |
| Physical path | `C:\inetpub\craternet` |
| Binding | `http`/`https` on the port you want |

The app writes to `App_Data` (backup snapshots) and optionally `logs`. Give the pool identity
modify rights:

```powershell
New-Item -ItemType Directory -Force C:\inetpub\craternet\App_Data | Out-Null
icacls C:\inetpub\craternet\App_Data /grant "IIS AppPool\<YourPoolName>:(OI)(CI)M" /T
```

---

## 6. First start

1. Browse the site — you should get the CraterNet sign-in page.
2. Sign in with the seeded account `admin@crater.local` / `admin123` (from `appsettings.json`), then
   **change the password immediately** in *Settings*.
3. Open *Settings* and set your business name, address, phone, email, Tax ID and currency — these are
   what the invoice header prints.

### Bring your existing data across

1. On the old machine: **Backup** → *Download backup (.sql)*.
2. On the server: **Backup** → upload that file → *Restore database*.

Restore replaces everything in the server database, **including the logins** — afterwards sign in with
the credentials from the backup (then sign out/in again). A `pre-restore-*.sql` snapshot of the
server's previous state is written to `App_Data\backups` first.

---

## Logs

The shipped `web.config` turns on IIS stdout logging, so the application's console output — including
**start-up exceptions** — lands in a file:

```xml
<aspNetCore processPath="dotnet" arguments=".\CraterNet.Web.dll"
            stdoutLogEnabled="true" stdoutLogFile=".\logs\stdout" hostingModel="inprocess" />
```

Each app-pool start writes `logs\stdout_<pid>_<timestamp>.log`. A healthy start looks like:

```
info: CraterNet.Web[0]
      CraterNet starting - environment Production, content root C:\inetpub\craternet, database 127.0.0.1:3306/craternet
info: CraterNet.Web[0]
      Database ready.
```

* The `logs` folder **must exist** and be writable by the pool identity — the package ships it, but
  check the ACL if the file never appears.
* When IIS shows a bare 500, this file is the first place to look: the real exception is there.
* ANCM does not rotate these files. Set `stdoutLogEnabled="false"` once the deployment is stable.
* Running the DLL directly (no IIS) prints the same output to the console.

## Deploying an update

The `scripts` folder has helpers for the server (copy it there, or run from a clone of the repo):

| Script | What it does |
| --- | --- |
| `stop-iis.ps1` | Stops the site, then the app pool, and waits until both report `Stopped` |
| `start-iis.ps1` | Starts the pool then the site; optional `-HealthUrl` probe |
| `deploy-iis.ps1` | Full cycle: stop -> back up config -> copy the zip -> start -> health check |

```powershell
# manual: stop, copy files yourself, start again
powershell -ExecutionPolicy Bypass -File stop-iis.ps1
# ... copy the new files into C:\inetpub\craternet ...
powershell -ExecutionPolicy Bypass -File start-iis.ps1 -HealthUrl http://localhost/health

# or the whole cycle in one command
powershell -ExecutionPolicy Bypass -File deploy-iis.ps1 `
    -PackageZip C:\temp\craternet-iis.zip -HealthUrl http://localhost/health
```

Defaults: `-SiteName CraterNet -AppPoolName CraterNet -SitePath C:\inetpub\craternet`. All three need an
**elevated** PowerShell and the IIS management tools; if the `WebAdministration` module is absent they
fall back to `appcmd.exe`.

`deploy-iis.ps1` **keeps the server's `appsettings.json` and `web.config`** — it copies the current ones
to `craternet-config-<timestamp>` beside the site and does not overwrite the connection string, unless
you pass `-OverwriteConfig`. If the copy fails after stopping, it starts the site again with the previous
files.

## When IIS shows only "500 - Internal server error"

IIS hides the reason behind its generic page. Work through this in order:

1. **Run the built-in probe** on the server (it ships next to the app):

   ```powershell
   powershell -ExecutionPolicy Bypass -File diagnose-iis.ps1
   ```

   It checks the runtime, the ASP.NET Core Module, the site files, `App_Data` permissions and the
   database port, then starts the app once on port 5099 and prints its **real** start-up error.

2. **Open `/health`** in the browser. If the app starts, it answers
   `{"status":"ok","database":"craternet"}` or a `503` with the database error.

3. **Database unreachable?** The app no longer crashes at start-up: you get a *503 — database
   unavailable* page naming the server, port and exact error, and it retries every 10 seconds — start
   MariaDB and refresh.

4. **Look in `logs\stdout_*.log`** next to the app — the start-up exception is written there.
5. **`/health` also 500s?** The app never started. Re-check the Hosting Bundle and the
   `AspNetCoreModuleV2` module, then read *Event Viewer → Windows Logs → Application* for
   `IIS AspNetCore Module V2`.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| HTTP 500.31 | ASP.NET Core 10 runtime missing — install the Hosting Bundle |
| HTTP 500.19 | `AspNetCoreModuleV2` not installed / bad `web.config` |
| HTTP 500.30 | App failed to start — usually the database connection string (run `diagnose-iis.ps1`) |
| Empty page / 502.5 | Worker process crashed; enable stdout logging (below) |
| “Connection string 'Default' is not configured” | `appsettings.json` missing or not beside the DLL |
| Restore fails with permission denied | Pool identity cannot write `App_Data` |

Enable startup logging (remember to switch it off afterwards — the file grows):

```xml
<aspNetCore ... stdoutLogEnabled="true" stdoutLogFile=".\logs\stdout" />
```

Create the `logs` folder and grant the pool write access, then look in the Windows **Event Viewer →
Windows Logs → Application** for `AspNetCoreModuleV2` entries.

---

## Running without IIS

```powershell
dotnet CraterNet.Web.dll --urls http://0.0.0.0:5080
```

The app honours `--urls`, `--environment` and `--contentRoot`; the first argument is only treated as a
CLI command for `import`, `reset-password` and `info`.

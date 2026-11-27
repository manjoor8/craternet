# CraterNet

A small, self-hosted, multi-currency invoicing app for Windows.

* **ASP.NET Core 10** (Razor Pages, C#), **MariaDB** backend, Dapper + MySqlConnector.
* Single user, cookie login, bcrypt password hashes.
* Invoices with line items, discounts, tax, payments, printable invoice, customer and item
  catalogues, per-currency reporting.
* Full-database backup and restore (including logins).

---

## Quick start

Double-click **`start.cmd`**, or run:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\start-app.ps1
```

Then open <http://localhost:5080>.

| Login | Password |
| --- | --- |
| `admin@crater.local` | `admin123` (created on first run — change it in **Settings**) |

> The `-ExecutionPolicy Bypass` part is only needed because PowerShell script execution is
> disabled on this machine. `start.cmd` already takes care of it.

---

## Deploy to IIS

Publishes as a ~2 MB framework-dependent package that runs on IIS with the **.NET 10 Hosting Bundle**.
Full steps — Hosting Bundle, MariaDB, app-pool permissions, HTTPS and moving your data — are in
[DEPLOY-IIS.md](DEPLOY-IIS.md).

```powershell
dotnet publish src\CraterNet.Web\CraterNet.Web.csproj -c Release -o publish\iis -p:UseAppHost=false
Compress-Archive publish\iis\* publish\craternet-iis.zip
```

## Backup & restore

Everything lives in one `.sql` file: invoices, lines, customers, items, payments, currencies, payment
methods, company settings **and logins** (`app_users`, including password hashes).

* **Backup** — menu **Backup** → **Download backup (.sql)**. The file lands in your Downloads folder.
* **Restore** — same page: upload the `.sql` (or paste its full path on disk), tick the confirmation
  box and press **Restore database**. Restoring replaces the whole database with the file's contents.
* Before every restore, the current database is snapshotted to
  `src\CraterNet.Web\App_Data\backups\pre-restore-<timestamp>.sql`, so a wrong restore can be undone by
  restoring that snapshot the same way.
* Restore refuses files that do not look like a CraterNet backup (no `app_users` table), so pointing
  it at the old Crater dump by mistake will not wipe anything.
* Keep backups private — they contain bcrypt password hashes.

## Legacy Crater import (retired)

A Crater dump was imported once when the app was created; that importer is no longer in the UI — the
**Backup** page replaced it. The command line still has it
(`scripts\import-backup.ps1 -Path <dump.sql>`), but it writes straight into the live tables and would
overwrite current invoices, so treat it as historical only. Keep dumps out of the repository (they are
git-ignored).

---
## Features

* **Dashboard** – outstanding, collected, invoiced and overdue totals, plus charts: a 12-month
  invoiced-vs-collected trend, receivables ageing (not due / 1–30 / 31–60 / 61–90 / 90+ days) and
  the largest outstanding balances. Charts are hand-rendered SVG/CSS (no chart library).
* **Invoices** – search/filter, create and edit with line items (quantity, rate, line
  discount %, tax %), invoice-level discount (amount or %), notes, status
  (Draft / Sent / Completed — change it on the edit form or with the status switcher on the invoice), automatic
  numbering `INV-{year}{sequence}`.
* **Clone an invoice** – duplicates the customer, lines, discount, currency and notes into a new
  draft dated today, keeping the original payment term; number and payments are not copied. Available
  from the invoice page and from the **Clone** button on each row of the invoice list.
* **Multi-currency** – every invoice carries its own currency (INR, USD, GBP, EUR, …); customers
  have a default currency that pre-fills new invoices. Totals are **never added across currencies**:
  the dashboard has a currency switcher and shows per-currency figures.
* **Invoice view** – clean printable sheet, payment history, record/delete payments.
  Use the browser's **Print → Save as PDF** for a PDF copy.
* **Payments** – list of everything received, filterable by **customer name** and **payment date
  range**, plus a **Record payment** button that lets you pick any invoice with a balance and take a
  full or partial payment. Shortcuts: **Receive** on each open invoice in the list, and
  **Receive payment** on the invoice itself.
* **Customers** – billing and shipping addresses, outstanding balance, invoice count.
* **Items** – catalogue that auto-fills description, unit and price on invoice lines.
* **Settings** – business details, currency code/symbol/decimals, invoice prefix and next
  number, default invoice notes, tax label, password change.
* **Backup** – download the whole database (including logins) as one `.sql` file, and restore it;
  an automatic snapshot is taken before any restore.

---

## Day-to-day

| Action | Command |
| --- | --- |
| Start app (and DB) | `start.cmd` or `scripts\start-app.ps1` |
| Download a full backup | **Backup** page → `Download backup (.sql)` |
| Restore a backup | **Backup** page → upload → `Restore database` |
| Stop / start the IIS site | `scripts\stop-iis.ps1` / `scripts\start-iis.ps1` |
| Deploy a package to IIS | `scripts\deploy-iis.ps1 -PackageZip <zip>` |
| Start database only | `powershell -ExecutionPolicy Bypass -File scripts\start-db.ps1` |
| Stop database | `powershell -ExecutionPolicy Bypass -File scripts\stop-db.ps1` |
| Import a backup | `scripts\import-backup.ps1 -Path <file.sql> [-Replace]` |
| Reset a password | `scripts\import-backup.ps1 -ResetPassword admin@crater.local -NewPassword secret123` |
| Show database totals | `dotnet run --project src\CraterNet.Web -- info` |

MariaDB keeps running after the web app stops; use `stop-db.ps1` to shut it down.

---

## Where things live

| What | Where |
| --- | --- |
| Web app | `src\CraterNet.Web` |
| MariaDB server (portable, 11.4.14) | `tools\mariadb` — `root` / `root`, port **3307** |
| MariaDB data | `data\mariadb` |
| MariaDB config | `db\my.ini` |
| Connection string | `src\CraterNet.Web\appsettings.json` |
| App database | `craternet` (plus scratch `crater_legacy` used by the retired importer) |
| .NET 10 SDK (optional user-local install) | `%USERPROFILE%\dotnet10` (not on `PATH`; the scripts find it) |
| Database backups (pre-restore snapshots) | `src\CraterNet.Web\App_Data\backups` |

### Backup your data

Use the **Backup** page: *Download backup (.sql)* writes a complete dump; *Restore database* puts one
back (a `pre-restore-*.sql` snapshot is saved first). For a raw server-side dump you can still run:

```powershell
tools\mariadb\bin\mariadb-dump.exe --defaults-file=db\my.ini -uroot -proot --databases craternet > backup.sql
```

---

## Project layout

```
CraterNet.slnx
start.cmd
db\my.ini.template                 MariaDB server configuration template
db\my.ini                          generated by start-db.ps1 (git-ignored)
scripts\                           start-db / stop-db / start-app / import-backup
src\CraterNet.Web\
    Program.cs                     start-up, auth, DI, CLI dispatch
    appsettings.json               connection string and seed settings
    Data\Db.cs                     connection factory
    Data\SchemaInitializer.cs      creates database/tables, seeds first login
    Models\                        entities + form models
    Services\
        InvoiceService.cs          invoice CRUD, numbering, totals, dashboard stats
        PaymentService.cs          payments + recalculation
        CustomerService.cs         customers and catalogue items
        CompanyService.cs          business profile
        AuthService.cs             bcrypt login (accepts Crater's $2y$ hashes)
        DatabaseBackupService.cs   full .sql export / restore (+ pre-restore snapshot)
        LegacyImporter.cs          Crater dump → app data (retired, CLI only)
        SqlScript.cs               SQL dump statement splitter
        Cli.cs                     import / reset-password / info
    Pages\                         Razor Pages (dashboard, invoices, payments, backup, ...)
    wwwroot\css\site.css           styling + print stylesheet
    wwwroot\js\invoice.js          line-item editor and live totals
```

---

## How the numbers work

* Amounts are stored as `DECIMAL(18,2)` **in each invoice's own currency** (snapshotted with its
  symbol and decimals, so historical invoices keep the currency they were issued in).
* Currencies are never converted or summed together. The dashboard switcher picks one currency at a
  time; invoice and payment lists show every row in its own currency.
* Per line: `net = qty × rate − line discount %`, `line tax = net × tax %`.
* Invoice: `total = Σ net − invoice discount + Σ line tax`.
* `paid_amount` = sum of that invoice's payments; `due_amount = total − paid` (never below 0).
* Imported invoices keep the totals from Crater instead of being recalculated, so history is
  preserved exactly.

---

## Limitations (by design — "very simple")

* One company, one currency, one login. No multi-user roles.
* No estimates, expenses, recurring invoices, email sending or customer portal.
* No PDF generator: the printable invoice page is the PDF source (browser print).
* Re-importing replaces the business profile but not app-only settings such as the tax label.

---

## Troubleshooting

**PowerShell says "running scripts is disabled"** — run with
`powershell -ExecutionPolicy Bypass -File ...` (or use `start.cmd`).

**Port 3307 or 5080 already in use** — `scripts\start-app.ps1 -Port 5090`, and change the port in
`db\my.ini`, `appsettings.json` and run `start-db.ps1` again for the database.

**"A .NET 10 SDK was not found"** — install the SDK from
<https://dotnet.microsoft.com/download/dotnet/10.0>, or pass
`-DotnetPath 'C:\Program Files\dotnet\dotnet.exe'`.

**Forgot the password** — `scripts\import-backup.ps1 -ResetPassword admin@crater.local -NewPassword secret123`.

**Import fails** — the message names the failing SQL fragment. The dump is restored into
`crater_legacy`; you can inspect it there.

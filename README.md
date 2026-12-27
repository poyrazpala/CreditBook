# PocketFull

*Dükkanının hesap defteri*

Offline customer, debt, and collection ledger for small businesses.
A .NET 10 + Avalonia desktop application that keeps its data locally in SQLite.

## Running

The .NET 10 SDK is required.

```sh
dotnet restore PocketFull.slnx
dotnet run --project PocketFull.UI
```

The database is stored in the operating system's ApplicationData folder as
`PocketFull/pocketfull.db`. The product was called CreditBook before; a ledger from that time stays in
`CreditBook/creditbook.db` and is still used. To use a different file during development, set the
`POCKETFULL_DB_PATH=/full/path/test.db` environment variable.

## Architecture

```mermaid
flowchart LR
    UI["Avalonia / ViewModels"] --> Storage["Ledger / SQLite operations"]
    Browser["Phone browser"] -- "HTTPS on the local network" --> Phone["Phone server"]
    UI --> Phone
    Phone --> Storage
    UI --> Core["Account summaries"]
    Storage --> Core
    Storage --> DB[(SQLite)]
```

- `PocketFull.Core`: models, payment allocation, validation, and the score calculated from history.
  It has no dependency on Avalonia or EF Core.
- `PocketFull.Storage`: one DbContext per operation, atomic payment posting, account queries,
  EF migrations, and SQLite backup. It does not hand tracked EF entities to the UI.
- `PocketFull.Phone`: the HTTPS server the desktop hosts for phones (ASP.NET Core Kestrel), device
  pairing, the certificate, the JSON API and the embedded web page. Every write goes through the
  same `Ledger` as the desktop.
- `PocketFull.UI`: screen state and commands; the ledger is provided through the constructor.
  Database operations run in the background. The refresh timer starts with the window and stops
  when it closes.
- `PocketFull.Tests`: an executable test project that verifies behavior against real temporary
  SQLite files and ViewModel flows. Screen bindings are also exercised with Avalonia Headless.

## Desktop UI

The desktop app uses the calm, editorial **Sakin Defter** ("Calm Ledger") interface: quiet
surfaces, hairline borders, generous spacing, and a restrained green accent. The application
UI itself remains Turkish.

- **Themes:** a persistent three-way selector for Light, Dark, and System. The choice is saved in
  the user's ApplicationData folder and restored on the next launch; System follows the
  operating system's appearance.
- **Customer sidebar:** a business-wide receivable/overdue micro-summary, search with sorting,
  quick filters (All / Indebted / Overdue) with live counts, monogram avatars with overdue
  indicators, and an expandable inline New Customer drawer.
- **Account workspace:** balance, family-total, and payment-score summary cards above a unified
  Quick Command Strip. The strip switches between Collection, with one-click quick amount chips
  (full balance, +100 ₺, +500 ₺, +1.000 ₺), and New Debt entry with amount, optional description,
  debt date, and due date.
- **Navigation and ledger views:** Ctrl+K on Windows/Linux or ⌘K on macOS focuses quick customer
  search. Underline tabs separate Debts, Collection history, Customer, Statement, and Related
  accounts. Debt lists use pill filters with a collapsible date-range filter, and each row shows
  a live due-date countdown badge and a partial-payment progress bar.
- **Backup / Google Drive:** a card-organized settings and recovery window for local backups,
  the Google Drive connection, recovery-key handling, and restore.

## Phone access

While the desktop app is running, a phone on the same network can view the ledger and record
entries in its browser. There is no second copy of the data, no cloud and no synchronization.

- Off by default; turned on from the **Telefon** window, and the choice is remembered.
- HTTPS only, with a self-signed certificate whose SHA-256 fingerprint is shown on the desktop.
- Pairing uses a single-use 8-digit code (also offered as a QR code) valid for 5 minutes. Each
  phone can be read-only or allowed to write, and can be disconnected at any time.
- Writes carry an idempotency key, so a repeated request does not record twice. The phone never
  resends on its own when the outcome is unknown, and keeps the write buttons disabled until the
  account has been loaded again.
- A form is bound to the ledger it was opened on: after a restore or restart its write is refused.
  Settling a debt collects only if the remaining amount is still the one shown.
- Only loopback, private, link-local and Tailscale source addresses are served.
- The computer must be on and awake. Offline entry on the phone is not supported.

Setup, certificate warnings, Tailscale and limits (in Turkish):
[Phone access guide](docs/phone-access.md).

## Account rules

- The original amount of a debt is fixed. Payments and their allocations to debts are recorded separately.
- A payment made against the account is applied to the oldest open debt by date and record number.
  The Close action on a debt row collects only that debt's remaining balance.
- Overpayments, more than two decimal places and amounts above 999.999.999,99 ₺ are rejected. Amounts are entered in Turkish
  format: `125,50`. The unit is ₺.
- Closed debts remain in history. An incorrect payment can be reversed; the reversed record and
  its allocations are not deleted, but their contribution to the balance is removed.
- An open debt with no payment history can be voided; the record is not deleted.
  Customers with transaction history cannot be removed.
- A customer's name, phone, and note can be edited on the Customer tab; the account identity and
  its transactions are preserved.
- A collection is dated today by default and can be back-dated, but not before the debts it pays.
- Voiding a debt and reversing a payment require a reason. The payment history shows how each
  payment was allocated to debts.
- A person's personal debt list belongs to that person. The family total is the sum of the
  separate accounts of the person and their directly linked relatives; an indirect chain of
  kinship is not included.
- Every debt has a due date, which defaults to 30 days after the debt date. The due day itself is
  not counted as late. The due date can be changed with a reason; the old and new due dates and
  the time of the change are preserved. Notifications are regenerated from open debts and are not
  lost permanently when the app closes.
- The score starts at 100: each overdue open debt is −10, a debt closed late is −25, and a debt
  closed on time is +5. The total is clamped to the 0–100 range. For old closed debts the payment
  date is unknown, so no score impact is calculated. Settling a debt again does not change the score.

## Database migration and backup

EF migrations are applied to new databases and to files that already have a migration history.
For the exactly recognized schema of the earlier EnsureCreated version, a SQLite backup named
`pocketfull.db.before-ledger-<id>.bak` is taken first; the old migrations are accepted as a
baseline and the new tables are added. An unrecognized schema is left untouched. Payments deleted
or original amounts changed by an older version cannot be reconstructed.

The Backup button copies the open database to a consistent file using SQLite's backup operation.
Overwriting is refused. The **Backup / Drive** window manages the local folder, Google account,
recovery key, and restore.

- A local automatic backup is taken after the first change of the day and kept for 30 days.
  A copy on the same disk does not protect against disk loss.
- Encrypted backups are sent to Google Drive every **3 hours** by default, or every **2 hours**
  if configured, when there are changes. The app must be open. If the internet drops, the upload
  waits; recording entries continues.
- The Drive success time advances only after an upload is verified. The last 48 hours are kept
  densely; after that, 30 daily, 12 weekly, and 12 monthly samples are retained. Manual backups
  are never pruned.
- The recovery key and Google credentials are kept in the operating system's secure vault.
  Store the key off the computer; access to the Google account alone will not decrypt the backup.
- Restore first validates the schema and integrity on a separate copy and takes a safety backup
  of the current ledger; only after confirmation does it replace the entire ledger. Records are
  never merged.
- Two desktop sessions cannot edit the same ledger at the same time. Drive is for backup and
  recovery only.

You must create a Google Cloud Desktop OAuth client and grant access in the browser with the
business's account. Setup and recovery from a new computer:
[Google Drive guide](docs/google-drive-setup.md).
Live Drive upload is not considered verified until real account authorization has been performed.

## Statements and filters

The debt list offers status and date filters plus sorting by date, due date, or amount.
The customer list sorts by name or balance. Filters do not change the total balance.

On the Statement tab, a period is selected with inclusive start and end dates. CSV and PDF show
the same calculated transactions and the opening/closing balance for the period. Print / Open
PDF opens the saved PDF in the system viewer, from which it can be printed. The openly licensed
Noto Sans font is embedded for Turkish characters and ₺.

A reversed payment remains at its original date; on the reversal date an offsetting entry and
the reason appear. Voids are recorded on their void date as well. If the payment/void date of an
old closed or voided debt is unknown, those records are excluded from the period's transactions,
and the statement notes that historical balances may be incomplete. Existing debts are migrated
with a due date of 30 days after the debt date.

## Verification

```sh
dotnet build PocketFull.slnx
dotnet run --project PocketFull.Tests
```

Tests never touch the user's database; they run on temporary files. A failure returns a non-zero
exit code. In environments with restricted package access, build with `-m:1` and
`--disable-build-servers`.

## macOS package

```sh
packaging/macos/build-dmg.sh 1.3.3
```

Writes `output/macos/PocketFull-<version>-macOS-Apple-Silicon.dmg` and never overwrites an existing
file. The app is `PocketFull.app`; an earlier `CreditBook.app` in Applications is not replaced by it,
so quit and delete the old one (the ledger is not inside the app and stays). The app carries its own
.NET runtime and needs macOS 12 or newer on Apple Silicon. It is signed ad hoc and not notarized by
Apple, so a downloaded copy has to be allowed once in System Settings → Privacy & Security.

## Windows package

```sh
packaging/windows/build-zip.sh 1.3.3
```

Runs on macOS or in Git Bash and writes `output/windows/PocketFull-<version>-Windows-x64.zip`, never
overwriting an existing file. It is for 64-bit Windows (x64) and carries the .NET and ASP.NET
runtimes, so nothing has to be installed.

To use it, extract the whole ZIP to a folder you can write to (do not run it from inside the ZIP)
and start `PocketFull\PocketFull.exe`. The executable is not code signed, so Windows SmartScreen may
warn on first launch. To update, close the app and replace the extracted folder; the ledger is kept
in `%APPDATA%\PocketFull`, outside that folder.

## Moving the ledger from a Mac to Windows

A local backup file carries the whole ledger.

1. On the Mac, press **Yedek al** and choose a folder. A `PocketFull_backup_<date>.db` file is written.
2. Copy that file to the Windows computer, for example on a USB stick. It is not encrypted and holds
   customer data, so do not leave copies behind.
3. On Windows, open **Yedek / Drive**, choose **Yerel yedek seç ve incele…**, and pick the file.
4. Check the date, customer count and open balance, then confirm. The backup **replaces** the whole
   ledger on that computer (a safety copy is taken first); records are not merged.

Stop entering records on the Mac once the file is taken, because the two computers do not
synchronize. Phone pairings, the backup settings, the recovery key and the Google connection are not
in the file and have to be set up again on Windows.

## Next phase

Reaching the ledger while the computer is off or asleep needs a hosted server with its own
accounts and synchronization. That is a separate phase and is not implemented.

# CreditBook

Offline customer, debt, and collection ledger for small businesses.
A .NET 10 + Avalonia desktop application that keeps its data locally in SQLite.

## Running

The .NET 10 SDK is required.

```sh
dotnet restore CreditBook.slnx
dotnet run --project CreditBook.UI
```

The database is stored in the operating system's ApplicationData folder as
`CreditBook/creditbook.db`. To use a different file during development, set the
`CREDITBOOK_DB_PATH=/full/path/test.db` environment variable.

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

- `CreditBook.Core`: models, payment allocation, validation, and the score calculated from history.
  It has no dependency on Avalonia or EF Core.
- `CreditBook.Storage`: one DbContext per operation, atomic payment posting, account queries,
  EF migrations, and SQLite backup. It does not hand tracked EF entities to the UI.
- `CreditBook.Phone`: the HTTPS server the desktop hosts for phones (ASP.NET Core Kestrel), device
  pairing, the certificate, the JSON API and the embedded web page. Every write goes through the
  same `Ledger` as the desktop.
- `CreditBook.UI`: screen state and commands; the ledger is provided through the constructor.
  Database operations run in the background. The refresh timer starts with the window and stops
  when it closes.
- `CreditBook.Tests`: an executable test project that verifies behavior against real temporary
  SQLite files and ViewModel flows. Screen bindings are also exercised with Avalonia Headless.

## Desktop UI

The desktop app uses the calm, editorial **Sakin Defter** ("Calm Ledger") interface: quiet
surfaces, hairline borders, generous spacing, and a restrained green accent. The application
UI itself remains Turkish.

- **Today screen:** shown while no customer is selected (and on launch): overdue accounts with the
  age of the oldest late debt and the debt count, accounts due today or in the six days after (what
  is due today is shown apart from the 7-day sum, also as a total with its account count on the
  7-day card), and today's collections. Choosing a row opens the
  account. The outlined **Bugün** button on the top bar goes back and carries the number of overdue
  accounts; overdue is always counted in accounts.
- **Top bar and settings:** search and phone access stay on the bar; refresh, backup, theme (Light,
  Dark, System) and text size (normal, large) are under **Ayarlar**. A backup error shows on the bar.
  While no Drive account is connected, Ayarlar carries a warning dot and the backup entry says so.
  Theme and text size are saved in the user's ApplicationData folder.
- **Customer sidebar:** receivable/overdue summary, search with sorting, quick filters
  (All / Indebted / Overdue) with live counts, monogram avatars with overdue indicators, and an
  expandable inline New Customer drawer. The last four phone digits are bold here, in the account
  header and on the Today screen, to tell same-named customers apart.
- **Account workspace:** one band with the name, balance, family total and payment score (coloured
  by the İyi / Orta / Dikkat thresholds), above the entry strip for Collection (quick amount chips,
  and a preview of which debts the amount closes, with their names and what remains in bold) or New Debt. The low-score warning appears on New
  Debt only. Dates are chosen with **Bugün / Dün / Başka gün**. An account is removed from its
  Customer tab.
- **Keyboard:** Ctrl+K / ⌘K focuses search, arrows move through the results, Enter opens the
  account with the amount box focused, and Enter records the collection.
- **Ledger views:** tabs for Debts, Collection history, Customer, Statement and Related accounts.
  The debt list opens on open debts (late ones included), oldest first — the order a collection
  pays them — and returns to that when another customer is opened. Each debt is one row of at least
  44 px with its purchase date (“Alış …”) and remaining amount (the original amount only when it
  differs). **Tahsil et** asks for confirmation with the debt, customer and amount, and the
  confirming button repeats the amount; Cancel has the focus and Esc cancels. The due date is in
  the badge tooltip and at the top of the row's **⋯** menu, which also changes it or voids the
  debt.
- **Readability:** input placeholders are at least 4.5:1 against their background in both themes.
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
  The **Tahsil et** action on a debt row collects only that debt's remaining balance.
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
  the time of the change are preserved. Overdue state is computed from open debts each time it is read.
- The score starts at 100: each overdue open debt is −10, a debt closed late is −25, and a debt
  closed on time is +5. The total is clamped to the 0–100 range. For old closed debts the payment
  date is unknown, so no score impact is calculated. Settling a debt again does not change the score.

## Database migration and backup

EF migrations are applied to new databases and to files that already have a migration history.
For the exactly recognized schema of the earlier EnsureCreated version, a SQLite backup named
`creditbook.db.before-ledger-<id>.bak` is taken first; the old migrations are accepted as a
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
dotnet build CreditBook.slnx
dotnet run --project CreditBook.Tests
```

Tests never touch the user's database; they run on temporary files. A failure returns a non-zero
exit code. In environments with restricted package access, build with `-m:1` and
`--disable-build-servers`.

## macOS package

```sh
packaging/macos/build-dmg.sh 1.3.0
```

Writes `output/macos/CreditBook-<version>-macOS-Apple-Silicon.dmg` and never overwrites an existing
file. The app carries its own .NET runtime and needs macOS 12 or newer on Apple Silicon. It is signed
ad hoc and not notarized by Apple, so a downloaded copy has to be allowed once in System Settings →
Privacy & Security.

## Next phase

Reaching the ledger while the computer is off or asleep needs a hosted server with its own
accounts and synchronization. That is a separate phase and is not implemented.

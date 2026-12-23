# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code.

## What TapSale is

A till for clubs and events in the browser: tap products, take cash, see the change – also without a network. The heart is the till (`src/TapSale.Web/wwwroot/js/till.js`,
`css/tapsale.css`), tuned over weeks on real devices. UI **English and German**. Port **9262**. Accent **#167D6D** (white on it is AA).

TapSale has no certified technical security device (TSE) **of its own**; a sale list can be connected to one (fiskaly, `src/TapSale.Web/Fiscal`). An app that records cash sales
is an electronic recording system in the sense of § 146a AO whatever it calls itself ([docs/REVIEW.md](docs/REVIEW.md) "Not a fault of the code"): never write that it is "only an
open cash drawer", and never that it fulfils the law: the connection was not tried with a real device yet (README "Security device").

Stack: .NET 10, ASP.NET Core Razor Pages, EF Core + PostgreSQL, **MatUi** (NuGet, Razor helpers and toolkit; rules: `../MatDesign/src/MatDesign.Core/RuleBook.cs`), MatPlatform
(copied into `src/TapSale/MatPlatform`, never edited by hand; taken with MatDesign's copy tool).

Read first: [docs/CONCEPT.md](docs/CONCEPT.md) (the shape), [docs/APP-API.md](docs/APP-API.md) (the binding contract with the desktop and iOS apps: never change its meaning
without them), [docs/REVIEW.md](docs/REVIEW.md) (the faults of the first version and the test that keeps each away).

## Three projects and a domain (MatDesign docs/PRODUCT-MODULES.md)

- `src/TapSale.Domain` – THE rules, pure and trimmable: records of the API (`Records/`, source-generated JSON `RecordFormat`), money (`Money`: one parser for every language;
  `Currencies`: ISO 4217, decimals, sign, notes, regions – the decimals of a code never change), `TaxRates`, `Barcodes`, the rows of a `Receipt`,
  totals and validation of a sale (`SaleRules`), shift expectation (`ShiftRules`), reports by days of a zone (`Reports/`), CSV. A package for the apps (workflow `domain.yml`: a
  change needs a new `<Version>`). `Fixtures/*.json` are the cases every port passes: the tests here, the till's `money.js` and `receipt.js`, the Swift package `TapSaleFixtures`.
- `src/TapSale.Web` – THE product, a Razor class library (root namespace `TapSale`): `Data/` (`TapSaleDb`, schema `tapsale` with its own history table), `Services/` (the
  business layer), `Api/` (`AppsApi` = docs/APP-API.md, `TillApi` = what the till fetches), `Pages/Till/`, texts, scripts, styles, the service worker (`Resources/sw.js`).
- `src/TapSale` – the standalone server: accounts, sessions, sign-in, device sign-in, administration, MatPlatform, layout, PWA manifest, the takeover of the old SQLite file.
- `src/TapSale.CloudModule` – the adapter for MatCloud (`SaleModule : ICloudModule`): pages under `/TapSale`, `/live/tapsale`, `/api/v1/tapsale`.

Rules, kept by `tests/TapSale.Tests/Rules/ArchitectureTests.cs`:
- **TapSale.Web knows no host.** It asks the seam `Hosting/ISaleHost` (who acts as a `SaleActor`, the one person a list is shared with, layout, connection, files, room), done by
  `src/TapSale/Hosting/StandaloneSaleHost.cs` and `src/TapSale.CloudModule/CloudSaleHost.cs`. The shell has no line for MatCloud; the adapter references only `MatCloud.Modules`.
- **No data access in a page, no request in a service.** A service takes the `SaleActor` and decides itself who may do what.
- Every page of the product says `Layout = "_TapSaleLayout"` (no `_ViewStart`: a host's would hide it); partials begin with `_TapSale`; links only through `asp-page`/`Url.Page`.
- No inline script, style or handler (CSP, also in MatCloud). A colour a person chose goes through `data-colour` or, in a script, `style.setProperty`.
- Texts: `Resources/Texts/*.json` with `en` and `de`; the product's keys in the product. `TextCatalogTests` finds missing **and unused** ones. Scripts read `Js.*` with `TapSale.t`.

## How selling stays right

- **Everything a client makes has a GUID it made itself**; the same PUT or sale again changes nothing. Forms carry the new id in a hidden field.
- **One lock per list** (`Services/ListLock`): every change of a list, its sales and shifts runs under a PostgreSQL advisory lock and takes the next `Revision` there. That is why
  the feed (`after`) has no gaps. Never write one of these tables outside of it.
- **A list has one currency** (`SaleList.Currency`), and every call of `Money`/`Ui.Money`/`TapSaleMoney` names it – there is no default to forget. `…Cents` is its smallest
  unit. It is fixed once there is a sale or a shift (`Currencies.CanChange`, 409 `currency_fixed`); a report is of one currency, never a sum of two.
- **Nobody gets a tax rate they did not type** (`TaxRates`): null is "nothing is said about tax", 0 is "0 %". A receipt that states a rate makes whoever charges no tax owe it
  (§ 14c UStG, BFH XI R 41/12), so no default, no proposal by country, and no word about tax where there is no rate.
- **A field an old app does not know stays** when its `PUT` leaves it out (`taxRate`, `barcode`, `receiptHeader`, `receiptFooter`); `-1` and `""` take it away.
- **A product version never changes.** Name, price, kind and tax rate belong to it; another one of them means a new `versionId`. The server computes names and totals from the version.
  It belongs to the list, without a foreign key to its product, and stays when that is deleted: a till without a network may have sold it already. And one that was replaced never
  becomes the present one again: a device that was offline over the new price sends the old one with every other change (`ListService.SaveProductAsync`).
- **An answer per sale** (`SaleService.TakeAsync`): accepted, duplicate or refused with a reason. A refused sale never stops the others.
- A sale names its shift; the server never guesses one. One open shift per person and list (partial unique index), one cancellation per sale (unique index), a closed shift
  does not change any more.
- The till writes a sale to IndexedDB (`js/outbox.js`, database `TapSale`) before anything else, its id is made when the payment opens, `complete` is locked while it writes.
  Batches of 100, one after the other. The store of the till before (`TabSale`) is still read and sent through `legacy-sales`.
- While the payment is open nothing changes: a new state waits (`take`), and a scanner is not heard – its digits are no money, its Enter completes nothing (`till.js` "a scanner").
- A receipt is drawn from the domain's rows (`Receipt.Rows`, `js/receipt.js`), in the till without a network; only its copy `.ts-paper` is printed.
- The service worker keeps only the till (`/Sale`), its files and the pictures; the cache carries the build in its name. Signing out removes it, never the unsent sales.

## The security device (TSE)

[docs/CONCEPT.md](docs/CONCEPT.md) "The security device", [docs/APP-API.md](docs/APP-API.md) "Security device". In `src/TapSale.Web/Fiscal`:
- `FiscalService`: an order begins (`StartAsync`), is given up (`AbortAsync`), a record is written in the transaction of its sale or shift (`WriteAsync`) and signed after the commit
  (`SignAsync`, never throws because of the device, at most 5 s). `TidyAsync` (the worker) ends what was left over. **Nothing is ever signed afterwards.**
- `FiskalyClient`: SIGN DE V2, every failure a `TseException`. `TseGate`: one thing at a time per device, and no customer waits for one that was just away.
- `FiscalSetup` (business, key, making the device step by step, the switch of a list), `ClosingService` (closings per till, with the master data of that moment), `DsfinvkExport`
  (columns from the official `index.xml`, embedded and unchanged; version 3.0 has to be there by 2029).
- The tables `Fiscal*` hang on no list: the records stay when a list is deleted. Do not change a record that has a number.
- The QR code is the domain's `QrCode`, in the browser `js/qr.js`. The till side: `till.js` "a list with a security device".

## The till's layout

`css/tapsale.css`: names at the top (`--ink`, `--brand`, `--display` …) on MatUi's tokens, then the rules of the till, then the rest (`ts-`). The densities of the payment
(`payment-receipt-collapsed` → `-compact` → `-dense` → `-system-input` → `-ultra`) are switched on by `updatePaymentReceiptLayout` until everything fits without scrolling.
Change a number only with the till open at 390, 820, 1024×600, 1280×720 and 1920, light and dark (`tests/e2e`: case "every size", `shots.mjs`).

## Build, test, run

- `dotnet build TapSale.slnx` (no warnings), `dotnet test TapSale.slnx`. Tests that start the app need PostgreSQL: `TAPSALE_TEST_DB` = a connection string that may create
  databases (one per test class); skipped without it. CI has a postgres service.
- `MatUi` and `MatCloud.Modules` come from GitHub Packages: `NUGET_AUTH_TOKEN` with `read:packages`, only in the environment.
- Browser: `tests/e2e` (`npm ci`, `node run.mjs http://localhost:9262`, `node --test money.test.mjs`; pictures: `node shots.mjs <address> <folder>`; README: `--readme`; icons:
  `node icons.mjs`). `browser.mjs` starts Playwright's own headless shell – **never an installed Edge or Chrome on Windows** (every start costs a failed logon).
- Run it locally: `./scripts/redeploy.ps1` (`docker-compose.local.yml`: web 9262, pgAdmin 9263, Postgres 9264).
- Test account everywhere: `admin@example.com` / `Start12345`. Tokens for the apps: `scripts/test-token.mjs` (docs/TESTING.md).
- Compose files: `docker-compose.yml` (main, `:latest`), `.dev.yml` (dev, `:nightly`), `.local.yml` (build). No variables needed for the web service.
- Migrations: product `dotnet ef migrations add <Name> -p src/TapSale.Web -s src/TapSale -o Data/Migrations --context TapSaleDb`; accounts
  `dotnet ef migrations add <Name> -p src/TapSale -s src/TapSale -o Data/Migrations --context AppDbContext`.
- Check every new page at 390, about 820 and desktop, light and dark, and look at the pictures.

## Versions

- App: `TapSaleMajor`/`TapSaleMinor` in `Directory.Build.props`; `main` → release `1.0.<run>-<date>` and `:latest`, `dev` → `nightly-<run>-<date>` and `:nightly`.
- Module: `TapSaleModuleVersion` (packages `TapSale.Web` + `TapSale.CloudModule`, tag `TapSale.Module/v…`): a change of either needs a new version, a published one never changes.
- Domain: `<Version>` in `TapSale.Domain.csproj` (tag `TapSale.Domain/v…`); publish it before a module that needs it.

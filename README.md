<div align="center">

<img src="src/TapSale/wwwroot/img/logo/tapsale-mark.svg" width="96" alt="TapSale" />

# TapSale

**The till for clubs and events – on every phone, tablet and computer, also without a network.**

Tap the products, take the cash, hand back the change. Self-hosted: one app container and PostgreSQL. Port **9262**.

</div>

![The till: products as tiles with categories, the order beside them](docs/images/till.png)

> **Germany:** whoever has to record their takings for tax may record cash sales only with a till that has a certified technical security device (TSE, § 146a AO). TapSale has none
> by itself. A sale list can be connected to the cloud TSE of fiskaly ([below](#security-device-tse)), so far only tried with an imitation of it and switched off for real devices:
> until that changes, do not use TapSale for such takings. Other countries have rules of their own.

---

## Variants

| | Where |
|---|---|
| Web (server, PWA) | **TapSale** (this repository) |
| In MatCloud | the module `tapsale` (packages `TapSale.Web` + `TapSale.CloudModule` from here) |
| Desktop and iOS | apps of their own; they work with this server or with MatCloud through the [app API](docs/APP-API.md) |

## At a glance

**Selling**
- Products as **tiles** or as a **list**, categories as **filters, sections or drill-down**; on a wide screen the order stands beside the products
- Every sale list has its **currency** (148 of them, with their decimals); amounts of two currencies are never added
- Payment with its **own keypad** and the notes of the currency (€5, €10, €20, €50), the **change** large; more deposit back than sold is **paid out**
- The payment never scrolls: on a low screen it folds step by step until everything fits
- **Deposit** charged and returned as products of their own
- **Barcodes**: a scanner with a cable or by Bluetooth adds the product to the order, wherever the focus is – and never while somebody pays
- **Receipts** to print (any printer of the device, a receipt printer with its driver too) or to share, also without a network, with head and foot of one's own
- **Tax rates** per product, if one charges tax: the tax stands on the receipt and in the report. Without a rate not a word is said about tax

**Without a network**
- Installed as an app the till **starts and sells offline**; sales wait on the device and are sent by themselves, in portions, each exactly once
- The server answers for **every sale on its own**: one it cannot take holds up none of the others and is listed under "Not transferred" with the reason
- A sale keeps the price, the moment and the **shift** it was sold in, whenever it arrives

**Together**
- A **sale list** is shared with people: **managers** change products, cancel and see every sale; **sellers** sell and see their own
- Several tills sell on one list; new products and prices appear on all of them by themselves

**Counting**
- **Cash shifts** with the opening cash, the counted cash and the difference – one open shift per person and list, and a closed one stays as it was counted
- **History** with search and filters, **cancelling** by an opposite entry (once, whoever taps), **CSV** for the spreadsheet of the language
- **Report** by product, day (in the time zone of the person), person, shift and tax rate, with deposit apart from revenue

**For the tax office (Germany)**
- Sale lists can use a **certified cloud TSE** (fiskaly SIGN DE, a contract of one's own): orders, sales, cancellations and the cash of the shifts are signed, the receipts carry all of
  § 6 KassenSichV with the QR code; without a connection selling goes on and the receipt says so
- **Closings** of every till by themselves, the export **DSFinV-K 2.4** and the data of the TSE at the push of a button

**Running it**
- Accounts with e-mail and password, or through **MatIdentity**; the first account is the administrator, then the registration is closed
- English and German, light and dark, phone to desktop; design of [MatDesign](https://github.com/Real-TTX/MatDesign) (MatUi), the accent can be changed
- Everybody downloads their data and deletes their account themselves; what they sold at other people's lists stays there without their name

## Screenshots

| Payment | Dark |
|---|---|
| ![Payment with keypad, quick notes and change](docs/images/payment.png) | ![The till in dark](docs/images/till-dark.png) |

| Report | History |
|---|---|
| ![Report by product, day, person and shift](docs/images/report.png) | ![History with filters](docs/images/history.png) |

| Products of a list | Sharing |
|---|---|
| ![Products in the order of the till](docs/images/products.png) | ![Managers and sellers of a list](docs/images/sharing.png) |

| Phone | |
|---|---|
| ![The till on a phone](docs/images/phone-till.png) | ![Payment on a phone](docs/images/phone-payment.png) |

## Starting

```bash
docker compose up -d                                       # release (branch main, image :latest)
docker compose -f docker-compose.dev.yml up -d             # development (branch dev, image :nightly), with pgAdmin on 9263
docker compose -f docker-compose.local.yml up -d --build   # from this folder, with pgAdmin (9263) and Postgres on 9264
```

Open **http://localhost:9262** and register: the first account is the administrator. After that the registration is **closed**; an administrator adds accounts
(*Administration → Users*) or opens it (*Administration → System*).

The compose files need no variables. Volumes of a stack: `web-data` (`/data`: the keys of the sessions, the pictures, the connections) and `db-data` (PostgreSQL) – back up
both. On the internet, put a reverse proxy with https in front (the offline start of the till needs https) and change the password of the database in the compose file.
The app runs as a user without rights (uid 1654) and checks itself (`/api/health`).

### Coming from the TapSale with SQLite

A server that finds the old `tabsale.db` in its data folder and has no account yet takes everything over, once: accounts (with their user name and password until an e-mail
address is entered in the settings), lists, products with all prices, pictures, shifts and sales. The lists belong to the first administrator; administrators and managers of
before become managers, the others sellers. The old file is only read.

```bash
docker compose create web                                                    # makes the volume
docker run --rm -v tabsale-data:/old:ro -v tapsale_web-data:/data alpine \
  sh -c "cp -r /old/tabsale.db* /old/uploads /old/theme.json /data/ 2>/dev/null; chown -R 1654:1654 /data"
docker compose up -d
```

Stop the old container first. A till that still has unsent sales of before sends them when it is opened at the same address and the person signs in.

### Settings (environment)

None is needed.

| Variable | Meaning |
|---|---|
| `ConnectionStrings__Default` | PostgreSQL (default in the image: `Host=db;Port=5432;Database=tapsale;Username=tapsale;Password=tapsale`) |
| `DataDirectory` | the data folder (default `/data`) |
| `TapSale__Tse__Live` | `true`: keys for **real** security devices are taken, not only those of fiskaly's test environment (default `false`, see [below](#security-device-tse)) |
| `SignIn__PerMinute` | sign-in attempts per address and minute (default 10); an account locks itself for ten minutes after eight wrong passwords |
| `TAPSALE_ADMIN_PASSWORD` | an installation without a setup: while there is no account, the start makes the administrator with this password (at least 10 characters). Mattiverse sets it |
| `MAT_API_KEY` | key of the platform API `/api/*` (header `X-Api-Key`) |
| `MAT_PUBLIC_URL` | the public address (the sign-in of the apps shows it); *Administration → System* shows it read-only then |
| `MAT_FRAME_ANCESTORS` | origins that may show TapSale in a frame (Mattiverse) |
| `MATIDENTITY_AUTHORITY`, `_CLIENT_ID`, `_CLIENT_SECRET`, `_INTERNAL_URL` | sign-in through MatIdentity (default client `tapsale`); `/Account/Login?local=1` stays the way in with a password |

## Security device (TSE)

*Sale lists → TSE and tax office*: who sells, the API key of fiskaly SIGN DE (a contract of one's own), the device, and which lists use it. The key is kept encrypted with the
keys of the server (its data folder) and never reaches a till; the records for the tax office stay in the database when a list is deleted, and go only with the account of its owner.

**State of 19.12.2026:** written after fiskaly's description (SIGN DE V2, OpenAPI 2.2.3), the DSFinV-K 2.4 and the KassenSichV, and tested against an imitation
(`tests/FakeTse`). It was never run with a device of fiskaly, not even one for tests, and nobody has checked the export with a tax office. So the server takes only keys of the test
environment until `TapSale__Tse__Live=true`. Before that: sell with a test key, check a receipt with a scanner for TSE receipts and the export with the tax adviser. The
report of every till to the tax office (Mein ELSTER) is the business's own; the page has what the form asks for. This is no tax advice.

## Apps

An app asks for the address of the server and signs in with a code that the person allows in the browser (*Settings → Connected apps*). [docs/APP-API.md](docs/APP-API.md) is
the contract; [docs/TESTING.md](docs/TESTING.md) says how to get a token for tests. The records, the rules for money, totals, shifts and reports and the cases every port has
to pass are the package `TapSale.Domain` (NuGet) and `TapSaleFixtures` (Swift, `Package.swift`).

## Developing

.NET 10, ASP.NET Core Razor Pages, EF Core with PostgreSQL, MatUi and MatPlatform. `src/TapSale.Web` is the product, `src/TapSale` the standalone server around it,
`src/TapSale.CloudModule` the adapter for MatCloud; [CLAUDE.md](CLAUDE.md) explains the parts.

```bash
dotnet build TapSale.slnx
dotnet test TapSale.slnx            # TAPSALE_TEST_DB: a PostgreSQL where databases may be created; without it those tests are skipped
cd tests/e2e && npm ci && node run.mjs http://localhost:9262
```

`MatUi` and `MatCloud.Modules` come from GitHub Packages (`nuget.config`): set `NUGET_AUTH_TOKEN` to a token with `read:packages`.

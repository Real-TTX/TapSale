# TapSale: one product, four places

Decided 19.12.2026. The owner: bring TapSale to the state of the newest Docker projects, a desktop app in MatLauncher, an iOS app "wo man die daten in der
cloud speichern kann und sharen kann … mit matcloud und angabe von server – wie bei matphoto bzw matdo".

## The shape (that of MatDo, MatDesign docs/PRODUCT-MODULES.md)

| Part | Repository | What |
|---|---|---|
| `TapSale.Domain` | TapSale | The records, money, prices, shifts, reports, CSV. Pure, trimmable, a NuGet package; shared fixtures that the Swift port passes too |
| `TapSale.Web` | TapSale | **The product**: data (PostgreSQL, schema `tapsale`), business layer, app API, the pages. Knows no host |
| `TapSale` | TapSale | The standalone server: accounts (e-mail), device sign-in, MatIdentity, MatPlatform, administration, PWA. Port 9262 |
| `TapSale.CloudModule` | TapSale | The adapter for MatCloud: app id `tapsale`, pages under `/TapSale`, app API under `/api/v1/tapsale` |
| TapSale for Windows and macOS | TapSaleDesktop | Avalonia + MatDesktop, launcher id `tapsale` |
| TapSale for iPhone and iPad | TapSaleMobile | SwiftUI + MatKit, bundle `info.schmoldt.tapsale` |

**Why a module and not the general sync:** MatCloud's general sync stays inside one account. Sharing a list with other accounts needs the product's own rules,
so MatCloud hosts the product. Sharing is written once, in `TapSale.Web`, and works on an own server and in MatCloud alike.

The name stays **TapSale** (a brand of its own like KommasKorrektus), without Mat or Thix.

## The idea

- A **sale list** (Verkaufsliste) is what is sold at one event or counter: categories and products. It belongs to the person who made it (**owner**) and is
  **shared** with others, each as **manager** (changes products, cancels, sees every sale) or **seller** (sells, sees their own sales and shifts).
- An administrator of the server manages accounts. They do not see the lists of others, as in MatDo and MatCloud.
- **Selling never waits for the network.** A till writes the sale on the device first, then sends it. Only at a list with a certified security device (TSE) the receipt waits for the
  signature, at most six seconds, and goes on without it.
- **Every record has an id made on the device** (GUID). Every write is an idempotent `PUT` or a batch that may be sent again. A client therefore has one
  outbox and replays it in order; a list made without a server moves to one by replaying everything.
- **A sale is never changed or deleted**, only cancelled by the opposite sale. It keeps the names and prices it was sold with.
- **Reports are the domain's**, computed from the sales. Clients mirror the sales they may see and show the same numbers offline.

## The security device (TSE, Germany)

Decided 19.12.2026, after "Bau jetzt noch die TSE-Anbindung ein".

- **The server speaks to the device, never a till.** The keys of a business do not belong on the phones of its helpers, and one device serves all tills. So a list kept on one
  device only has no TSE.
- **fiskaly SIGN DE** first: certified, in the cloud, with a description everybody can read. Another maker would be another class beside `FiskalyClient`.
- **A business per account, a switch per list.** What is recorded (`FiscalRecord`) is written in the transaction of the sale and signed after it; the number of a receipt counts per
  till without a gap. What was not signed stays so, with the reason.
- **Live devices only when somebody says so** (`TapSale:Tse:Live`): they cost money, cannot be deleted, and their receipts count.

## Connections of an app (desktop and iOS)

1. **Auf diesem Gerät**: no account. Can be moved to 2 or 3 later ("Übertragen nach …").
2. **MatCloud** (default address `https://matcloud.info`, changeable).
3. **Server**: the address of a TapSale.

Several connections at once; the list chooser shows the lists of all of them.

## Data of before

The old app kept SQLite in `/app/data/tabsale.db`. A new server that finds `tabsale.db` in its `/data` and has no account yet takes it over once: people
(the old user name stays an alias until an e-mail is set), lists (owner = the first administrator, the others by their old role), products with every price
version, sales, shifts, pictures.

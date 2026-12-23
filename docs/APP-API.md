# The app API

Spoken by TapSale for Windows, macOS, iPhone and iPad. The same calls and bodies in two places:

| Where | Base | Sign-in |
|---|---|---|
| An own TapSale server | `https://<server>/api/apps/v1` | `device/start`, `device/poll` (below), token `tps_…` |
| MatCloud | `https://<cloud>/api/v1/tapsale` | MatCloud's own (`/api/v1/devices/link`), app id `tapsale`, contract ≥ 1.39.0; header `X-MatCloud-Protocol: 1` |

JSON, camelCase, enums as text in camelCase, nulls left out. Ids are GUIDs in lower case, **made by the client** unless said otherwise. Money is a whole number of the
smallest unit of the list's currency (`…Cents`, 64 bit; "Currency" below). Moments are ISO 8601 in UTC. Unknown fields are ignored and never an error. `Authorization: Bearer <token>` on every call but the
device sign-in.

**Errors**: `{ "error": "<code>", "message": "<sentence in the person's language>", "field"? }`. The guard of MatCloud answers without `error`: go by the status.
400 `invalid_body` · 401 signed out (the app signs the connection out, keeps its data and its outbox) · 403 `forbidden` (the person sees it, but their role is
not enough) · 404 `not_found` (also: exists, but is not theirs) · 409 a conflict (code below) · 413 · 422 `invalid` with `field` · 429 `rate_limited` · 507 the
space of the account is full. **An outbox keeps** a call after a network failure, 401, 408, 429 and 5xx (507 too); any other 4xx drops that one call and shows its message.

## Device sign-in (own server only)

As MatDo, MatPhoto and MatPaper (MatKit `DeviceSignIn`): `POST device/start { "client": "tapsale" | "tapsale-ios", "deviceName" }` →
`{ deviceCode, userCode: "WXYZ-1234", verificationUrl: "<server>/Account/Apps/Link?code=…", interval: 3, expiresIn: 600 }`; `POST device/poll { deviceCode }` →
428 `authorization_pending` · 200 `{ token, accountName }` exactly once · 400 `access_denied` · 400 `expired_token`. `POST device/logout` (with the token) → 204.
A server without this API answers 404: "the server needs an update".

## Records

```jsonc
// List
{ "id", "name", "currency": "EUR",                                                        // ISO 4217, see "Currency"
  "categoryDisplayMode": "filter|sections|drilldown", "isActive": true,
  "role": "owner|manager|seller", "owner": { "id", "name" }, "memberCount": 3,          // people beside the owner
  "receiptHeader"?, "receiptFooter"?,                                                    // see "Tax, barcode, receipt"
  "scope": "all|own",                                                                    // whose sales the feed carries
  "categories": [ Category ], "products": [ Product ], "revision": 41, "updatedAt" }
// Category
{ "id", "name", "color": "#167D6D", "icon": "tag", "sortOrder": 10, "isActive": true }
// Product
{ "id", "versionId", "name", "priceCents": 350, "kind": "product|depositCharge|depositReturn", "taxRate"?: 1900, "barcode"?, "categoryId"?, "color", "icon", "imageId"?, "sortOrder", "isActive" }
// Shift
{ "id", "listId", "seller": { "id", "name" }, "name"?, "openingCents", "openedAt", "closedAt"?, "countedCents"?, "revision" }
// Sale
{ "id", "listId", "shiftId"?, "kind": "sale|cancellation", "originalId"?, "seller": { "id", "name" }, "device", "soldAt", "recordedAt",
  "totalCents", "tenderedCents"?, "changeCents"?, "lines": [ Line ], "revision" }
// Line
{ "productId", "versionId", "name", "kind", "priceCents", "taxRate"?, "quantity", "totalCents" }     // priceCents ≥ 0; totalCents is negative for depositReturn and in a cancellation
```

Person ids are strings of the host. Icons: the set of `ProductIconCatalog` (`tag drink beer food sausage dessert coffee wine snack icecream ticket deposit`); an
unknown one is shown as `tag`.

**A product's version.** `versionId` names one state of name, price, kind and tax rate. A client that changes one of them makes a **new** `versionId`; every other change keeps
it. A sale names the version it was sold with, so a price changed offline and the sales after it arrive right. The server keeps every version for good, also when its product is
deleted: a till that had no network then may have sold it, and those sales count when they come.

**An old version never counts again.** A client that had no network when somebody else changed the price still sends the product with the version it knew, whatever it changed
itself. The server knows that version and that it is no longer the present one: it takes `barcode`, `categoryId`, `color`, `icon`, `sortOrder` and `isActive` of the call and leaves
`versionId`, `name`, `priceCents`, `kind` and `taxRate` as they are now. The answer (200) is the product as it stands. Whoever wants the old price back makes a new version with it. A
product that was deleted meanwhile has no present version: such a call makes it again, as it was sent.

**Making a version of before known.** A sale that still waits in a client may name a version the server never got. The client sends the product with that version first, which makes it
the present one, and right after it the product as it is now – under a **new** `versionId`, because the one it had is an old one by then.

## Currency

Every list has one currency, for its prices, sales and shifts. `TapSale.Domain` `Currencies` (fixture `currencies.json`) is the table every client carries: the code, **how many
decimals an amount has** (0, 2 or 3: `350` is 3.50 €, 350 ¥, 0.350 KWD – for good, it never changes for a code), the sign, four notes, the regions.

- `PUT lists/{id}` without `currency` keeps the one the list has; a new list without one is in `EUR`. A code that is not in the table: 422 `invalid`, field `currency`.
- It changes only while the list has **no sale and no shift**; and to a currency with **other decimals** only while it has no product either (the prices keep their number: 3.50 €
  becomes 3.50 CHF). Otherwise 409 `currency_fixed`, and nothing of that call is done. With other decimals the versions of deleted products go too, because their prices would be
  other amounts: a sale of one that comes later is refused (`product_unknown`).
- A server without `"currency"` in `features` ignores the field and makes every list in euros: a client offers no other currency there ("the server needs an update").
- A code a client does not know (a newer server): two decimals, the code as the sign.
- **Amounts of different currencies are never added**: a report over several lists is of one currency. The CSV names the currency in a column of its own.

## Tax, barcode, receipt

Three things a product or list may have; each has its own word in `features` (`tax`, `barcode`, `receipt`). The rules are `TapSale.Domain` `TaxRates`, `Barcodes` and `Receipt`
(fixtures `tax.json`, `barcodes.json`, `receipts.json`).

- **A field that is left out of a `PUT` changes nothing**, because an app from before knows none of them. Taking one away is said: `taxRate: -1`, `barcode: ""`,
  `receiptHeader: ""`, `receiptFooter: ""`. Answers never carry these: what is not there is left out.
- **`taxRate`** is the tax inside the end price in hundredths of a percent (`1900` = 19 %, `810` = 8.1 %, `0` = "0 %"; 0 … 10000). Not there means: **nothing is said about tax** –
  not on a receipt, not in a report, not in a form that nobody asked. A client never proposes a rate the person did not type somewhere in that list: whoever charges no tax
  owes it as soon as a receipt states a rate (§ 14c UStG). The rate belongs to the version of the product; a sale keeps the one it was sold with.
- **`barcode`** is 1 … 64 printable ASCII characters, kept as `Barcodes.Clean` writes it (no spaces; a UPC-A of 12 digits with a nought in front). It belongs to no version. Two
  products may have the same one (two devices without a network): the till asks then, and a form says who has it already.
- **`receiptHeader`, `receiptFooter`**: at most 8 lines and 400 characters, apart by `\n`. Without a header the name of the list stands at the top.
- **The receipt** is made by every client itself, from the sale and the list, so it is there without a network: `Receipt.Rows` gives the rows, the client draws them for its printer.
  The last row says that it is no fiscal receipt, and it stays.
- A server without one of the words ignores the field: a client hides it there ("the server needs an update") and does not move a list there that uses it.

## Security device

A list of a server that has the word `"tse"` in `me.features` can belong to a business with a certified technical security device (TSE, § 146a AO). Only its owner sets that up,
in the browser (`/Tse`); a client never asks for a key. The server speaks to the device; the keys never reach a till.

- **`List.fiscal`** (`FiscalSeller`: `name, street, postalCode, city, taxNumber?, vatId?, exemptNote?, isTest`) is there when the sales of the list go through a device. Its
  absence means that they do not. Such a list is in euros, its products have 19 %, 7 % or no rate (422 `taxRate` otherwise), its currency is fixed. It is not moved or copied to
  another connection: the records of the tax office stay where they are.
- **`tillId`** is a GUID the app makes once at its installation (the browser: once): the till. The server gives it its serial number. It goes with `SaleInput`, `CancelInput`,
  `ShiftInput`, `ShiftCloseInput`. Without one the server takes the name of the device.
- **An order begins with its first product** (the basket was empty): the client makes the id of the later sale, keeps it and the moment with the basket, and calls
  `tse/{id}/start`. It does not wait for the answer and does not repeat it. An order that is emptied again is told with `tse/{id}/abort` and the lines that stood in it: that call
  waits in the outbox until it got through, with `sentAt` = the clock of the device when it is sent. The next product begins another order.
- **The sale** has that id, `startedAt`, `tillId`, and is written to the disk first, as always. Then the till sends it at once and waits for the answer, at most
  `FiscalRules.Patience` (6 s): `results[].fiscal` is the `FiscalStamp` for the receipt (`till, number, device, transaction, counter, start, end, signature, code, error?, isTest`).
  Without a network it does not wait.
- **No answer**: the till goes on. The receipt gets a stamp with `error: "Keine Verbindung zum Server"` and the serial number the till had last, and the sale in the outbox gets
  the same text as `tseError`. **Nothing is ever signed afterwards**: a sale with `tseError`, or one that is older than `FiscalRules.Late` (2 min: `sentAt` of the batch less
  `soldAt`), is recorded with its reason. A duplicate answers the stamp it got the first time.
- `Sale.fiscal` in the feed is the same stamp. A sale without one was sold without a device.
- **The receipt** is given out (§ 146a (2) AO): after a sale at such a list it opens by itself unless the person chose otherwise. `Receipt.Rows` has all of § 6 KassenSichV; the row
  of the kind `code` is a QR code (`QrCode`, at least 3 cm wide, four light modules around).
- Cancellations, the change at the beginning and the count at the end of a shift are signed by the server; a client only sends its `tillId`, and `sentAt` when the call waited
  in its outbox.

## Calls

| Call | Answer |
|---|---|
| `GET me` | `{ id, name, email, language, timeZone, server: "tapsale" \| "matcloud", version, limits: { salesPerBatch: 100, imageBytes: 5242880 }, features: ["share", "images", "wait", "currency", "tax", "barcode", "receipt", "tse"] }` |
| `GET lists` | `{ state, lists: [ List ] }`, everything the person sees, archived too, with `ETag: "<state>"`; `If-None-Match` → 304 |
| `GET wait?state=<state>&timeout=25` | a long poll, ≤ 30 s: `{ state }` as soon as it is another one (a list, a sale, a shift, a share), else the same one |
| `PUT lists/{id}` `{ name, currency?, categoryDisplayMode?, isActive?, receiptHeader?, receiptFooter? }` | made (201, the caller is the owner) or changed (200, owner or manager) → `List`; 409 `currency_fixed` ("Currency") |
| `DELETE lists/{id}` | owner; 409 `has_sales` while it has sales, unless `?sales=true` (the app asks by typing the name) → 204 |
| `PUT lists/{id}/categories/{id}` `Category` · `DELETE …` | owner, manager → `Category` · 204 (its products keep living without a category) |
| `PUT lists/{id}/products/{id}` `Product` · `DELETE …` | owner, manager → `Product`; 409 `version_conflict` when `versionId` is known with another name, price, kind or tax rate, or of another product or list; an old `versionId` changes no price ("A product's version") · 204, or 409 `has_sales` (archive it: `isActive: false`) |
| `PUT lists/{id}/order` `{ categories: [id], products: [id] }` | → 204 |
| `PUT lists/{id}/products/{id}/image` (the bytes) · `DELETE …/image` | PNG, JPEG, GIF, WebP (by content), ≤ 5 MB → `Product` with a new `imageId` · `Product` |
| `GET images/{imageId}` | the bytes, only for people who see the list; `Cache-Control: private, immutable` |
| `POST sales` `{ sales: [ SaleInput ] }` (≤ 100) | **always 200** for a readable body: `{ results: [ { id, state: "accepted" \| "duplicate" \| "refused", error?, message? } ] }` in the order sent, each sale on its own |
| `POST sales/{id}/cancel` `{ id, cancelledAt }` (`id` = of the cancellation) | owner, manager → 201 `Sale`; the same `id` again → 200; 409 `already_cancelled` |
| `POST tse/{id}/start` `{ listId, tillId, startedAt }` · `POST tse/{id}/abort` `{ listId, tillId, startedAt, endedAt, sentAt, lines }` | at a list with a security device ("Security device"): an order is begun, was given up → `{ id, fiscal }`; 409 `no_tse` |
| `PUT shifts/{id}` `{ listId, openingCents, openedAt }` | opens one → 201 / 200; 409 `shift_open` while the person has another open one on that list |
| `POST shifts/{id}/close` `{ countedCents, name?, closedAt }` | the person's own → `Shift`; again with the same values → 200 |
| `GET lists/{id}/feed?after=<n>&limit=500` | `{ sales: [ Sale ], shifts: [ Shift ], next, hasMore }` by `revision`, oldest first, above `after` (0 = from the start) |
| `GET lists/{id}/members` | owner, manager → `[ { id, name, email, role, isYou } ]`, the owner first |
| `POST lists/{id}/members` `{ person, role: "manager" \| "seller" }` | owner; `person` = the sign-in name or e-mail, exact → 201 the member; 404 `person_unknown`, 409 `already_member` |
| `PUT …/members/{personId}` `{ role }` · `DELETE …/members/{personId}` | owner → the member · 204. A member may delete themselves (leave) |

`SaleInput`: `{ id, listId, shiftId?, soldAt, totalCents, tenderedCents?, lines: [ { productId, versionId, quantity } ], tillId?, startedAt?, tseError? }`; the batch may say
`sentAt`, the clock of the device.

- The server takes names, prices and kinds from the versions, computes every total itself, and refuses a sale whose `totalCents` differs (`total_mismatch`).
- Refusals: `list_unknown`, `product_unknown`, `total_mismatch`, `insufficient_cash`, `shift_unknown`, `invalid` (no lines, quantity not 1…999, an empty id, `soldAt` more
  than a day ahead), `id_taken`. The app keeps a refused sale under "Nicht übertragen" with the message, and can send it again or export it. **It never drops one by itself.**
- A sale may name a closed shift when it was sold while that shift was open (it was offline). `shift_unknown` otherwise.
- A total ≤ 0 (more deposit returned than bought) is a payout: `tenderedCents` is left out.
- A cancellation goes into the original's shift while that is open, else into the canceller's own open shift of that list, else into none.

**The feed.** `revision` counts per list, under a lock, so nothing above `next` was missed. When `scope` or `role` of a list changes, or the list comes back after it
was gone, the client reads its feed from 0 again and replaces what it has. A list that is no longer in `GET lists` is gone: the client keeps unsent sales of it as refused
(`list_unknown`) and removes the rest.

## Order of a client's outbox

List → categories → products → pictures → shift opened → sales (batches of 100) → shift closed. One queue, in the order things happened, is enough: every call may be sent twice.
"Übertragen nach …" of a list on this device writes exactly these calls for everything it has.

## Clarifications (from building the server, 19.12.2026)

Nothing above changed its meaning; this is what it left open.

- **Moments** are written with milliseconds and `Z` (`2026-12-19T17:30:00.000Z`) and kept in whole milliseconds; every ISO 8601 moment with an offset is read.
- **A `DELETE` of what is gone already answers 404.** For an outbox that replays, that is "done", not a message for the person.
- **Products**: `imageId` is the server's, a `PUT` of the product does not change it. A `categoryId` the list does not have (any more) is left out instead of refusing the
  product. The id of a category or product that lives in another list answers 404.
- **`scope: "own"`** carries the person's own sales and shifts and the cancellations others made of them: without those their drawer would not add up. A client computes a
  shift from every sale that names it, whoever the seller is.
- **`POST sales`** with more than 100 sales (or none to read) is no batch: 400 `invalid_body`. The same `id` is a `duplicate` when list, seller and total are the same, else
  `id_taken`. A sale into an archived list is accepted: it was sold.
- **A closed shift** takes a sale with `soldAt` between `openedAt` and `closedAt`, with a minute of grace at both ends; an open shift takes any of its person at its list.
  Closing a closed shift with other values: 409 `shift_closed`. A shift may be closed without `countedCents` (the account of its person was deleted).
- **Cancelling**: a cancellation cannot be cancelled (409 `already_cancelled`); an `id` that another sale has: 409 `id_taken`.
- **A deleted account**: its sales at the lists of others stay, with the seller "Deleted account" / "Gelöschtes Konto" (another id, the same for all of them) and an empty
  `device`. They come in the feed again with new revisions; a client replaces by `id`.
- **Codes not named above**: 401 `unauthorized` · 413 `too_large` · 507 `storage_full` · 422 `invalid` with `field` `role` or `person` for members.
- **In MatCloud** the answers before TapSale is reached are MatCloud's own: 401 (the device is signed out), 403 (the app is switched off, or the token belongs to another app)
  and 507 (the plan is full) carry `{ "message": "…" }` in German without `error`. Go by the status there. `version` of `GET me` is the version of the module.
- **A refused shift** (409 `shift_open`: the person has another open one at this list): the client sends the sales it made in that shift without `shiftId` and does not send
  the closing of the shift; it tells the person. The sales are not refused one by one.
- **A 4xx without `error`** is not yet an answer of TapSale (MatCloud's guard, a proxy, another site): the client asks `GET me` first, and the refusal counts only if
  TapSale answers there. A 401 there signs the connection out; anything else keeps the call in the outbox.
- **The same `id` after a refusal**: a refused sale is not stored, so its `id` stays free. Sent again with what was wrong put right (e.g. without the `shiftId` of a shift
  the server never opened, `shift_unknown`), it is accepted.
- **Days** in reports, CSV files and "today" are those of `me.timeZone`, on every device, so the same list shows the same numbers in the web, on the desktop and on the phone.
  A list that is kept on the device only uses the zone of the device.
- **Refused sales** are not in the numbers.
- **The average** of a sale is revenue / (sales - cancellations), rounded half away from zero; there is none when that count is 0. The report of the web shows no average.
- `GET lists` orders lists by name, categories and products by `sortOrder`, then name; the category of a product has no say in its place. `GET wait` with `timeout` above 30 waits 30 s.

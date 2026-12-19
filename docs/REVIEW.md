# Review of TapSale (19.12.2026)

Read on `dev` 9a21092. Severity: **A** = money or access is wrong, **B** = the till or a page stops working, **C** = out of date or untidy.
The rebuild ([CONCEPT.md](CONCEPT.md)) answers every point; a point is closed only with a test that fails on the old behaviour.

| # | Sev. | Where | What happens | Answer |
|---|---|---|---|---|
| 1 | A | `wwwroot/js/sale.js` `sync()` / `SaleService.SyncAsync` | The till sends **all** pending sales at once, the server refuses more than 100. After 101 offline sales nothing ever syncs again. | Batches of 100, one after the other |
| 2 | A | `sale.js` `completeSale` | No guard while the sale is written: a double tap on "Abschließen" stores two sales with two tokens. | The button is locked, the id of the sale is made when the payment opens |
| 3 | A | `SaleService.SyncAsync` | One sale the server cannot take ends the run. It stays first in the queue, so every later sale is stuck behind it. | An answer per sale; a refused one is shown, the others go through |
| 4 | A | `SaleService.SyncAsync` (`CashShiftId`) | An offline sale is put into the shift that is open **when it arrives**, not the one it was sold in. Both counts are wrong. | The sale carries its shift |
| 5 | A | `Program.cs` `OnValidatePrincipal` | The role is a claim of a cookie that lives 10 years and is never read again: a person who is no longer administrator keeps the rights on every signed-in device. | The role comes from the database on every request |
| 6 | A | `Admin/Products/Edit` (`decimal` binding) | With the English UI "3,50" is read as 350 €. | One parser for money, comma and point |
| 7 | A | `SaleService.CancelAsync` | No unique index: two taps at once book two cancellations. A cancellation also changes the totals of a shift that was counted and closed. | Unique index; a closed shift stays closed |
| 8 | B | `SaleService.OpenShiftAsync`, `Sale/Shift` | Two open shifts of one person and list are possible; then `SingleOrDefault` throws and the shift page answers 500 for good. | Partial unique index |
| 9 | B | `sale.js` `completeSale` | A product that was archived while it lay in the cart is `undefined`: the sale cannot be completed any more. | The cart drops it and says so |
| 10 | B | `History/Index` | The container runs in UTC: a day ends at 1 or 2 o'clock, sales after midnight fall into the wrong day. | Time zone of the person |
| 11 | A | `Login`, `Setup` | No limit on sign-in attempts, no lockout; two first visitors at once both become administrator. | Rate limit, lockout, setup under a lock |
| 12 | A | `Admin/Users/Edit` | The last administrator can be demoted, switched off or deleted; a new password leaves old sessions signed in; deleting a person deletes their shifts. | Refused; sessions end; records keep the name |
| 13 | A | `Program.cs` | No forwarded headers (behind the proxy the cookie is not `Secure`), no security headers, no CSP; the container runs as root. | As MatDo / MatFig |
| 14 | B | `service-worker.js` | Pages of a signed-in person (history, administration) stay in the cache after sign-out; scripts are served from the cache without looking at `?v=`, so a new version needs a bump by hand. | Only the till is kept, removed at sign-out; cache named after the build |
| 15 | C | `History` CSV | Names are not guarded against formulas (`=…`), German Excel reads `3.50` as text. | Guarded, decimal comma in German |
| 16 | C | Every request | `LastSeenDate` is written on every request: one SQLite write lock per picture. | At most every five minutes |
| 17 | C | PageModels | Rules and queries in the pages, twice for shifts (page and API). | Business layer only |
| 18 | C | Whole app | No MatUi, MatPlatform, MatIdentity, e-mail sign-in, published image, app API, MatCloud. Bootstrap and jQuery are shipped and not used. | CONCEPT.md |

**Not a fault of the code, but to know:** TapSale is an open cash drawer with a tally, not an electronic recording system with a certified security device
(TSE, § 146a AO). The README and the help say so; whoever is obliged to use one needs another till.

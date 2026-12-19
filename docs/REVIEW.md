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

**Not a fault of the code, but to know:** TapSale has no certified technical security device (TSE). Until 19.12.2026 the README and the help called it "an open cash drawer with a
tally, not an electronic recording system". That does not hold: by the administration's decree on § 146a AO (AEAO no. 1.2) a system is a till as soon as it *can* record and process
cash payments, whatever it is called and whether or not that is used. Whoever has to keep records for tax in Germany and sells with TapSale would need a TSE, receipts (§ 6
KassenSichV), the export DSFinV-K and the report to the tax office. Since then a sale list can be connected to a TSE (README "Security device"): signing, receipts and the export are
built, but not yet tried with a real one and switched off for it; the report stays with the business. § 146a (1) sentence 5 AO also forbids to advertise or distribute such software
*commercially*; a till that can be connected to a TSE may be (AEAO no. 1.18.2). What that means for offering TapSale in Germany is a question for a tax adviser, not for this file.
Other countries have rules of their own.

## Closed by

`tests/TapSale.Tests` (server, against PostgreSQL), `tests/TapSale.Domain.Tests` (rules), `tests/e2e/run.mjs` (the till in a browser; the name of the case).

| # | What holds it | Test |
|---|---|---|
| 1 | The outbox sends batches of 100, one after the other; the server refuses a larger one as a whole | e2e `250 pending` · `SalesTests.A_batch_holds_a_hundred_sales` |
| 2 | The button locks while the sale is written; the id of the sale is made when the payment opens, so the same payment is the same sale | e2e `double tap` · `SalesTests.The_same_batch_twice_at_the_same_moment_is_stored_once` |
| 3 | `SaleService.TakeAsync` answers for every sale; refused ones stay on the device under "Not transferred" (send again, without the shift, save as a file, discard) | e2e `refused sale` · `SalesTests.A_refused_sale_holds_up_none_of_the_others` |
| 4 | The sale names its shift; the server never puts it into another one | e2e `the shift of a sale` · `SalesTests.A_sale_counts_in_the_shift_it_was_sold_in` |
| 5 | The session is a row; role and state of the account come from the database | `AccountTests.An_administrator_who_is_none_any_more_loses_the_rights_at_once` |
| 6 | `Money.TryParse` in TapSale.Domain, the same in `money.js`; what could be two amounts is asked again | `PagesTests.A_price_means_the_same_in_every_language` · `MoneyTests` · `money.test.mjs` |
| 7 | Unique index on the cancelled sale, under the lock of the list; a cancellation of a closed shift belongs to none | `SalesTests.A_sale_is_cancelled_once_also_by_many_at_the_same_moment` · `.A_closed_shift_stays_as_it_was_counted` · `PagesTests.The_history_finds_shows_and_cancels_a_sale_once` |
| 8 | Partial unique index: one open shift per person and list | `SalesTests.A_person_has_one_open_shift_at_a_list` · `PagesTests.The_shift_page_survives_what_must_not_be` |
| 9 | What is no longer sold leaves the order, with a notice; nothing changes while a payment is open | e2e `archived product in the cart` |
| 10 | Days are counted in the time zone of the person (`Days`), in the history, the report and the CSV | `PagesTests.A_day_is_a_day_where_the_person_is` · `ReportTests` |
| 11 | Ten sign-ins a minute per address, ten minutes' lockout after eight failures, the first account under a lock | `SignInLimitTests` · `AccountTests.Too_many_wrong_passwords_lock_the_account` · `SetupTests` |
| 12 | The last administrator stays (decided under a lock); a new password, switching off and deleting end every session and app; a deleted person leaves their records at other people's lists without the name | `AccountTests.The_last_administrator_stays_also_when_two_go_at_the_same_moment` · `.A_new_password_or_an_account_that_is_switched_off_ends_every_session_and_app` · `.A_deleted_person_leaves_the_records_of_others_whole` |
| 13 | Forwarded headers, CSP without inline code, secure cookies behind https, an image that runs as uid 1654 | `PagesTests.Every_answer_carries_the_headers_and_the_cookie_is_secure_behind_the_proxy` · `ArchitectureTests.No_page_has_an_inline_script_or_style` |
| 14 | The worker keeps the till only and is named after the build; signing out clears it, pages are `no-store` | e2e `sign-out leaves nothing behind` · `PagesTests.The_service_worker_keeps_the_till_only_and_is_named_after_the_build` |
| 15 | `SaleCsv`: guarded names, decimal comma and semicolon in German | `PagesTests.The_CSV_is_one_for_the_spreadsheet_of_the_person` · `CsvTests` |
| 16 | Written at most every five minutes | `AccountTests.When_somebody_was_seen_is_written_every_few_minutes_only` |
| 17 | Business layer only | `ArchitectureTests.The_pages_have_no_data_access_and_the_services_no_request` |
| 18 | MatUi, MatPlatform, MatIdentity, e-mail sign-in, app API, MatCloud module; Bootstrap and jQuery are gone | `PlatformTests` · `SignInTests` · `tests/TapSale.CloudModule.Tests` |

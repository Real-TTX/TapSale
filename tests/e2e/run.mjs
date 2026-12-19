// The till in a real browser against a running test server: what docs/REVIEW.md found, and that selling goes on without a network.
//   node run.mjs http://localhost:9262 [--only "double tap"] [--tse http://localhost:9290]
// --tse: the server speaks to tests/FakeTse there (docs/TESTING.md); without it the case about the security device is left out.
// Every case makes sale lists of its own for admin@example.com; kasse@example.com is the second person. Only for test servers.
import { launch } from './browser.mjs';
import { ADMIN, SELLER, app, signIn } from './lib.mjs';

const args = process.argv.slice(2);
const only = args.includes('--only') ? args[args.indexOf('--only') + 1] : null;
const [part, parts] = (args.includes('--part') ? args[args.indexOf('--part') + 1] : '1/1').split('/').map(Number); // --part 2/4: every fourth case from the second on
const tse = args.includes('--tse') ? args[args.indexOf('--tse') + 1].replace(/\/$/, '') : null;
const base = (args[0] || 'http://localhost:9262').replace(/\/$/, '');
const device = parts > 1 ? `E2E ${part}` : 'E2E'; // a token replaces the one before of the same device
const admin = app(base, ADMIN, device), seller = app(base, SELLER, device);
const browser = await launch();
let checks = 0, failures = 0;

function check(ok, what) {
  checks++;
  if (!ok) failures++;
  console.log(`${ok ? '  ok  ' : '  FAIL'} ${what}`);
}
const equal = (got, wanted, what) => check(JSON.stringify(got) === JSON.stringify(wanted), `${what}${JSON.stringify(got) === JSON.stringify(wanted) ? '' : ` – got ${JSON.stringify(got)}, wanted ${JSON.stringify(wanted)}`}`);

/** A till: a browser of its own, signed in, at the list. Errors of the page fail the case. */
async function till(list, { email = ADMIN, width = 1280, height = 800, touch = false } = {}) {
  const context = await browser.newContext({ viewport: { width, height }, locale: 'de-DE', timezoneId: 'Europe/Berlin', hasTouch: touch });
  const page = await context.newPage();
  page.errors = [];
  page.setDefaultTimeout(12000);
  page.on('pageerror', e => page.errors.push(e.message));
  page.on('console', m => { if (m.type() === 'error' && !/ERR_INTERNET_DISCONNECTED|Failed to load resource|ERR_FAILED/.test(m.text())) page.errors.push(m.text()); });
  await signIn(page, base, email);
  if (list) { await page.goto(`${base}/Sale?list=${list.id}`); await page.waitForSelector('.product-card'); }
  return page;
}
const tap = (page, name, times = 1) => page.locator(`.product-card:has-text("${name}") .product-add`).click({ clickCount: 1 }).then(() => (times > 1 ? tap(page, name, times - 1) : null));
const pay = async (page, cash) => { await page.click('#payBar'); for (const c of [].concat(cash ?? [])) await page.click(`[data-cash="${c}"]`); };
const count = (page, kind) => page.evaluate(k => window.TapSaleOutbox[k](window.TapSale.person).then(all => all.length), kind);
const until = async (read, wanted, ms = 15000) => {
  const end = Date.now() + ms;
  for (let value; ; await new Promise(r => setTimeout(r, 150))) { value = await read(); if (JSON.stringify(value) === JSON.stringify(wanted) || Date.now() > end) return value; }
};
const close = async page => { equal(page.errors, [], 'no error on the page'); await page.context().close(); };

const cases = {
  async 'a security device'() {
    if (!tse) { console.log('  left out (--tse)'); return; }
    const fault = kind => fetch(`${tse}/fault?kind=${kind}`, { method: 'POST' });
    await fault('none');
    const list = await admin.make(`TSE ${Date.now().toString(36)}`, [['Coffee', 250, { taxRate: 1900 }], ['Roll', 300, { taxRate: 700 }]]);
    const page = await till(null);
    await page.goto(`${base}/Tse`);
    if (await page.locator('form[action*="handler=Use"]').count() === 0) {
      for (const [name, value] of Object.entries({ Name: 'TSV Musterstadt e. V.', Street: 'Am Sportplatz 1', PostalCode: '12345', City: 'Musterstadt', TaxNumber: '12/345/67890' })) await page.fill(`input[name=${name}]`, value);
      await page.click('form[action*="handler=Business"] button[type=submit]');
      await page.fill('input[name=ApiKey]', 'test_key'); await page.fill('input[name=ApiSecret]', 'test_secret');
      await page.click('form[action*="handler=Key"] button[type=submit]');
      await page.click('form[action*="handler=Device"] button[type=submit]');
    }
    await page.click(`.ts-switches li:has-text("${list.name}") button`);
    await page.click('dialog[open] .mat-btn--primary');
    await page.waitForSelector(`.ts-switches li:has-text("${list.name}") .mat-pill--ok`);
    await page.goto(`${base}/Sale?list=${list.id}`); await page.waitForSelector('.product-card');

    await tap(page, 'Coffee', 2); await tap(page, 'Roll');
    await pay(page, '1000'); await page.click('#completeSale');
    await page.waitForSelector('#receiptDialog[open]');
    const receipt = () => page.locator('#receiptPaper').innerText();
    const first = await receipt();
    check(/TSV Musterstadt e\. V\.[\s\S]*Tax no\. 12\/345\/67890[\s\S]*TAPSALE-[0-9A-F]{12}[\s\S]*TSE transaction[\s\S]*Signature [\w+/=]{60}/.test(first), 'the receipt opens by itself and carries the signature');
    equal(await page.locator('#receiptPaper .ts-receipt__code path').count(), 1, 'and the QR code');
    check((await page.locator('#receiptPaper .ts-receipt__code').boundingBox()).width > 110, 'which is wide enough');
    await page.keyboard.press('Escape');
    const stamp = (await admin.feed(list.id))[0].fiscal;
    equal([stamp.number, Boolean(stamp.signature), stamp.error ?? null], [1, true, null], 'the server has the same');

    // given up: written down, also without a network at that moment
    await tap(page, 'Coffee');
    await page.locator('.product-card:has-text("Coffee") .product-minus').click();
    await page.context().setOffline(true);
    await tap(page, 'Roll', 2);
    await page.locator('[data-reset-cart]:visible').first().click(); await page.locator('dialog[open] button:has-text("Clear")').last().click();

    // sold without a network: at once, and the receipt says why
    await tap(page, 'Roll');
    await pay(page, '500');
    const begin = Date.now();
    await page.click('#completeSale'); await page.waitForSelector('#receiptDialog[open]');
    check(Date.now() - begin < 1500, 'nobody waits for a device without a network');
    check(/Security device \(TSE\) not available\s+Keine Verbindung zum Server[\s\S]*TAPSALE-/.test(await receipt()), 'the receipt says that the device was not there');
    await page.keyboard.press('Escape');
    await page.context().setOffline(false);
    equal(await until(async () => (await admin.feed(list.id)).map(s => s.fiscal.error ?? ''), ['', 'Keine Verbindung zum Server']), ['', 'Keine Verbindung zum Server'], 'and it is never signed afterwards');

    // the device is away, the server is there; then it is too slow
    await fault('down');
    await tap(page, 'Coffee'); await pay(page, '500'); await page.click('#completeSale'); await page.waitForSelector('#receiptDialog[open]');
    check(/Keine Verbindung zur TSE/.test(await receipt()), 'an outage of the device stands on the receipt');
    await page.keyboard.press('Escape');
    await fault('none');
    await tap(page, 'Coffee'); await page.waitForTimeout(600);
    await fault('slow');
    await pay(page, '500');
    const slow = Date.now();
    await page.click('#completeSale'); await page.waitForTimeout(400);
    equal([await page.textContent('#completeSale'), await page.textContent('#changeTotal')], ['Signing …', '€2.50'], 'the change stands there while the till waits');
    await page.keyboard.press('Escape'); await page.click('[data-cash="1000"]', { force: true });
    await page.waitForSelector('#receiptDialog[open]', { timeout: 9000 });
    check(Date.now() - slow < 7500, `and not for long (${Date.now() - slow} ms)`);
    check(/not available/.test(await receipt()), 'then it goes on without');
    await page.keyboard.press('Escape');
    await fault('none');
    equal(await page.textContent('#orderTotal'), '€0.00', 'the order is sold');

    await page.goto(`${base}/Tse`);
    check(/Records not closed yet: [1-9]\d*/.test(await page.locator('main').innerText()), 'the page counts what is not closed');
    const numbers = (await admin.feed(list.id)).map(s => s.fiscal.number);
    equal(numbers, [...new Set(numbers)], 'every receipt has a number of its own');
    await close(page);
  },

  async 'a scanner'() {
    const list = await admin.make(`Scanner ${Date.now().toString(36)}`, [['Cola', 250, { barcode: '4006381333931' }], ['Chips', 300, { barcode: '036000291452' }], ['Los', 100, { barcode: 'LOS-7' }], ['Los rot', 100, { barcode: 'LOS-7' }]]);
    const page = await till(list);
    const scan = async (code, delay = 4) => { await page.keyboard.type(code, { delay }); await page.keyboard.press('Enter'); await page.waitForTimeout(120); };
    await scan('4006381333931'); await scan('4006381333931'); await scan('036000291452');
    equal(await page.textContent('#orderTotal'), '€8.00', 'every scan adds one, also with the code of a scanner with a cable');
    // the keyboard stands on a product: its button is not pressed by the Enter of the scanner
    await page.locator('.product-card:has-text("Cola") .product-add').focus();
    await scan('036000291452');
    equal(await page.textContent('#orderTotal'), '€11.00', 'nothing else is tapped by it');
    await scan('LOS-7');
    check(await page.locator('dialog[open]:has-text("Los, Los rot")').count() === 1, 'two products with one code: the person chooses');
    await page.locator('dialog[open] button').last().click();

    // while somebody pays a code is no money
    await page.click('#payBar'); await page.click('[data-cash="500"]');
    await scan('4006381333931');
    equal([await page.inputValue('#givenInput'), await page.locator('#paymentDialog[open]').count()], ['€5.00', 1], 'a scan while paying changes and completes nothing');
    await page.keyboard.press('Escape');
    await page.evaluate(() => document.activeElement.blur());
    for (const key of '1234') { await page.keyboard.press(key); await page.waitForTimeout(90); }
    await page.keyboard.press('Enter');
    await page.waitForTimeout(150);
    equal(await page.locator('dialog[open]').count(), 0, 'a person who types is no scanner');

    await scan('999888777');
    await page.locator('dialog[open] button:has-text("Create product")').click();
    await page.waitForURL(/barcode=999888777/);
    equal(await page.inputValue('input[name=Barcode]'), '999888777', 'an unknown code begins a product');
    await page.focus('input[name=Barcode]'); await page.keyboard.press('Enter'); await page.waitForTimeout(200);
    check(/barcode=999888777/.test(page.url()), 'the Enter of a scanner does not send the form');
    await close(page);
  },
  async 'a receipt'() {
    const list = await admin.make(`Beleg ${Date.now().toString(36)}`, [['Cola', 250, { taxRate: 1900 }], ['Bratwurst im Brötchen mit Senf und Röstzwiebeln', 350, { taxRate: 700 }]], { receiptHeader: 'TSV Musterstadt e. V.\nAm Sportplatz 1', receiptFooter: 'Danke!' });
    const page = await till(list, { width: 390, height: 844, touch: true });
    await page.evaluate(() => { window.printed = 0; window.print = () => { window.printed++; }; });
    check(await page.locator('#lastReceipt').isHidden(), 'no receipt before the first sale');
    await page.context().setOffline(true);
    await tap(page, 'Cola', 2); await tap(page, 'Bratwurst');
    await pay(page, 1000); await page.click('#completeSale');
    await page.click('#lastReceipt');
    const text = (await page.innerText('#receiptPaper')).replace(/\u00a0/g, ' ').replace(/\s+/g, ' ');
    check(/TSV Musterstadt e\. V\. Am Sportplatz 1 .*2 × €2\.50 €5\.00 A .*Total €8\.50 Cash given €10\.00 Change €1\.50 A Net €4\.20 19% VAT €0\.80 B Net €3\.27 7% VAT €0\.23 Danke! Not a fiscal receipt/.test(text), `the receipt is there without a network: ${text}`);
    if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/receipt-dialog.png` });
    await page.check('#receiptAlways');
    await page.click('#receiptDialog [data-print]');
    equal(await page.evaluate(() => window.printed), 1, 'it is printed');
    await page.emulateMedia({ media: 'print' });
    equal(await page.evaluate(() => [...document.body.children].filter(e => getComputedStyle(e).display !== 'none').map(e => e.className)), ['ts-paper'], 'only the receipt is on the paper');
    if (process.env.SHOTS) { await page.setViewportSize({ width: 302, height: 520 }); await page.screenshot({ path: `${process.env.SHOTS}/receipt-paper.png` }); await page.setViewportSize({ width: 390, height: 844 }); }
    await page.emulateMedia({ media: null });
    await page.evaluate(() => dispatchEvent(new Event('afterprint'))); await page.waitForTimeout(1200);
    equal(await page.locator('.ts-paper').count(), 0, 'and the page is as before');
    await page.keyboard.press('Escape');
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale');
    check(await page.waitForSelector('#receiptDialog[open]', { timeout: 5000 }).then(() => true, () => false), 'after every sale, when the person wants it');
    await page.context().setOffline(false);

    // the receipt of the history is the same
    const [first] = await until(async () => { const all = await admin.feed(list.id); return all.length === 2 ? all : null; }, 'never', 8000) ?? [];
    await page.goto(`${base}/History/${first.id}`);
    equal((await page.innerText('.ts-receipt')).replace(/\u00a0/g, ' ').replace(/\s+/g, ' '), text, 'the server writes the same receipt');
    page.errors = page.errors.filter(e => !/fetch|network|offline/i.test(e));
    await close(page);
  },
  async 'a currency of its own'() {
    // names of this run: the till's list has those of the runs before too
    const run = Date.now().toString(36);
    const yen = await admin.make('Matsuri', [['Tee', 350]], { currency: 'JPY' }), dinar = await admin.make(`Souk ${run}`, [['Tee', 1250]], { currency: 'KWD' });
    const dong = await admin.make(`Chợ ${run}`, [['Tee', 45000]], { currency: 'VND' });
    const page = await till(yen, { width: 390, height: 844, touch: true });
    const notes = () => page.evaluate(() => [...document.querySelectorAll('#quickCash button')].map(b => b.textContent.replace(/\u00a0/g, ' ')));
    await tap(page, 'Tee', 4);
    equal(await page.textContent('#orderTotal'), '¥1,400', 'yen have no decimals');
    equal(await notes(), ['¥500', '¥1,000', '¥5,000', '¥10,000'], 'the notes of Japan');
    await pay(page, '5000');
    equal(await page.textContent('#changeTotal'), '¥3,600', 'the change');
    await page.click('#clearGiven');
    for (const key of '1400') await page.click(`[data-key="${key}"]`);
    equal(await page.inputValue('#givenInput'), '¥1,400', 'typed digits are whole yen');
    await page.click('#completeSale');
    equal(await until(async () => (await admin.feed(yen.id)).map(x => [x.totalCents, x.tenderedCents]), [[1400, 1400]]), [[1400, 1400]], 'and it arrives like that');

    // another list in the same till: its currency, its notes
    await page.click('#saleListOpen'); await page.click(`.sale-list-option:has-text("${dinar.name}")`);
    await tap(page, 'Tee');
    equal((await page.textContent('#orderTotal')).replace(/\u00a0/g, ' '), 'KWD 1.250', 'dinars have three');
    await pay(page, '5000');
    equal((await page.textContent('#changeTotal')).replace(/\u00a0/g, ' '), 'KWD 3.750', 'five dinars are 5.000');
    await page.keyboard.press('Escape');
    await page.click('#saleListOpen'); await page.click(`.sale-list-option:has-text("${dong.name}")`);
    await tap(page, 'Tee', 3);
    await pay(page);
    const fits = await page.evaluate(() => [...document.querySelectorAll('#quickCash button')].every(b => b.scrollWidth <= b.clientWidth));
    check(fits, `long notes fit on a phone: ${(await notes()).join(', ')}`);
    if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/dong.png` });

    // without a network the till knows the currency too
    await page.keyboard.press('Escape');
    await page.context().setOffline(true);
    await pay(page, '200000'); await page.click('#completeSale');
    equal(await count(page, 'pending'), 1, 'a sale waits');
    await page.context().setOffline(false);
    equal(await until(async () => (await admin.feed(dong.id)).map(x => [x.totalCents, x.changeCents]), [[135000, 65000]]), [[135000, 65000]], 'and arrives');
    page.errors = page.errors.filter(e => !/fetch|network|offline/i.test(e));
    await close(page);
  },
  async 'a sale with change'() {
    const list = await admin.make('Verkauf', [['Cola', 250], ['Wurst', 350], ['Becher zurück', 200, { kind: 'depositReturn' }]]);
    const page = await till(list);
    await tap(page, 'Cola', 2); await tap(page, 'Wurst'); await tap(page, 'Becher zurück');
    await page.click('.product-card:has-text("Cola") .product-minus');
    equal(await page.textContent('#orderTotal'), '€4.00', 'the total of the order');
    await page.click('#payBar');
    check(await page.isDisabled('#completeSale'), 'nothing is completed without cash');
    for (const key of ['3', '9', '9']) await page.click(`[data-key="${key}"]`);
    check(await page.isDisabled('#completeSale'), 'nor with one cent too little');
    await page.click('#clearGiven'); await page.click('[data-cash="1000"]');
    equal(await page.textContent('#changeTotal'), '€6.00', 'the change');
    await page.click('#completeSale');
    const sales = await until(async () => (await admin.feed(list.id)).map(s => [s.totalCents, s.tenderedCents, s.changeCents, s.lines.length]), [[400, 1000, 600, 3]]);
    equal(sales, [[400, 1000, 600, 3]], 'the sale as the server has it');
    equal(await page.textContent('#orderTotal'), '€0.00', 'the order is empty again');
    await tap(page, 'Becher zurück', 2); await page.click('#payBar');
    equal(await page.textContent('#payoutTotal'), '€4.00', 'more deposit back than sold is paid out');
    await page.click('#completeSale');
    equal(await until(async () => (await admin.feed(list.id)).at(-1).totalCents, -400), -400, 'and booked as a payout');
    await close(page);
  },

  // REVIEW 2
  async 'double tap'() {
    const list = await admin.make('Doppeltipp', [['Cola', 250]]);
    const page = await till(list);
    for (let round = 1; round <= 3; round++) {
      await tap(page, 'Cola'); await pay(page, 500);
      await page.evaluate(() => { const b = document.getElementById('completeSale'); b.click(); b.click(); b.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
      await page.waitForSelector('#paymentDialog:not([open])', { state: 'attached' });
      await until(() => count(page, 'pending'), 0);
      equal((await admin.feed(list.id)).length, round, `round ${round}: one sale, however often it was tapped`);
    }
    await close(page);
  },

  async 'offline'() {
    const list = await admin.make('Ohne Netz', [['Cola', 250], ['Wurst', 350]]);
    const page = await till(list);
    // the worker keeps the till; the second visit is already served by it
    await page.evaluate(() => navigator.serviceWorker.ready);
    await page.reload(); await page.waitForSelector('.product-card');
    await until(() => page.evaluate(() => !!navigator.serviceWorker.controller), true);
    await page.context().setOffline(true);
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale');
    await page.waitForSelector('#paymentDialog:not([open])', { state: 'attached' });
    equal(await count(page, 'pending'), 1, 'the sale waits on the device');

    // the till starts without a network: a reload, and a new window of the app
    await page.reload(); await page.waitForSelector('.product-card');
    const cold = await page.context().newPage();
    await cold.goto(`${base}/Sale`); await cold.waitForSelector('.product-card');
    equal(await cold.textContent('#saleListName'), 'Ohne Netz', 'the till starts offline with its list');
    await tap(cold, 'Wurst'); await pay(cold, 500); await cold.click('#completeSale');
    equal(await until(() => count(cold, 'pending'), 2), 2, 'and sells');
    await cold.goto(`${base}/History`).catch(() => {});
    check(new URL(cold.url()).pathname === '/Sale', 'a page that needs the server leads back to the till');
    await cold.close();
    equal((await admin.feed(list.id)).length, 0, 'the server knows nothing yet');

    await page.context().setOffline(false);
    equal(await until(async () => (await admin.feed(list.id)).length, 2), 2, 'with the network both arrive by themselves');
    equal(await until(() => count(page, 'pending'), 0), 0, 'and nothing waits any more');
    page.errors = page.errors.filter(e => !/fetch|network|offline/i.test(e));
    await close(page);
  },

  // REVIEW 1
  async '250 pending'() {
    const list = await admin.make('250 Verkäufe', [['Cola', 250]]);
    const page = await till(list);
    await page.context().setOffline(true);
    await page.evaluate(async ({ list, product, version }) => {
      for (let i = 0; i < 250; i++) {
        const id = window.TapSale.id(), soldAt = new Date(Date.now() - (250 - i) * 1000).toISOString();
        await window.TapSaleOutbox.add(window.TapSale.person, { id, listId: list, soldAt, totalCents: 250, tenderedCents: 500, lines: [{ productId: product, versionId: version, quantity: 1 }] }, { list: 'x', lines: [] });
      }
    }, { list: list.id, product: list.products[0].id, version: list.products[0].versionId });
    equal(await count(page, 'pending'), 250, '250 sales wait');
    const batches = [];
    page.on('request', r => { if (r.method() === 'POST' && r.url().endsWith('/sales')) batches.push(JSON.parse(r.postData()).sales.length); });
    await page.context().setOffline(false);
    equal(await until(() => count(page, 'pending'), 0, 30000), 0, 'all are sent');
    equal(batches, [100, 100, 50], 'in portions of at most a hundred');
    equal(new Set((await admin.feed(list.id)).map(s => s.id)).size, 250, 'and the server has each once');
    await close(page);
  },

  // REVIEW 9
  async 'archived product in the cart'() {
    const list = await admin.make('Archiviert', [['Cola', 250], ['Wurst', 350]]);
    const page = await till(list);
    await tap(page, 'Cola'); await tap(page, 'Wurst');
    const cola = list.products.find(p => p.name === 'Cola');
    await admin.put(`lists/${list.id}/products/${cola.id}`, { ...cola, isActive: false });
    equal(await until(() => page.textContent('#orderTotal'), '€3.50'), '€3.50', 'the product leaves the order');
    check(await page.locator('text=Cola').first().isVisible().catch(() => false), 'and the person is told which one');
    await pay(page, 500); await page.click('#completeSale');
    equal(await until(async () => (await admin.feed(list.id)).map(s => s.totalCents), [350]), [350], 'the rest is sold');

    // a change while somebody pays waits until the payment is over
    await tap(page, 'Wurst'); await page.click('#payBar');
    const wurst = list.products.find(p => p.name === 'Wurst');
    await admin.put(`lists/${list.id}/products/${wurst.id}`, { ...wurst, priceCents: 400, versionId: crypto.randomUUID() });
    await page.waitForTimeout(1500);
    equal(await page.textContent('#dueTotal'), '€3.50', 'nothing changes under the hands of somebody who counts coins');
    await page.click('[data-cash="500"]'); await page.click('#completeSale');
    equal(await until(async () => (await admin.feed(list.id)).length, 2), 2, 'the sale counts with the price it was sold for');
    equal((await admin.feed(list.id))[1].totalCents, 350, 'of 3.50');
    equal(await until(() => page.textContent('.product-card .product-copy small'), '€4.00'), '€4.00', 'the next one costs the new price');
    await close(page);
  },

  // REVIEW 3
  async 'refused sale'() {
    const list = await admin.make('Abgelehnt', [['Cola', 250]]);
    const page = await till(list);
    const [product] = list.products;
    await page.evaluate(async ({ list, product }) => {
      const sale = (more, at) => ({ id: window.TapSale.id(), listId: list, soldAt: new Date(Date.now() - at).toISOString(), totalCents: 250, tenderedCents: 500, lines: [{ productId: product.id, versionId: product.versionId, quantity: 1 }], ...more });
      const show = { list: 'Abgelehnt', lines: [{ name: 'Cola', quantity: 1, totalCents: 250 }] };
      await window.TapSaleOutbox.add(window.TapSale.person, sale({ shiftId: window.TapSale.id() }, 3000), show);
      await window.TapSaleOutbox.add(window.TapSale.person, sale({ totalCents: 999, tenderedCents: 999 }, 2000), show);
      await window.TapSaleOutbox.add(window.TapSale.person, sale({}, 1000), show);
    }, { list: list.id, product });
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale');
    equal(await until(async () => (await admin.feed(list.id)).length, 2), 2, 'the good ones go through, also those behind a refused one');
    equal(await until(() => count(page, 'refused'), 2), 2, 'the two others stay');
    equal(await until(() => page.textContent('#refusedCount'), '2 not transferred'), '2 not transferred', 'and the till says so');
    await page.click('#refusedOpen'); await page.waitForSelector('#refusedDialog[open]');
    equal(await page.locator('.ts-refused-item').count(), 2, 'they are listed');
    check((await page.textContent('#refusedList')).includes('Cola'), 'with what was sold');
    const files = page.waitForEvent('download'); await page.click('#refusedExport');
    check((await files).suggestedFilename().endsWith('.json'), 'they can be saved as a file');
    await page.click('#refusedRetry');
    equal(await until(() => count(page, 'refused'), 2), 2, 'sending them again changes nothing');
    await page.click('.ts-refused-item button:has-text("Send without a shift")');
    equal(await until(async () => (await admin.feed(list.id)).length, 3), 3, 'the one with the unknown shift goes without it');
    await page.click('.ts-refused-item button:has-text("Discard")');
    await page.locator('dialog[open] button:has-text("Discard")').last().click();
    equal(await until(() => count(page, 'refused'), 0), 0, 'the other one is discarded after a question');
    check(await page.isHidden('#refusedOpen'), 'and the notice is gone');
    await close(page);
  },

  async 'two tills on a shared list'() {
    const list = await admin.make('Zwei Kassen', [['Cola', 250], ['Wurst', 350]]);
    await admin.post(`lists/${list.id}/members`, { person: SELLER, role: 'seller' });
    const one = await till(list), two = await till(list, { email: SELLER, width: 390, height: 844, touch: true });
    check(await two.isVisible('#payBar'), 'the second till works on a phone');
    await Promise.all([one, two].map(async (page, i) => { for (let n = 0; n < 5; n++) { await tap(page, i ? 'Wurst' : 'Cola'); await pay(page, 500); await page.click('#completeSale'); await page.waitForSelector('#paymentDialog:not([open])', { state: 'attached' }); } }));
    const sums = async () => (await admin.feed(list.id)).reduce((all, s) => ({ ...all, [s.seller.name]: (all[s.seller.name] ?? 0) + s.totalCents }), {});
    equal(Object.values(await until(sums, {}, 1) && await until(async () => (await admin.feed(list.id)).length, 10) && await sums()).sort(), [1250, 1750], 'every sale of both arrives under its seller');
    equal((await seller.feed(list.id)).length, 5, 'the seller sees the own ones');
    const id = crypto.randomUUID();
    await admin.put(`lists/${list.id}/products/${id}`, { id, versionId: crypto.randomUUID(), name: 'Brezel', priceCents: 150, sortOrder: 99 });
    await two.waitForSelector('.product-card:has-text("Brezel")', { timeout: 15000 }).catch(() => {});
    check(await two.locator('.product-card:has-text("Brezel")').count() === 1, 'a new product appears at the other till by itself');
    await close(one); await close(two);
  },

  // the same at a list: what is still on the device is not lost and not sold in silence
  async 'role taken away'() {
    const list = await admin.make('Entzogen', [['Cola', 250]]), own = await seller.make('Eigene', [['Tee', 200]]);
    const { id: person } = await seller.get('me');
    await admin.post(`lists/${list.id}/members`, { person: SELLER, role: 'seller' });
    const page = await till(list, { email: SELLER });
    await page.context().setOffline(true);
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale');
    await until(() => count(page, 'pending'), 1);
    await admin.del(`lists/${list.id}/members/${person}`);
    await page.context().setOffline(false);
    equal(await until(() => count(page, 'refused'), 1), 1, 'the sale of a list that is no longer theirs is refused and kept');
    equal((await admin.feed(list.id)).length, 0, 'the list has nothing of it');
    check(await until(() => page.locator(`[data-list-id="${list.id}"]`).count(), 0) === 0, 'the list is no longer offered');
    await page.goto(`${base}/Lists/${list.id}`);
    check((await page.textContent('body')).length > 0 && (await page.request.get(`${base}/Lists/${list.id}`)).status() === 404, 'its page is not there');
    await page.goto(`${base}/Sale?list=${own.id}`); await page.waitForSelector('.product-card:has-text("Tee")');
    await page.evaluate(() => window.TapSaleOutbox.refused(window.TapSale.person).then(all => window.TapSaleOutbox.remove(all.map(e => e.id))));
    page.errors = [];
    await close(page);
  },

  // REVIEW 4
  async 'the shift of a sale'() {
    const list = await admin.make('Schichten', [['Cola', 250]]);
    const page = await till(list);
    await page.goto(`${base}/Sale/Shift?list=${list.id}`);
    await page.fill('input[name=Opening]', '100,00'); await page.click('form.mat-form button[type=submit]');
    await page.waitForSelector('.product-card');
    check(await page.isVisible('#shiftState'), 'the till shows the open shift');
    await page.context().setOffline(true);
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale');
    await until(() => count(page, 'pending'), 1);
    // meanwhile the shift is closed and the next one opened, by the app
    const first = (await admin.get(`lists/${list.id}/feed`)).shifts[0];
    await new Promise(r => setTimeout(r, 50));
    await admin.post(`shifts/${first.id}/close`, { countedCents: 10250 });
    const second = crypto.randomUUID();
    await admin.put(`shifts/${second}`, { listId: list.id, openingCents: 0 });
    await page.context().setOffline(false);
    const shifts = await until(async () => (await admin.feed(list.id)).map(s => s.shiftId), [first.id]);
    equal(shifts, [first.id], 'the sale goes into the shift it was sold in, not into the one that is open now');
    await page.goto(`${base}/Reports?shift=${first.id}`);
    check(/€102\.50\s*€0\.00/.test((await page.textContent('table:last-of-type >> nth=-1')).replace(/\s+/g, ' ')), 'and its drawer is right');
    await close(page);
  },

  // the sales the till of before left on the device
  async 'pending sales of the old till'() {
    const page = await till(null);
    const person = await page.evaluate(() => window.TapSale.person);
    await page.evaluate(owner => new Promise((resolve, reject) => {
      const open = indexedDB.open('TabSale', 1);
      open.onupgradeneeded = () => open.result.createObjectStore('pending', { keyPath: 'token' });
      open.onsuccess = () => {
        const work = open.result.transaction('pending', 'readwrite'), store = work.objectStore('pending');
        store.put({ token: crypto.randomUUID(), ownerId: Number(owner), saleListId: 987654, soldDate: new Date().toISOString(), tenderedCents: 500, lines: [{ productId: 1, version: 1, quantity: 1 }] });
        store.put({ token: crypto.randomUUID(), ownerId: 999999, saleListId: 1, soldDate: new Date().toISOString(), tenderedCents: 500, lines: [{ productId: 1, version: 1, quantity: 1 }] });
        work.oncomplete = () => { open.result.close(); resolve(); }; work.onerror = () => reject(work.error);
      };
    }), person);
    await page.goto(`${base}/Sale`); await page.waitForSelector('#saleApp');
    equal(await until(() => count(page, 'refused'), 1), 1, 'they are sent; one whose list the server does not know is kept with its reason');
    const left = await page.evaluate(() => new Promise(resolve => { const open = indexedDB.open('TabSale'); open.onsuccess = () => { const all = open.result.transaction('pending').objectStore('pending').getAll(); all.onsuccess = () => { open.result.close(); resolve(all.result.map(x => x.ownerId)); }; }; }));
    equal(left, [999999], 'those of another person stay for them');
    await close(page);
  },

  // REVIEW 14
  async 'sign-out leaves nothing behind'() {
    const list = await admin.make('Abmelden', [['Cola', 250]]);
    const page = await till(list);
    await page.evaluate(() => navigator.serviceWorker.ready); await page.reload(); await page.waitForSelector('.product-card');
    await until(() => page.evaluate(() => caches.keys().then(k => k.length > 0)), true);
    await page.goto(`${base}/History`); await page.goto(`${base}/Admin/Users`);
    const kept = await page.evaluate(async () => (await Promise.all((await caches.keys()).map(async k => (await (await caches.open(k)).keys()).map(r => new URL(r.url).pathname)))).flat());
    equal(kept.filter(p => /^\/(History|Admin|Account|Reports|Lists)/.test(p)), [], 'no page of a signed-in person is kept but the till');
    check(kept.includes('/Sale'), 'the till is');
    await page.goto(`${base}/Sale`); await page.waitForSelector('.product-card');
    await page.context().setOffline(true);
    await tap(page, 'Cola'); await pay(page, 500); await page.click('#completeSale'); await until(() => count(page, 'pending'), 1);
    await page.route('**/api/app/sales', route => route.abort());
    await page.context().setOffline(false);
    await page.evaluate(() => document.querySelector('form[data-logout]').requestSubmit());
    await page.waitForSelector('dialog[open]:has-text("not transferred yet")');
    check(true, 'the person is told that a sale waits');
    await page.locator('dialog[open] button:has-text("Sign out anyway")').click();
    await page.waitForURL(u => u.pathname.startsWith('/Account/Login'));
    const after = await page.evaluate(async () => (await Promise.all((await caches.keys()).map(async k => (await (await caches.open(k)).keys()).map(r => new URL(r.url).pathname)))).flat());
    check(!after.includes('/Sale'), 'the till of the person is gone from the device');
    await page.unroute('**/api/app/sales');
    await signIn(page, base);
    equal(await until(async () => (await admin.feed(list.id)).length, 1), 1, 'the sale waited for them and is sent at the next sign-in');
    page.errors = page.errors.filter(e => !/ERR_FAILED|fetch/i.test(e));
    await close(page);
  },

  async 'every size'() {
    const list = await admin.make('Alle Größen', Array.from({ length: 14 }, (_, i) => [`Produkt ${i + 1}`, 100 + i * 10]));
    for (const [width, height] of [[360, 640], [390, 844], [820, 1180], [1024, 600], [1024, 768], [1280, 720], [1920, 1080]]) {
      const page = await till(list, { width, height, touch: width < 900 });
      await page.locator('.product-add').first().click();
      const wide = await page.evaluate(() => { const m = document.querySelector('.mat-main'); return m.scrollWidth - m.clientWidth; });
      await page.click('#payBar'); await page.waitForTimeout(150);
      const fits = await page.evaluate(() => {
        const inside = e => { const r = e.getBoundingClientRect(); return r.height > 0 && r.top >= -1 && r.bottom <= innerHeight + 1; };
        const keypad = document.querySelector('.keypad'), system = !document.getElementById('givenInput').readOnly;
        return inside(document.getElementById('completeSale')) && inside(document.getElementById('dueTotal')) && (system || [...keypad.children].every(inside));
      });
      check(wide <= 1 && fits, `${width} × ${height}: nothing sticks out, and paying needs no scrolling`);
      await close(page);
    }
  },
};

try {
  for (const [i, [name, run]] of Object.entries(cases).entries()) {
    if ((only && !name.includes(only)) || i % parts !== part - 1) continue;
    console.log(`-- ${name}`);
    try { await run(); } catch (error) { check(false, `${name}: ${error.message.split('\n')[0]}`); console.log(error.stack.split('\n').filter(l => l.includes('run.mjs')).slice(0, 3).join('\n')); }
  }
} finally {
  await browser.close();
}
console.log(`\n${checks} checks, ${failures} failed`);
process.exit(failures ? 1 : 0);

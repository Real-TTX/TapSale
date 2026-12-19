// Pictures of every page, to look at: phone (390), tablet (820) and desktop, light and dark; with --readme the ones of the README.
//   node shots.mjs http://localhost:9262 <folder> [--readme] [--only Sale,Reports]
import fs from 'node:fs';
import path from 'node:path';
import { launch } from './browser.mjs';
import { ADMIN, SELLER, app, signIn } from './lib.mjs';

const args = process.argv.slice(2);
const readme = args.includes('--readme');
const only = args.includes('--only') ? args[args.indexOf('--only') + 1].split(',') : null;
const [base, folder] = args;
fs.mkdirSync(folder, { recursive: true });

// ---- something to look at -------------------------------------------------------------------------------------------------------------------------------
const admin = app(base, ADMIN), seller = app(base, SELLER);
let list = (await admin.get('lists')).lists.find(l => l.name === 'Summer fair');
if (!list) {
  list = await admin.make('Summer fair', [], { categoryDisplayMode: 'filter' });
  const categories = [['Drinks', 'drink', '#2D769B'], ['Food', 'food', '#B4541A'], ['Deposit', 'deposit', '#6B7280']].map(([name, icon, color], i) => ({ id: crypto.randomUUID(), name, icon, color, sortOrder: (i + 1) * 10 }));
  for (const c of categories) await admin.put(`lists/${list.id}/categories/${c.id}`, c);
  const [drinks, food, deposit] = categories.map(c => c.id);
  const products = [['Cola 0.3 l', 250, drinks, 'drink'], ['Beer 0.5 l', 400, drinks, 'beer'], ['Wine spritzer', 450, drinks, 'wine'], ['Coffee', 200, drinks, 'coffee'], ['Sausage in a bun', 350, food, 'sausage'],
    ['Chips', 300, food, 'food'], ['Pretzel', 150, food, 'snack'], ['Cake', 200, food, 'dessert'], ['Ice cream', 180, food, 'icecream'], ['Cup deposit', 200, deposit, 'deposit', 'depositCharge'], ['Cup returned', 200, deposit, 'deposit', 'depositReturn']];
  let order = 0;
  for (const [name, priceCents, categoryId, icon, kind = 'product'] of products) {
    const id = crypto.randomUUID();
    await admin.put(`lists/${list.id}/products/${id}`, { id, versionId: crypto.randomUUID(), name, priceCents, categoryId, icon, kind, color: categories.find(c => c.id === categoryId).color, sortOrder: order += 10 });
  }
  await admin.post(`lists/${list.id}/members`, { person: SELLER, role: 'seller' });
  list = await admin.list(list.id);
  const hour = 3600e3, now = Date.now();
  const shift = crypto.randomUUID(), opened = new Date(now - 30 * hour).toISOString();
  await seller.put(`shifts/${shift}`, { listId: list.id, openingCents: 10000, openedAt: opened });
  const menu = [['Cola 0.3 l', 2], ['Sausage in a bun', 1], ['Beer 0.5 l', 3], ['Chips', 2], ['Pretzel', 1], ['Cup deposit', 2], ['Coffee', 2], ['Cake', 1], ['Wine spritzer', 1]];
  const early = Array.from({ length: 24 }, (_, i) => seller.sale(list, [menu[i % 9], menu[(i * 5 + 2) % 9]].filter((l, n, a) => a.findIndex(x => x[0] === l[0]) === n), { shiftId: shift, soldAt: new Date(now - 30 * hour + (i + 1) * 600e3).toISOString() }));
  early.push(seller.sale(list, [['Cup returned', 4]], { shiftId: shift, soldAt: new Date(now - 25 * hour).toISOString() }));
  await seller.sell(...early);
  const sum = early.reduce((s, x) => s + x.totalCents, 10000);
  await seller.post(`shifts/${shift}/close`, { countedCents: sum - 150, name: 'Friday evening', closedAt: new Date(now - 24 * hour).toISOString() });
  const today = Array.from({ length: 18 }, (_, i) => admin.sale(list, [menu[(i * 2) % 9], menu[(i * 4 + 1) % 9]].filter((l, n, a) => a.findIndex(x => x[0] === l[0]) === n), { soldAt: new Date(now - i * 240e3).toISOString() }));
  await admin.sell(...today);
  await admin.post(`sales/${today[3].id}/cancel`, { id: crypto.randomUUID() });
  await admin.put(`shifts/${crypto.randomUUID()}`, { listId: list.id, openingCents: 15000 });
  await admin.make('Flea market', [['Stall fee', 1000, { icon: 'ticket' }]], { isActive: false });
}
const cola = list.products[0].id, sale = (await admin.feed(list.id)).find(s => s.kind === 'sale' && s.lines.length > 1).id;

// a sale that was signed, when the server has a list with a security device (the case in run.mjs makes one)
const signed = (await Promise.all((await admin.get('lists')).lists.filter(l => l.fiscal).slice(0, 3).map(l => admin.feed(l.id)))).flat().find(s => s.fiscal?.signature)?.id;

const pages = {
  Tse: '/Tse', ...(signed ? { ReceiptTse: `/History/${signed}` } : {}),
  Sale: `/Sale?list=${list.id}`, Shift: `/Sale/Shift?list=${list.id}`, History: '/History', Receipt: `/History/${sale}`, Reports: '/Reports?all=1', Lists: '/Lists', ListNew: '/Lists/New', List: `/Lists/${list.id}`,
  Categories: `/Lists/${list.id}/Categories`, Sharing: `/Lists/${list.id}/Sharing`, Settings: `/Lists/${list.id}/Settings`, Product: `/Lists/${list.id}/Product/${cola}`, Help: '/Help',
  Account: '/Account', Password: '/Account/Password', Data: '/Account/Data', Apps: '/Account/Apps', Users: '/Admin/Users', User: '/Admin/Users/Edit', Connections: '/Admin/Connections', Appearance: '/Admin/Appearance', System: '/Admin/System',
};

const browser = await launch();
const problems = [];
async function open(width, height, scheme, use, options = {}) {
  const context = await browser.newContext({ viewport: { width, height }, colorScheme: scheme, locale: 'de-DE', timezoneId: 'Europe/Berlin', serviceWorkers: 'block', ...options });
  const page = await context.newPage();
  page.on('pageerror', e => problems.push(`${page.url()}: ${e.message}`));
  page.on('console', m => { if (m.type() === 'error') problems.push(`${page.url()}: ${m.text()}`); });
  page.on('response', r => { if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`); });
  await use(page);
  await context.close();
}
const shot = async (page, name, full = true) => { await page.waitForTimeout(350); await page.screenshot({ path: path.join(folder, name + '.png'), fullPage: full }); };
// the content scrolls inside the frame of the app: the window is made as high as the content for a picture of all of it
const whole = async (page, name) => {
  const { width, height } = page.viewportSize();
  const all = await page.evaluate(() => { const m = document.querySelector('.mat-main'); return m ? Math.max(innerHeight, m.scrollHeight) : document.documentElement.scrollHeight; });
  await page.setViewportSize({ width, height: Math.min(all, 3200) });
  await shot(page, name, false);
  const wide = await page.evaluate(() => { const m = document.querySelector('.mat-main') ?? document.documentElement; return m.scrollWidth - m.clientWidth; });
  if (wide > 1) problems.push(`${name}: ${wide} px too wide`);
  await page.setViewportSize({ width, height });
};
async function fill(page) {
  for (const name of ['Cola 0.3 l', 'Cola 0.3 l', 'Sausage in a bun', 'Cup deposit', 'Cup deposit']) await page.click(`.product-card:has-text("${name}") .product-add`);
}

if (readme) {
  await open(1280, 800, 'light', async page => {
    await signIn(page, base); await page.goto(base + pages.Sale); await page.waitForSelector('.product-card'); await fill(page); await shot(page, 'till', false);
    await page.click('#payBar'); await page.click('[data-cash="2000"]'); await shot(page, 'payment', false);
    for (const [name, url] of [['report', pages.Reports], ['history', pages.History], ['products', pages.List], ['sharing', pages.Sharing]]) { await page.goto(base + url); await shot(page, name, false); }
  });
  await open(1280, 800, 'dark', async page => { await signIn(page, base); await page.goto(base + pages.Sale); await page.waitForSelector('.product-card'); await fill(page); await shot(page, 'till-dark', false); });
  await open(390, 844, 'light', async page => {
    await signIn(page, base); await page.goto(base + pages.Sale); await page.waitForSelector('.product-card'); await fill(page); await page.evaluate(() => document.querySelector('.mat-main').scrollTo(0, 0)); await shot(page, 'phone-till', false);
    await page.click('#payBar'); await page.click('[data-cash="2000"]'); await shot(page, 'phone-payment', false);
  }, { hasTouch: true, isMobile: true, deviceScaleFactor: 2 });
} else {
  for (const [width, height, scheme] of [[390, 844, 'light'], [390, 844, 'dark'], [820, 1180, 'light'], [820, 1180, 'dark'], [1366, 900, 'light'], [1366, 900, 'dark']]) {
    const tag = `${width}-${scheme}`;
    await open(width, height, scheme, async page => {
      if (!only) {
        for (const [name, url] of [['Start', '/'], ['Login', '/Account/Login?local=1'], ['Register', '/Account/Register']]) { await page.goto(base + url); await whole(page, `${name}-${tag}`); }
      }
      await signIn(page, base);
      for (const [name, url] of Object.entries(pages)) {
        if (only && !only.includes(name)) continue;
        await page.goto(base + url);
        if (name === 'Sale') {
          await page.waitForSelector('.product-card'); await fill(page); await shot(page, `Sale-${tag}`, false);
          await page.click('#payBar'); await page.click('[data-cash="2000"]'); await shot(page, `Payment-${tag}`, false);
          await page.keyboard.press('Escape');
        } else await whole(page, `${name}-${tag}`);
      }
    });
  }
}
await browser.close();
for (const p of [...new Set(problems)]) console.log('PROBLEM', p);
console.log(`${problems.length} problems`);

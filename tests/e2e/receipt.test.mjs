// Tax, barcodes and receipts of the till (wwwroot/js/receipt.js) pass the cases of TapSale.Domain:  node --test receipt.test.mjs
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const read = path => fs.readFileSync(new URL(path, import.meta.url), 'utf8');
const fixture = name => JSON.parse(read(`../../src/TapSale.Domain/Fixtures/${name}.json`));
const context = vm.createContext({ Intl, TextEncoder });
for (const file of ['money', 'qr', 'receipt']) vm.runInContext(read(`../../src/TapSale.Web/wwwroot/js/${file}.js`), context);
const r = context.TapSaleReceipt, plain = value => JSON.parse(JSON.stringify(value));
const currencies = Object.fromEntries(fixture('currencies').currencies.map(c => [c.code, c]));

test('the tax inside an amount', () => { for (const c of fixture('tax').included) assert.equal(r.included(c.cents, c.rate), c.tax, JSON.stringify(c)); });
test('rates for people', () => { for (const c of fixture('tax').format) assert.deepEqual([r.formatRate(c.rate, 'de'), r.formatRate(c.rate, 'en')], [c.de, c.en]); });
test('sums by rate', () => {
  for (const c of fixture('tax').sums) assert.deepEqual(plain(r.sums(c.lines)), c.expect.map(s => ({ taxRate: null, ...s })));
});
test('barcodes', () => {
  const { clean, products, find } = fixture('barcodes');
  for (const c of clean) assert.equal(r.cleanCode(c.text), c.code, JSON.stringify(c));
  for (const c of find) assert.deepEqual(plain(r.find(products, c.scanned).map(p => p.id)), c.found, c.scanned);
});
test('QR codes', () => {
  for (const c of fixture('qr').cases) {
    const code = context.TapSaleQr.of(c.text);
    const rows = Array.from({ length: code.size }, (_, y) => Array.from({ length: code.size }, (_, x) => (code.dark(x, y) ? '#' : '.')).join('')).join('\n');
    assert.deepEqual([code.version, code.size, createHash('sha256').update(rows).digest('hex')], [c.version, c.size, c.rows], c.text.slice(0, 60));
  }
  assert.throws(() => context.TapSaleQr.of('x'.repeat(2332)));
  assert.match(context.TapSaleQr.path(context.TapSaleQr.of('A')), /^M4 4h7v1h-7z/);
});
test('receipts', () => {
  const { lists, cases, timeZone } = fixture('receipts');
  for (const c of cases) {
    const list = lists.find(l => l.id === c.sale.listId), rows = r.rows(c.sale, list, currencies[list.currency], timeZone, c.language);
    assert.deepEqual(plain(rows), c.rows.map(x => ({ ...x, right: x.right ?? null })), `${c.name} ${c.language}`);
    assert.equal(r.share(rows), c.share);
  }
});

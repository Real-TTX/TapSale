// The till's money (wwwroot/js/money.js) passes the cases of TapSale.Domain, as the Windows and the iPhone app do:  node --test money.test.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const read = path => fs.readFileSync(new URL(path, import.meta.url), 'utf8');
const context = vm.createContext({});
vm.runInContext(read('../../src/TapSale.Web/wwwroot/js/money.js'), context);
const money = context.TapSaleMoney, cases = JSON.parse(read('../../src/TapSale.Domain/Fixtures/money.json'));
const currencies = Object.fromEntries(JSON.parse(read('../../src/TapSale.Domain/Fixtures/currencies.json')).currencies.map(c => [c.code, c]));
// a code nobody knows has two decimals and is its own sign
const of = code => currencies[code] ?? { code, digits: 2, sign: code };

test('typed amounts', () => { for (const c of cases.parse) assert.equal(money.parse(c.text, of(c.currency)), c.cents, JSON.stringify(c)); });
test('amounts for people', () => {
  for (const c of cases.format) {
    const of1 = of(c.currency);
    assert.deepEqual([money.format(c.cents, of1, 'de'), money.format(c.cents, of1, 'en'), money.plain(c.cents, of1, 'de'), money.plain(c.cents, of1, 'en')], [c.de, c.en, c.plainDe, c.plainEn]);
  }
});
test('round amounts', () => { for (const c of cases.whole) assert.deepEqual([money.whole(c.units, of(c.currency), 'de'), money.whole(c.units, of(c.currency), 'en')], [c.de, c.en]); });
test('the euro without data', () => { const { code, digits, sign, notes } = currencies.EUR; assert.deepEqual(JSON.parse(JSON.stringify(money.euro)), { code, digits, sign, notes }); });

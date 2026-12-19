// The till's money (wwwroot/js/money.js) passes the cases of TapSale.Domain, as the Windows and the iPhone app do:  node --test money.test.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const read = path => fs.readFileSync(new URL(path, import.meta.url), 'utf8');
const context = vm.createContext({});
vm.runInContext(read('../../src/TapSale.Web/wwwroot/js/money.js'), context);
const money = context.TapSaleMoney, cases = JSON.parse(read('../../src/TapSale.Domain/Fixtures/money.json'));

test('typed amounts', () => { for (const c of cases.parse) assert.equal(money.parse(c.text), c.cents, JSON.stringify(c)); });
test('amounts for people', () => { for (const c of cases.format) { assert.equal(money.format(c.cents, 'de'), c.de); assert.equal(money.format(c.cents, 'en'), c.en); assert.equal(money.plain(c.cents, 'de'), c.plainDe); assert.equal(money.plain(c.cents, 'en'), c.plainEn); } });

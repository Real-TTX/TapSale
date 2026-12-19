/* Amounts in the smallest unit of their currency: the port of TapSale.Domain Money for the till. It passes the same cases (src/TapSale.Domain/Fixtures/money.json,
   tests/e2e/money.test.mjs). One parser for every language: "3,50" and "3.50" are the same amount, and what could mean two ("1.234" euros) is none.
   A currency is { code, digits, sign, notes } as the till's data brings it (TapSale.Domain Currencies). */
(root => {
  'use strict';

  const euro = { code: 'EUR', digits: 2, sign: '€', notes: [5, 10, 20, 50] };

  /** The cents of a text as a person types it; null when it is no amount of this currency. */
  function parse(text, currency) {
    let value = String(text ?? '').replace(/[\s'’]/g, '');
    for (const mark of [currency.code, currency.sign]) value = value.replace(new RegExp(mark.replace(/[$^*+?.()|[\]{}\\]/g, '\\$&'), 'gi'), '');
    const sign = /^[-−]/.test(value) ? -1 : 1;
    if (/^[-−+]/.test(value)) value = value.slice(1);
    if (!/^[0-9.,]+$/.test(value) || !/[0-9]/.test(value)) return null;

    const points = value.split('.').length - 1, commas = value.split(',').length - 1;
    let mark = null, group = null;
    if (points && commas) {
      mark = value.lastIndexOf('.') > value.lastIndexOf(',') ? '.' : ',';
      group = mark === '.' ? ',' : '.';
      if (value.split(mark).length > 2) return null;
    } else if (points + commas === 1) {
      const only = points ? '.' : ',';
      if (currency.digits === 0 && value.length - value.indexOf(only) === 4) group = only; else mark = only;
    } else if (points + commas > 1) group = points ? '.' : ',';

    let whole = value, part = '';
    if (mark) {
      const at = value.lastIndexOf(mark);
      whole = value.slice(0, at);
      part = value.slice(at + 1);
      if (part.length > currency.digits) return null;
    }
    if (group) {
      const groups = whole.split(group);
      if (groups[0].length < 1 || groups[0].length > 3 || groups[0][0] === '0' || groups.slice(1).some(x => x.length !== 3)) return null;
      whole = groups.join('');
    }
    whole = whole.replace(/^0+/, '');
    if (whole.length > 15 - currency.digits) return null;
    const cents = Number(whole || 0) * 10 ** currency.digits + Number(part.padEnd(currency.digits, '0') || 0);
    return cents === 0 ? 0 : sign * cents;
  }

  const grouped = (value, german) => String(value).replace(/\B(?=(\d{3})+(?!\d))/g, german ? '.' : ',');

  const digits = (cents, currency, german, groups) => {
    const value = Math.abs(cents), unit = 10 ** currency.digits, whole = Math.floor(value / unit);
    return (groups ? grouped(whole, german) : String(whole)) + (currency.digits ? (german ? ',' : '.') + String(value % unit).padStart(currency.digits, '0') : '');
  };

  const signed = (negative, text, currency, german) => {
    const minus = negative ? '-' : '';
    return german ? `${minus}${text}\u00a0${currency.sign}` : `${minus}${currency.sign}${currency.sign.length > 1 ? '\u00a0' : ''}${text}`;
  };

  /** For people: "1.234,50 €" in German (the space does not break), "€1,234.50" in English, "CHF 1,234.50" there for a sign of several letters. */
  const format = (cents, currency, language) => signed(cents < 0, digits(cents, currency, language === 'de', true), currency, language === 'de');

  /** A round amount in whole units, as on a note: "50 €", "€50", "10.000 Ft". */
  const whole = (units, currency, language) => signed(units < 0, grouped(Math.abs(units), language === 'de'), currency, language === 'de');

  /** As it is typed: "1234,50" / "1234.50". */
  const plain = (cents, currency, language) => (cents < 0 ? '-' : '') + digits(cents, currency, language === 'de', false);

  root.TapSaleMoney = { parse, format, whole, plain, euro };
})(typeof window === 'undefined' ? globalThis : window);

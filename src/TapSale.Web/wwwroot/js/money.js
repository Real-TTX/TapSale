/* Amounts in whole cents: the port of TapSale.Domain Money for the till. It passes the same cases (src/TapSale.Domain/Fixtures/money.json, tests/e2e/money.test.mjs).
   One parser for every language: "3,50" and "3.50" are the same amount, and what could mean two ("1.234") is none. */
(root => {
  'use strict';

  /** The cents of a text as a person types it; null when it is no amount. */
  function parse(text) {
    let value = String(text ?? '').replace(/eur/gi, '').replace(/[\s€'’]/g, '');
    const sign = /^[-−]/.test(value) ? -1 : 1;
    if (/^[-−+]/.test(value)) value = value.slice(1);
    if (!/^[0-9.,]+$/.test(value) || !/[0-9]/.test(value)) return null;

    const points = value.split('.').length - 1, commas = value.split(',').length - 1;
    let mark = null, group = null;
    if (points && commas) {
      mark = value.lastIndexOf('.') > value.lastIndexOf(',') ? '.' : ',';
      group = mark === '.' ? ',' : '.';
      if (value.split(mark).length > 2) return null;
    } else if (points + commas === 1) mark = points ? '.' : ',';
    else if (points + commas > 1) group = points ? '.' : ',';

    let whole = value, part = '';
    if (mark) {
      const at = value.lastIndexOf(mark);
      whole = value.slice(0, at);
      part = value.slice(at + 1);
      if (part.length > 2) return null;
    }
    if (group) {
      const groups = whole.split(group);
      if (groups[0].length < 1 || groups[0].length > 3 || groups.slice(1).some(x => x.length !== 3)) return null;
      whole = groups.join('');
    }
    whole = whole.replace(/^0+/, '');
    if (whole.length > 13) return null;
    const cents = Number(whole || 0) * 100 + Number((part || '0').padEnd(2, '0'));
    return cents === 0 ? 0 : sign * cents;
  }

  const digits = (cents, german, grouped) => {
    const value = Math.abs(cents);
    let whole = String(Math.floor(value / 100));
    if (grouped) whole = whole.replace(/\B(?=(\d{3})+(?!\d))/g, german ? '.' : ',');
    return whole + (german ? ',' : '.') + String(value % 100).padStart(2, '0');
  };

  /** For people: "1.234,50 €" in German (the space does not break), "€1,234.50" in English. */
  const format = (cents, language) => {
    const german = language === 'de', minus = cents < 0 ? '-' : '';
    return german ? `${minus}${digits(cents, true, true)}\u00a0€` : `${minus}€${digits(cents, false, true)}`;
  };

  /** As it is typed: "1234,50" / "1234.50". */
  const plain = (cents, language) => (cents < 0 ? '-' : '') + digits(cents, language === 'de', false);

  root.TapSaleMoney = { parse, format, plain };
})(typeof window === 'undefined' ? globalThis : window);

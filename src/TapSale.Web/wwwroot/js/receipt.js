/* Tax, barcodes and receipts: the port of TapSale.Domain TaxRates, Barcodes and Receipt for the till, which prints a receipt also without a network. It passes the same
   cases (src/TapSale.Domain/Fixtures: tax.json, barcodes.json, receipts.json; tests/e2e/receipt.test.mjs). And what a page does with a receipt: drawing, printing, sharing. */
(root => {
  'use strict';

  // ---- tax ---------------------------------------------------------------------------------------------------------------------------------------------

  /** The tax inside an amount with tax, rounded half away from zero; the rate in hundredths of a percent. */
  const included = (cents, rate) => {
    const divisor = 10000 + rate, tax = Number((BigInt(Math.abs(cents)) * BigInt(rate) * 2n + BigInt(divisor)) / (BigInt(divisor) * 2n));
    return cents < 0 && tax ? -tax : tax;
  };

  const formatRate = (rate, language) => {
    const part = String(rate % 100).padStart(2, '0').replace(/0+$/, ''), german = language === 'de';
    return `${Math.floor(rate / 100)}${part ? (german ? ',' : '.') + part : ''}${german ? '\u00a0%' : '%'}`;
  };

  /** Lines by rate, the highest first, without one at the end; empty when none has a rate. */
  function sums(lines) {
    const by = new Map();
    for (const { rate = null, cents } of lines) by.set(rate ?? null, (by.get(rate ?? null) ?? 0) + cents);
    const all = [...by].map(([taxRate, grossCents]) => {
      const taxCents = taxRate === null ? 0 : included(grossCents, taxRate);
      return { taxRate, grossCents, taxCents, netCents: grossCents - taxCents };
    }).sort((a, b) => (b.taxRate ?? -1) - (a.taxRate ?? -1));
    return all.some(s => s.taxRate !== null) ? all : [];
  }

  // ---- barcodes ----------------------------------------------------------------------------------------------------------------------------------------

  const checks = code => /^\d+$/.test(code) && [...code].reduce((sum, d, i) => sum + Number(d) * ((code.length - i) % 2 === 0 ? 3 : 1), 0) % 10 === 0;

  /** The code as it is kept and compared: without spaces and control characters; a UPC-A is the EAN-13 with a nought in front. */
  const cleanCode = text => {
    const code = String(text ?? '').replace(/[\s\p{Cc}]/gu, '');
    return code.length === 12 && checks(code) ? `0${code}` : code;
  };

  /** The products on sale with the code a scanner read. */
  const find = (products, scanned) => {
    const code = cleanCode(scanned);
    return code ? products.filter(p => p.isActive !== false && p.barcode === code) : [];
  };

  // ---- the receipt -------------------------------------------------------------------------------------------------------------------------------------

  const number = id => id.replaceAll('-', '').slice(0, 8).toUpperCase();

  function textLines(text) {
    const lines = String(text ?? '').split(/\r\n|\r|\n|\u0085|\u2028|\u2029|\f/).map(l => l.replace(/\p{Cc}/gu, '').trim());
    while (lines.length && !lines.at(-1)) lines.pop();
    while (lines.length && !lines[0]) lines.shift();
    return lines;
  }

  function stamp(moment, zone, language) {
    const parts = timeZone => Object.fromEntries(new Intl.DateTimeFormat('en-GB', { timeZone, day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
      .formatToParts(new Date(moment)).map(p => [p.type, p.value]));
    let p;
    try { p = parts(zone || 'UTC'); } catch { p = parts('UTC'); }
    const mark = language === 'de' ? '.' : '/';
    return `${p.day}${mark}${p.month}${mark}${p.year} ${p.hour}:${p.minute}`;
  }

  /** The rows of a receipt: { kind: 'center' | 'text' | 'pair' | 'line', left, right, strong }. */
  function rows(sale, list, currency, zone, language) {
    const { format } = root.TapSaleMoney, german = language === 'de';
    const amount = cents => format(cents, currency, language), say = (de, en) => (german ? de : en), out = [];
    const add = (kind, left = '', right = null, strong = false) => out.push({ kind, left, right, strong });

    const head = textLines(list.receiptHeader);
    add('center', head[0] ?? list.name, null, true);
    for (const line of head.slice(1)) add('center', line);
    if (head.length && head[0] !== list.name) add('center', list.name);
    add('line');
    if (sale.kind === 'cancellation') {
      add('center', say('STORNO', 'CANCELLATION'), null, true);
      if (sale.originalId) add('text', say('Storniert Beleg ', 'Cancels receipt ') + number(sale.originalId));
    }
    add('pair', say('Beleg ', 'Receipt ') + number(sale.id), stamp(sale.soldAt, zone, language));
    if (sale.device) add('pair', sale.seller.name, sale.device); else add('text', sale.seller.name);
    add('line');

    const taxes = sums(sale.lines.map(l => ({ rate: l.taxRate, cents: l.totalCents }))).filter(s => s.taxRate !== null);
    const letter = rate => { const i = rate == null ? -1 : taxes.findIndex(s => s.taxRate === rate); return i >= 0 && i < 26 ? ` ${String.fromCharCode(65 + i)}` : ''; };
    for (const line of sale.lines) {
      const total = amount(line.totalCents) + letter(line.taxRate);
      if (line.quantity === 1) { add('pair', line.name, total); continue; }
      add('text', line.name);
      add('pair', `  ${line.quantity} × ${amount(line.priceCents)}`, total);
    }
    add('line');
    add('pair', say('Summe', 'Total'), amount(sale.totalCents), true);
    if (sale.tenderedCents != null) {
      add('pair', say('Bar gegeben', 'Cash given'), amount(sale.tenderedCents));
      add('pair', say('Rückgeld', 'Change'), amount(sale.changeCents ?? 0));
    }
    if (taxes.length) {
      add('line');
      for (const tax of taxes) {
        add('pair', `${letter(tax.taxRate).trim()} ${say('Netto', 'Net')}`, amount(tax.netCents));
        add('pair', `   ${formatRate(tax.taxRate, language)} ${say('MwSt.', 'VAT')}`, amount(tax.taxCents));
      }
    }
    add('line');
    for (const line of textLines(list.receiptFooter)) add('center', line);
    add('center', say('Ohne TSE, kein Kassenbeleg nach § 146a AO.', 'Not a fiscal receipt.'));
    return out;
  }

  /** The rows as a text to pass on. */
  const share = all => `${all.map(r => (r.kind === 'line' ? '' : r.kind === 'pair' ? `${r.left.trim()}: ${r.right}` : r.left)).join('\n')}\n`;

  root.TapSaleReceipt = { included, formatRate, sums, cleanCode, find, number, rows, share };
  if (typeof document === 'undefined') return;

  // ---- on a page ---------------------------------------------------------------------------------------------------------------------------------------

  /** Draws the rows into a .ts-receipt, as _TapSaleReceipt.cshtml does. */
  root.TapSaleReceipt.draw = (paper, all) => paper.replaceChildren(...all.map(r => {
    if (r.kind === 'line') return document.createElement('hr');
    const p = document.createElement('p');
    p.className = `ts-receipt__${r.kind}${r.strong ? ' ts-receipt__strong' : ''}`;
    if (r.kind !== 'pair') { p.textContent = r.left; return p; }
    const left = document.createElement('span'), right = document.createElement('b');
    left.textContent = r.left; right.textContent = r.right;
    p.append(left, right);
    return p;
  }));

  const paperOf = button => (button.closest('dialog') ?? document).querySelector('.ts-receipt');

  /* Only the receipt goes to the printer: a copy of it at the end of the page, everything else is not there for that moment. It stays until the next thing somebody does –
     a phone makes its preview after this function has returned. */
  function print(button) {
    document.querySelector('body > .ts-paper')?.remove();
    const paper = document.createElement('div');
    paper.className = 'ts-paper';
    paper.append(paperOf(button).cloneNode(true));
    document.body.append(paper);
    document.documentElement.classList.add('ts-printing');
    const end = () => { document.documentElement.classList.remove('ts-printing'); paper.remove(); removeEventListener('afterprint', late); };
    const late = () => setTimeout(end, 1000);
    addEventListener('afterprint', late);
    root.print();
  }

  const textOf = paper => `${[...paper.children].map(e => (e.tagName === 'HR' ? '' : e.classList.contains('ts-receipt__pair') ? `${e.firstElementChild.textContent.trim()}: ${e.lastElementChild.textContent}` : e.textContent)).join('\n')}\n`;

  document.addEventListener('click', event => {
    const button = event.target.closest?.('[data-print], [data-share-receipt]');
    if (!button) return;
    if (button.hasAttribute('data-print')) print(button);
    else navigator.share({ text: textOf(paperOf(button)) }).catch(() => { /* the person closed it */ });
  });
  if (navigator.share) document.querySelectorAll('[data-share-receipt]').forEach(b => { b.hidden = false; });

  // A scanner ends a code with Enter: in the field of a product that must not send the form.
  document.querySelector('input[name=Barcode]')?.addEventListener('keydown', event => { if (event.key === 'Enter') event.preventDefault(); });
})(typeof window === 'undefined' ? globalThis : window);

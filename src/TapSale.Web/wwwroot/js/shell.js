/* TapSale on every page: where it lives in its host (#ts-shell), its texts, the service worker that starts the till without a network, and what happens at sign-out.
   window.TapSale = { base, api, person, language, t(key, ...values), id(), till() } for the scripts of the pages. */
(() => {
  'use strict';

  const shell = document.getElementById('ts-shell');
  if (!shell) return;
  let texts = {};
  try { texts = JSON.parse(document.getElementById('ts-texts').textContent); } catch { /* the keys are shown */ }

  const base = shell.dataset.base || '';
  const TapSale = window.TapSale = {
    base,
    api: shell.dataset.api || '/api/app',
    person: shell.dataset.person || '',
    language: (document.documentElement.lang || 'en').slice(0, 2) === 'de' ? 'de' : 'en',
    /** A text of the catalogue (Js.…) with its values. */
    t: (key, ...values) => (texts[key] ?? key).replace(/\{(\d+)\}/g, (all, i) => values[i] ?? all),
    /** A new id; crypto.randomUUID is only there on https and localhost, a till in a club's network may be neither. */
    id: () => {
      if (crypto.randomUUID) return crypto.randomUUID();
      const b = crypto.getRandomValues(new Uint8Array(16));
      b[6] = (b[6] & 0x0f) | 0x40; b[8] = (b[8] & 0x3f) | 0x80;
      const hex = [...b].map(x => x.toString(16).padStart(2, '0')).join('');
      return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
    },
  };

  /* Which till this browser is, for a list with a security device (TSE): made once, the same for everybody who signs in here. The forms that move cash carry it too. */
  let till = null;
  TapSale.till = () => {
    try {
      till ??= localStorage.getItem('tapsale-till') ?? TapSale.id();
      localStorage.setItem('tapsale-till', till);
    } catch { till ??= TapSale.id(); /* a browser that keeps nothing */ }
    return till;
  };
  document.querySelectorAll('[data-till-id]').forEach(field => { field.value = TapSale.till(); });

  if ('serviceWorker' in navigator && window.isSecureContext && TapSale.person) {
    navigator.serviceWorker.register(`${base}/sw.js`, { scope: `${base}/` }).catch(() => { /* the till works without it, but does not start offline */ });
  }

  // Signing out: the next person at this device must not find the till of the last one. The sales that were not sent stay – they are money –, and the person is told.
  document.addEventListener('submit', event => {
    const form = event.target;
    if (!form.matches?.('[data-logout]')) return;
    event.preventDefault();
    (async () => {
      const waiting = await window.TapSaleOutbox?.count(TapSale.person).catch(() => 0) ?? 0;
      if (waiting > 0 && !await window.MatUi.confirm(TapSale.t('Js.SignOut.Waiting', waiting), { ok: TapSale.t('Js.SignOut.Anyway') })) return;
      navigator.serviceWorker?.controller?.postMessage('tapsale-clear');
      if (window.caches) for (const key of await caches.keys().catch(() => [])) if (/^(tapsale|tabsale)-/.test(key)) await caches.delete(key);
      // without another submit event: this one was the question
      HTMLFormElement.prototype.submit.call(form);
    })();
  });
})();

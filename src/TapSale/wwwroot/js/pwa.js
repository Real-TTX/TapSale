/* TapSale as an app (PWA): the entry "Install" in the menu of the person, and the notice in the top bar while the device has no network. The service worker is the
   product's (TapSale.Web: js/shell.js, /sw.js). */
(() => {
  'use strict';

  let prompt = null;
  const entries = document.querySelectorAll('[data-pwa-install]');
  addEventListener('beforeinstallprompt', event => {
    event.preventDefault();
    prompt = event;
    entries.forEach(entry => { entry.hidden = false; });
  });
  addEventListener('appinstalled', () => entries.forEach(entry => { entry.hidden = true; }));
  entries.forEach(entry => entry.addEventListener('click', () => { prompt?.prompt(); prompt = null; entry.hidden = true; }));

  const mark = document.getElementById('ts-offline');
  if (!mark) return;
  const show = () => { mark.hidden = navigator.onLine !== false; };
  mark.querySelector('[data-offline-text]').textContent = mark.dataset.text;
  mark.addEventListener('click', () => { if (navigator.onLine === false) show(); else location.reload(); });
  addEventListener('online', show);
  addEventListener('offline', show);
  show();
})();

/* The order of products and categories: MatUi moves the rows (drag or keyboard), this sends the result. A failure puts the page back to what the server has. */
(() => {
  'use strict';
  document.addEventListener('mat:reorder', async event => {
    const form = event.target.closest?.('[data-order]');
    if (!form) return;
    const body = new FormData(form);
    for (const id of event.detail.order) body.append('order', id);
    try {
      const response = await fetch(form.action, { method: 'POST', body, credentials: 'same-origin' });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
    } catch {
      await window.MatUi.alert(window.TapSale.t('Js.Order.Failed'));
      location.reload();
    }
  });
})();

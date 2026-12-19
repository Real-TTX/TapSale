/* The till: products, the order, the payment. Everything here works without a network; outbox.js keeps and sends the sales. The records are those of docs/APP-API.md. */
(() => {
  'use strict';

  const app = document.getElementById('saleApp');
  if (!app || !window.TapSale) return;
  const { t, api, language, person } = window.TapSale;
  const outbox = window.TapSaleOutbox;
  const { format, whole, parse, euro } = window.TapSaleMoney;
  const receipts = window.TapSaleReceipt;
  const $ = id => document.getElementById(id);

  const grid = $('productGrid'), categoryFilter = $('categoryFilter'), payBar = $('payBar');
  const listDialog = $('saleListDialog'), listOpen = $('saleListOpen'), dialog = $('paymentDialog'), refusedDialog = $('refusedDialog'), receiptDialog = $('receiptDialog');
  const restaurantToggle = $('restaurantToggle'), orderLines = $('orderLines'), shiftLink = $('cashShiftLink');
  const paymentReceipt = $('paymentReceipt'), paymentReceiptToggle = $('paymentReceiptToggle'), paymentReceiptOverlay = $('paymentReceiptOverlay');
  const paymentActions = dialog.querySelector('.payment-actions'), givenInput = $('givenInput'), complete = $('completeSale');

  // ---- what the till knows -----------------------------------------------------------------------------------------------------------------------------

  let data = JSON.parse($('tillData').textContent);
  let waiting = null;            // a newer state that came while somebody pays: taken when the payment is over
  let token = null;              // the anti-forgery token of the next call, { header, value }
  let signedOut = false;

  const keep = {
    get(key) { try { return localStorage.getItem(key); } catch { return null; } },
    set(key, value) { try { localStorage.setItem(key, value); } catch { /* a browser that keeps nothing */ } },
  };

  const asked = new URLSearchParams(location.search);
  let listId = asked.get('list') ?? keep.get(`tapsale-list-${person}`);
  let cart = {}, given = 0, inputDigits = '', activeCategory = 'all';
  let saleId = null, writing = false, finish = null;
  let order = null;              // at a list with a security device (TSE): the order that was begun there, { id, startedAt }

  const currentList = () => data.lists.find(l => l.id === listId) ?? { id: '', name: '', products: [], categories: [], role: 'seller' };
  /* every amount of the till is in the currency of its list */
  const currency = () => data.currencies?.[currentList().currency] ?? euro;
  const money = cents => format(cents, currency(), language);
  /* what is sold: the active products in the order of the list; a category that is switched off does not group */
  const products = () => currentList().products.filter(p => p.isActive);
  const categoryOf = product => currentList().categories.find(c => c.id === product.categoryId && c.isActive);
  const signedPrice = product => (product.kind === 'depositReturn' ? -product.priceCents : product.priceCents);
  const symbol = icon => data.icons[icon] ?? data.icons.tag;
  const itemsText = count => t(count === 1 ? 'Js.Till.Item' : 'Js.Till.Items', count);
  const shift = () => data.shifts.find(s => s.listId === listId);

  const orderProducts = () => products().filter(p => cart[p.id] > 0);
  const total = () => orderProducts().reduce((sum, p) => sum + signedPrice(p) * cart[p.id], 0);
  const itemCount = () => orderProducts().reduce((sum, p) => sum + cart[p.id], 0);

  const cartKey = () => `tapsale-cart-${person}-${listId}`;
  const storeCart = () => keep.set(cartKey(), JSON.stringify(cart));
  const orderKey = () => `tapsale-order-${person}-${listId}`;
  const read = (key, otherwise) => { try { return JSON.parse(keep.get(key)) ?? otherwise; } catch { return otherwise; } };
  const loadCart = () => { cart = read(cartKey(), {}); order = read(orderKey(), null); };
  const loadCategory = () => { activeCategory = keep.get(`tapsale-category-${person}-${listId}`) ?? 'all'; };

  /* What is no longer sold leaves the order, and the person is told: else it could not be paid any more. */
  function tidyCart() {
    const before = linesOf();
    const there = new Set(products().map(p => p.id));
    const names = new Map(currentList().products.map(p => [p.id, p.name]));
    const gone = Object.keys(cart).filter(id => !there.has(id));
    if (!gone.length) return;
    const told = gone.filter(id => cart[id] > 0).map(id => names.get(id) ?? t('Js.Till.AProduct'));
    for (const id of gone) delete cart[id];
    storeCart();
    followOrder(before);
    if (told.length) window.MatUi.toast(t('Js.Till.Gone', told.join(', ')), { tone: 'warning' });
  }

  const setQuantity = (id, quantity) => {
    const before = linesOf();
    if (quantity <= 0) delete cart[id]; else cart[id] = Math.min(999, quantity);
    storeCart(); followOrder(before); render();
  };

  // ---- a list with a security device (TSE, docs/APP-API.md "Security device") ------------------------------------------------------------------------------

  const PATIENCE = 6000;         // how long a customer waits for the signature (TapSale.Domain FiscalRules.Patience)
  const ALONE = 'Keine Verbindung zum Server'; // why a receipt has none: it goes to the tax office as it is
  const fiscal = () => currentList().fiscal ?? null;
  const linesOf = () => orderProducts().map(p => ({ productId: p.id, versionId: p.versionId, quantity: cart[p.id] }));
  const storeOrder = next => { order = next; keep.set(orderKey(), JSON.stringify(next)); };
  const abortsKey = `tapsale-aborts-${person}`;
  const stamps = new Map();      // sales somebody waits for the signature of
  let isOut = false;

  /* The device hears of an order with its first product, and of one that was given up: before is what stood in it. The server does the rest; nothing here waits for it. */
  function followOrder(before) {
    if (!fiscal()) { if (order) storeOrder(null); return; }
    const count = itemCount();
    if (count && !order) {
      storeOrder({ id: window.TapSale.id(), startedAt: new Date().toISOString() });
      const { id, startedAt } = order;
      post(`tse/${id}/start`, { listId, tillId: window.TapSale.till(), startedAt }).then(answer => {
        const stamp = answer.body?.fiscal;
        if (stamp?.till) keep.set(`tapsale-serial-${listId}`, stamp.till);
        if (stamp) tellOutage(!stamp.transaction);
      });
    } else if (!count && order) {
      keep.set(abortsKey, JSON.stringify([...read(abortsKey, []).slice(-199), { id: order.id, body: { listId, tillId: window.TapSale.till(), startedAt: order.startedAt, endedAt: new Date().toISOString(), lines: before } }]));
      storeOrder(null);
      sync();
    }
  }

  function tellOutage(now) {
    if (now === isOut) return;
    isOut = now;
    window.MatUi.toast(t(now ? 'Js.Tse.Out' : 'Js.Tse.Back'), { tone: now ? 'warning' : 'info' });
  }

  /* Orders that were given up, one after the other. Returns why it stopped, as the outbox does. */
  async function sendAborts() {
    for (let next; (next = read(abortsKey, [])[0]);) {
      const { status, body } = await post(`tse/${next.id}/abort`, { ...next.body, sentAt: new Date().toISOString() });
      if (status === 401) return 'signedOut';
      if (status !== 200 && (!status || status >= 500 || [408, 429].includes(status) || !body?.error)) return 'network';
      keep.set(abortsKey, JSON.stringify(read(abortsKey, []).filter(a => a.id !== next.id)));
    }
    return null;
  }

  /* another tab of the till may be the one that sends */
  const channel = 'BroadcastChannel' in window ? new BroadcastChannel('tapsale-stamps') : null;
  const heard = result => { stamps.get(result.id)?.(result.fiscal ?? null); channel?.postMessage({ id: result.id, fiscal: result.fiscal ?? null }); };
  channel?.addEventListener('message', event => stamps.get(event.data?.id)?.(event.data.fiscal));

  /* The stamp for the receipt of a sale that is in the outbox already: what the device said – or that it was not reached, and then the sale says so too. */
  async function signed(id, list) {
    let stamp = null;
    if (navigator.onLine !== false) {
      stamp = await new Promise(resolve => {
        stamps.set(id, resolve);
        setTimeout(() => resolve(null), PATIENCE);
        sync().then(stopped => { if (stopped) resolve(null); });
      });
      stamps.delete(id);
    }
    if (stamp) {
      if (stamp.till) keep.set(`tapsale-serial-${list.id}`, stamp.till);
      tellOutage(Boolean(stamp.error));
      return stamp;
    }
    await outbox.change(id, sale => ({ ...sale, tseError: ALONE })).catch(error => console.error(error));
    tellOutage(true);
    return { till: keep.get(`tapsale-serial-${list.id}`) ?? '', error: ALONE, isTest: list.fiscal.isTest };
  }

  // ---- drawing -----------------------------------------------------------------------------------------------------------------------------------------

  const make = (tag, className, text) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
  };
  const icon = name => {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('class', 'mat-icon'); svg.setAttribute('aria-hidden', 'true'); svg.setAttribute('focusable', 'false');
    const use = document.createElementNS('http://www.w3.org/2000/svg', 'use');
    use.setAttribute('href', `#mat-i-${name}`);
    svg.append(use);
    return svg;
  };
  const button = (className, ...content) => { const b = make('button', className); b.type = 'button'; b.append(...content); return b; };

  function categoryInfo() {
    const used = new Set(products().map(p => p.categoryId));
    return {
      categories: currentList().categories.filter(c => c.isActive && used.has(c.id)),
      hasOther: products().some(p => !categoryOf(p)),
    };
  }
  const matchesCategory = (product, id) => id === 'all' || (id === 'other' ? !categoryOf(product) : product.categoryId === id);
  const selectCategory = id => {
    activeCategory = id;
    keep.set(`tapsale-category-${person}-${listId}`, id);
    render();
  };

  function renderCategoryFilter({ categories, hasOther }) {
    categoryFilter.replaceChildren();
    categoryFilter.hidden = !categories.length;
    if (!categories.length) { activeCategory = 'all'; return; }
    const add = (id, label, sign, color) => {
      const chip = button('category-chip', make('span', '', sign), make('strong', '', label));
      chip.classList.toggle('active', activeCategory === id);
      chip.setAttribute('aria-pressed', String(activeCategory === id));
      chip.style.setProperty('--category-color', color);
      chip.onclick = () => selectCategory(id);
      categoryFilter.append(chip);
    };
    add('all', t('Js.Till.AllCategories'), '▦', 'var(--brand)');
    for (const c of categories) add(c.id, c.name, symbol(c.icon), c.color);
    if (hasOther) add('other', t('Js.Till.OtherCategory'), '•••', 'var(--muted)');
  }

  function renderCategoryBack({ categories }) {
    categoryFilter.replaceChildren();
    categoryFilter.hidden = activeCategory === 'all';
    if (activeCategory === 'all') return;
    const copy = make('span');
    copy.append(make('small', '', t('Js.Till.BackToCategories')), make('strong', '', categories.find(c => c.id === activeCategory)?.name ?? t('Js.Till.OtherCategory')));
    const arrow = make('b'); arrow.append(icon('back'));
    const back = button('category-back', arrow, copy);
    back.onclick = () => selectCategory('all');
    categoryFilter.append(back);
  }

  function categoryCard(id, name, sign, color, count) {
    const copy = make('span', 'category-card-copy');
    copy.append(make('strong', '', name), make('small', '', itemsText(count)));
    const arrow = make('b'); arrow.append(icon('arrow-right'));
    const card = button('category-card', make('span', 'category-card-icon', sign), copy, arrow);
    card.style.setProperty('--category-color', color);
    card.onclick = () => selectCategory(id);
    return card;
  }

  /* the picture of a product, or its icon; a picture that cannot be loaded (a till without a network) gives way to the icon */
  function visual(product, className, imageClass) {
    const box = make('span', className, product.imageId ? undefined : symbol(product.icon));
    if (product.imageId) {
      const image = make('img', imageClass);
      image.src = `${api}/images/${product.imageId}`; image.alt = ''; image.draggable = false;
      image.onerror = () => { box.textContent = symbol(product.icon); };
      box.append(image);
    }
    return box;
  }

  function productCard(product) {
    const count = cart[product.id] || 0;
    const card = make('article', 'product-card');
    card.classList.toggle('return', product.kind === 'depositReturn');
    card.classList.toggle('has-count', count > 0);
    card.style.setProperty('--product-color', product.color);
    card.dataset.product = product.id;
    const copy = make('span', 'product-copy');
    copy.append(make('strong', '', product.name), make('small', '', money(signedPrice(product))), make('em', 'product-count', `${count}×`));
    const plus = make('b'); plus.setAttribute('aria-hidden', 'true'); plus.append(icon('plus'));
    const add = button('product-add', visual(product, 'product-icon', 'product-image'), copy, plus);
    add.setAttribute('aria-label', `${t('Js.Till.Add', product.name)}, ${money(signedPrice(product))}, ${count}×`);
    add.onclick = () => setQuantity(product.id, count + 1);
    const minus = button('product-minus', icon('minus'));
    minus.disabled = count === 0;
    minus.setAttribute('aria-label', t('Js.Till.Remove', product.name));
    minus.onclick = event => { event.stopPropagation(); setQuantity(product.id, count - 1); };
    card.append(add, minus);
    return card;
  }

  function renderSections({ categories, hasOther }, view) {
    categoryFilter.hidden = true;
    categoryFilter.replaceChildren();
    grid.className = 'product-sections';
    const groups = categories.map(c => ({ name: c.name, sign: symbol(c.icon), color: c.color, products: products().filter(p => matchesCategory(p, c.id)) }));
    if (hasOther) groups.push({ name: t('Js.Till.OtherCategory'), sign: '•••', color: 'var(--muted)', products: products().filter(p => matchesCategory(p, 'other')) });
    for (const group of groups) {
      const section = make('section', 'product-section'), heading = make('h2', 'category-section-title');
      heading.style.setProperty('--category-color', group.color);
      heading.append(make('span', '', group.sign), make('strong', '', group.name), make('small', '', String(group.products.length)));
      const cards = make('div', `product-grid ${view}`);
      cards.append(...group.products.map(productCard));
      section.append(heading, cards);
      grid.append(section);
    }
  }

  function renderOrderPanel() {
    const order = orderProducts();
    $('orderCount').textContent = itemsText(itemCount());
    orderLines.replaceChildren();
    if (!order.length) { orderLines.append(make('p', 'order-empty', t('Js.Till.EmptyOrder'))); return; }
    for (const product of order) {
      const quantity = cart[product.id];
      const line = make('article', 'order-line'), copy = make('div', 'order-line-copy');
      copy.append(make('strong', '', product.name), make('small', '', money(signedPrice(product) * quantity)));
      const controls = make('div', 'order-line-controls');
      const minus = button('', '−'), plus = button('', '+');
      minus.setAttribute('aria-label', t('Js.Till.Remove', product.name)); minus.onclick = () => setQuantity(product.id, quantity - 1);
      plus.setAttribute('aria-label', t('Js.Till.Add', product.name)); plus.onclick = () => setQuantity(product.id, quantity + 1);
      controls.append(minus, make('b', '', `${quantity}×`), plus);
      line.append(visual(product, 'order-line-visual', ''), copy, controls);
      orderLines.append(line);
    }
  }

  function render() {
    const view = keep.get('tapsaleView') === 'list' ? 'list' : 'tiles';
    const list = currentList(), info = categoryInfo();
    const focused = document.activeElement?.closest?.('[data-product]')?.dataset.product, onMinus = document.activeElement?.classList.contains('product-minus');
    grid.replaceChildren();
    if (activeCategory !== 'all' && !info.categories.some(c => c.id === activeCategory) && !(activeCategory === 'other' && info.hasOther)) activeCategory = 'all';

    if (list.categoryDisplayMode === 'sections' && info.categories.length) {
      activeCategory = 'all';
      renderSections(info, view);
    } else if (list.categoryDisplayMode === 'drilldown' && info.categories.length && activeCategory === 'all') {
      categoryFilter.hidden = true;
      categoryFilter.replaceChildren();
      grid.className = 'category-selection';
      const count = id => products().filter(p => matchesCategory(p, id)).length;
      grid.append(...info.categories.map(c => categoryCard(c.id, c.name, symbol(c.icon), c.color, count(c.id))));
      if (info.hasOther) grid.append(categoryCard('other', t('Js.Till.OtherCategory'), '•••', 'var(--muted)', count('other')));
    } else {
      grid.className = `product-grid ${view}`;
      if (list.categoryDisplayMode === 'drilldown' && info.categories.length) renderCategoryBack(info); else renderCategoryFilter(info);
      grid.append(...products().filter(p => matchesCategory(p, activeCategory)).map(productCard));
    }

    const value = money(total());
    document.querySelectorAll('[data-total]').forEach(element => { element.textContent = value; });
    payBar.disabled = !orderProducts().length;
    document.querySelectorAll('[data-reset-cart]').forEach(b => { b.disabled = itemCount() === 0; });
    renderOrderPanel();

    // the keyboard stays on the product it was on
    if (focused) grid.querySelector(`[data-product="${CSS.escape(focused)}"] .${onMinus ? 'product-minus:not(:disabled)' : 'product-add'}`)?.focus();
  }

  function renderHead() {
    const list = currentList(), manages = list.role !== 'seller';
    renderNotes();
    showAlways();
    $('saleListName').textContent = list.id ? list.name : t('Js.Till.NoList');
    listOpen.disabled = !data.lists.length;
    $('tillEmpty').hidden = data.lists.length > 0;
    $('tillNoProducts').hidden = !list.id || products().length > 0;
    document.querySelectorAll('[data-manager]').forEach(e => { e.hidden = !manages; });
    document.querySelectorAll('[data-seller]').forEach(e => { e.hidden = manages; });
    const add = $('tillAddProduct');
    add.href = add.dataset.href.replace('00000000-0000-0000-0000-000000000000', list.id);
    shiftLink.href = list.id ? `${shiftLink.dataset.href}?list=${list.id}` : shiftLink.dataset.href;
    $('shiftState').hidden = !shift();
    $('shiftState').textContent = t('Js.Till.ShiftOpen');

    const options = $('saleListOptions');
    options.replaceChildren(...data.lists.map(l => {
      const active = l.id === listId, mark = make('b'), name = make('strong', '', l.name);
      mark.append(icon(active ? 'check' : 'arrow-right'));
      const option = button('sale-list-option', name, mark);
      option.classList.toggle('active', active);
      option.setAttribute('aria-pressed', String(active));
      option.dataset.listId = l.id;
      option.onclick = () => { chooseList(l.id); listDialog.close(); };
      return option;
    }));
  }

  function chooseList(id) {
    listId = data.lists.some(l => l.id === id) ? id : data.lists[0]?.id ?? '';
    keep.set(`tapsale-list-${person}`, listId);
    loadCart(); loadCategory(); tidyCart(); followOrder([]); renderHead(); render();
  }

  /* a new state of the lists: at once, or when the payment that is open is over – nothing changes under the hands of somebody who counts coins */
  function take(next) {
    if (dialog.open) { waiting = next; return; }
    waiting = null;
    data = { ...data, ...next };
    chooseList(listId);
  }

  // ---- the controls ------------------------------------------------------------------------------------------------------------------------------------

  document.querySelectorAll('[data-reset-cart]').forEach(b => b.addEventListener('click', async () => {
    if (itemCount() === 0 || !await window.MatUi.confirm(t('Js.Till.ResetConfirm'), { danger: true, ok: t('Js.Till.Reset') })) return;
    const before = linesOf();
    cart = {}; storeCart(); followOrder(before); render();
  }));

  const showView = view => document.querySelectorAll('[data-view]').forEach(b => {
    b.classList.toggle('active', b.dataset.view === view);
    b.setAttribute('aria-pressed', String(b.dataset.view === view));
  });
  document.querySelectorAll('[data-view]').forEach(b => { b.onclick = () => { keep.set('tapsaleView', b.dataset.view); showView(b.dataset.view); render(); }; });
  showView(keep.get('tapsaleView') === 'list' ? 'list' : 'tiles');

  const restaurantMedia = matchMedia('(min-width: 900px) and (orientation: landscape)');
  let restaurantPreference = keep.get('tapsaleRestaurantMode');
  const applyRestaurantMode = () => {
    const on = restaurantPreference === 'on' || (restaurantPreference === null && restaurantMedia.matches);
    app.classList.toggle('restaurant-layout', on);
    restaurantToggle.classList.toggle('active', on);
    restaurantToggle.setAttribute('aria-pressed', String(on));
  };
  restaurantToggle.onclick = () => {
    restaurantPreference = app.classList.contains('restaurant-layout') ? 'off' : 'on';
    keep.set('tapsaleRestaurantMode', restaurantPreference);
    applyRestaurantMode();
  };
  restaurantMedia.addEventListener('change', () => { if (restaurantPreference === null) applyRestaurantMode(); });

  const wide = $('tillWide');
  const showWide = () => wide?.setAttribute('aria-pressed', String(document.documentElement.classList.contains('ts-wide')));
  wide?.addEventListener('click', () => {
    keep.set('tapsaleWide', document.documentElement.classList.toggle('ts-wide') ? 'on' : 'off');
    showWide();
  });
  showWide();

  listOpen.onclick = () => listDialog.showModal();
  for (const d of [listDialog, refusedDialog, receiptDialog]) d.addEventListener('click', event => { if (event.target === d) d.close(); });

  // ---- the payment -------------------------------------------------------------------------------------------------------------------------------------

  function renderPaymentReceipt() {
    const countText = itemsText(itemCount());
    $('paymentItemCount').textContent = countText;
    $('paymentReceiptToggleCount').textContent = countText;
    const lines = () => orderProducts().map(p => {
      const line = make('div', 'payment-line');
      line.append(make('span', '', `${cart[p.id]}× ${p.name}`), make('strong', '', money(signedPrice(p) * cart[p.id])));
      return line;
    });
    $('paymentLines').replaceChildren(...lines());
    $('paymentOverlayLines').replaceChildren(...lines());
  }

  const setPaymentReceiptOverlay = open => {
    paymentReceiptOverlay.hidden = !open;
    paymentReceiptToggle.setAttribute('aria-expanded', String(open));
  };

  /* The dialog never scrolls: step by step it gets denser until everything fits – the receipt folds, the keys shrink, at last the keyboard of the device takes over. */
  function updatePaymentReceiptLayout() {
    if (!dialog.open) return;
    setPaymentReceiptOverlay(false);
    dialog.classList.remove('payment-receipt-collapsed', 'payment-compact', 'payment-dense', 'payment-system-input', 'payment-ultra');
    givenInput.readOnly = true;
    const payout = $('paymentNormal').hidden, panel = $(payout ? 'paymentPayout' : 'paymentNormal');
    const px = value => parseFloat(value) || 0;
    const fits = () => {
      const d = getComputedStyle(dialog), r = getComputedStyle(paymentReceipt), a = getComputedStyle(paymentActions);
      const room = dialog.clientHeight - px(d.paddingTop) - px(d.paddingBottom);
      return paymentReceipt.offsetHeight + px(r.marginBottom) + panel.scrollHeight + paymentActions.offsetHeight + px(a.marginTop) + px(a.marginBottom) <= room + 1;
    };
    for (const step of ['payment-receipt-collapsed', 'payment-compact', 'payment-dense', ...(payout ? [] : ['payment-system-input', 'payment-ultra'])]) {
      if (fits()) break;
      dialog.classList.add(step);
    }
    givenInput.readOnly = !dialog.classList.contains('payment-system-input');
  }

  function updatePayment(keepInput = false) {
    const due = total(), payout = due < 0;
    renderPaymentReceipt();
    $('paymentNormal').hidden = payout;
    $('paymentPayout').hidden = !payout;
    $('paymentChange').hidden = payout;
    $('dueTotal').textContent = money(due);
    $('payoutTotal').textContent = money(Math.abs(due));
    if (!keepInput) givenInput.value = money(given);
    $('changeTotal').textContent = money(Math.max(0, given - due));
    complete.disabled = writing || !orderProducts().length || (due > 0 && given < due);
  }

  payBar.onclick = () => {
    // the id belongs to this payment: however often "complete" is tapped, it is one sale. The device knows the order by it since its first product.
    saleId = order?.id ?? window.TapSale.id();
    given = 0; inputDigits = '';
    updatePayment(); dialog.showModal();
    requestAnimationFrame(updatePaymentReceiptLayout);
  };
  paymentReceiptToggle.onclick = () => setPaymentReceiptOverlay(true);
  $('paymentReceiptClose').onclick = $('paymentReceiptBack').onclick = () => setPaymentReceiptOverlay(false);
  dialog.addEventListener('cancel', event => {
    if (writing) { event.preventDefault(); return; }
    if (paymentReceiptOverlay.hidden) return;
    event.preventDefault();
    setPaymentReceiptOverlay(false);
  });
  dialog.addEventListener('submit', event => { if (writing) event.preventDefault(); });
  dialog.addEventListener('close', () => {
    setPaymentReceiptOverlay(false);
    finish?.();
    if (waiting) take(waiting);
  });
  addEventListener('resize', () => { if (dialog.open) updatePaymentReceiptLayout(); });

  const MAX_GIVEN = 99999999;
  /* the notes of the currency, to take them with one tap */
  function renderNotes() {
    const notes = $('quickCash'), money = currency(), unit = 10 ** money.digits;
    if (notes.dataset.currency === money.code) return;
    notes.dataset.currency = money.code;
    // four stand in a row on a phone: "100.000 ₫" does not fit there, the sign is above in the total
    const labels = money.notes.map(note => whole(note, money, language)), short = labels.some(label => label.length > 7);
    notes.replaceChildren(...money.notes.map((note, i) => {
      const b = button('', short ? whole(note, { sign: '' }, language).trim() : labels[i]);
      b.setAttribute('aria-label', labels[i]);
      b.dataset.cash = note * unit;
      b.onclick = () => {
        if (writing) return;
        given = Math.min(MAX_GIVEN, given + note * unit);
        inputDigits = String(given);
        updatePayment();
      };
      return b;
    }));
  }
  $('clearGiven').onclick = () => { if (writing) return; given = 0; inputDigits = ''; updatePayment(); };
  givenInput.addEventListener('input', () => {
    if (givenInput.readOnly) return;
    // an amount that is none (yet) pays nothing: it is never guessed
    given = Math.max(0, Math.min(MAX_GIVEN, parse(givenInput.value, currency()) ?? 0));
    inputDigits = String(given || '');
    updatePayment(true);
  });
  givenInput.addEventListener('focus', () => { if (!givenInput.readOnly) givenInput.select(); });
  givenInput.addEventListener('blur', () => { givenInput.value = money(given); });
  const applyKey = key => {
    if (writing) return;
    if (key === 'C') inputDigits = '';
    else if (key === '⌫') inputDigits = inputDigits.slice(0, -1);
    else if (/^[0-9]$/.test(key) && inputDigits.length < 8) inputDigits += key;
    given = Number(inputDigits || 0);
    updatePayment();
  };
  document.querySelectorAll('[data-key]').forEach(b => { b.onclick = () => applyKey(b.dataset.key); });
  dialog.addEventListener('keydown', event => {
    if (!givenInput.readOnly && event.target === givenInput && event.key !== 'Enter') return;
    const key = event.key;
    if (/^[0-9]$/.test(key)) applyKey(key);
    else if (key === 'Backspace') applyKey('⌫');
    else if (key === 'Delete' || key === 'c' || key === 'C') applyKey('C');
    else if (key === 'Enter' && (event.target === dialog || event.target === givenInput || event.target.closest('[data-key], [data-cash], .payment-actions')) && !complete.disabled) complete.click();
    else return;
    event.preventDefault();
  });

  complete.onclick = async () => {
    if (writing || complete.disabled) return;
    writing = true;
    complete.disabled = true;
    const due = total(), items = orderProducts(), list = currentList();
    const sale = {
      id: saleId, listId, shiftId: shift()?.id, soldAt: new Date().toISOString(), totalCents: due, tenderedCents: due > 0 ? given : undefined,
      lines: linesOf(),
    };
    if (list.fiscal) Object.assign(sale, { tillId: window.TapSale.till(), startedAt: order?.startedAt ?? sale.soldAt });
    const receipt = {
      ...sale, seller: { name: data.till?.seller ?? '' }, device: data.till?.device ?? '', changeCents: due > 0 ? given - due : undefined,
      lines: items.map(p => ({ name: p.name, priceCents: p.priceCents, taxRate: p.taxRate, quantity: cart[p.id], totalCents: signedPrice(p) * cart[p.id] })),
    };
    const money = currency(), show = { list: list.name, currency: money, lines: items.map(p => ({ name: p.name, quantity: cart[p.id], totalCents: signedPrice(p) * cart[p.id] })) };
    try {
      await outbox.add(person, sale, show);
    } catch (error) {
      // nothing is lost: the order stays on the till
      writing = false;
      updatePayment(true);
      console.error(error);
      window.MatUi.alert(t('Js.Till.CannotKeep'));
      return;
    }
    // sold: what is kept of the order goes at once, what is shown when the payment is over
    const cartOf = cartKey(), orderOf = orderKey();
    keep.set(cartOf, '{}'); keep.set(orderOf, 'null');
    finish = () => { finish = null; cart = {}; order = null; };
    if (list.fiscal) {
      // the receipt carries the signature: the change stands there meanwhile, and the till goes on without it when it does not come
      const label = complete.firstElementChild, text = label.textContent;
      label.textContent = t('Js.Tse.Signing');
      receipt.fiscal = await signed(sale.id, list);
      label.textContent = text;
    }
    showReceipt(receipt, list, money);
    writing = false;
    if (saleId === sale.id) dialog.close();
    finish?.();
    render();
    sync();
    $('lastReceipt').hidden = false;
    if (always.checked) receiptDialog.showModal();
  };

  // ---- the receipt of the last sale: drawn here, so it is there without a network too ----------------------------------------------------------------------

  const always = $('receiptAlways');
  /* whoever sells with a security device has to hand out a receipt: there it opens by itself until somebody says otherwise */
  function showAlways() { const wanted = keep.get('tapsaleReceiptAlways'); always.checked = wanted ? wanted === 'on' : Boolean(fiscal()); }
  always.onchange = () => keep.set('tapsaleReceiptAlways', always.checked ? 'on' : 'off');
  const showReceipt = (sale, list, money) => receipts.draw($('receiptPaper'), receipts.rows(sale, list, money, data.till?.timeZone, language));
  $('lastReceipt').onclick = () => receiptDialog.showModal();

  // ---- a scanner: a keyboard that types faster than a person and ends with Enter -----------------------------------------------------------------------------

  const FAST = 60, SHORTEST = 4;       // milliseconds between two keys; signs of a code
  let scan = '', lastKey = 0, before = null;
  addEventListener('keydown', event => {
    if (event.ctrlKey || event.altKey || event.metaKey || event.isComposing) return;
    const now = performance.now();
    if (now - lastKey > FAST) { scan = ''; before = { given, inputDigits }; }
    lastKey = now;
    if (event.key.length === 1) { scan += event.key; return; }
    if (event.key !== 'Enter') return;
    const code = scan;
    scan = '';
    if (code.length < SHORTEST) return;
    event.preventDefault(); event.stopPropagation();
    if (dialog.open) {
      // somebody pays: the digits of the code are no money, and its Enter completes nothing
      ({ given, inputDigits } = before);
      updatePayment();
    } else if (!document.querySelector('dialog[open]')) scanned(code);
  }, true);

  async function scanned(code) {
    const found = receipts.find(products(), code), list = currentList();
    if (found.length === 1) {
      setQuantity(found[0].id, (cart[found[0].id] ?? 0) + 1);
      $('scanState').textContent = t('Js.Scan.Added', found[0].name);
      const card = grid.querySelector(`[data-product="${CSS.escape(found[0].id)}"]`);
      card?.classList.add('is-scanned');
      card?.scrollIntoView({ block: 'nearest' });
    } else if (found.length) window.MatUi.alert(t('Js.Scan.Several', found.map(p => p.name).join(', ')));
    else if (list.id && list.role !== 'seller' && navigator.onLine !== false) {
      if (await window.MatUi.confirm(t('Js.Scan.Unknown', code), { ok: t('Js.Scan.Create') })) location.href = `${$('tillAddProduct').href}?barcode=${encodeURIComponent(code)}`;
    } else window.MatUi.alert(t('Js.Scan.Unknown', code));
  }

  // ---- the server --------------------------------------------------------------------------------------------------------------------------------------

  async function call(path, options = {}) {
    try {
      const response = await fetch(`${api}/${path}`, { credentials: 'same-origin', cache: 'no-store', headers: { accept: 'application/json', ...(options.headers ?? {}) }, ...options, signal: options.signal ?? AbortSignal.timeout(30000) });
      // an address that answers with a page is a portal or a sign-in, not the till's server
      const json = (response.headers.get('content-type') ?? '').includes('application/json') ? await response.json() : null;
      return { status: response.ok && !json ? 0 : response.status, body: json };
    } catch {
      return { status: 0, body: null };
    }
  }

  async function refresh() {
    const { status, body } = await call('till');
    if (status === 401) { signedOut = true; showState(); return false; }
    if (status !== 200) return false;
    // somebody else signed in here meanwhile: their till, not this one
    if (body.person !== person) { location.reload(); return false; }
    signedOut = false;
    token = { header: body.header, value: body.token };
    const next = { at: new Date().toISOString(), state: body.state, lists: body.lists, currencies: body.currencies, till: body.till, shifts: body.shifts };
    const changed = body.state !== data.state;
    data.state = body.state;
    if (changed || !sameShifts(body.shifts)) take(next);
    outbox.remember(`till-${person}`, { ...data, ...next }).catch(() => { /* the copy of the page is there too */ });
    const ids = body.lists.flatMap(l => l.products.filter(p => p.isActive && p.imageId).map(p => p.imageId));
    navigator.serviceWorker?.controller?.postMessage({ type: 'tapsale-pictures', ids });
    return true;
  }
  const sameShifts = shifts => JSON.stringify(shifts.map(s => s.id).sort()) === JSON.stringify(data.shifts.map(s => s.id).sort());

  async function post(path, body) {
    for (let attempt = 0; ; attempt++) {
      if (!token && !await refresh()) return { status: signedOut ? 401 : 0, body: null };
      const answer = await call(path, { method: 'POST', headers: { 'content-type': 'application/json', [token.header]: token.value }, body: JSON.stringify(body) });
      // the token of a page that was open for long, or of somebody who signed in again
      if (answer.status === 400 && answer.body?.error === 'bad_token' && attempt === 0) { token = null; continue; }
      return answer;
    }
  }

  let running = null, again = false, retry = 0, retryTimer = null;

  /* Sends what waits; one run at a time, also over several tabs of the till. */
  function sync() {
    if (running) { again = true; return running; }
    clearTimeout(retryTimer);
    const work = async () => {
      await showState();
      if (navigator.onLine === false) return 'network';
      return await outbox.send(person, post, heard) ?? sendAborts();
    };
    running = (navigator.locks ? navigator.locks.request('tapsale-sync', work) : work()).catch(error => { console.error(error); return 'network'; }).then(async stopped => {
      running = null;
      signedOut = stopped === 'signedOut';
      await showState(stopped);
      if (again) { again = false; return sync(); }
      if (stopped === 'network' && (read(abortsKey, []).length || (await outbox.pending(person).catch(() => [])).length)) {
        retry = Math.min(retry ? retry * 2 : 5, 120);
        retryTimer = setTimeout(sync, retry * 1000);
      } else retry = 0;
      return stopped;
    });
    return running;
  }

  let sent = false;
  async function showState(stopped) {
    const state = $('syncState');
    const pending = await outbox.pending(person).catch(() => []), refused = await outbox.refused(person).catch(() => []);
    if (pending.length) sent = true;
    state.textContent = signedOut ? t('Js.Till.SignedOut', pending.length) : pending.length ? t('Js.Till.Pending', pending.length) : navigator.onLine === false ? t('Js.Till.Offline') : t(sent ? 'Js.Till.Synced' : 'Js.Till.Ready');
    state.classList.toggle('pending', pending.length > 0 || signedOut);
    state.dataset.pending = pending.length;
    const notice = $('refusedOpen');
    notice.hidden = !refused.length;
    $('refusedCount').textContent = t('Js.Till.Refused', refused.length);
    // while a run is on, what was refused is on its way again: the dialog waits for the answer
    if (refusedDialog.open && (refused.length || !running)) renderRefused(refused);
  }

  // ---- what the server refused ---------------------------------------------------------------------------------------------------------------------------

  function renderRefused(entries) {
    if (!entries.length) { refusedDialog.close(); return; }
    $('refusedList').replaceChildren(...entries.map(e => {
      const item = make('article', 'ts-refused-item'), head = make('header');
      const when = new Date(e.soldAt).toLocaleString(language === 'de' ? 'de-DE' : 'en-GB', { dateStyle: 'short', timeStyle: 'short' });
      head.append(make('span', '', `${when}${e.show?.list ? ` · ${e.show.list}` : ''}`), make('span', '', e.sale ? format(e.sale.totalCents, e.show?.currency ?? euro, language) : ''));
      item.append(head, make('small', '', (e.show?.lines ?? []).map(l => `${l.quantity}× ${l.name}`).join(', ')), make('p', '', e.message ?? ''));
      const actions = make('footer');
      if (e.error === 'shift_unknown' && e.sale) {
        const without = button('mat-btn mat-btn--secondary mat-btn--sm', t('Js.Till.WithoutShift'));
        without.onclick = async () => { await outbox.retry(person, [e.id], sale => ({ ...sale, shiftId: undefined })); await sync(); };
        actions.append(without);
      }
      const drop = button('mat-btn mat-btn--ghost mat-btn--sm', t('Js.Till.Discard'));
      drop.onclick = async () => {
        if (!await window.MatUi.confirm(t('Js.Till.DiscardConfirm'), { danger: true, ok: t('Js.Till.Discard') })) return;
        await outbox.remove([e.id]); await showState();
      };
      actions.append(drop);
      item.append(actions);
      return item;
    }));
  }
  $('refusedOpen').onclick = async () => { renderRefused(await outbox.refused(person)); refusedDialog.showModal(); };
  $('refusedRetry').onclick = async () => { await outbox.retry(person); await sync(); };
  $('refusedExport').onclick = async () => {
    const entries = await outbox.refused(person);
    const link = make('a');
    link.href = URL.createObjectURL(new Blob([JSON.stringify(entries.map(({ owner, state, ...rest }) => rest), null, 2)], { type: 'application/json' }));
    link.download = `tapsale-${t('Js.Till.RefusedFile')}-${new Date().toISOString().slice(0, 10)}.json`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 10000);
  };

  // ---- staying up to date ------------------------------------------------------------------------------------------------------------------------------

  /* Another till sold, a price changed, a list was shared: the long poll answers, the till asks for the new state. Only while somebody looks at it. */
  async function follow() {
    for (let pause = 0; ; ) {
      if (document.hidden || navigator.onLine === false || signedOut) await new Promise(resolve => {
        const wake = () => { if (!document.hidden && navigator.onLine !== false) { ['visibilitychange', 'online', 'focus'].forEach(e => removeEventListener(e, wake, true)); signedOut = false; resolve(); } };
        ['visibilitychange', 'online', 'focus'].forEach(e => addEventListener(e, wake, true));
      });
      if (pause) await new Promise(resolve => setTimeout(resolve, pause));
      const { status, body } = await call(`wait?state=${encodeURIComponent(data.state ?? '')}`, { signal: AbortSignal.timeout(40000) });
      if (status === 200 && body.state) { pause = 0; if (body.state !== data.state) await refresh(); }
      else if (status === 401) { signedOut = true; showState(); }
      else pause = Math.min(pause ? pause * 2 : 2000, 60000);
    }
  }

  addEventListener('online', async () => { retry = 0; await refresh(); sync(); });
  addEventListener('offline', () => showState());
  document.addEventListener('visibilitychange', () => { if (!document.hidden) sync(); });

  async function start() {
    applyRestaurantMode();
    chooseList(listId);
    if (asked.has('offline')) window.MatUi.toast(t('Js.Till.NeedsServer'), { tone: 'info' });
    if (asked.has('list') || asked.has('offline')) history.replaceState(null, '', location.pathname);
    // a till that started from the copy of the page may know a newer state than the page
    const last = await outbox.recall(`till-${person}`).catch(() => null);
    if (last && last.at > data.at) take({ at: last.at, state: last.state, lists: last.lists, shifts: last.shifts });
    await refresh();
    await sync();
    follow();
  }
  start();
})();

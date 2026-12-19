/* Before the till is painted: what the person chose the last time, so that nothing jumps (the choices of the TapSale of before are taken over). */
(() => {
  'use strict';
  try {
    for (const key of Object.keys(localStorage)) {
      if (!key.startsWith('tabsale')) continue;
      const now = 'tapsale' + key.slice('tabsale'.length);
      if (localStorage.getItem(now) === null) localStorage.setItem(now, localStorage.getItem(key));
    }
    if (localStorage.getItem('tapsaleWide') === 'on') document.documentElement.classList.add('ts-wide');
    const app = document.getElementById('saleApp');
    const restaurant = localStorage.getItem('tapsaleRestaurantMode');
    app?.classList.toggle('restaurant-layout', restaurant === 'on' || (restaurant === null && matchMedia('(min-width: 900px) and (orientation: landscape)').matches));
  } catch { /* a browser that keeps nothing */ }
})();

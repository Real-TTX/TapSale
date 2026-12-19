/* TapSale's service worker: the till starts and sells without a network.
   - Only the till is kept (its page and what that page loads), never a page that shows sales or the administration; the cache is named after the build, so a new version
     never runs with the scripts of the old one.
   - The till comes from the network while there is one; a copy answers when there is none, or when it does not answer within a few seconds.
   - Pictures of products are kept too (their address changes with the picture).
   - Signing out removes everything; so does a till that answers with the sign-in page. Sales that were not sent yet are not here but in the IndexedDB of the till. */
'use strict';

const CACHE = 'tapsale-till-__VERSION__';
const PICTURES = 'tapsale-pictures';
const TILL = '__BASE__/Sale';
const IMAGES = '__API__/images/';
const PATIENCE = 4000;

self.addEventListener('install', event => {
  event.waitUntil(load().catch(() => { /* nobody is signed in yet, or there is no network: the first visit keeps it */ }).then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => {
  event.waitUntil((async () => {
    for (const key of await caches.keys()) {
      // also what the TapSale of before kept (tapsale-v36 and so on)
      if (/^(tapsale|tabsale)-/.test(key) && key !== CACHE && key !== PICTURES) await caches.delete(key);
    }
    await self.clients.claim();
  })());
});

async function forget() {
  for (const key of await caches.keys()) if (/^(tapsale|tabsale)-/.test(key)) await caches.delete(key);
}

self.addEventListener('message', event => {
  const data = event.data;
  if (data === 'tapsale-clear' || data === 'mc-clear') event.waitUntil(forget());
  else if (data && data.type === 'tapsale-pictures') event.waitUntil(keepPictures(data.ids));
});

/* the pictures of the lists there are: fetched for the time without a network, the others go */
async function keepPictures(ids) {
  const cache = await caches.open(PICTURES);
  const wanted = new Set(ids.map(id => new URL(IMAGES + id, self.location.origin).href));
  for (const request of await cache.keys()) if (!wanted.has(request.url)) await cache.delete(request);
  for (const url of wanted) {
    if (await cache.match(url)) continue;
    const answer = await fetch(url, { credentials: 'same-origin' }).catch(() => null);
    if (answer && answer.ok) await cache.put(url, answer);
  }
}

/* what the page of the till loads: its styles, scripts and images of this origin */
function assets(html) {
  const found = new Set();
  for (const match of html.matchAll(/<(?:link|script|img)\b[^>]*?\s(?:href|src)="([^"]+)"/g)) {
    const url = new URL(match[1].replaceAll('&amp;', '&'), self.location.origin);
    if (url.origin === self.location.origin && !url.pathname.startsWith('__API__/')) found.add(url.href);
  }
  return [...found];
}

async function keep(response) {
  const cache = await caches.open(CACHE);
  const html = await response.clone().text();
  const wanted = assets(html);
  await Promise.all(wanted.map(async url => {
    if (await cache.match(url)) return;
    const answer = await fetch(url, { credentials: 'same-origin' });
    if (answer.ok) await cache.put(url, answer);
  }));
  await cache.put(TILL, response);
  // files of an earlier state of the page
  const named = new Set([...wanted, new URL(TILL, self.location.origin).href]);
  for (const request of await cache.keys()) if (!named.has(request.url)) await cache.delete(request);
}

async function load() {
  const response = await fetch(TILL, { credentials: 'same-origin' });
  if (response.ok && !response.redirected) await keep(response);
}

async function till(event) {
  const cached = () => caches.open(CACHE).then(cache => cache.match(TILL));
  const network = fetch(event.request).then(response => {
    if (response.ok && !response.redirected && response.type === 'basic') event.waitUntil(keep(response.clone()).catch(() => { /* kept the next time */ }));
    // signed out: the next person at this device must not find the till of the last one
    else if (response.type === 'opaqueredirect' || response.redirected || response.status === 401 || response.status === 403) event.waitUntil(forget());
    return response;
  });
  const copy = await cached();
  if (!copy) return network.catch(() => new Response('TapSale: offline', { status: 503, headers: { 'content-type': 'text/plain; charset=utf-8' } }));
  const late = new Promise(resolve => setTimeout(resolve, PATIENCE, null));
  return (await Promise.race([network.catch(() => null), late])) || copy;
}

self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET') return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  if (request.mode === 'navigate') {
    if (url.pathname.toLowerCase() === TILL.toLowerCase()) event.respondWith(till(event));
    // every other page needs the server: without it the till is where to be
    else if (url.pathname.startsWith('__BASE__/')) {
      event.respondWith(fetch(request).catch(async () => (await (await caches.open(CACHE)).match(TILL)) ? Response.redirect(TILL + '?offline=1') : Response.error()));
    }
    return;
  }

  if (url.pathname.startsWith(IMAGES)) {
    event.respondWith(caches.open(PICTURES).then(cache => cache.match(request.url)).then(hit => hit || fetch(request)));
    return;
  }

  if (url.pathname.startsWith('__API__/')) return;

  // a file the till of this build loads; its address carries the version, so it is never an old one. Without a network also one of another page of the same name.
  if (['style', 'script', 'image', 'font', 'manifest'].includes(request.destination)) {
    event.respondWith(caches.open(CACHE).then(cache => cache.match(request.url)).then(hit => hit || fetch(request)));
  }
});

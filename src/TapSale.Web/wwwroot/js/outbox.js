/* What a till has sold and the server has not confirmed yet. A sale is written here first and only then sent, so selling never waits for the network.
   - IndexedDB "TapSale", store "sales": { id, owner, state: 'pending' | 'refused', soldAt, sale (what is sent), show (what the person sees), error, message }
   - sent in batches of 100, one after the other; the server answers for every sale on its own: taken ones go, a refused one stays with its reason and holds up nothing
   - the pending sales of the TapSale of before (IndexedDB "TabSale", store "pending") are sent too and then move here
   window.TapSaleOutbox for till.js and for the sign-out (shell.js). */
(() => {
  'use strict';

  const BATCH = 100;
  let database = null;

  const open = () => database ??= new Promise((resolve, reject) => {
    const request = indexedDB.open('TapSale', 1);
    request.onupgradeneeded = () => {
      request.result.createObjectStore('sales', { keyPath: 'id' }).createIndex('owner', 'owner');
      request.result.createObjectStore('state', { keyPath: 'key' });
    };
    request.onsuccess = () => {
      // another tab with a newer version of the till may change the store
      request.result.onversionchange = () => { request.result.close(); database = null; };
      resolve(request.result);
    };
    request.onerror = () => { database = null; reject(request.error); };
    request.onblocked = () => { database = null; reject(new Error('blocked')); };
  });

  /** Runs work in one transaction; done when it is written for good. */
  async function run(store, mode, work, db = null) {
    const transaction = (db ?? await open()).transaction(store, mode);
    const request = work(transaction.objectStore(store));
    return new Promise((resolve, reject) => {
      transaction.oncomplete = () => resolve(request?.result);
      transaction.onerror = transaction.onabort = () => reject(transaction.error ?? new Error('aborted'));
    });
  }

  const byMoment = (a, b) => (a.soldAt < b.soldAt ? -1 : a.soldAt > b.soldAt ? 1 : 0);
  const all = async owner => ((await run('sales', 'readonly', s => s.index('owner').getAll(owner))) ?? []).sort(byMoment);
  const put = entries => run('sales', 'readwrite', s => { for (const entry of entries) s.put(entry); });
  const remove = ids => run('sales', 'readwrite', s => { for (const id of ids) s.delete(id); });

  /** The store of before, or null: opening must not create it. */
  const openOld = () => new Promise(resolve => {
    let created = false;
    const request = indexedDB.open('TabSale');
    request.onupgradeneeded = () => { created = true; request.transaction.abort(); };
    request.onsuccess = () => {
      const db = request.result;
      if (created || !db.objectStoreNames.contains('pending')) { db.close(); resolve(null); } else resolve(db);
    };
    request.onerror = request.onblocked = () => resolve(null);
  });

  const Outbox = window.TapSaleOutbox = {
    /** Keeps a sale. The same id again is the same sale: two taps are one. */
    add: (owner, sale, show) => put([{ id: sale.id, owner, state: 'pending', soldAt: sale.soldAt, sale, show }]),
    pending: async owner => (await all(owner)).filter(e => e.state === 'pending'),
    refused: async owner => (await all(owner)).filter(e => e.state === 'refused'),
    count: async owner => (await all(owner)).length,
    /** Sends refused sales again with the next run; change may alter what is sent. */
    retry: async (owner, ids = null, change = sale => sale) => put((await all(owner)).filter(e => e.state === 'refused' && (!ids || ids.includes(e.id)))
      .map(e => ({ ...e, state: 'pending', sale: e.sale ? change(e.sale) : e.sale, error: undefined, message: undefined }))),
    remove,
    /** Changes what is sent of a sale that is still here: a till that goes on without the signature says so, and it is not signed afterwards. */
    change: (id, change) => run('sales', 'readwrite', s => {
      const request = s.get(id);
      request.onsuccess = () => { if (request.result?.sale) s.put({ ...request.result, sale: change(request.result.sale) }); };
      return request;
    }),
    remember: (key, value) => run('state', 'readwrite', s => s.put({ key, value })),
    recall: async key => (await run('state', 'readonly', s => s.get(key)))?.value,

    /** Sends what waits. post(path, body) is the till's: it answers { status, body }; taken(result) hears the answer for every sale. Returns why it stopped: null (nothing
        waits any more), 'network', 'signedOut'. */
    async send(owner, post, taken = () => {}) {
      const old = await this.sendOld(owner, post);
      if (old) return old;
      for (;;) {
        const entries = (await this.pending(owner)).slice(0, BATCH);
        if (!entries.length) return null;
        // what came from the TapSale of before goes its own way
        const legacy = entries.filter(e => e.legacy), today = entries.filter(e => !e.legacy);
        for (const [part, path, body] of [[today, 'sales', e => e.sale], [legacy, 'legacy-sales', e => e.legacy]]) {
          const stop = part.length ? await this.batch(part, path, body, post, taken) : null;
          if (stop) return stop;
        }
      }
    },

    async batch(entries, path, body, post, heard = () => {}) {
      // the clock of this device goes with them: the server sees how long ago a sale was made, however wrong the clock is
      const answer = await post(path, { sentAt: new Date().toISOString(), sales: entries.map(body) });
      if (answer.status === 401) return 'signedOut';
      if (answer.status === 200 && answer.body?.results?.length === entries.length) {
        const taken = [], refused = [];
        answer.body.results.forEach((result, i) => (result.state === 'refused' ? refused.push({ ...entries[i], state: 'refused', error: result.error, message: result.message }) : taken.push(entries[i].id)));
        if (refused.length) await put(refused);
        if (taken.length) await remove(taken);
        answer.body.results.forEach(heard);
        return null;
      }
      // no answer, a busy or broken server, a server without room, an app that is switched off, or a refusal that names no `error` (a proxy, another site): that is no
      // answer of TapSale. Later: the sales wait.
      if (!answer.status || answer.status >= 500 || [403, 404, 408, 429].includes(answer.status) || !answer.body?.error) return 'network';
      // the batch as a whole was refused: one by one, so that only the sale it is about is held up
      if (entries.length > 1) {
        for (const entry of entries) {
          const stop = await this.batch([entry], path, body, post, heard);
          if (stop) return stop;
        }
        return null;
      }
      await put([{ ...entries[0], state: 'refused', error: answer.body.error, message: answer.body.message ?? `HTTP ${answer.status}` }]);
      return null;
    },

    /** The pending sales of before move over here: first kept in the new store, then taken out of the old one. Their person is the one with the same number. */
    async sendOld(owner) {
      const db = await openOld().catch(() => null);
      if (!db) return null;
      try {
        const mine = ((await run('pending', 'readonly', s => s.getAll(), db)) ?? []).filter(e => String(e.ownerId) === owner);
        if (!mine.length) return null;
        await put(mine.map(e => ({
          id: e.token, owner, state: 'pending', soldAt: e.soldDate, show: null,
          legacy: { token: e.token, saleListId: e.saleListId, soldDate: e.soldDate, tenderedCents: e.tenderedCents, lines: e.lines },
        })));
        await run('pending', 'readwrite', s => { for (const e of mine) s.delete(e.token); }, db);
      } finally {
        db.close();
      }
      return null;
    },
  };
  Object.freeze(Outbox);
})();

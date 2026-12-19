// What the browser tests and the screenshots share: an app client (docs/APP-API.md) that fills a test server, and a person signed in in a browser.
import { execFileSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
export const ADMIN = 'admin@example.com', SELLER = 'kasse@example.com';
export const password = process.env.TAPSALE_TEST_PASSWORD ?? 'Start12345';

/** An app signed in as a person of the test server (scripts/test-token.mjs makes the account when it is missing). */
export function app(base, user, device = 'E2E') {
  const token = execFileSync(process.execPath, [path.join(root, 'scripts/test-token.mjs'), base, 'tapsale', '--user', user, '--device', device], { encoding: 'utf8' }).trim();
  const call = async (method, url, body) => {
    const raw = body instanceof Uint8Array;
    const response = await fetch(`${base}/api/apps/v1/${url}`, { method, headers: { authorization: `Bearer ${token}`, ...(body && !raw ? { 'content-type': 'application/json' } : {}) }, body: raw ? body : body && JSON.stringify(body) });
    const text = await response.text();
    if (!response.ok) throw Object.assign(new Error(`${method} ${url}: ${response.status} ${text}`), { status: response.status });
    return text ? JSON.parse(text) : null;
  };
  return {
    token, call,
    get: url => call('GET', url), put: (url, body) => call('PUT', url, body), post: (url, body) => call('POST', url, body), del: url => call('DELETE', url),
    list: async id => (await call('GET', 'lists')).lists.find(l => l.id === id),
    /** A list with products [name, cents, more?]. */
    async make(name, products, more = {}) {
      const id = randomUUID();
      await call('PUT', `lists/${id}`, { name, ...more });
      let order = 0;
      for (const [title, priceCents, rest = {}] of products) {
        const product = randomUUID();
        await call('PUT', `lists/${id}/products/${product}`, { id: product, versionId: randomUUID(), name: title, priceCents, sortOrder: order += 10, ...rest });
      }
      return this.list(id);
    },
    sale: (list, lines, more = {}) => {
      const rows = lines.map(([name, quantity]) => ({ product: list.products.find(p => p.name === name), quantity }));
      const totalCents = rows.reduce((sum, r) => sum + (r.product.kind === 'depositReturn' ? -1 : 1) * r.product.priceCents * r.quantity, 0);
      return { id: randomUUID(), listId: list.id, soldAt: new Date().toISOString(), totalCents, tenderedCents: totalCents > 0 ? totalCents : undefined, ...more,
        lines: rows.map(r => ({ productId: r.product.id, versionId: r.product.versionId, quantity: r.quantity })) };
    },
    sell: async (...sales) => (await call('POST', 'sales', { sales })).results,
    feed: async list => (await call('GET', `lists/${list}/feed`)).sales,
  };
}

export async function signIn(page, base, email = ADMIN) {
  await page.goto(`${base}/Account/Login?local=1`);
  await page.fill('input[name=Email]', email);
  await page.fill('input[name=Password]', password);
  await page.click('form.mat-form button[type=submit]');
  await page.waitForURL(url => !url.pathname.startsWith('/Account/Login'));
}

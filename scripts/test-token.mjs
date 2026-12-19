// A token of the device sign-in from a TEST TapSale, for the apps (Windows, macOS, iPhone, iPad) and their tests:
//   node scripts/test-token.mjs http://<test-tapsale>:<port> [tapsale|tapsale-ios] [--user kasse@example.com] [--device "Test-Kasse"]
// Signs in over HTTP with the test account admin@example.com / Start12345 (on a fresh server it registers it: the first account is the administrator), starts a device
// sign-in, allows the code in the web like a person and prints the token (tps_…). Another --user is created by the administrator when it does not exist yet, with the same
// password. Only for test servers. TAPSALE_TEST_PASSWORD names another password.
const args = process.argv.slice(2);
const option = name => { const at = args.indexOf(name); return at < 0 ? null : args.splice(at, 2)[1]; };
const user = option('--user') ?? 'admin@example.com';
const deviceName = option('--device') ?? 'TapSale-Test';
const [base, client = 'tapsale'] = args;
if (!base) {
  console.error('usage: node scripts/test-token.mjs <TapSale> [tapsale|tapsale-ios] [--user <e-mail>] [--device <name>]');
  process.exit(2);
}

const ADMIN = 'admin@example.com';
const password = process.env.TAPSALE_TEST_PASSWORD ?? 'Start12345';

/** A browser: keeps the cookies, posts the forms of the pages with their anti-forgery token. */
function browser() {
  const cookies = new Map();
  async function request(path, options = {}) {
    const headers = { ...(options.headers ?? {}), cookie: [...cookies].map(([k, v]) => `${k}=${v}`).join('; ') };
    const response = await fetch(new URL(path, base), { ...options, headers, redirect: 'manual' });
    for (const line of response.headers.getSetCookie?.() ?? []) {
      const [pair] = line.split(';');
      cookies.set(pair.slice(0, pair.indexOf('=')), pair.slice(pair.indexOf('=') + 1));
    }
    return response;
  }
  async function submit(path, fields, handler) {
    let page = await request(path);
    for (let hops = 0; hops < 3 && page.status >= 300 && page.status < 400; hops++) {
      const next = new URL(page.headers.get('location'), base);
      path = next.pathname + next.search;
      page = await request(path);
    }
    const token = (await page.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    if (!token) throw new Error(`no form on ${path} (${page.status})`);
    const query = new URLSearchParams(path.split('?')[1] ?? '');
    if (handler) query.set('handler', handler);
    return request(`${path.split('?')[0]}?${query}`, {
      method: 'POST', body: new URLSearchParams({ ...fields, __RequestVerificationToken: token }), headers: { 'content-type': 'application/x-www-form-urlencoded' },
    });
  }
  const signedIn = async () => (await request('/Account')).status === 200;
  async function signIn(email) {
    await submit('/Account/Login?local=1', { Email: email, Password: password, Remember: 'true' });
    return signedIn();
  }
  return { request, submit, signedIn, signIn };
}

const me = browser();
// a fresh server sends the sign-in to the registration of its first account
const first = await me.request('/Account/Login?local=1');
if (first.status === 302 && (first.headers.get('location') ?? '').includes('/Account/Register')) {
  const admin = user === ADMIN ? me : browser();
  await admin.submit('/Account/Register', { DisplayName: 'Anna Keller', Email: ADMIN, Password: password, TimeZone: 'Europe/Berlin' });
}
if (!(await me.signedIn()) && !(await me.signIn(user))) {
  if (user === ADMIN) throw new Error(`cannot sign in as ${user}`);
  const admin = browser();
  if (!(await admin.signIn(ADMIN))) throw new Error(`cannot sign in as ${ADMIN} to create ${user}`);
  const name = user.split('@')[0];
  await admin.submit('/Admin/Users/Edit', { DisplayName: name[0].toUpperCase() + name.slice(1), Email: user, Role: 'User', IsActive: 'true', Password: password });
  if (!(await me.signIn(user))) throw new Error(`cannot sign in as ${user}`);
}

const json = (path, body) => me.request(path, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) });
const started = await json('/api/apps/v1/device/start', { client, deviceName });
if (started.status !== 200) throw new Error(`device/start answered ${started.status}: is this a TapSale with the API for apps?`);
const start = await started.json();
const allowed = await me.submit(`/Account/Apps/Link?code=${encodeURIComponent(start.userCode)}`, { Code: start.userCode }, 'Allow');
if (allowed.status >= 400) throw new Error(`allowing the device failed (${allowed.status})`);
const poll = await json('/api/apps/v1/device/poll', { deviceCode: start.deviceCode });
if (poll.status !== 200) throw new Error(`no token (${poll.status}: ${await poll.text()})`);
console.log((await poll.json()).token);

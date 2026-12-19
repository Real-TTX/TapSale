# Testing

## A server for the apps

| What | Where |
|---|---|
| Test server: any TapSale with test accounts only | `docker compose -f docker-compose.local.yml up -d --build` → `http://localhost:9262` |
| Administrator | `admin@example.com` / `Start12345` |
| A second person, to share with | `kasse@example.com` / `Start12345` |

A token of the device sign-in, without clicking through it (it signs in over HTTP, starts a device sign-in, allows its code like a person, prints `tps_…`):

```
node scripts/test-token.mjs http://localhost:9262 tapsale
node scripts/test-token.mjs http://localhost:9262 tapsale-ios --user kasse@example.com --device "Annas iPad"
```

On a fresh server it registers the administrator first, and it creates a `--user` that does not exist yet. Another token for the same person, app and device name replaces
the one before. Only for test servers.

The address for the sign-in with a code: the app asks `POST /api/apps/v1/device/start`, the person opens `/Account/Apps/Link?code=…` and allows it.

## The tests

- `dotnet test tests/TapSale.Domain.Tests` needs nothing. `TAPSALE_WRITE_FIXTURES=1` writes `src/TapSale.Domain/Fixtures` anew.
- `dotnet test` (everything) needs PostgreSQL: `TAPSALE_TEST_DB` is a connection string with the right to create databases, e.g.
  `Host=localhost;Port=5432;Username=postgres;Password=…;Database=postgres`. Every test class makes a database of its own and drops it. Without the variable these tests are
  skipped.
- The security device of the tests is an imitation of fiskaly SIGN DE (`tests/FakeTse/FakeTse.cs`). It runs on its own too: `dotnet run --project tests/FakeTse --urls
  http://localhost:9290`, a TapSale with `TapSale__Tse__Address=http://localhost:9290`, key `test_key`, secret `test_secret`; `POST /fault?kind=down|slow|none` makes trouble.
  The browser case: `node run.mjs <address> --tse http://localhost:9290`. `--part 2/4` runs every fourth case: four at once take half a minute.
- `tests/e2e` drives the till in a browser against a running server (Playwright's own headless shell): `npm ci`, then `node run.mjs http://localhost:9262`.

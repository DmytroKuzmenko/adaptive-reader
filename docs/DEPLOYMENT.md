# Deployment (Docker Compose behind an HTTPS reverse proxy)

How to run Adaptive Reader as a container for daily use, for example on a small VPS. The design is in [ARCHITECTURE.md](ARCHITECTURE.md) (sections 8 and 13) and [DECISIONS.md](DECISIONS.md) (D6, D14, D15, D16).

> **Status.** Written and statically checked in Slice 5. The `Dockerfile`, the compose `prod` profile and `scripts/smoke-container.sh` have **not** been run by the author of this slice (no Docker daemon was available); CI runs the smoke script, and the checklist in [SLICE5_VERIFICATION.md](SLICE5_VERIFICATION.md) is the local sign-off. Treat public deployment as **not approved** until both have passed.

## What runs

```text
Internet ──HTTPS──▶ reverse proxy (Caddy, nginx, …)  ──HTTP──▶  127.0.0.1:${APP_PORT}  ──▶  app container ──▶ postgres container
                    terminates TLS, outside this repo                                     API + Angular app     named volume
```

- `app`: ASP.NET Core serving the API under `/api` and the compiled Angular app from `wwwroot` on **one origin** (so the auth cookie is first-party and no CORS exists).
- `postgres`: PostgreSQL 17 with the named volume `postgres-data`.
- Both published ports bind to `127.0.0.1`. **Never publish them on a public interface**; the proxy is the only way in.

## 1. Prerequisites

- A host with Docker Engine and the Compose plugin (v2), and the repository checked out on it.
- A domain name pointing at the host and an HTTPS reverse proxy (section 5).

## 2. Configure

Create `.env` from the example and fill in real values. `.env` is git-ignored; never commit it.

```bash
cp .env.example .env
chmod 600 .env
# generate two secrets (letters and digits only, they are placed into a connection string)
openssl rand -hex 24   # -> POSTGRES_PASSWORD
openssl rand -hex 16   # -> AUTH_PASSWORD (or choose your own long passphrase without $ ; " ' = spaces)
$EDITOR .env
```

| Variable | Purpose | Notes |
|---|---|---|
| `AUTH_PASSWORD` | The one password of the app (`Auth__Password` in the container). | Required. At least 12 characters. The app refuses to start if it is missing, blank, too short, or still contains the `CHANGE_ME` placeholder. |
| `POSTGRES_PASSWORD` | Password of the database user. | The app refuses to start with the development default (`adaptive_reader_dev`). Letters and digits only. **Set it before the first `up`**: the database is initialised with it, and changing `.env` later does not change the existing database. |
| `POSTGRES_DB`, `POSTGRES_USER` | Database and user name. | Defaults are fine. |
| `POSTGRES_PORT` | Host port of the database (127.0.0.1 only). | Change if 5432 is taken. |
| `APP_PORT` | Host port of the app (127.0.0.1 only). | Default 8080. The proxy forwards to it. |
| `APP_SUBNET` | Subnet of the compose network, default `172.30.0.0/24`. | Requests from your reverse proxy arrive from this range, so it is the **only range whose `X-Forwarded-For`/`X-Forwarded-Proto` headers the app trusts**. Change it only if it overlaps another network on the host. |

Application settings that are not in `.env` are set in `compose.yaml` (`ASPNETCORE_ENVIRONMENT=Production`, the connection string built from the variables above, `ForwardedHeaders__KnownNetworks__0`, `DataProtection__KeysPath=/data/keys`). Provider keys for explanations and speech arrive with Slices 8 and 9 and will use the same mechanism.

## 3. First installation

Use the same project name for every command (the default, the directory name, is fine; keep it consistent).

```bash
# 1. build the image (Angular build + .NET publish)
docker compose --profile prod build app

# 2. start the database and wait until it is healthy
docker compose --profile prod up -d --wait postgres

# 3. create the schema and the single user. Explicit on purpose: the app never migrates a production database by itself.
docker compose --profile prod run --rm app --migrate

# 4. start the app
docker compose --profile prod up -d app

# 5. check
docker compose --profile prod ps
curl -s http://127.0.0.1:8080/api/health        # {"status":"ok"}
```

`--migrate` applies the EF Core migrations, creates the one `users` row if it is missing, prints `The database is up to date.` and exits with code 0 (1 on failure). It does **not** import sample documents (that seeder only runs in Development) and does not need `AUTH_PASSWORD`. On a brand-new database EF Core logs one `Failed executing DbCommand … __EFMigrationsHistory` error line before it creates the table; that is expected, the exit code is what matters.

The library starts **empty**. Sign in at your HTTPS address with `AUTH_PASSWORD` and paste a text.

## 4. Updating without losing data

Your data lives in the volumes `postgres-data` (database) and `app-keys` (cookie encryption keys). Rebuilding or recreating containers does not touch them. **Never** run `docker compose down -v` on the production project: `-v` deletes the volumes.

```bash
git pull
docker compose --profile prod build app
# back up first (section 6), especially when the update contains a migration
docker compose --profile prod run --rm app --migrate    # applies new migrations, a no-op when there are none
docker compose --profile prod up -d app                 # recreates only the app container
docker compose --profile prod logs --tail 50 app
```

- Existing sessions stay valid across the update because the key ring is on the `app-keys` volume.
- Migrations only move forward. If an update goes wrong, restore the backup taken before it (section 6) and start the previous image.
- The app logs a warning at startup when migrations are pending (`Run the --migrate step`); until they are applied, requests that touch the new schema fail.

**Changing the password** (for example after it leaked): edit `AUTH_PASSWORD` in `.env`, then `docker compose --profile prod up -d app`. Every existing session is signed out, because cookies are bound to the password that created them (D15).

## 5. HTTPS reverse proxy requirements

TLS is terminated outside this repository. The proxy must:

1. Serve HTTPS with a valid certificate (the auth cookie is `Secure`; browsers other than Chrome/Firefox-on-localhost will not store it over plain HTTP).
2. Forward all paths to `http://127.0.0.1:${APP_PORT}`. The app serves both `/api` and the SPA, including client-side routes such as `/library`.
3. Send the real client address and scheme in `X-Forwarded-For` and `X-Forwarded-Proto` and **replace, not extend**, values a client may have sent. Caddy does this by default; for nginx use `proxy_set_header X-Forwarded-For $remote_addr;`.
4. Run on the host (or in a container attached to the compose network) so its connections arrive from `APP_SUBNET`. Connections from the host to a loopback-published port appear from the network's gateway address, which is inside that range.

Caddy (automatic certificates):

```text
reader.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

nginx (certificate management not shown):

```nginx
location / {
    proxy_pass http://127.0.0.1:8080;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header X-Forwarded-Proto $scheme;
}
```

Why the trusted range matters: login is limited to 5 attempts per minute **per client IP** (MVP_SPEC S14). Behind a proxy the app only sees the real IP if it trusts the proxy's forwarded headers. With `ForwardedHeaders__KnownNetworks` unset, forwarded headers are ignored (safe), every visitor shares the proxy's address, and the app logs a warning at startup. Trusting too much is worse: if `APP_SUBNET` covered addresses an attacker controls, they could invent a new client IP per request. The app reads only one forwarded hop, so it uses the address the proxy itself appended.

Use HSTS at the proxy once HTTPS works (`header Strict-Transport-Security "max-age=31536000"` in Caddy).

## 6. Backup and restore

All user data is in PostgreSQL. Back it up with a logical dump from the running container:

```bash
mkdir -p backups
docker compose exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "backups/adaptive-reader-$(date +%F-%H%M).dump"
```

Run it from cron on the host, copy the files off the host, and test a restore occasionally. `backups/` and `*.dump` are git-ignored. A dump contains your documents and vocabulary: protect it like the database.

Restore into the running database (this **replaces** its contents; stop the app first):

```bash
docker compose --profile prod stop app
docker compose exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --no-owner' < backups/adaptive-reader-YYYY-MM-DD-HHMM.dump
docker compose --profile prod run --rm app --migrate     # brings an older dump up to the current schema
docker compose --profile prod up -d app
```

The `app-keys` volume holds only the cookie encryption keys; losing it signs everyone out and nothing else, so it does not need a backup. Passwords are never stored in the database.

## 7. Common failures

| Symptom | Cause and fix |
|---|---|
| The `app` container exits immediately; log says `Auth:Password is not configured` | `AUTH_PASSWORD` is missing, blank, shorter than 12 characters or still the `CHANGE_ME` placeholder in `.env`. Fix `.env`, then `up -d app`. This is the fail-closed behaviour. |
| Log says `The connection string uses the development database password` | `POSTGRES_PASSWORD` is not set in `.env`. Set it **before** the first start (see the table above). |
| Log says `password authentication failed for user …` | The database volume was initialised with a different password (for example the development default, or an earlier `.env`). Use the original password, or change it inside the database with `ALTER USER`. Deleting the volume destroys the data. |
| Login always answers 401 | The password is wrong. Check `.env` for stray quotes, spaces or `$` (compose treats `$` specially). Passwords are compared exactly. |
| Login answers 429 | Five attempts in a minute from one client address. Wait a minute. If it happens to you on the first attempt, the proxy is not trusted and everyone shares one address: check the startup warning `ForwardedHeaders:KnownProxies/KnownNetworks are not configured` and that the proxy connects from `APP_SUBNET`. |
| Login says the server is not set up (`not_initialized`, 503) | The migration step was not run, or ran against another database. `docker compose --profile prod run --rm app --migrate`. |
| Login succeeds but you are sent back to the login page | The browser rejected the `Secure` cookie because the page is served over plain HTTP. Use HTTPS (Chrome and Firefox also accept `http://localhost`; Safari does not). |
| Everyone is signed out after each update | The key ring is not persisted: the `app-keys` volume is missing or the container runs without `DataProtection__KeysPath`. Check `docker volume ls`. |
| `up` fails with `Pool overlaps with other one on this address space` | `APP_SUBNET` clashes with another Docker network. Pick another range in `.env` (for example `172.31.90.0/24`). |
| `address already in use` | `APP_PORT` or `POSTGRES_PORT` is taken. Change them in `.env`. |
| `docker compose up -d` on a laptop starts only PostgreSQL | Intended: the `app` service needs `--profile prod`. |
| Log shows pending migrations | Run the `--migrate` step. |
| 404 for a page when you open a deep link | The proxy must forward every path to the app, not only `/api`. |

## 8. Security notes and limits

- One shared password protects a personal deployment. Choose a long random one and use a password manager. Login is rate limited, compared in constant time, and answers generically.
- Cookies are encrypted, not server-side sessions. **Signing out removes the cookie from that browser but cannot revoke a copy**; a stolen cookie works until it expires (30 days of inactivity) or you change the password (which signs everyone out).
- No CORS is enabled and state-changing API requests from other sites are refused (`Sec-Fetch-Site`), on top of `SameSite=Lax` and JSON-only bodies. Do not add CORS without revisiting this.
- No Content-Security-Policy is sent yet (the Angular app loads Google Fonts). Basic headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Cache-Control: no-store` on `/api`) are.
- Keep the host patched, restrict SSH, and keep the database port on `127.0.0.1`.

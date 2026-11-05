# Slice 5 verification checklist (macOS and a physical Android phone)

Slice 5 is **implemented, pending local verification** (see [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md)). Work through this list; when everything in sections A to D passes, tick Slice 5 in the plan. Public deployment additionally needs section E and your own judgement.

What was already verified in the cloud session that wrote Slice 5 (so you know what is *not* covered): backend and Angular tests against a local PostgreSQL 16, and a scripted Chromium run (360 px, touch emulation) against the published app with the Angular build in `wwwroot`. **Not run anywhere yet:** the Docker image build, the compose `prod` profile, `scripts/smoke-container.sh` (CI runs it), a real phone, Safari, Firefox, and a real reverse proxy with HTTPS.

## A. Automated checks (macOS)

Requirements: .NET 10 SDK, Node 22, Docker Desktop.

```bash
git fetch && git checkout <this branch>
dotnet build AdaptiveReader.sln -c Release          # expect 0 warnings, 0 errors
dotnet test AdaptiveReader.sln -c Release            # Core.Tests and Api.Tests (needs Docker for Testcontainers)
cd web && npm ci && npm run build && npm test -- --watch=false && npm run api:types && git diff --exit-code -- src/app/core/api/schema.d.ts && cd ..
scripts/smoke-container.sh                            # builds the image and tests the prod profile on a throwaway project
```

- [ ] build: 0 warnings, 0 errors
- [ ] all .NET tests pass (record counts: Core __, Api __)
- [ ] Angular build and tests pass (record count: __)
- [ ] generated API types have no diff
- [ ] `scripts/smoke-container.sh` ends with `all N checks passed`
- [ ] GitHub Actions: backend, frontend and container jobs are green on the PR

## B. macOS: development setup

```bash
docker compose up -d
dotnet run --project src/AdaptiveReader.Api          # Development: password is "development" unless you set Auth:Password
cd web && npm start                                   # http://localhost:4200
```

- [ ] Opening `http://localhost:4200/library` while signed out lands on the login page (address contains `returnUrl=%2Flibrary`).
- [ ] Empty submit shows "Enter your password."; a wrong password shows "The password is not correct." and the button works again.
- [ ] Six wrong attempts within a minute show "Too many attempts…"; after a minute the right password works.
- [ ] The right password opens the library with the two sample documents; **Continue**, reading and progress still work.
- [ ] Reload on a reader page keeps you signed in and on that page.
- [ ] Account menu → **Settings**: change the language to Українська, save ("Explanation language saved."), reload: it is still selected. Choose **Other…**, enter `pl`, save, reload: `pl` is shown. Enter `not a code`: blocked with a message.
- [ ] DevTools → Application → Cookies: `adaptive_reader_session` is **HttpOnly**, SameSite **Lax**, expires in about 30 days; `document.cookie` in the console does not list it.
- [ ] Delete the cookie in DevTools, then press the back arrow on any page: you land on the login page with "Your session has ended", and after signing in you return to where you were.
- [ ] Account menu → **Sign out** goes to the login page; the browser's back button does not show the library.
- [ ] Own password: stop the API, `dotnet user-secrets set "Auth:Password" "something-else-123" --project src/AdaptiveReader.Api`, start it: the old password no longer works, the new one does, and you were signed out.

## C. macOS: production container

```bash
cp .env.example .env && chmod 600 .env
# edit .env: POSTGRES_PASSWORD (openssl rand -hex 24) and AUTH_PASSWORD (12+ characters)
docker compose --profile prod build app
docker compose --profile prod up -d --wait postgres
docker compose --profile prod run --rm app --migrate      # expect "The database is up to date." and exit code 0
docker compose --profile prod up -d app
```

Use Chrome or Firefox (they accept the `Secure` cookie on `http://localhost`; Safari needs HTTPS).

- [ ] `docker compose --profile prod ps` shows `app` as healthy.
- [ ] `http://localhost:8080` shows the login page (same origin for SPA and API); `curl -i http://localhost:8080/api/documents` is `401`.
- [ ] The library is **empty** (no sample documents in production); paste a text, read it, close the tab, reopen: position restored.
- [ ] `docker compose --profile prod restart app`: you are **still signed in** (key ring on the volume).
- [ ] Change `AUTH_PASSWORD` in `.env`, `docker compose --profile prod up -d app`: you are signed out and only the new password works.
- [ ] Remove `AUTH_PASSWORD` from `.env`, `up -d app`: the container exits with `Auth:Password is not configured` (fail closed). Restore it.
- [ ] Update drill: `docker compose --profile prod build app && docker compose --profile prod run --rm app --migrate && docker compose --profile prod up -d app`: your text is still there.
- [ ] Backup drill: `pg_dump` command from [DEPLOYMENT.md](DEPLOYMENT.md) section 6 produces a non-empty file.
- [ ] `git status` shows `.env` is not tracked; `git grep -n "AUTH_PASSWORD="` shows only placeholders.

## D. Physical Android phone

Check the layout at real size and the cookie behaviour on a real browser. Two ways, depending on what you test:

**D1. Development stack over your Wi-Fi (plain HTTP, no proxy).** Phone and Mac on the same network.

```bash
docker compose up -d
dotnet run --project src/AdaptiveReader.Api          # stays on localhost: the Angular dev server proxies /api to it
cd web && npm start -- --host 0.0.0.0                 # reachable from the phone
ipconfig getifaddr en0                                # the Mac's address, for example 192.168.1.20
```

Open `http://192.168.1.20:4200` in Chrome on the phone. (The development password is public in the repository; use this only on a trusted network.)

**D2. Production container over HTTPS.** The `Secure` cookie needs HTTPS on a phone. Use a proxy you control: a reverse proxy on a VPS (see [DEPLOYMENT.md](DEPLOYMENT.md) section 5), or a private tunnel such as Tailscale (`tailscale serve --bg 8080` on the Mac exposes `https://<mac>.<tailnet>.ts.net` to your own devices only). Avoid public quick tunnels: they expose the login page to the internet.

- [ ] The login page fits at phone width with no horizontal scrolling; the password field is easy to hit; the on-screen keyboard does not hide the button (scroll if needed).
- [ ] The Android password manager offers to save and fill the password; "show password" toggle works.
- [ ] Wrong password message, then the right password: library opens.
- [ ] Library, import (paste a text on the phone), reader, section navigation, font size: all unchanged and usable.
- [ ] Reading progress: scroll, switch to another app for a minute, come back: still signed in and on the same sentence; close the tab, reopen: position restored.
- [ ] Settings page is usable one-handed; the language select opens the native picker.
- [ ] Sign out, then use the browser back button: you stay on the login page.
- [ ] (D2 only) Lock the phone for a few minutes and return: still signed in; the address bar shows a valid certificate.

## E. Before any public deployment (all must be true)

- [ ] Sections A to D passed on your machines, including the container smoke test and a real HTTPS proxy.
- [ ] `AUTH_PASSWORD` is long and random; `POSTGRES_PASSWORD` is not the development default; `.env` is `chmod 600` and not in Git.
- [ ] The proxy forwards `X-Forwarded-For`/`X-Forwarded-Proto` and the app log shows no "ForwardedHeaders … not configured" warning; after five wrong attempts from your phone, your laptop (other address) is not locked out.
- [ ] Ports 8080 and 5432 are reachable only on `127.0.0.1` of the host (`ss -ltnp`, and a scan from another machine).
- [ ] A backup was taken **and restored once** on a scratch database.
- [ ] You accept the documented limits: cookies cannot be revoked individually (rotate the password), no CSP yet, one shared password, no audit log.

Record the results (date, machine, versions, anything surprising) at the bottom of this file or in the PR before ticking Slice 5.

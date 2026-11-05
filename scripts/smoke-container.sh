#!/usr/bin/env bash
# Smoke test of the production container, end to end, on a throwaway compose project (own database, own volumes):
#   build image -> start PostgreSQL -> `--migrate` -> start app -> check SPA, API, login, sessions, rate limit,
#   trusted-proxy headers, restart persistence and the fail-closed startup. Requires Docker (compose v2) and curl.
# It never touches the development stack or your .env. Used by CI; run it locally with:  scripts/smoke-container.sh
set -euo pipefail
cd "$(dirname "$0")/.."

PROJECT=adaptive-reader-smoke
APP_PORT=${SMOKE_APP_PORT:-18080}
BASE="http://127.0.0.1:${APP_PORT}"
PASSWORD="smoke-test-password-$(date +%s)"
ENV_FILE="$(mktemp)"
JAR_DIR="$(mktemp -d)"

cat > "$ENV_FILE" <<ENV
POSTGRES_DB=adaptive_reader
POSTGRES_USER=adaptive_reader
POSTGRES_PASSWORD=smoketestdbpassword$(date +%s)
POSTGRES_PORT=${SMOKE_POSTGRES_PORT:-15432}
AUTH_PASSWORD=${PASSWORD}
APP_PORT=${APP_PORT}
APP_SUBNET=${SMOKE_SUBNET:-172.31.77.0/24}
ENV

compose() { docker compose --env-file "$ENV_FILE" -p "$PROJECT" --profile prod "$@"; }
cleanup() {
  status=$?
  if [ $status -ne 0 ]; then
    echo "--- smoke test FAILED (exit $status); app logs:"; compose logs --no-color --tail 60 app || true
  fi
  compose down -v --remove-orphans >/dev/null 2>&1 || true
  rm -rf "$ENV_FILE" "$JAR_DIR"
  exit $status
}
trap cleanup EXIT

pass=0
ok()   { pass=$((pass + 1)); echo "ok   - $1"; }
fail() { echo "FAIL - $1"; exit 1; }
status_of() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
expect_status() { # expected description curl-args...
  local expected=$1 description=$2; shift 2
  local actual; actual=$(status_of "$@")
  [ "$actual" = "$expected" ] && ok "$description ($actual)" || fail "$description: expected $expected, got $actual"
}
login() { # password forwarded-for jar-file -> prints status; stores cookie header in jar-file when successful
  local password=$1 forwarded=$2 jar=$3
  curl -s -o /dev/null -D "$jar.headers" -w '%{http_code}' -X POST "$BASE/api/auth/login" \
    -H 'Content-Type: application/json' -H "X-Forwarded-For: $forwarded" -H 'X-Forwarded-Proto: https' \
    -d "{\"password\":\"$password\"}"
}
cookie_from() { grep -i '^set-cookie:' "$1.headers" | head -1 | sed -E 's/^[Ss]et-[Cc]ookie: *([^;]*).*/\1/' | tr -d '\r'; }

echo "== build and start"
compose build app
compose up -d --wait postgres
echo "== --migrate (first install: empty database)"
compose run --rm app --migrate
echo "== --migrate again (idempotent)"
compose run --rm app --migrate
compose up -d --wait app
ok "app container is healthy"

echo "== one origin: SPA and API"
expect_status 200 "GET / serves the SPA shell" "$BASE/"
curl -s "$BASE/" | grep -q '<app-root' && ok "index.html contains the Angular root" || fail "index.html has no <app-root>"
expect_status 200 "client route /library gets the shell" "$BASE/library"
expect_status 200 "client route /login gets the shell" "$BASE/login"
expect_status 200 "health is anonymous" "$BASE/api/health"
expect_status 401 "documents need a session" "$BASE/api/documents"
expect_status 401 "me needs a session" "$BASE/api/me"
expect_status 401 "unknown API path does not return the shell" "$BASE/api/does-not-exist"
expect_status 401 "OpenAPI is not exposed anonymously in production" "$BASE/openapi/v1.json"

echo "== login, session, logout"
[ "$(login 'wrong-password' 203.0.113.10 "$JAR_DIR/a")" = 401 ] && ok "wrong password is 401" || fail "wrong password was not 401"
grep -qi '^set-cookie:' "$JAR_DIR/a.headers" && fail "a failed login set a cookie" || ok "a failed login sets no cookie"
[ "$(login "$PASSWORD" 203.0.113.11 "$JAR_DIR/b")" = 200 ] && ok "right password is 200" || fail "right password was not 200"
grep -i '^set-cookie:' "$JAR_DIR/b.headers" | grep -qi 'httponly' && ok "cookie is HttpOnly" || fail "cookie is not HttpOnly"
grep -i '^set-cookie:' "$JAR_DIR/b.headers" | grep -qi 'secure' && ok "cookie is Secure" || fail "cookie is not Secure"
grep -i '^set-cookie:' "$JAR_DIR/b.headers" | grep -qi 'samesite=lax' && ok "cookie is SameSite=Lax" || fail "cookie is not SameSite=Lax"
COOKIE=$(cookie_from "$JAR_DIR/b")
expect_status 200 "me with the cookie" "$BASE/api/me" -H "Cookie: $COOKIE"
curl -s "$BASE/api/documents" -H "Cookie: $COOKIE" | grep -qx '\[\]' && ok "a fresh production database has no documents (no sample seed)" || fail "documents are not empty"
expect_status 403 "cross-site POST is refused" -X POST "$BASE/api/auth/logout" -H 'Sec-Fetch-Site: cross-site' -H "Cookie: $COOKIE"
expect_status 200 "settings update" -X PUT "$BASE/api/me/settings" -H 'Content-Type: application/json' -H "Cookie: $COOKIE" -d '{"explanationLanguage":"uk"}'

echo "== sessions survive a restart (key ring on a volume)"
compose restart app
for _ in $(seq 1 30); do [ "$(status_of "$BASE/api/health")" = 200 ] && break; sleep 2; done
expect_status 200 "the same cookie works after the container restarted" "$BASE/api/me" -H "Cookie: $COOKIE"
curl -s "$BASE/api/me" -H "Cookie: $COOKIE" | grep -q '"explanationLanguage":"uk"' && ok "settings survived the restart" || fail "settings lost"

expect_status 204 "logout" -X POST "$BASE/api/auth/logout" -H "Cookie: $COOKIE"

echo "== rate limit follows the forwarded client address (trusted proxy network)"
for i in 1 2 3 4 5; do login 'nope' 198.51.100.77 "$JAR_DIR/r$i" >/dev/null; done
[ "$(login 'nope' 198.51.100.77 "$JAR_DIR/r6")" = 429 ] && ok "6th attempt from one forwarded address is 429" || fail "no 429 after 5 attempts from the same forwarded address"
[ "$(login 'nope' 198.51.100.78 "$JAR_DIR/r7")" = 401 ] && ok "another forwarded address is not limited" || fail "forwarded addresses are not honoured (is APP_SUBNET the trusted network?)"

echo "== fail closed"
if compose run --rm -e Auth__Password= app >"$JAR_DIR/nopass.log" 2>&1; then fail "app started without a password"; fi
grep -q 'Auth:Password is not configured' "$JAR_DIR/nopass.log" && ok "startup without AUTH_PASSWORD fails with a clear message" || { cat "$JAR_DIR/nopass.log"; fail "unexpected failure output"; }

echo "all $pass checks passed"

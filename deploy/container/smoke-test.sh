#!/usr/bin/env bash
# Smoke test of SGC's images (Phase 0, task I6): Postgres with deploy/postgres/init, the migrations image, then the Host image, read-only,
# checked from outside over HTTP. CI runs it on every image it builds (.github/workflows/ci.yml, job container). To run it locally:
#
#   docker build --target sgc-migrations -t sgc-migrations . && docker build -t sgc . && deploy/container/smoke-test.sh sgc sgc-migrations
#
# It needs Docker, curl and python3, and leaves nothing behind: containers and network are removed on exit.
set -euo pipefail

host_image=${1:-sgc}
migrations_image=${2:-sgc-migrations}
port=${SMOKE_TEST_PORT:-18080}
root=$(cd "$(dirname "$0")/../.." && pwd)
run="sgc-smoke-$$"
base="http://127.0.0.1:$port"
work=$(mktemp -d)

# The image the integration tests use (PostgresFixture) and the AppHost starts.
postgres_image="pgvector/pgvector:0.8.7-pg18"

# Throwaway passwords: the database lives as long as the test.
password() { head -c 18 /dev/urandom | base64 | tr -d '/+='; }
postgres_password=$(password)
migrator_password=$(password)
app_password=$(password)

step() { echo "== $*"; }
# On GitHub, as an annotation on the run.
fail() { if [ -n "${GITHUB_ACTIONS:-}" ]; then echo "::error::$*"; fi; echo "FAILED: $*" >&2; exit 1; }

cleanup() {
  local status=$?
  if [ "$status" -ne 0 ] && docker container inspect "$run-host" >/dev/null 2>&1; then
    echo "== The Host's log"
    docker logs "$run-host" 2>&1 | tail -n 100
  fi
  docker rm -f "$run-host" "$run-db" "$run-files" >/dev/null 2>&1 || true
  docker network rm "$run" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

# --- The images ----------------------------------------------------------------------------------------------------------------------------

step "The images run as a non-root user"
for image in "$host_image" "$migrations_image"; do
  user=$(docker image inspect --format '{{.Config.User}}' "$image")
  case "$user" in "" | root | root:* | 0 | 0:*) fail "$image runs as root (user '$user')." ;; esac
  echo "$image: user $user"
done

step "The SPA's files are public, outside /api, /bff and /_content (ADR-0024)"
# The publish's list of the files MapStaticAssets serves, read from the image without starting it.
docker create --name "$run-files" "$host_image" >/dev/null
docker cp "$run-files:/app/Sgc.Host.staticwebassets.endpoints.json" - | tar -xO > "$work/endpoints.json"
python3 - "$work/endpoints.json" <<'PY'
import json, sys
routes = sorted({endpoint["Route"] for endpoint in json.load(open(sys.argv[1]))["Endpoints"]})
outside = [route for route in routes if route.split("/")[0].lower() in ("api", "bff", "_content")]
print(f"{len(routes)} routes, among them index.html and theme-init.js:", "index.html" in routes and "theme-init.js" in routes)
if outside:
    sys.exit("Files served under /api, /bff or /_content: " + ", ".join(outside))
if "index.html" not in routes or not any(route.startswith("assets/") for route in routes):
    sys.exit("The image serves no SPA: index.html or assets/ is missing.")
PY

# --- The stack -----------------------------------------------------------------------------------------------------------------------------

step "Postgres, with the roles and extensions of deploy/postgres/init"
docker network create "$run" >/dev/null
docker run -d --name "$run-db" --network "$run" \
  -e POSTGRES_PASSWORD="$postgres_password" -e POSTGRES_DB=sgc \
  -e SGC_MIGRATOR_PASSWORD="$migrator_password" -e SGC_APP_PASSWORD="$app_password" \
  -v "$root/deploy/postgres/init:/docker-entrypoint-initdb.d:ro" \
  "$postgres_image" >/dev/null
# Over TCP: while the init scripts run, the image's temporary server listens on its socket only.
for _ in $(seq 1 60); do
  docker exec "$run-db" pg_isready -q -h 127.0.0.1 -U postgres -d sgc && break
  sleep 1
done
docker exec "$run-db" pg_isready -h 127.0.0.1 -U postgres -d sgc || fail "Postgres didn't start."

step "The migrations, as sgc_migrator"
# In Development, so that the seeders create the demo tenant: nothing else creates a tenant yet, and every page needs one.
docker run --rm --network "$run" \
  -e DOTNET_ENVIRONMENT=Development \
  -e ConnectionStrings__sgc="Host=$run-db;Database=sgc;Username=sgc_migrator;Password=$migrator_password" \
  -e Tenancy__DefaultTenantSlug=demo \
  "$migrations_image"

step "The Host, as sgc_app, in Production, on a read-only file system, without any Linux capability"
# The identity provider is only checked for form: the Host reads its metadata at the first sign-in, and calls its Admin API at the first invitation,
# which this test does neither of.
started=$(date +%s)
docker run -d --name "$run-host" --network "$run" -p "127.0.0.1:$port:8080" \
  --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges \
  -e ConnectionStrings__sgc="Host=$run-db;Database=sgc;Username=sgc_app;Password=$app_password" \
  -e Tenancy__DefaultTenantSlug=demo \
  -e IdentityProvider__Authority=https://identity.invalid/realms/sgc \
  -e IdentityProvider__ClientId=sgc-web \
  -e IdentityProvider__ClientSecret=unused \
  -e IdentityProvider__Admin__ClientSecret=unused \
  "$host_image" >/dev/null

step "The image's health check passes (dotnet Sgc.Host.dll --health-check)"
status=starting
for _ in $(seq 1 90); do
  status=$(docker inspect --format '{{.State.Health.Status}}' "$run-host")
  [ "$status" = healthy ] && break
  [ "$(docker inspect --format '{{.State.Running}}' "$run-host")" = true ] || fail "The Host stopped."
  sleep 1
done
[ "$status" = healthy ] || fail "The Host's health check reports '$status'."
echo "Healthy $(($(date +%s) - started)) s after docker run."

# --- Over HTTP -----------------------------------------------------------------------------------------------------------------------------

# Prints the status line, then the headers, of a GET; the body goes to $body.
body="$work/body"
get() { curl -sS --max-time 10 -o "$body" -D - "$@" | tr -d '\r'; }
header() { grep -i "^$1:" | head -n 1 | cut -d' ' -f2- || true; }
expect() { [ "$2" = "$3" ] || fail "$1: expected '$3', got '$2'."; echo "ok: $1"; }

step "Readiness, with the database"
headers=$(get "$base/health/ready")
expect "/health/ready" "$(head -n 1 <<<"$headers" | cut -d' ' -f2)" 200
expect "/health/ready says" "$(cat "$body")" Healthy

step "The SPA's pages get index.html, revalidated on each load"
for page in / /fr/audit /en/settings/branding; do
  headers=$(get "$base$page")
  expect "GET $page" "$(head -n 1 <<<"$headers" | cut -d' ' -f2)" 200
  expect "GET $page, type" "$(header content-type <<<"$headers")" "text/html"
  expect "GET $page, caching" "$(header cache-control <<<"$headers")" "no-cache"
  grep -q '<div id="root">' "$body" || fail "GET $page isn't the SPA's index.html."
done

step "Vite's assets are cached for a year, compressed"
asset=$(grep -o '/assets/[^"]*\.js' "$body" | head -n 1 || true)
[ -n "$asset" ] || fail "index.html names no script under /assets/."
headers=$(get -H 'Accept-Encoding: br, gzip' "$base$asset")
expect "GET $asset" "$(head -n 1 <<<"$headers" | cut -d' ' -f2)" 200
expect "GET $asset, caching" "$(header cache-control <<<"$headers")" "public, max-age=31536000, immutable"
expect "GET $asset, encoding" "$(header content-encoding <<<"$headers")" br

step "theme-init.js, which isn't named after its content, is revalidated"
headers=$(get "$base/theme-init.js")
expect "GET /theme-init.js" "$(head -n 1 <<<"$headers" | cut -d' ' -f2)" 200
expect "GET /theme-init.js, caching" "$(header cache-control <<<"$headers")" "no-cache"

step "An unknown API route stays a 404 problem"
headers=$(get "$base/api/v1/nowhere")
expect "GET /api/v1/nowhere" "$(head -n 1 <<<"$headers" | cut -d' ' -f2)" 404
expect "GET /api/v1/nowhere, code" "$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["code"])' "$body")" http.not_found

step "The Host logged no error"
if docker logs "$run-host" 2>&1 | grep -E '^(fail|crit):|Cannot load library'; then
  fail "The Host logged the errors above."
fi
echo "ok: no error in the log"

step "Memory after the checks"
docker stats --no-stream --format '{{.Name}}: {{.MemUsage}}' "$run-host"

echo "The images passed the smoke test."

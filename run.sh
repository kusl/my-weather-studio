#!/usr/bin/env bash
set -Eeuo pipefail
IFS=$'\n\t'

REPOSITORY_ROOT="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")"
SOLUTION="${REPOSITORY_ROOT}/weather.slnx"
APPHOST_PROJECT="${REPOSITORY_ROOT}/src/Weather.AppHost/Weather.AppHost.csproj"
EXPORT_SCRIPT="${REPOSITORY_ROOT}/export.sh"
RUN_DIRECTORY="${REPOSITORY_ROOT}/artifacts/run"
APPHOST_LOG="${RUN_DIRECTORY}/apphost.log"

CONFIGURATION="${CONFIGURATION:-Debug}"
WEB_URL="${WEB_URL:-http://localhost:5080}"
DASHBOARD_URL="${DASHBOARD_URL:-http://localhost:15080}"
TUNNEL_METRICS_PORT="${TUNNEL_METRICS_PORT:-20241}"
STARTUP_TIMEOUT_SECONDS="${STARTUP_TIMEOUT_SECONDS:-300}"
TUNNEL_TIMEOUT_SECONDS="${TUNNEL_TIMEOUT_SECONDS:-90}"
REQUIRED_PORTS=(5080 5180 15080 19080 20080)

RUN_EXPORT=true
RUN_TESTS=true
USE_TUNNEL=true
APPHOST_PID=""

usage() {
    cat <<'USAGE'
Usage: ./run.sh [--skip-export] [--skip-tests] [--no-tunnel] [--help]

Runs export.sh, builds and tests the solution, then starts the Aspire AppHost
(API, web app and dashboard) and publishes the web app through a Cloudflare
quick tunnel (https://<random>.trycloudflare.com). Ctrl+C stops everything.

Environment overrides:
  CONFIGURATION             build configuration            (default: Debug)
  STARTUP_TIMEOUT_SECONDS   wait for the web app           (default: 300)
  TUNNEL_TIMEOUT_SECONDS    wait for the public URL        (default: 90)
  TUNNEL_METRICS_PORT       local cloudflared metrics port (default: 20241)
USAGE
}

if [[ -t 1 ]]; then
    BOLD=$'\033[1m'; BLUE=$'\033[1;34m'; GREEN=$'\033[1;32m'; YELLOW=$'\033[1;33m'; RED=$'\033[1;31m'; RESET=$'\033[0m'
else
    BOLD=""; BLUE=""; GREEN=""; YELLOW=""; RED=""; RESET=""
fi

step() { printf '\n%s==> %s%s\n' "$BLUE" "$*" "$RESET"; }
warn() { printf '%swarning:%s %s\n' "$YELLOW" "$RESET" "$*" >&2; }
die() { printf '%serror:%s %s\n' "$RED" "$RESET" "$*" >&2; exit 1; }

parse_arguments() {
    while (( $# > 0 )); do
        case "$1" in
            --skip-export) RUN_EXPORT=false ;;
            --skip-tests) RUN_TESTS=false ;;
            --no-tunnel) USE_TUNNEL=false ;;
            -h|--help) usage; exit 0 ;;
            *) usage >&2; die "Unknown option: $1" ;;
        esac
        shift
    done
}

require_command() {
    command -v "$1" >/dev/null 2>&1 || die "'$1' is required but was not found on PATH. $2"
}

check_prerequisites() {
    require_command dotnet "Install the .NET 11 SDK."
    require_command curl "Install curl."
    require_command setsid "Install util-linux."
    if [[ "$USE_TUNNEL" == true ]]; then
        require_command cloudflared "Install cloudflared or pass --no-tunnel."
        REQUIRED_PORTS+=("$TUNNEL_METRICS_PORT")
    fi
}

check_ports() {
    command -v ss >/dev/null 2>&1 || return 0
    local port busy=()
    for port in "${REQUIRED_PORTS[@]}"; do
        if [[ -n "$(ss -Hltn "sport = :${port}" 2>/dev/null)" ]]; then
            busy+=("$port")
        fi
    done
    if (( ${#busy[@]} > 0 )); then
        die "Port(s) already in use: $(printf '%s ' "${busy[@]}")- stop the other instance first."
    fi
}

run_export() {
    if [[ ! -f "$EXPORT_SCRIPT" ]]; then
        warn "export.sh not found; skipping the repository dump."
        return 0
    fi
    step "Exporting repository dump"
    bash "$EXPORT_SCRIPT"
}

build_solution() {
    step "Building (${CONFIGURATION})"
    dotnet build "$SOLUTION" --configuration "$CONFIGURATION"
}

test_solution() {
    step "Testing"
    dotnet test --solution "$SOLUTION" --configuration "$CONFIGURATION" --no-build
}

apphost_running() {
    [[ -n "$APPHOST_PID" ]] && kill -0 "$APPHOST_PID" 2>/dev/null
}

show_log_tail() {
    [[ -f "$APPHOST_LOG" ]] || return 0
    printf '\n%s--- last lines of %s ---%s\n' "$BOLD" "$APPHOST_LOG" "$RESET" >&2
    tail -n 40 "$APPHOST_LOG" >&2 || true
}

start_apphost() {
    step "Starting the Aspire AppHost"
    mkdir -p "$RUN_DIRECTORY"
    : > "$APPHOST_LOG"
    Tunnel__Enabled="$USE_TUNNEL" Tunnel__MetricsPort="$TUNNEL_METRICS_PORT" \
        setsid dotnet run --project "$APPHOST_PROJECT" --configuration "$CONFIGURATION" --no-build --launch-profile http \
        >"$APPHOST_LOG" 2>&1 </dev/null &
    APPHOST_PID=$!
}

wait_for_web() {
    step "Waiting for the web app at ${WEB_URL}"
    local deadline=$(( SECONDS + STARTUP_TIMEOUT_SECONDS ))
    until curl -fsS -o /dev/null --max-time 5 "${WEB_URL}/health" 2>/dev/null; do
        if ! apphost_running; then
            show_log_tail
            die "The AppHost exited before the web app became healthy."
        fi
        if (( SECONDS >= deadline )); then
            show_log_tail
            die "The web app did not become healthy within ${STARTUP_TIMEOUT_SECONDS}s."
        fi
        sleep 2
    done
}

read_tunnel_hostname() {
    curl -fsS --max-time 3 "http://127.0.0.1:${TUNNEL_METRICS_PORT}/quicktunnel" 2>/dev/null \
        | sed -n 's/.*"hostname"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' || true
}

wait_for_tunnel() {
    step "Waiting for the Cloudflare quick tunnel"
    local deadline=$(( SECONDS + TUNNEL_TIMEOUT_SECONDS )) hostname=""
    while [[ -z "$hostname" ]]; do
        hostname="$(read_tunnel_hostname)"
        if [[ -n "$hostname" ]]; then
            break
        fi
        if ! apphost_running; then
            show_log_tail
            die "The AppHost exited before the tunnel came up."
        fi
        if (( SECONDS >= deadline )); then
            show_log_tail
            die "cloudflared did not report a quick tunnel hostname within ${TUNNEL_TIMEOUT_SECONDS}s. Check the 'tunnel' resource logs in the Aspire dashboard."
        fi
        sleep 2
    done
    PUBLIC_URL="https://${hostname}"

    local reachable_deadline=$(( SECONDS + 60 ))
    until curl -fsS -o /dev/null --max-time 10 "${PUBLIC_URL}/health" 2>/dev/null; do
        if (( SECONDS >= reachable_deadline )); then
            warn "${PUBLIC_URL} is not answering yet; DNS for new quick tunnels can take a minute to propagate."
            return 0
        fi
        sleep 3
    done
}

dashboard_login_url() {
    grep -Eo 'https?://[^[:space:]]+/login\?t=[[:alnum:]]+' "$APPHOST_LOG" 2>/dev/null | tail -n 1 || true
}

print_summary() {
    local dashboard
    dashboard="$(dashboard_login_url)"
    printf '\n%s%s%s\n' "$GREEN" "Weather is running." "$RESET"
    if [[ "$USE_TUNNEL" == true ]]; then
        printf '  %-12s %s%s%s\n' "Public:" "$BOLD" "$PUBLIC_URL" "$RESET"
    fi
    printf '  %-12s %s\n' "Local web:" "$WEB_URL"
    printf '  %-12s %s\n' "Dashboard:" "${dashboard:-$DASHBOARD_URL}"
    printf '  %-12s %s\n' "Log:" "$APPHOST_LOG"
    printf '\nPress Ctrl+C to stop.\n'
}

stop_apphost() {
    apphost_running || return 0
    printf '\nStopping...\n' >&2
    kill -INT -- "-${APPHOST_PID}" 2>/dev/null || true
    local deadline=$(( SECONDS + 30 ))
    while apphost_running && (( SECONDS < deadline )); do
        sleep 1
    done
    if apphost_running; then
        kill -KILL -- "-${APPHOST_PID}" 2>/dev/null || true
    fi
}

main() {
    parse_arguments "$@"
    cd "$REPOSITORY_ROOT"

    check_prerequisites
    check_ports

    if [[ "$RUN_EXPORT" == true ]]; then
        run_export
    fi
    build_solution
    if [[ "$RUN_TESTS" == true ]]; then
        test_solution
    fi

    trap stop_apphost EXIT
    trap 'exit 130' INT TERM HUP

    start_apphost
    wait_for_web
    if [[ "$USE_TUNNEL" == true ]]; then
        wait_for_tunnel
    fi
    print_summary

    local status=0
    wait "$APPHOST_PID" || status=$?
    show_log_tail
    die "The AppHost stopped unexpectedly (exit code ${status})."
}

main "$@"

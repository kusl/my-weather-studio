#!/usr/bin/env bash
set -Eeuo pipefail
IFS=$'\n\t'

REPOSITORY_ROOT="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")"
SOLUTION="${REPOSITORY_ROOT}/weather.slnx"
APPHOST_PROJECT="${REPOSITORY_ROOT}/src/Weather.AppHost/Weather.AppHost.csproj"
EXPORT_SCRIPT="${REPOSITORY_ROOT}/export.sh"
RUN_DIRECTORY="${REPOSITORY_ROOT}/artifacts/run"
APPHOST_LOG="${RUN_DIRECTORY}/apphost.log"
TUNNEL_LOG="${RUN_DIRECTORY}/cloudflared.log"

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
TUNNEL_PID=""
PUBLIC_URL=""

usage() {
    cat <<'USAGE'
Usage: ./run.sh [--skip-export] [--skip-tests] [--no-tunnel] [--help]

Runs export.sh, builds and tests the solution, starts the Aspire AppHost
(API, web app and dashboard), then publishes the web app through a Cloudflare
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

is_running() {
    [[ -n "$1" ]] && kill -0 "$1" 2>/dev/null
}

show_log_tail() {
    [[ -f "$1" ]] || return 0
    printf '\n%s--- last lines of %s ---%s\n' "$BOLD" "$1" "$RESET" >&2
    tail -n 40 "$1" >&2 || true
}

start_apphost() {
    step "Starting the Aspire AppHost"
    : > "$APPHOST_LOG"
    setsid dotnet run --project "$APPHOST_PROJECT" --configuration "$CONFIGURATION" --no-build --launch-profile http \
        >"$APPHOST_LOG" 2>&1 </dev/null &
    APPHOST_PID=$!
}

wait_for_web() {
    step "Waiting for the web app at ${WEB_URL}"
    local deadline=$(( SECONDS + STARTUP_TIMEOUT_SECONDS ))
    until curl -fsS -o /dev/null --max-time 5 "${WEB_URL}/health" 2>/dev/null; do
        if ! is_running "$APPHOST_PID"; then
            show_log_tail "$APPHOST_LOG"
            die "The AppHost exited before the web app became healthy."
        fi
        if (( SECONDS >= deadline )); then
            show_log_tail "$APPHOST_LOG"
            die "The web app did not become healthy within ${STARTUP_TIMEOUT_SECONDS}s."
        fi
        sleep 2
    done
}

start_tunnel() {
    step "Starting the Cloudflare quick tunnel"
    : > "$TUNNEL_LOG"
    setsid cloudflared tunnel --no-autoupdate --metrics "127.0.0.1:${TUNNEL_METRICS_PORT}" --url "$WEB_URL" \
        >"$TUNNEL_LOG" 2>&1 </dev/null &
    TUNNEL_PID=$!
}

read_tunnel_hostname() {
    local hostname
    hostname="$(curl -fsS --max-time 3 "http://127.0.0.1:${TUNNEL_METRICS_PORT}/quicktunnel" 2>/dev/null \
        | sed -n 's/.*"hostname"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' || true)"
    if [[ -z "$hostname" ]]; then
        hostname="$(grep -Eo 'https://[[:alnum:].-]+\.trycloudflare\.com' "$TUNNEL_LOG" 2>/dev/null | head -n 1 | sed 's#^https://##' || true)"
    fi
    printf '%s' "$hostname"
}

wait_for_tunnel() {
    local deadline=$(( SECONDS + TUNNEL_TIMEOUT_SECONDS )) hostname=""
    while true; do
        hostname="$(read_tunnel_hostname)"
        if [[ -n "$hostname" ]]; then
            break
        fi
        if ! is_running "$TUNNEL_PID"; then
            show_log_tail "$TUNNEL_LOG"
            die "cloudflared exited before the quick tunnel came up."
        fi
        if (( SECONDS >= deadline )); then
            show_log_tail "$TUNNEL_LOG"
            die "cloudflared did not report a quick tunnel hostname within ${TUNNEL_TIMEOUT_SECONDS}s."
        fi
        sleep 2
    done
    PUBLIC_URL="https://${hostname}"

    local reachable_deadline=$(( SECONDS + 60 ))
    until curl -fsS -o /dev/null --max-time 10 "${PUBLIC_URL}/health" 2>/dev/null; do
        if (( SECONDS >= reachable_deadline )); then
            warn "${PUBLIC_URL} is not answering from this machine yet; new quick-tunnel hostnames can take a minute to resolve."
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
    if [[ -n "$PUBLIC_URL" ]]; then
        printf '  %-12s %s%s%s\n' "Public:" "$BOLD" "$PUBLIC_URL" "$RESET"
    fi
    printf '  %-12s %s\n' "Local web:" "$WEB_URL"
    printf '  %-12s %s\n' "Dashboard:" "${dashboard:-$DASHBOARD_URL}"
    printf '  %-12s %s\n' "Logs:" "$RUN_DIRECTORY"
    printf '\nPress Ctrl+C to stop.\n'
}

stop_group() {
    local pid="$1"
    is_running "$pid" || return 0
    kill -TERM -- "-${pid}" 2>/dev/null || true
    local deadline=$(( SECONDS + 30 ))
    while is_running "$pid" && (( SECONDS < deadline )); do
        sleep 1
    done
    if is_running "$pid"; then
        kill -KILL -- "-${pid}" 2>/dev/null || true
    fi
}

stop_all() {
    if is_running "$TUNNEL_PID" || is_running "$APPHOST_PID"; then
        printf '\nStopping...\n' >&2
    fi
    stop_group "$TUNNEL_PID"
    stop_group "$APPHOST_PID"
}

supervise() {
    local status=0
    if [[ -n "$TUNNEL_PID" ]]; then
        wait -n "$APPHOST_PID" "$TUNNEL_PID" || status=$?
    else
        wait "$APPHOST_PID" || status=$?
    fi
    if ! is_running "$APPHOST_PID"; then
        show_log_tail "$APPHOST_LOG"
        die "The AppHost stopped unexpectedly (exit code ${status})."
    fi
    show_log_tail "$TUNNEL_LOG"
    die "cloudflared stopped unexpectedly (exit code ${status})."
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

    mkdir -p "$RUN_DIRECTORY"
    trap stop_all EXIT
    trap 'exit 130' INT TERM HUP

    start_apphost
    wait_for_web
    if [[ "$USE_TUNNEL" == true ]]; then
        start_tunnel
        wait_for_tunnel
    fi
    print_summary
    supervise
}

main "$@"

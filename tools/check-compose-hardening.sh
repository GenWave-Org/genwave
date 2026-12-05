#!/usr/bin/env bash
# check-compose-hardening.sh — gh-#272 container-hardening guard (steps 1 to 3).
#
# Every service in every render this repo produces must carry:
#   * security_opt containing "no-new-privileges:true" — no setuid/file-cap escalation inside
#   * cap_drop containing ALL — every Linux capability dropped; a service that genuinely needs
#     one gets a commented `cap_add:` line in compose.yaml saying why
#
# Step 2 adds two rules about root:
#   * `api` / `piper` must depend on `api-perms` / `piper-perms` (service_completed_successfully).
#   * `api` must set `user` to a non-root uid — a missing `user` (the image default may be root)
#     or uid 0 / root fails
#   * a service that explicitly runs as uid 0 AND carries `cap_add` is only allowed if it is the
#     known one-shots `api-perms` / `piper-perms` (chown the data volumes for api / piper);
#     anything else fails
#
# Step 3: `admin_ui` runs as non-root via its image's USER, so compose leaves `user` unset; the
# guard fails if it is forced to uid 0. (That the image really sets a non-root USER is a runtime
# fact, not visible in a render.) `piper` must say `user: 10002` in compose, the uid piper-perms
# chowns to: an older USER-less image would otherwise run as capability-less root and fail to
# write its model volume.
#
# Same render matrix as tools/check-compose-socket.sh: every file set x every profile
# combination, dummy secrets, `docker compose config --format json`. Fails naming the
# service (and render) missing either property.
#
# Usage:
#   tools/check-compose-hardening.sh
#     Renders the real merged config itself (needs the docker CLI; `config` never talks to a
#     daemon). Dummy secrets are exported so it runs without a real .env.
#
#   tools/check-compose-hardening.sh --config-file <path>
#     Checks one already-rendered `docker compose ... config --format json` document instead.
#
# Exit: 0 — every service in every render is hardened.
#       1 — at least one offending service:render is named on stdout.
#       2 — usage/environment error, a failed render, or a render with zero services
#           (fail-closed: nothing checked is never a pass).

set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

CONFIG_FILE=""

while [ $# -gt 0 ]; do
  case "$1" in
    --config-file)
      [ $# -ge 2 ] || { echo "check-compose-hardening: --config-file needs a path" >&2; exit 2; }
      CONFIG_FILE="$2"
      shift 2
      ;;
    -h|--help)
      awk 'NR==1{next} /^#/{sub(/^# ?/,""); print; next} {exit}' "$0"
      exit 0
      ;;
    *)
      echo "check-compose-hardening: unknown argument: $1" >&2
      exit 2
      ;;
  esac
done

command -v jq >/dev/null 2>&1 || { echo "check-compose-hardening: jq is required" >&2; exit 2; }

# One TSV row per service: name, has no-new-privileges:true, has cap_drop ALL, the uid part of
# `user` (`unset` when absent — never empty, tab-IFS `read` would collapse it; `root` normalised to 0), has any cap_add.
# `config --format json` renders security_opt/cap_drop as arrays; compare case-insensitively on
# cap_drop (ALL/all) and tolerate the `no-new-privileges=true` spelling Docker also accepts.
HARDENING_ROWS_FILTER='
  (.services // {}) | to_entries[] |
  [ .key,
    ((.value.security_opt // []) | any(. == "no-new-privileges:true" or . == "no-new-privileges=true") | tostring),
    ((.value.cap_drop // []) | any(ascii_upcase == "ALL") | tostring),
    ((.value.user // "unset") | tostring | split(":")[0] | ascii_downcase | if . == "root" then "0" else . end),
    (((.value.cap_add // []) | length) > 0 | tostring)
  ] | @tsv
'

offenders=()
checked=0

check_render() {
  local label="$1" config_json="$2"
  local rows service no_new_privs cap_drop_all run_uid has_cap_add

  jq -e '(.services // {}) | type == "object" and length > 0' <<<"$config_json" >/dev/null 2>&1 \
    || { echo "check-compose-hardening: no services in render: $label" >&2; exit 2; }

  rows="$(jq -r "$HARDENING_ROWS_FILTER" <<<"$config_json")"

  while IFS=$'\t' read -r service no_new_privs cap_drop_all run_uid has_cap_add; do
    [ -n "$service" ] || continue
    checked=$((checked + 1))
    [ "$no_new_privs" = "true" ] || offenders+=("$label: $service lacks security_opt no-new-privileges:true")
    [ "$cap_drop_all" = "true" ] || offenders+=("$label: $service lacks cap_drop: [ALL]")
    if [ "$service" = "api" ] && { [ "$run_uid" = "unset" ] || [ "$run_uid" = "0" ]; }; then
      offenders+=("$label: api runs as root (user unset or uid 0)")
    fi
    if [ "$run_uid" = "0" ] && [ "$has_cap_add" = "true" ] && [ "$service" != "api-perms" ] && [ "$service" != "piper-perms" ]; then
      offenders+=("$label: $service runs as root with cap_add (only api-perms and piper-perms may)")
    fi
    if [ "$service" = "admin_ui" ] && [ "$run_uid" = "0" ]; then
      offenders+=("$label: $service is forced to run as root (user uid 0)")
    fi
    if [ "$service" = "piper" ] && [ "$run_uid" != "10002" ]; then
      offenders+=("$label: piper must run as uid 10002, the owner piper-perms chowns to (got $run_uid)")
    fi
  done <<<"$rows"

  # A non-root service must start after the one-shot that hands it its volumes: an overlay that
  # resets depends_on (compose.piper-only.yaml does) could otherwise drop the wait silently.
  local pair svc perms
  for pair in api:api-perms piper:piper-perms; do
    svc="${pair%%:*}"; perms="${pair#*:}"
    jq -e --arg s "$svc" --arg p "$perms" \
      '(.services[$s] == null) or (.services[$s].depends_on[$p].condition == "service_completed_successfully")' \
      <<<"$config_json" >/dev/null \
      || offenders+=("$label: $svc does not wait for $perms (depends_on condition service_completed_successfully)")
  done
}

if [ -n "$CONFIG_FILE" ]; then
  [ -f "$CONFIG_FILE" ] || { echo "check-compose-hardening: no such file: $CONFIG_FILE" >&2; exit 2; }
  config_file_json="$(cat "$CONFIG_FILE")"
  jq empty <<<"$config_file_json" >/dev/null 2>&1 || {
    echo "check-compose-hardening: malformed JSON in $CONFIG_FILE" >&2
    exit 2
  }
  check_render "config-file" "$config_file_json"
else
  command -v docker >/dev/null 2>&1 || { echo "check-compose-hardening: docker is required (or pass --config-file)" >&2; exit 2; }

  : "${POSTGRES_PASSWORD:=check-compose-hardening-dummy}"
  : "${LIBRARY_DB_PASSWORD:=check-compose-hardening-dummy}"
  : "${STATION_DB_PASSWORD:=check-compose-hardening-dummy}"
  : "${ICECAST_SOURCE_PASSWORD:=check-compose-hardening-dummy}"
  : "${ICECAST_ADMIN_PASSWORD:=check-compose-hardening-dummy}"
  : "${ADMIN_PASSWORD:=check-compose-hardening-dummy}"
  : "${MEDIA_DIR:=/tmp/check-compose-hardening-dummy}"
  export POSTGRES_PASSWORD LIBRARY_DB_PASSWORD STATION_DB_PASSWORD ICECAST_SOURCE_PASSWORD \
         ICECAST_ADMIN_PASSWORD ADMIN_PASSWORD MEDIA_DIR

  # Every file-set this repo actually deploys: the base stack, the --pinned published-image
  # pins, and the piper-only low-memory overlay on each (gh-#242 — always merged last,
  # matching launch.sh --piper-only), and the chatterbox overlay (launch.sh --chatterbox).
  # Add a new overlay here the day one ships.
  FILE_SETS=(
    "base:compose.yaml"
    "base+pinned:compose.yaml compose.pinned.yaml"
    "base+piper-only:compose.yaml compose.piper-only.yaml"
    "base+chatterbox:compose.yaml compose.chatterbox.yaml"
    "base+pinned+piper-only:compose.yaml compose.pinned.yaml compose.piper-only.yaml"
  )

  # Every profile combination that changes which services exist. "admin" gates admin_ui,
  # "fallback" gates the piper fallback voice, "logging" gates alloy,
  # "chatterbox" gates the chatterbox voice.
  # An unknown profile name is not an error to `docker compose config` (verified) — it just
  # filters out services that don't opt in, exactly like a real one.
  PROFILE_COMBOS=(
    "none:"
    "admin:admin"
    "logging:logging"
    "fallback:fallback"
    "chatterbox:chatterbox"
    "admin+logging+fallback+chatterbox:admin,logging,fallback,chatterbox"
  )

  for file_set in "${FILE_SETS[@]}"; do
    files_label="${file_set%%:*}"
    files="${file_set#*:}"
    compose_file_args=()
    for f in $files; do compose_file_args+=(-f "$f"); done

    for combo in "${PROFILE_COMBOS[@]}"; do
      combo_label="${combo%%:*}"
      profiles="${combo#*:}"
      compose_profile_args=()
      if [ -n "$profiles" ]; then
        IFS=',' read -ra profs <<<"$profiles"
        for p in "${profs[@]}"; do compose_profile_args+=(--profile "$p"); done
      fi

      render_label="$files_label (profiles: $combo_label)"
      # Fail closed with exit 2 and the render label, not docker's own exit code.
      config_json="$(cd "$REPO_ROOT" && docker compose "${compose_profile_args[@]}" "${compose_file_args[@]}" config --format json)" \
        || { echo "check-compose-hardening: render failed: $render_label" >&2; exit 2; }
      check_render "$render_label" "$config_json"
    done
  done
fi

if [ "${#offenders[@]}" -gt 0 ]; then
  echo "check-compose-hardening: FAIL — hardening violations (missing no-new-privileges/cap_drop ALL, api/admin_ui as root, piper not uid 10002, root with cap_add, or api/piper not waiting for their perms one-shot):"
  for offender in "${offenders[@]}"; do
    echo "  $offender"
  done
  exit 1
fi

echo "check-compose-hardening: OK — $checked service renders all carry no-new-privileges:true + cap_drop: [ALL], api is non-root, admin_ui is not forced to root, piper runs as 10002"
exit 0

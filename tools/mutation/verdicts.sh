#!/usr/bin/env bash
# verdicts.sh [--markdown] [--changed-only <list>] <report.json>... — SPEC F223.7–.9, F223.12 /
# STORY-589, STORY-591 / PLAN T844, T845.
#
# Joins Stryker JSON reports into one verdict per test:
#   {"caught": [...], "nothing": [...], "notChecked": [...], "survivors": [{file, line, ...}]}
# --markdown prints the same result as a GitHub job summary. The rules live in verdicts.jq.
# --changed-only keeps the survivors in the files <list> names: NUL separated, from the repository root.
# A missing or broken report is named on stderr and nothing is printed. Needs only `jq`.

set -euo pipefail

prog="${0##*/}"
lib="${0%/*}"
[[ $lib != "$0" ]] || lib="."

usage_error() {
  echo "$prog: $1" >&2
  echo "usage: $prog [--markdown] [--changed-only <list>] <report.json>..." >&2
  exit 2
}

markdown="" changed_list=""
while (( $# > 0 )); do
  case "$1" in
    --markdown) markdown=1; shift ;;
    --changed-only)
      [[ -r ${2-} ]] || usage_error "no list of changed files: ${2-}"
      changed_list="$2"
      shift 2 ;;
    *) break ;;
  esac
done

(( $# > 0 )) || usage_error "no report given"
for arg in "$@"; do
  [[ $arg != -* ]] || usage_error "unknown flag: $arg"
done

# One jq run per report, so a failure can name its file.
digests=()
for report in "$@"; do
  if ! digest="$(jq -c -L "$lib" 'include "verdicts"; digest' "$report")" || [[ -z $digest ]]; then
    echo "$prog: cannot read report: $report" >&2
    exit 1
  fi
  digests+=("$digest")
done

result="$(printf '%s\n' "${digests[@]}" | jq -s -L "$lib" 'include "verdicts"; verdicts')"

scope=""
if [[ -n $changed_list ]]; then
  result="$(jq -L "$lib" --rawfile changed "$changed_list" 'include "verdicts"; survivors_in($changed | split("\u0000"))' <<< "$result")"
  scope=" in changed files"
fi

if [[ -n $markdown ]]; then
  jq -r -L "$lib" --arg scope "$scope" 'include "verdicts"; markdown($scope)' <<< "$result"
else
  printf '%s\n' "$result"
fi

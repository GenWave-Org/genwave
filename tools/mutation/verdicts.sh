#!/usr/bin/env bash
# verdicts.sh [--markdown] <report.json>... — SPEC F223.7–.9, F223.12 / STORY-589 / PLAN T844.
#
# Joins Stryker JSON reports into one verdict per test:
#   {"caught": [...], "nothing": [...], "notChecked": [...], "survivors": [{file, line, ...}]}
# --markdown prints the same result as a GitHub job summary. The rules live in verdicts.jq.
# A missing or broken report is named on stderr and nothing is printed. Needs only `jq`.

set -euo pipefail

prog="${0##*/}"
lib="${0%/*}"
[[ $lib != "$0" ]] || lib="."

usage_error() {
  echo "$prog: $1" >&2
  echo "usage: $prog [--markdown] <report.json>..." >&2
  exit 2
}

markdown=""
if [[ ${1-} == "--markdown" ]]; then
  markdown=1
  shift
fi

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

if [[ -n $markdown ]]; then
  jq -r -L "$lib" 'include "verdicts"; markdown' <<< "$result"
else
  printf '%s\n' "$result"
fi

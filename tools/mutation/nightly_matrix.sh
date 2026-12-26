#!/usr/bin/env bash
# nightly_matrix.sh <yyyy-mm-dd> — SPEC F223.15, F223.16 / STORY-592 / PLAN T850.
#
# Prints, on one line of JSON, the runs of that night: an array of {suite, source, slice, slices}.
# A pair of suites.json with one slice runs every night. A split pair runs "perNight" of its slices,
# taken in turn and picked from the date alone, so nothing is stored.
# Exit 2: a missing, extra or bad date. Needs `jq`.

set -euo pipefail

map="$(dirname -- "$0")/suites.json"

usage_error() {
  echo "usage: ${0##*/} <yyyy-mm-dd>, a date from 1970 on" >&2
  exit 2
}

[[ $# == 1 && $1 =~ ^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])$ ]] || usage_error

# Whole days since 1970-01-01. mktime turns 02-30 into a day of March, so such a date doesn't come
# back as it was given and prints nothing.
day="$(jq -nr --arg date "$1" '$date | strptime("%Y-%m-%d") | mktime
  | select(. >= 0 and strftime("%Y-%m-%d") == $date) | . / 86400')"
[[ -n $day ]] || usage_error

jq -c --argjson day "$day" '[
  .suites[] | .tests as $suite | .sources[] | . as $pair
  | (if .slices == 1 then 1 else (range(.perNight) + $day * .perNight) % .slices + 1 end)
  | {suite: $suite, source: $pair.project, slice: ., slices: $pair.slices}
]' "$map"

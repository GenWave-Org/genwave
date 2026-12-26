#!/usr/bin/env bash
# mutation_issue.sh <results dir> — SPEC F223.17, F223.18 / STORY-593 / PLAN T851.
#
# Joins every result.json below the folder, old and new, and writes the one open issue labelled
# mutation-report: creates it, or replaces its text. It never comments, and a low score is not a
# failure. The text is built in mutation_issue.jq.
# Two results of one run on one date: a finished one wins, then the last by path.
# Exit 2: bad arguments. Exit 1: no readable result, and the issue is left alone. A failing gh or jq
# stops the script with its own exit code.
# Needs `gh` (authenticated through GH_TOKEN) and `jq`.

set -euo pipefail
shopt -s inherit_errexit

prog="${0##*/}"
tools="${0%/*}"
[[ $tools != "$0" ]] || tools="."
label="mutation-report"
title="Mutation testing report"

if (( $# != 1 )) || [[ ! -d $1 ]]; then
  echo "usage: $prog <results dir>" >&2
  exit 2
fi
results="$1"
# find would read a folder such as "-old" as one of its options.
[[ $results == /* ]] || results="./$results"

work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT

# Listed first: a find that fails must stop the script, not shorten the list.
find "$results" -type f -name result.json -print0 > "$work/found"
LC_ALL=C sort -z "$work/found" > "$work/sorted"

: > "$work/results.jsonl"
readable=0 unreadable=0
while IFS= read -r -d '' file; do
  # One jq per file, so a broken one can be named. An empty file gives no output and no error from
  # jq alone, so the file is taken whole and must hold one value.
  if jq -c -s -L "$tools" 'include "mutation_issue"; one_result' "$file" >> "$work/results.jsonl" 2> /dev/null; then
    readable=$(( readable + 1 ))
  else
    echo "$prog: cannot read result: $file" >&2
    unreadable=$(( unreadable + 1 ))
  fi
done < "$work/sorted"

if (( readable == 0 )); then
  echo "$prog: no readable result.json below $1, so the issue is left alone" >&2
  exit 1
fi

jq -r -s -L "$tools" --slurpfile map "$tools/suites.json" --argjson unreadable "$unreadable" \
  'include "mutation_issue"; issue_body($map[0]; $unreadable)' "$work/results.jsonl" > "$work/body.md"

listed="$(gh issue list --label "$label" --state open --limit 1000 --json number)"
# Anything but a list of issue numbers stops here: read as "none open", it would make a second issue,
# and anything else would reach gh as an argument.
oldest="$(jq -r -s -L "$tools" 'include "mutation_issue";
  if length == 1 and (.[0] | type == "array" and all(.[]; type == "object" and (.number | is_count)))
  then .[0] | map(.number) | min // ""
  else error("gh issue list did not answer with a list of issues") end' <<< "$listed")"

if [[ -n $oldest ]]; then
  gh issue edit "$oldest" --body-file "$work/body.md"
else
  # Made on demand, so a fork or a fresh repository needs no setup.
  gh label create "$label" --description "What the mutation tests found" --color 5319E7 --force
  gh issue create --title "$title" --label "$label" --body-file "$work/body.md"
fi

#!/usr/bin/env bash
# fetch_results.sh <dir> — SPEC F223.17 / STORY-593 / PLAN T852.
#
# Downloads the results of mutation.yml's runs on this branch into <dir>, one folder per run, named
# after the run's id so that a later run sorts last (mutation_issue.sh takes the last by path).
# Read: the runs of the last 30 days that the schedule or a person started, and this run. A pull
# request's results have the same shape but few tests, so they are never read.
#
# A nightly run attaches one artifact per job, mutation-result-*. Its issue job then attaches them all
# again as one, mutation-joined, and later runs download that one. GitHub allows a repository's token
# 1,000 requests an hour; a run costs 3 this way and 31 without the joined artifact.
#
# Needs GITHUB_REPOSITORY, GITHUB_REF_NAME, GITHUB_RUN_ID, `gh` (GH_TOKEN) and `jq`.
# Exit 2: bad arguments. A failing gh or jq stops the script with its own exit code, so that an
# incomplete picture never reaches the issue.

set -euo pipefail
shopt -s inherit_errexit

prog="${0##*/}"

if (( $# != 1 )) || [[ -z $1 || -z ${GITHUB_REPOSITORY:-} || -z ${GITHUB_REF_NAME:-} || ! ${GITHUB_RUN_ID:-} =~ ^[1-9][0-9]*$ ]]; then
  echo "usage: $prog <dir>, with GITHUB_REPOSITORY, GITHUB_REF_NAME and GITHUB_RUN_ID set" >&2
  exit 2
fi
# gh would read a folder such as "-old" as one of its options.
dir="$1"
[[ $dir == /* ]] || dir="./$dir"
mkdir -p "$dir"

# fetch_run <run id> <true if it is this run>
fetch_run() {
  local id="$1" current="$2" pattern folder
  # The joined artifact is read only if it is newer than every result: a job run again adds a result
  # that an older joined one doesn't hold. This run has not finished, so its joined one never counts.
  pattern="$(gh api --paginate "repos/$GITHUB_REPOSITORY/actions/runs/$id/artifacts?per_page=100" |
    jq -r -s --argjson current "$current" '
      if length == 0 or any(.[]; (.artifacts | type) != "array")
      then error("gh did not answer with a list of artifacts") else . end
      | [.[].artifacts[] | select(.expired | not)]
      | map(select(.name | startswith("mutation-result-"))) as $results
      | (map(select(.name == "mutation-joined")) | max_by(.created_at)) as $joined
      | if ($current | not) and $joined != null and all($results[]; .created_at < $joined.created_at)
        then "mutation-joined"
        elif $results != [] then "mutation-result-*"
        else empty end')"
  # gh run download fails when nothing matches, so a run with nothing to read is not asked.
  [[ -n $pattern ]] || return 0
  printf -v folder '%020d' "$id"
  gh run download "$id" --repo "$GITHUB_REPOSITORY" --pattern "$pattern" --dir "$dir/$folder"
}

since="$(date -u -d '30 days ago' +%F)"
# Assigned first: in the loop's list a failing gh would not stop the script.
ids="$(gh api -X GET "repos/$GITHUB_REPOSITORY/actions/workflows/mutation.yml/runs" --paginate \
    -f "branch=$GITHUB_REF_NAME" -f "created=>=$since" -f per_page=100 |
  jq -r -s 'if length == 0 or any(.[]; (.workflow_runs | type) != "array")
    or any(.[].workflow_runs[]; (.id | type) != "number")
    then error("gh did not answer with a list of runs") else . end
    | .[].workflow_runs[] | select(.event == "schedule" or .event == "workflow_dispatch") | .id')"

for id in $ids; do
  [[ $id == "$GITHUB_RUN_ID" ]] || fetch_run "$id" false
done
fetch_run "$GITHUB_RUN_ID" true

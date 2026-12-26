#!/usr/bin/env bash
# run.sh (--all | --suite <name> [--source <path>] [--slice <n>] | --changed [--base <commit>]) [--minutes <n>] [--out <dir>]
# — SPEC F223.3–.5, F223.11–.13, F223.16, F223.16a, F223.19
# / STORY-588, STORY-591 / PLAN T843, T843c, T845, T847a, T848.
#
# The only way CI or a person starts Stryker. Runs the (test project, source) pairs of
# suites.json one after another, at low priority, each under its time limit. Writes
# <out>/<suite>/<source>[-<slice>]/result.json beside Stryker's reports, and <out>/summary.md.
# A slice runs only the test classes of its share of the test files, against the whole source project.
# --minutes limits the Stryker runs and listings of the whole call, counted from its start, not the tool
# restore, clean-up or verdicts. Each run gets the smaller of its pair's limit and what is left; a pair
# with nothing left isn't started and did not finish.
# A pair's "ignore" list names kinds of change Stryker leaves out; --changed leaves out none.
# A pair's "extraSeconds" is added to Stryker's time limit for each mutant, in place of its own 10. A run
# that hits the limit credits only the tests that had failed by then, so a suite whose tests wait
# before they fail needs more. It slows the run a lot: measure before adding it to a pair.
# Every Stryker run gets an empty home folder: mutated code can send a test to a real path.
# --changed runs only the test classes changed since the common commit of <base> (origin/main) and
# HEAD, unsliced, and only against code changed since then or reached by those tests. Unchanged code
# that runs once at start-up, such as a static list, is skipped even when those tests reach it.
# It needs the full history back to <base>, and the main checkout or a clone: not a linked git worktree.
# Exit 2: bad arguments. Exit 1: Stryker or verdicts.sh failed. Running out of time exits 0.
# Another tool that fails, such as jq, stops the script with its own exit code.
# Needs `jq`, `dotnet` and the tool pinned in .config/dotnet-tools.json; --changed needs `git`.

set -euo pipefail
# Without this a jq that fails inside $(...) is carried on from, and reads as a bad argument.
shopt -s inherit_errexit
started_at="$(date +%s)"

prog="${0##*/}"
tools="$(cd -- "$(dirname -- "$0")" && pwd -P)"
root="$(cd -- "$tools/../.." && pwd -P)"
map="$tools/suites.json"
# Integration tests need Docker, and script tests don't run the mutated code.
category_filter='Category!=Integration&Category!=Script'

# shellcheck source-path=SCRIPTDIR source=testclasses.sh
source "$tools/testclasses.sh"
# shellcheck source-path=SCRIPTDIR source=changed.sh
source "$tools/changed.sh"

# Builds must be children of this run: a shared build server keeps its own priority and outlives it.
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=false UseSharedCompilation=false

# ---- Arguments ----

usage_error() {
  echo "$prog: $1" >&2
  echo "usage: $prog (--all | --suite <name> [--source <path>] [--slice <n>] | --changed [--base <commit>]) [--minutes <n>] [--out <dir>]" >&2
  exit 2
}

parse_args() {
  all="" changed="" base="" suite="" source="" slice="" minutes="" out=""
  while (( $# > 0 )); do
    case "$1" in
      --all) all=1; shift; continue ;;
      --changed) changed=1; shift; continue ;;
      --base | --suite | --source | --slice | --minutes | --out) ;;
      *) usage_error "Unknown flag: $1" ;;
    esac
    [[ -n ${2-} && ${2-} != -* ]] || usage_error "Missing value for $1"
    case "$1" in
      --base) base="$2" ;;
      --suite) suite="$2" ;;
      --source) source="$2" ;;
      --slice) slice="$2" ;;
      --minutes) minutes="$2" ;;
      --out) out="$2" ;;
    esac
    shift 2
  done

  [[ -n $all$suite$changed ]] || usage_error "Give --all, --suite or --changed"
  [[ -z $changed || -z $all$suite$source$slice ]] || usage_error "--changed takes no --all, --suite, --source or --slice"
  [[ -z $base || -n $changed ]] || usage_error "--base needs --changed"
  [[ -z $all || -z $suite$source$slice ]] || usage_error "--all takes no --suite, --source or --slice"
  [[ -n $suite || -z $source$slice ]] || usage_error "--source and --slice need --suite"
  [[ -z $slice || $slice =~ ^[1-9][0-9]{0,3}$ ]] || usage_error "Not a slice number: $slice"
  [[ -z $minutes || $minutes =~ ^[1-9][0-9]{0,3}$ ]] || usage_error "Not a number of minutes: $minutes"
}

# One line per run: suite, source, slice, slices, minutes, the kinds to ignore (none for --changed) and
# the extra seconds, 0 for Stryker's own.
select_runs() {
  if [[ -n $changed ]]; then
    changed_runs
    return
  fi
  if [[ -n $suite ]] && ! jq -e --arg suite "$suite" 'any(.suites[]; .tests == $suite)' "$map" > /dev/null; then
    usage_error "Unknown suite: $suite. Known suites: $(jq -r '[.suites[].tests] | join(", ")' "$map")"
  fi

  local runs
  runs="$(jq -r --arg suite "$suite" --arg source "$source" --arg slice "$slice" '
    .suites[] | .tests as $tests | select($suite == "" or $tests == $suite)
    | .sources[] | select($source == "" or .project == $source)
    | . as $pair
    | (if $slice == "" then range(1; .slices + 1) else ($slice | tonumber) | select(. <= $pair.slices) end)
    | [$tests, $pair.project, ., $pair.slices, $pair.minutes, ($pair.ignore // [] | tojson),
        $pair.extraSeconds // 0] | @tsv
  ' "$map")"

  if [[ -z $runs ]]; then
    [[ -z $slice ]] || usage_error "No slice $slice for ${source:-$suite}"
    usage_error "Unknown source for $suite: $source"
  fi
  printf '%s\n' "$runs"
}

# Stryker treats an uncommitted file in a test project as a reason to test everything.
resolve_out() {
  [[ -n $out ]] || { out="$(mktemp -d)"; echo "Writing to $out"; }
  out="$(realpath -m -- "$out")"
  [[ $out != "$root" && $out != "$root"/* ]] || usage_error "--out must be outside the checkout: $out"
}

# ---- One Stryker run ----

worker_cap() {
  local workers=$(( $(nproc) / 2 ))
  (( workers <= 8 )) || workers=8
  (( workers >= 1 )) || workers=1
  echo "$workers"
}

# Mixing mutants in one test session makes the killedBy lists differ between identical runs.
# The class terms arrive in a file: a large change wouldn't fit in one argument.
write_config() { # source classes-file  (uses the current run's suite, kinds to ignore and extra seconds)
  local classes="$2"
  [[ -f $classes ]] || classes=/dev/null
  jq -n --arg project "${1##*/}.csproj" --argjson workers "$(worker_cap)" \
    --rawfile classes "$classes" --arg target "$target" --arg filter "$category_filter" \
    --argjson ignore "$run_ignore" --argjson extra "$run_extra" '
    ($classes | split("\n") | map(select(. != "")) | unique | join("|")) as $terms
    | {"stryker-config": ({
      project: $project,
      "test-case-filter": ($filter + if $terms == "" then "" else "&(\($terms))" end),
      concurrency: $workers,
      "disable-bail": true,
      "disable-mix-mutants": true,
      reporters: ["json", "html"]
    } + (if $ignore == [] then {} else {"ignore-mutations": $ignore} end)
      + (if $extra == 0 then {} else {"additional-timeout": ($extra * 1000)} end)
      + (if $target == "" then {} else {since: {enabled: true, target: $target}} end))}' > "$work/config.json"
}

# The smaller of <seconds> and what is left of --minutes. 0 means nothing is left: never give it to
# timeout, where it means no limit.
capped_seconds() { # seconds
  local left="$1"
  if [[ -n $minutes ]]; then
    left=$(( minutes * 60 - ($(date +%s) - started_at) ))
    (( left <= $1 )) || left="$1"
    (( left >= 0 )) || left=0
  fi
  echo "$left"
}

# 124 is the time limit; 137 is too when the command had to be killed, but not before it.
timed_out() { # status started seconds
  (( $1 == 124 || ($1 == 137 && SECONDS - $2 >= $3) ))
}

# A mutant may leave read-only files and closed folders behind, or a link in place of the folder.
# rm follows no link, and neither does chmod -R below $1; it would follow $1 itself.
remove_folder() { # folder
  [[ -L $1 ]] || chmod -R u+rwX -- "$1" 2> /dev/null || true
  rm -rf -- "$1" || echo "$prog: Could not remove $1" >&2
}

# In the background, so a signal to this script can stop it at once.
# The XDG folders are unset so that they, too, fall inside the new home.
run_stryker() { # test-folder out-folder seconds
  local status=0 home
  # The caller's || turns set -e off in here. Without HOME, .NET uses the real home folder.
  home="$(mktemp -d "$work/home.XXXXXX")" || {
    echo "$prog: Could not make a home folder for Stryker, so it was not started." > "$2/stryker.log"
    return 1
  }
  (cd -- "$1" && exec env -u XDG_CONFIG_HOME -u XDG_DATA_HOME -u XDG_CACHE_HOME -u XDG_STATE_HOME \
    -u XDG_RUNTIME_DIR HOME="$home" nice timeout -k 30 "$3" dotnet stryker -f "$work/config.json" -O "$2") \
    > "$2/stryker.log" 2>&1 &
  child=$!
  wait "$child" || status=$?
  child=""
  remove_folder "$home"
  return "$status"
}

# Stryker makes no backup while one exists, so restoring an old one would undo a newer build.
discard_old_backups() { # test-folder
  [[ ! -d $1/bin ]] || find "$1/bin" -name '*.stryker-unchanged' -delete
}

# After a full run Stryker copies the original back and leaves the backup. Its mutated copy stays in
# the test project's bin/ only when it had no mutants to run or was stopped.
restore_originals() { # test-folder
  [[ -d $1/bin ]] || return 0
  local backup
  while IFS= read -r -d '' backup; do
    mv -f -- "$backup" "${backup%.stryker-unchanged}"
  done < <(find "$1/bin" -name '*.stryker-unchanged' -print0)
}

# Percent of the mutants that were tested or never reached; null when there were none.
score_of() { # report
  jq '[.files[].mutants[].status] as $all
    | ($all | map(select(. == "Killed" or . == "Timeout")) | length) as $detected
    | ($all | map(select(. == "Killed" or . == "Timeout" or . == "Survived" or . == "NoCoverage")) | length) as $tested
    | if $tested == 0 then null else ($detected * 1000 / $tested | round) / 10 end' "$1"
}

# The verdicts come on stdin: thousands of test names don't fit in one argument.
write_result() { # folder finished score  (uses the current run's suite, source, slice, slices)
  jq --arg suite "$run_suite" --arg source "$run_source" --argjson slice "$run_slice" \
    --argjson slices "$run_slices" --arg date "$today" --argjson finished "$2" --argjson score "$3" '
    {suite: $suite, source: $source, slice: $slice, slices: $slices, date: $date,
     finished: $finished, score: $score, caught, nothing, notChecked}' > "$1/result.json"
}

no_verdicts='{"caught": [], "nothing": [], "notChecked": []}'

report_failure() { # label log
  echo "$prog: Stryker failed: $1" >&2
  [[ ! -f $2 ]] || tail -n 30 -- "$2" >&2
}

run_one() { # suite source slice slices minutes ignore extra-seconds
  run_suite="$1" run_source="$2" run_slice="$3" run_slices="$4" run_ignore="$6" run_extra="$7"
  local limit=$(( $5 * 60 )) seconds name="${2##*/}" label="$1 / $2" filtered=""
  [[ -z $changed ]] || filtered=1
  if (( run_slices > 1 )); then
    filtered=1
    name+="-$run_slice"
    label+=" (slice $run_slice of $run_slices)"
  fi
  local folder="$out/$run_suite/$name"
  local report="$folder/reports/mutation-report.json" log="$folder/stryker.log"
  mkdir -p -- "$folder"
  rm -f -- "$folder/result.json" "$report" "$log"

  if (( run_slices > 1 )); then
    collect_slice "$run_suite" "$run_slice" "$run_slices"
    if [[ ! -f $work/classes/$run_suite ]]; then
      write_result "$folder" true null <<< "$no_verdicts"
      notes+=("$label: nothing to check")
      return
    fi
  fi
  # An unfiltered run must not pick up the classes an earlier slice of this suite left.
  write_config "$run_source" "${filtered:+$work/classes/$run_suite}"

  local status=0 started=$SECONDS listed="" verdicts score
  test_folder="$root/tests/$run_suite"
  seconds="$(capped_seconds "$limit")"
  # A pair with nothing left of --minutes ends as one that ran out of time.
  if (( seconds == 0 )); then
    status=124
  else
    echo "Running $label"
    discard_old_backups "$test_folder"
    run_stryker "$test_folder" "$folder" "$seconds" || status=$?
    restore_originals "$test_folder"
    ! timed_out "$status" "$started" "$seconds" || status=124
  fi

  # Stryker 5.2.0 fails when it finds no test: the filter matches none, as for a file of
  # Integration tests, or the test setup is broken. Only the suite's own list tells them apart.
  if [[ -n $filtered ]] && (( status != 0 && status != 124 )) && grep -q 'No test cases matched .test-case-filter.' "$log"; then
    listed=0
    suite_lists_tests "$limit" "$log" || listed=$?
    (( listed != 124 )) || status=124
  fi

  if (( status == 124 )); then
    write_result "$folder" false null <<< "$no_verdicts"
    notes+=("$label: did not finish")
    unfinished=1
  elif [[ $listed == 0 ]]; then
    write_result "$folder" true null <<< "$no_verdicts"
    notes+=("$label: nothing to check (no test to run)")
  elif (( status == 0 )) && [[ -f $report ]] && verdicts="$("$tools/verdicts.sh" "$report" 2>> "$log")" &&
    score="$(score_of "$report" 2>> "$log")"; then
    local outcome="score ${score/null/none}"
    # Only some tests ran, so a score would mean nothing.
    [[ -z $filtered ]] || score=null outcome="finished"
    write_result "$folder" true "$score" <<< "$verdicts"
    reports+=("$report")
    notes+=("$label: $outcome")
  else
    report_failure "$label" "$log"
    notes+=("$label: Stryker failed")
    unfinished=1
    failed=1
  fi
}

# ---- Summary ----

# One joined call, so a test that caught something against any source counts as having caught something.
write_summary() {
  local limit=()
  [[ -z $changed ]] || limit=(--changed-only "$work/changed")
  {
    if (( ${#reports[@]} > 0 )); then
      "$tools/verdicts.sh" --markdown "${limit[@]}" "${reports[@]}"
    elif [[ -n $changed && -z $unfinished ]]; then
      printf '# Mutation testing\n\nThere was nothing to check.\n\n'
    else
      printf '# Mutation testing\n\nNo run gave a report.\n\n'
    fi
    if (( ${#notes[@]} > 0 )); then
      printf '## Runs\n\n'
      printf -- '- %s\n' "${notes[@]}"
    fi
    [[ -z $changed ]] || changed_notes
    if (( unread > 0 )); then
      local kind="Test"
      [[ -z $changed ]] || kind="Changed test"
      printf '\n%s files with no readable namespace and class, and so left out: %s.\n' "$kind" "$unread"
    fi
    if [[ -n $source ]]; then
      printf '\nThis run was limited by --source. Other sources, if any, were not run, so a test listed as catching nothing may still catch something there.\n'
    fi
    if [[ -n $slice ]]; then
      printf '\nThis run was limited by --slice. The tests of other slices were not run.\n'
    fi
    if [[ -n $unfinished ]]; then
      printf '\nSome runs gave no report, so a test listed as catching nothing may have caught something in them.\n'
    fi
  } > "$out/summary.md"
}

# ---- Main ----

# Once clean-up has begun, a second signal must not cut it short.
clean_up() {
  trap '' INT TERM
  [[ -z $test_folder ]] || restore_originals "$test_folder"
  [[ -z $work ]] || remove_folder "$work"
}

stop() {
  trap '' INT TERM
  if [[ -n $child ]]; then
    kill -TERM "$child" 2> /dev/null || true
    wait "$child" || true
  fi
  exit 130
}

# The NuGet packages, and an SDK installed in the home folder (found through PATH), are still read from
# the real one. The dotnet settings folder is always new: a caller's may be its home, and a test could
# delete there.
keep_dotnet_working() {
  export NUGET_PACKAGES="${NUGET_PACKAGES:-${HOME-}/.nuget/packages}"
  export DOTNET_CLI_HOME="$work/dotnet-home"
}

restore_tools() {
  (cd -- "$root" && dotnet tool restore > "$work/restore.log" 2>&1) || {
    echo "$prog: Could not restore the dotnet tools:" >&2
    tail -n 30 -- "$work/restore.log" >&2
    exit 1
  }
}

parse_args "$@"
target=""
if [[ -n $changed ]]; then
  require_main_checkout
  target="$(target_commit)"
fi

child="" test_folder="" work="" failed="" unfinished=""
reports=() notes=() suites=() untracked=0 unread=0
trap clean_up EXIT
trap stop INT TERM
work="$(mktemp -d)"
mkdir -- "$work/classes"
keep_dotnet_working
today="$(date -u +%F)"

[[ -z $changed ]] || collect_changed
selected="$(select_runs)"
runs=()
[[ -z $selected ]] || mapfile -t runs <<< "$selected"
resolve_out
mkdir -p -- "$out"

# With nothing to run, no tool is needed.
(( ${#runs[@]} == 0 )) || restore_tools
for run in "${runs[@]}"; do
  IFS=$'\t' read -r -a fields <<< "$run"
  run_one "${fields[@]}"
done

write_summary
echo "Summary: $out/summary.md"
[[ -z $failed ]] || exit 1

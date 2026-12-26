# shellcheck shell=bash
# The --changed part of run.sh, which sources this file and testclasses.sh (SPEC F223.11). Functions
# only. They use run.sh's globals: prog, root, map, work, base, category_filter, target, run_suite,
# child, reports, suites, untracked; and its functions capped_seconds and timed_out.
# shellcheck disable=SC2154 # Those globals are assigned in run.sh.

# File names and contents here come from the pull request: quoted, NUL separated, never evaluated.

# In a linked worktree Stryker 5.2.0 looks for the changed files under .git/worktrees/<name>, so it
# matches none and ignores every mutant.
require_main_checkout() {
  [[ "$(git -C "$root" rev-parse --absolute-git-dir 2> /dev/null)" == \
     "$(git -C "$root" rev-parse --path-format=absolute --git-common-dir 2> /dev/null)" ]] || {
    echo "$prog: --changed doesn't work in a linked git worktree. Run it in the main checkout or in a clone." >&2
    exit 2
  }
}

target_commit() {
  git -C "$root" merge-base "${base:-origin/main}" HEAD 2> /dev/null || {
    echo "$prog: Cannot find the common commit of '${base:-origin/main}' and HEAD. Give --base a commit that exists, with the full history (a shallow clone is not enough)." >&2
    exit 2
  }
}

# The suite of the map a test file belongs to; fails for any other path.
suite_of() { # path
  local known
  for known in "${suites[@]}"; do
    [[ $1 == "tests/$known/"*.cs ]] || continue
    echo "$known"
    return 0
  done
  return 1
}

collect_changed() {
  git -C "$root" diff --name-only -z --diff-filter=d "$target" -- src tools tests > "$work/changed"
  git -C "$root" ls-files -z --others --exclude-standard -- tests > "$work/untracked"

  local listed path name
  listed="$(jq -r '.suites[].tests' "$map")"
  mapfile -t suites <<< "$listed"
  while IFS= read -r -d '' path; do
    name="$(suite_of "$path")" || continue
    add_test_file "$name" "$root/$path"
  done < "$work/changed"
  # git diff doesn't show them.
  while IFS= read -r -d '' path; do
    ! suite_of "$path" > /dev/null || untracked=$(( untracked + 1 ))
  done < "$work/untracked"
}

# Every pair of a suite with a changed class, as one run over the whole source project.
changed_runs() {
  local found=("$work"/classes/*)
  [[ -e ${found[0]} ]] || return 0
  jq -r '.suites[] | .tests as $tests | select($ARGS.positional | index($tests))
    | .sources[] | [$tests, .project, 1, 1, .minutes, "[]", .extraSeconds // 0] | @tsv' "$map" --args "${found[@]##*/}"
}

# Whether the run's suite, without the class terms, has any test to list. Returns 124 when --minutes
# left too little time to find out.
# In the background, as run_stryker: a signal to this script stops the listing at once.
suite_lists_tests() { # seconds log
  local listed="$work/listed" status=0 started=$SECONDS seconds
  seconds="$(capped_seconds "$1")"
  (( seconds > 0 )) || return 124
  (cd -- "$root" && DOTNET_CLI_UI_LANGUAGE=en exec nice timeout -k 30 "$seconds" dotnet test "tests/$run_suite" \
    --no-build --list-tests --filter "$category_filter") > "$listed" 2>&1 &
  child=$!
  wait "$child" || status=$?
  child=""
  cat -- "$listed" >> "$2"
  # Cut short by --minutes is not a broken suite.
  ! { (( seconds < $1 )) && timed_out "$status" "$started" "$seconds"; } || return 124
  # Each test is listed, indented, below this heading.
  if (( status != 0 )) || ! sed -n '/^The following Tests are available:/,$p' "$listed" | grep '^    ' > /dev/null; then
    echo "$prog: The suite lists no test, or listing them failed: its test setup is broken." >> "$2"
    return 1
  fi
}

changed_notes() {
  (( ${#reports[@]} == 0 )) || printf '\nOnly the changed test classes ran.\n'
  (( untracked == 0 )) || printf '\nNew test files not yet added to git, and so left out: %s.\n' "$untracked"
}

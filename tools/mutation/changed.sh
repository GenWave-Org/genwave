# shellcheck shell=bash
# The --changed part of run.sh, which sources this file (SPEC F223.11). Functions only.
# They use run.sh's globals: prog, root, map, work, base, category_filter, target, run_suite,
# child, reports, suites, untracked, unread.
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

# The test classes of one file, as namespace.class lines. Nothing for a file without them.
classes_of() { # text
  local namespace
  namespace="$(sed -n -E 's/^namespace[[:space:]]+([[:alnum:]_.]+)[[:space:]]*;.*/\1/p' <<< "$1" | head -n 1)"
  [[ -n $namespace ]] || return 0
  sed -n -E 's/^(\[[^]]*\][[:space:]]*)*((public|internal|static|sealed|abstract|partial)[[:space:]]+)*class[[:space:]]+([[:alnum:]_]+).*/\4/p' <<< "$1" |
    sed "s/^/$namespace./"
}

# Adds the filter terms of one changed test file to its suite's list. A term ends in "+" (nested
# class) or "." (method), so FeatureFoo doesn't match FeatureFooBar.
add_test_file() { # suite file
  [[ -f $2 && ! -L $2 ]] || return 0
  local text classes class
  text="$(LC_ALL=C sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' -- "$2")"
  grep -qE '^[[:space:]]*\[([^]]*,[[:space:]]*)?(Fact|Theory)\b' <<< "$text" || return 0
  # The filter leaves script tests out, so a file of them has nothing to check.
  ! grep -qE '^[[:space:]]*\[Trait\("Category",[[:space:]]*"Script"\)\]' <<< "$text" || return 0

  classes="$(classes_of "$text")"
  if [[ -z $classes ]]; then
    unread=$(( unread + 1 ))
    return 0
  fi
  while IFS= read -r class; do
    printf 'FullyQualifiedName~%s+\nFullyQualifiedName~%s.\n' "$class" "$class" >> "$work/classes/$1"
  done <<< "$classes"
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
  mkdir -- "$work/classes"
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
    | .sources[] | [$tests, .project, 1, 1, .minutes] | @tsv' "$map" --args "${found[@]##*/}"
}

# Whether the run's suite, without the class terms, has any test to list.
# In the background, as run_stryker: a signal to this script stops the listing at once.
suite_lists_tests() { # seconds log
  local listed="$work/listed" status=0
  (cd -- "$root" && DOTNET_CLI_UI_LANGUAGE=en exec nice timeout -k 30 "$1" dotnet test "tests/$run_suite" \
    --no-build --list-tests --filter "$category_filter") > "$listed" 2>&1 &
  child=$!
  wait "$child" || status=$?
  child=""
  cat -- "$listed" >> "$2"
  # Each test is listed, indented, below this heading.
  if (( status != 0 )) || ! sed -n '/^The following Tests are available:/,$p' "$listed" | grep '^    ' > /dev/null; then
    echo "$prog: The suite lists no test, or listing them failed: its test setup is broken." >> "$2"
    return 1
  fi
}

changed_notes() {
  (( ${#reports[@]} == 0 )) || printf '\nOnly the changed test classes ran.\n'
  (( untracked == 0 )) || printf '\nNew test files not yet added to git, and so left out: %s.\n' "$untracked"
  (( unread == 0 )) || printf '\nChanged test files with no readable namespace and class, and so left out: %s.\n' "$unread"
}

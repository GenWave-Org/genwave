# shellcheck shell=bash
# The test classes a run is limited to, for --changed and for a slice (SPEC F223.11, F223.16). run.sh
# sources this file. Functions only. They use run.sh's globals: root, work, unread.
# shellcheck disable=SC2154 # Those globals are assigned in run.sh.

# File names and contents here come from a pull request: quoted, NUL separated, never evaluated.

# The test classes of one file, as namespace.class lines. Nothing for a file without them.
classes_of() { # text
  local namespace
  namespace="$(sed -n -E 's/^namespace[[:space:]]+([[:alnum:]_.]+)[[:space:]]*;.*/\1/p' <<< "$1" | head -n 1)"
  [[ -n $namespace ]] || return 0
  sed -n -E 's/^(\[[^]]*\][[:space:]]*)*((public|internal|static|sealed|abstract|partial)[[:space:]]+)*class[[:space:]]+([[:alnum:]_]+).*/\4/p' <<< "$1" |
    sed "s/^/$namespace./"
}

# Whether the file may hold a test outside the classes with the Script trait, which the filter leaves
# out: a test attribute, or a class with a base type, from which it may inherit its tests. In doubt the
# file is kept, as a term too many is harmless and a lost test is not.
# Reads the layout the formatter gives: a class ends at the first line indented no deeper than its
# declaration, its opening brace aside. Not read: an attribute list with "]" inside a string before
# Fact, or with Fact on a later line than its "[".
has_test_to_run() { # text
  awk '
    BEGIN { script = -1 }
    /^[[:space:]]*$/ || /^[[:space:]]*\/\// { next }
    { match($0, /^[[:space:]]*/); indent = RLENGTH }
    indent <= script && !/^[[:space:]]*{[[:space:]]*$/ { script = -1 }
    /^[[:space:]]*\[Trait\("Category",[[:space:]]*"Script"\)\]/ { trait = 1 }
    /^[[:space:]]*\[([^]]*,[[:space:]]*)?(Xunit\.)?(Fact|Theory)[^[:alnum:]_]/ && script < 0 { found = 1; exit }
    /^[[:space:]]*\[/ && !/ class / { next }
    /(^|[[:space:]])class[[:space:]]/ && script < 0 {
      if (trait) script = indent
      else declaring = 1
    }
    # The base list may start on a later line of the declaration.
    declaring && /:/ { found = 1; exit }
    declaring && /[{;]/ { declaring = 0 }
    { trait = 0 }
    END { exit !found }
  ' <<< "$1"
}

# Adds the filter terms of one test file to its suite's list. A term ends in "+" (nested class) or
# "." (method), so FeatureFoo doesn't match FeatureFooBar.
add_test_file() { # suite file
  [[ -f $2 && ! -L $2 ]] || return 0
  local text classes class
  text="$(LC_ALL=C sed -e '1s/^\xEF\xBB\xBF//' -e 's/\r$//' -- "$2")"
  has_test_to_run "$text" || return 0

  classes="$(classes_of "$text")"
  if [[ -z $classes ]]; then
    unread=$(( unread + 1 ))
    return 0
  fi
  while IFS= read -r class; do
    printf 'FullyQualifiedName~%s+\nFullyQualifiedName~%s.\n' "$class" "$class" >> "$work/classes/$1"
  done <<< "$classes"
}

# The suite's list, made anew from the test files of one slice.
# A file's slice comes from its path in the test project alone, so adding a file moves no other.
collect_slice() { # suite slice slices
  (cd -- "$root/tests/$1" && find . \( -path ./bin -o -path ./obj \) -prune -o -type f -name '*.cs' -print0) |
    jq -R -s --join-output --argjson slice "$2" --argjson slices "$3" '
      def slice_of: reduce explode[] as $char (0; (. * 31 + $char) % 1000003) % $slices + 1;
      split("\u0000")[] | select(. != "") | ltrimstr("./") | select(slice_of == $slice) | . + "\u0000"' > "$work/slice"
  rm -f -- "$work/classes/$1"
  local file
  while IFS= read -r -d '' file; do
    add_test_file "$1" "$root/tests/$1/$file"
  done < "$work/slice"
}

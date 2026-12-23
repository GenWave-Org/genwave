# The rules behind verdicts.sh (SPEC F223.7–.9, F223.12).

def as_set: reduce .[] as $item ({}; .[$item] = true);

def scenario_class: split(".")[:-1] | join(".");

# One report boiled down to names, because test ids differ from report to report.
# Only Killed and Survived mutants say which tests they ran against. A Timeout names no killer,
# and CompileError, Ignored and NoCoverage mutants never ran, so none of them is evidence.
def digest:
  if (.files | type) != "object" or (.testFiles | type) != "object"
  then error("not a Stryker report") else . end
  # projectRoot is <repo>/src/<Project> or <repo>/tools/<Project>; file keys are absolute paths under <repo>.
  | ((.projectRoot // "") | if test("/(src|tools)/[^/]+/?$") then sub("(src|tools)/[^/]+/?$"; "") else "" end) as $root
  # Tests are joined by name, so the cases of one theory, which share a name, count as one test.
  # An id with no entry in testFiles is silently dropped: a kill credited only to such an id reaches
  # no test, and the test behind it can then show up as having caught nothing.
  | ([.testFiles[].tests[] | {key: .id, value: .name}] | from_entries) as $names
  | def named: unique | map($names[.] // empty) | unique;
    def change: [.file, .location.start.line, .location.start.column, .location.end.line,
                 .location.end.column, .mutatorName, .replacement];
  # A mutant is known by its change, numbered so that two identical ones in a report stay two.
    [.files | to_entries[] | (.key | ltrimstr($root)) as $file | .value.mutants[] | . + {file: $file}]
    | group_by(change)
    | map(to_entries[] | .key as $nth | .value | . + {identity: (change + [$nth] | tojson)})
  | . as $mutants
  | ($mutants | map(select(.status == "Killed"))) as $killed
  | {
      tests: ([$names[]] | unique),
      caught: ([$killed[] | .killedBy[]?] | named),
      reached: ([$mutants[] | select(.status == "Killed" or .status == "Survived") | .coveredBy[]?] | named),
      # A mutant with no coveredBy ("static") reaches the whole class of whoever caught it.
      reachedClasses: ([$killed[] | select(has("coveredBy") | not) | .killedBy[]?]
                       | named | map(scenario_class) | unique),
      detected: [$mutants[] | select(.status == "Killed" or .status == "Timeout") | .identity],
      survivors: [$mutants[] | select(.status == "Survived")
                  | {id: .identity, file, line: .location.start.line, column: .location.start.column,
                     mutator: .mutatorName, replacement}]
    };

# All digests (slurped) joined into one verdict per test.
def verdicts:
  . as $digests
  | def all_of(key): [$digests[] | key[]] | unique;
    all_of(.tests) as $tests
  | (all_of(.caught) | as_set) as $caught
  | (all_of(.reached) | as_set) as $reached
  | (all_of(.reachedClasses) | as_set) as $reachedClasses
  | (all_of(.detected) | as_set) as $detected
  | def ran: $reached[.] or $reachedClasses[scenario_class];
    {
      caught: ($tests | map(select($caught[.]))),
      nothing: ($tests | map(select(($caught[.] | not) and ran))),
      notChecked: ($tests | map(select(($caught[.] | not) and (ran | not)))),
      # A mutant one report let through and another caught is not a survivor.
      survivors: ([$digests[].survivors[]] | unique_by(.id) | map(select($detected[.id] | not))
                  | sort_by(.file, .line, .column) | map(del(.id)))
    };

def survivors_in($files):
  ($files | as_set) as $wanted | .survivors |= map(select($wanted[.file]));

# ---- Markdown ----
# Names and replacement code come from pull request code. They only ever appear inside indented
# code blocks, flattened to one line each, where Markdown and HTML are not interpreted.

# GitHub refuses a job summary over 1 MiB; three lists this size stay well under it.
def list_limit: 200;
def line_limit: 200;

def code_line:
  gsub("[\\p{Cc}\\p{Cf}]+"; " ")
  | if length > line_limit then .[:line_limit] + "..." else . end
  | "    " + .;

def section(title; note; line):
  "## \(title)", "",
  (if length == 0 then "Nothing here."
   else
     note, "",
     (.[:list_limit][] | line | code_line),
     (if length > list_limit then "", "\(length - list_limit) more not shown." else empty end)
   end),
  "";

def markdown($scope):
  "# Mutation testing", "",
  "- Caught something: \(.caught | length)",
  "- Caught nothing: \(.nothing | length)",
  "- Not checked (Stryker couldn't tell): \(.notChecked | length)",
  "- Surviving mutants: \(.survivors | length)",
  "",
  (.nothing | section("Caught nothing (worth a look)";
    "These ran against broken code and still passed. A test that checks a rule stays quiet can land here and still be worth keeping.";
    .)),
  (.notChecked | section("Stryker couldn't tell";
    "No tested mutant gave an answer for these. That says nothing about the tests.";
    .)),
  (.survivors | section("Surviving mutants\($scope)";
    "Each line is a change to the code that no test noticed: file:line, then the change.";
    "\(.file):\(.line)  \(.mutator): \(.replacement)"));

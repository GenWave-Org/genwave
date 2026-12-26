# The text behind mutation_issue.sh (SPEC F223.17, F223.18).
# Table cells hold only names from suites.json and values one_result has checked. Test names come
# from code, so they only ever appear in indented code blocks (see verdicts.jq).

include "verdicts";

# ---- One result.json ----

def is_count: type == "number" and . >= 1 and . == floor;
def is_names: type == "array" and all(.[]; type == "string");

# Slurped: the file has to hold exactly one result, as run.sh writes it.
def one_result:
  if length == 1 and (.[0]
    | type == "object"
      and (.suite | type) == "string" and (.source | type) == "string"
      and (.slice | is_count) and (.slices | is_count) and .slice <= .slices
      and (.date | type == "string" and test("\\A[0-9]{4}-[0-9]{2}-[0-9]{2}\\z"))
      and (.finished | type) == "boolean"
      and (.score | . == null or (type == "number" and . >= 0 and . <= 100))
      and (.caught | is_names) and (.nothing | is_names) and (.notChecked | is_names))
  then .[0] else error("not a result of run.sh") end;

# ---- History ----

def run_key: [.suite, .source, .slice, .slices] | tojson;

# Every run suites.json has now, in its order, each with one result per date, oldest first.
# Results of a pair or slice count that is gone match no run, and so are left out.
def runs($map):
  . as $results
  | (reduce $results[] as $result ({}; .[$result | run_key] += [$result])) as $by_run
  | [$map.suites[] | .tests as $suite | .sources[] | . as $pair
     | range(1; .slices + 1) | {suite: $suite, source: $pair.project, slice: ., slices: $pair.slices}]
  # The sort keeps the order of the files among equals, so the last of a date is a finished one if any.
  | map(. + {days: ($by_run[run_key] // [] | sort_by(.date, .finished) | group_by(.date) | map(last))});

def last_finished: .days | map(select(.finished)) | last;

# ---- Scores ----

def tenth: . * 10 | round / 10;
# A fall too small to show rounds to -0, which is shown as 0.
def signed: if . > 0 then "+\(.)" elif . == 0 then "0" else "\(.)" end;
def row: "| " + join(" | ") + " |";
def table($head): ($head | row), ($head | map("---") | row), (.[] | row), "";

def score_row:
  (.days | last) as $latest
  | (.days | map(select(.finished and .score != null))) as $scored
  | ($scored | last) as $score
  | ($scored | map(select(.date < $latest.date)) | last) as $before
  | (if $score == null then "no score yet" else "last \($score.score | tenth) on \($score.date)" end) as $kept
  | [.suite, .source, $latest.date]
    + if $latest.finished and $latest.score != null
      then ["\($latest.score | tenth)",
            if $before == null then "-" else $latest.score - $before.score | tenth | signed end]
      else [(if $latest.finished then "nothing to score" else "did not finish" end) + ", " + $kept, "-"]
      end;

def slice_row:
  (.days | last) as $latest
  | last_finished as $done
  | [.suite, .source, "\(.slice)/\(.slices)",
     $latest.date
     + if $latest.finished then ""
       else ", did not finish" + if $done == null then "" else " (counts from \($done.date))" end
       end]
    + if $done == null then ["-", "-", "-"]
      else [$done.caught, $done.nothing, $done.notChecked | length | tostring]
      end;

def score_sections:
  (map(select(.days != [] and .slices == 1)) | map(score_row)) as $whole
  | (map(select(.days != [] and .slices > 1)) | map(slice_row)) as $split
  | (map(select(.days == [])) | length) as $unrun
  | (if $whole == [] then empty else
       "## Scores", "",
       ($whole | table(["Test project", "Source", "Date", "Score (%)", "Change"]))
     end),
    (if $split == [] then empty else
       "## Split projects", "",
       "These run a few slices a night, so a slice has counts of tests in place of a score.", "",
       ($split | table(["Test project", "Source", "Slice", "Date", "Caught something", "Caught nothing", "Not checked"]))
     end),
    (if $unrun == 0 then empty else "No result yet for \($unrun) of \(length) parts. A part is a test project with one source, or one slice of a split one.", "" end);

# ---- Caught nothing ----

# A test is its test project and name. It is listed only if no source and no slice saw it catch
# anything in that run's latest finished result. A test project with none listed is left out.
def caught_nothing:
  group_by(.suite)
  | map(.[0].suite as $suite
      | [.[] | last_finished | values]
      | ([.[].caught[]] | as_set) as $caught
      | {$suite, lines: ([.[].nothing[]] | unique | map(select($caught[.] | not) | code_line))}
      | select(.lines != []));

# GitHub refuses a body over 65,536 characters. Bytes are never fewer than characters, however they
# are counted. What is left under that covers the few line breaks not counted here.
def body_limit: 65000;

def heading: "### \(.suite) (\(.lines | length))";
def left_out($count): if $count == 1 then "1 more name left out" else "\($count) more names left out" end;

# What a section takes besides its names, at its longest.
def frame_size: [heading, "", "", left_out(.lines | length), ""] | join("\n") | utf8bytelength + 1;

# How many names of each project fit: the first of every project, then the second of each, and so
# on, so that one project with many names cannot hide another.
def shares($room):
  . as $projects
  | [to_entries[] | .key as $project | .value.lines | to_entries[]
     | {turn: .key, $project, size: (.value | utf8bytelength + 1)}]
  | sort_by(.turn, .project)
  | reduce .[] as $name ({taken: [$projects[] | 0], used: 0, full: false};
      (.used + $name.size) as $used
      | if .full or $used > $room then .full = true else .used = $used | .taken[$name.project] += 1 end)
  | .taken;

def name_sections($room):
  if . == [] then "Nothing here."
  else
    shares($room - (map(frame_size) | add)) as $taken
    | to_entries[] | $taken[.key] as $shown | .value
    | heading, "", .lines[:$shown][], "",
      ((.lines | length) - $shown | if . > 0 then left_out(.), "" else empty end)
  end;

# ---- The issue ----

def issue_body($map; $unreadable):
  runs($map)
  | . as $runs
  | [ "Rewritten by the nightly mutation run. A score is the share of deliberate changes to the code that the tests noticed.",
      "",
      score_sections,
      (if $unreadable == 0 then empty else "\($unreadable) result file\(if $unreadable == 1 then "" else "s" end) could not be read.", "" end),
      "## Caught nothing (worth a look)", "",
      "These ran against broken code and still passed. A test that checks a rule stays quiet can land here and still be worth keeping.",
      "A test that is not listed isn't proven good: one that can only fail when the code crashes counts as catching something.",
      ""
    ] as $head
  | ($head | join("\n")) as $top
  | $top, ($runs | caught_nothing | name_sections(body_limit - ($top | utf8bytelength)));

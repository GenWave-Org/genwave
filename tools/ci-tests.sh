#!/usr/bin/env bash
# ci-tests.sh <part> — run one part of the tier 1 suite. tests.yml runs every part side by side on its own runner,
# because the whole suite in one job hits the 30 min job limit. Build the solution first (--configuration Release).
#
#   projects      every test project except GenWave.Host.Tests
#   host-gate-N   the slow Host classes listed in gate_N below (they drive the real stack-gate script)
#   host-rest     every other Host test: the exact opposite of all the gate lists, so a new or renamed class
#                 lands here and no test can be left out
#   --list        print the part names
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

gate_1=(FeatureTheStackGateRunsAFreshInstallInAScratch)
gate_2=(FeatureCapturedAudioProvesNoDeadAirAndLevel FeatureTheUpgradeLegMigratesThePreviousReleaseForward)
gate_3=(FeatureTheStreamSurvivesAnApiOutageAndAnEngineRestart)

tier1="Category!=Integration"
host=tests/GenWave.Host.Tests

any_of() { local f="" c; for c in "$@"; do f="$f|FullyQualifiedName~$c"; done; echo "${f#|}"; }
none_of() { local f="" c; for c in "$@"; do f="$f&FullyQualifiedName!~$c"; done; echo "${f#&}"; }
# dotnet test passes when a filter matches nothing; for a Host part that is always a mistake.
run_host() { dotnet test "$host" --no-build --configuration Release --filter "$tier1&($1)" -- RunConfiguration.TreatNoTestsAsError=true; }

case "${1:-}" in
  --list) printf '%s\n' projects host-gate-1 host-gate-2 host-gate-3 host-rest ;;
  projects) dotnet test GenWave.sln --no-build --configuration Release --filter "$tier1&FullyQualifiedName!~GenWave.Host.Tests." ;;
  host-gate-1) run_host "$(any_of "${gate_1[@]}")" ;;
  host-gate-2) run_host "$(any_of "${gate_2[@]}")" ;;
  host-gate-3) run_host "$(any_of "${gate_3[@]}")" ;;
  host-rest) run_host "$(none_of "${gate_1[@]}" "${gate_2[@]}" "${gate_3[@]}")" ;;
  *) echo "usage: tools/ci-tests.sh projects|host-gate-1|host-gate-2|host-gate-3|host-rest|--list" >&2; exit 2 ;;
esac

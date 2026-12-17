#!/usr/bin/env bash
# Build the add-in, its loader and the hand-overs for copies installed under
# a former name (DCAccelerate, DCForge) for every supported Revit year, build
# the export checker, run the unit tests, and check that the release text is
# for this version.
#
#   tools/check.sh                 all years (2022-2027) + tests
#   tools/check.sh 2024 2026       just these years + tests
#   NO_TESTS=1 tools/check.sh      builds only
#
# Works on any OS with the .NET SDK (8 and 10): the Revit API comes from
# NuGet reference packages, Revit itself is not needed.
set -u
cd "$(dirname "$0")/.."
# on the build server a failure also becomes an annotation on the run
flag() { [ "${GITHUB_ACTIONS:-}" = "true" ] && echo "::error::$1"; return 0; }
years=("$@")
[ ${#years[@]} -eq 0 ] && years=(2022 2023 2024 2025 2026 2027)
config="${CONFIG:-Debug}"
fail=0
for y in "${years[@]}"; do
  ok=1
  warn=0
  # the add-in, the small loader Revit's manifest points at, and what the
  # loader of a copy installed under a former name starts instead - the one
  # hand-over project, once for each of those names
  for build in src/DCAutomate src/DCAutomate.Loader src/DCAutomate.Handover:DCAccelerate src/DCAutomate.Handover:DCForge; do
    project=${build%%:*}
    former=
    [ "$project" != "$build" ] && former=${build#*:}
    out=$(dotnet build "$project" -c "$config" -p:RevitYear="$y" ${former:+-p:FormerName="$former"} -v q -nologo 2>&1)
    if echo "$out" | grep -q "Build succeeded"; then
      warn=$((warn + $(echo "$out" | grep -cE "warning (CS|MC|XAML)[0-9]+" || true)))
    else
      echo "Revit $y: BUILD FAILED ($project${former:+ for $former})"
      echo "$out" | grep -E "error|Error" | sort -u | head -60
      flag "Revit $y: $project${former:+ for $former} does not build - $(echo "$out" | grep -E "error" | sort -u | head -1)"
      ok=0
      fail=1
    fi
  done
  [ $ok -eq 1 ] && echo "Revit $y: build ok ($warn compiler warnings)"
done
# the export checker: a console program beside the add-in, no Revit in it
out=$(dotnet build tools/VerifyExports -c "$config" -v q -nologo 2>&1)
if echo "$out" | grep -q "Build succeeded"; then
  echo "Export checker: build ok"
else
  echo "Export checker: BUILD FAILED"
  echo "$out" | grep -E "error" | sort -u | head -20
  flag "tools/VerifyExports does not build - $(echo "$out" | grep -E "error" | sort -u | head -1)"
  fail=1
fi
if [ -z "${NO_TESTS:-}" ]; then
  out=$(dotnet test tests/DCAutomate.Tests -v q -nologo 2>&1)
  echo "$out" | grep -E "^(Passed!|Failed!)|error|\[FAIL\]" | sort -u | head -80
  if ! echo "$out" | grep -q "^Passed!"; then
    fail=1
    flag "The unit tests do not pass - $(echo "$out" | grep -E "\[FAIL\]|^Failed!|error" | sort -u | head -5 | tr '\n' ' ')"
  fi
  # the dialog check runs on Windows only (tools/uismoke.ps1); here it just has to compile
  out=$(dotnet build tests/DCAutomate.UiSmoke -v q -nologo 2>&1)
  if ! echo "$out" | grep -q "Build succeeded"; then
    echo "Dialog check program: BUILD FAILED"
    echo "$out" | grep -E "error" | sort -u | head -20
    flag "tests/DCAutomate.UiSmoke does not build - $(echo "$out" | grep -E "error" | sort -u | head -1)"
    fail=1
  fi
fi
# the words the release is published with belong to the version in version.txt
# (tools/release-text.sh says what is wrong and flags it on the build server)
tools/release-text.sh || fail=1
exit $fail

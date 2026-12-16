#!/usr/bin/env bash
# Build the add-in for every supported Revit year and run the unit tests.
#
#   tools/check.sh                 all years (2022-2027) + tests
#   tools/check.sh 2024 2026       just these years + tests
#   NO_TESTS=1 tools/check.sh      builds only
#
# Works on any OS with the .NET SDK (8 and 10): the Revit API comes from
# NuGet reference packages, Revit itself is not needed.
set -u
cd "$(dirname "$0")/.."
years=("$@")
[ ${#years[@]} -eq 0 ] && years=(2022 2023 2024 2025 2026 2027)
config="${CONFIG:-Debug}"
fail=0
for y in "${years[@]}"; do
  ok=1
  warn=0
  # the add-in, then the small loader Revit's manifest points at
  for project in src/DCForge src/DCForge.Loader; do
    out=$(dotnet build "$project" -c "$config" -p:RevitYear="$y" -v q -nologo 2>&1)
    if echo "$out" | grep -q "Build succeeded"; then
      warn=$((warn + $(echo "$out" | grep -cE "warning (CS|MC|XAML)[0-9]+" || true)))
    else
      echo "Revit $y: BUILD FAILED ($project)"
      echo "$out" | grep -E "error|Error" | sort -u | head -60
      ok=0
      fail=1
    fi
  done
  [ $ok -eq 1 ] && echo "Revit $y: build ok ($warn compiler warnings)"
done
if [ -z "${NO_TESTS:-}" ]; then
  out=$(dotnet test tests/DCForge.Tests -v q -nologo 2>&1)
  echo "$out" | grep -E "^(Passed!|Failed!)|error|\[FAIL\]" | sort -u | head -80
  echo "$out" | grep -q "^Passed!" || fail=1
fi
exit $fail

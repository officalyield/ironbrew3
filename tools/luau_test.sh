#!/bin/sh
# Runtime test harness (shell version: the sandbox kills dotnet when it is started
# from python, so the driver lives in sh).
#
#   tools/luau_test.sh standard 1
#   IB3_PRESET=maximum IB3_DISABLE=CFS,VMP tools/luau_test.sh maximum 3
#
# Arguments: label runs
set -u

ROOT=$(cd "$(dirname "$0")/.." && pwd)
LUA="$ROOT/Lua/luau"
DOTNET=/workspace/.dotnet/dotnet
CLI=${IB3_CLI:-/workspace/build/cur/Ironbrew3.CLI.dll}
CORPUS=${IB3_CORPUS:-$ROOT/tests/runtime}
FILTER=${IB3_ONLY:-}

export DOTNET_ROOT=/workspace/.dotnet
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export HOME=/workspace
export TMPDIR=/workspace/tmp

WORK=/workspace/tmp/ib3run-$$
rm -rf "$WORK"; mkdir -p "$WORK"
ln -s "$ROOT/Lua" "$WORK/Lua"

LABEL=${1:-run}
RUNS=${2:-1}
pass=0; fail=0; compile_fail=0; total_time=0

for src in "$CORPUS"/*.lua; do
  name=$(basename "$src")
  case "$name" in *"$FILTER"*) ;; *) continue ;; esac
  "$LUA" "$src" > "$WORK/expected.txt" 2>"$WORK/expected.err"
  expected_rc=$?
  i=0
  while [ "$i" -lt "$RUNS" ]; do
    i=$((i+1))
    start=$(date +%s%N)
    (cd "$WORK" && "$DOTNET" "$CLI" "$src" "out-$name" >"$WORK/obf.log" 2>&1)
    rc=$?
    end=$(date +%s%N)
    ms=$(( (end - start) / 1000000 ))
    total_time=$((total_time + ms))
    if [ $rc -ne 0 ]; then
      compile_fail=$((compile_fail+1))
      echo "FAIL(obfuscate) $name run $i rc=$rc $(tail -3 "$WORK/obf.log" | tr '\n' ' ')"
      continue
    fi
    "$LUA" "$WORK/out-$name" > "$WORK/actual.txt" 2>"$WORK/actual.err"
    actual_rc=$?
    if [ $actual_rc -eq $expected_rc ] && cmp -s "$WORK/expected.txt" "$WORK/actual.txt"; then
      pass=$((pass+1))
    else
      fail=$((fail+1))
      echo "FAIL(runtime) $name run $i rc=$actual_rc expected=$expected_rc"
      diff "$WORK/expected.txt" "$WORK/actual.txt" | head -4 | sed 's/^/    /'
      head -3 "$WORK/actual.err" | sed 's/^/    stderr: /'
      if [ -n "${IB3_KEEP:-}" ]; then cp "$WORK/out-$name" "$IB3_KEEP/keep-$name"; fi
    fi
  done
done

echo "=== $LABEL: $pass passed, $fail runtime fails, $compile_fail obfuscate fails ==="
echo "    avg obfuscation time: $((total_time / (pass + fail + compile_fail + 1))) ms"
[ -n "${IB3_KEEP:-}" ] || rm -rf "$WORK"
[ "$fail" -eq 0 ] && [ "$compile_fail" -eq 0 ]

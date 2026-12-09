#!/bin/sh
# Verifies the anti-hook / anti-loadstring layer.
#
# Builds one obfuscated script with the maximum preset (double VM off) and runs it in four simulated
# hosts:
#   1. clean host                      -> must print normally
#   2. loadstring wrapped in Lua        -> must refuse (no output, non-zero exit / timeout)
#   3. hookfunction present             -> must refuse
#   4. newcclosure present              -> must refuse
set -u

ROOT=$(cd "$(dirname "$0")/.." && pwd)
LUA="$ROOT/Lua/luau"
DOTNET=/workspace/.dotnet/dotnet
CLI=${IB3_CLI:-/workspace/build/cur/Ironbrew3.CLI.dll}

export DOTNET_ROOT=/workspace/.dotnet
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export HOME=/workspace
export TMPDIR=/workspace/tmp
export IB3_PRESET=maximum
export IB3_DISABLE=DOUBLE_VM

WORK=/workspace/tmp/hook-$$
rm -rf "$WORK"; mkdir -p "$WORK"
ln -s "$ROOT/Lua" "$WORK/Lua"

cat > "$WORK/subject.lua" <<'LUA'
local t = { greeting = 'hi' }
print(t.greeting .. ' ' .. tostring(1 + 1))
LUA

(cd "$WORK" && "$DOTNET" "$CLI" subject.lua obf.lua >/dev/null 2>&1) || { echo "FAIL: obfuscation"; exit 1; }

run_case() {
    label=$1; expect=$2; prelude=$3
    {
        [ -n "$prelude" ] && printf '%s\n' "$prelude"
        cat "$WORK/obf.lua"
    } > "$WORK/case.lua"

    out=$(cd "$WORK" && timeout 25 "$LUA" case.lua 2>&1)
    rc=$?

    if [ "$expect" = "run" ]; then
        case "$out" in
            *"hi 2"*) echo "PASS  $label (ran: $(echo "$out" | head -1))";;
            *) echo "FAIL  $label: expected normal output, got rc=$rc: $(echo "$out" | head -2 | tr '\n' ' ')";;
        esac
    else
        case "$out" in
            *"hi 2"*) echo "FAIL  $label: executed despite the hook ($(echo "$out" | head -1))";;
            *) echo "PASS  $label (refused, rc=$rc)";;
        esac
    fi
}

run_case "clean host"                run   ""
run_case "loadstring wrapped (Lua)"  trap  "loadstring = function(src) return nil end"
run_case "hookfunction present"      trap  "hookfunction = function(f, g) return f end"
run_case "newcclosure present"       trap  "newcclosure = function(f) return f end"

rm -rf "$WORK"

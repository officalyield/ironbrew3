#!/bin/sh
# usage: rep.sh <script> <runs> <envassignment>...
# Runs the obfuscator <runs> times with the given environment and reports failures.
set -u
SCRIPT=$1; RUNS=$2; shift 2

export DOTNET_ROOT=/workspace/.dotnet
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export HOME=/workspace TMPDIR=/workspace/tmp
CLI=${IB3_CLI:-/workspace/build/cur/Ironbrew3.CLI.dll}
ROOT=/workspace/work/ironbrew3

WORK=/workspace/tmp/rep-$$
rm -rf "$WORK"; mkdir -p "$WORK"; ln -s "$ROOT/Lua" "$WORK/Lua"
cp "$SCRIPT" "$WORK/in.lua"
expected=$("$ROOT/Lua/luau" "$WORK/in.lua" 2>&1)

bad=0; i=0
while [ "$i" -lt "$RUNS" ]; do
  i=$((i+1))
  ( cd "$WORK" && timeout 120 env "$@" /workspace/.dotnet/dotnet "$CLI" in.lua out.lua >/dev/null 2>&1 )
  got=$(timeout 60 "$ROOT/Lua/luau" "$WORK/out.lua" 2>&1 || echo "TIMEOUT/ERROR")
  if [ "$got" != "$expected" ]; then
    bad=$((bad+1))
    [ "$bad" -le 2 ] && echo "  bad#$i: $(echo "$got" | head -2 | tr '\n' ' ')"
  fi
done
echo "$(basename "$SCRIPT") [$*]: bad=$bad/$RUNS"
rm -rf "$WORK"

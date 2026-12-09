#!/bin/sh
# usage: seedscan.sh <script> <from> <to> [env...]
# Runs one deterministic build per seed and prints the failing seeds.
set -u
SCRIPT=$1; FROM=$2; TO=$3; shift 3

export DOTNET_ROOT=/workspace/.dotnet
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export HOME=/workspace TMPDIR=/workspace/tmp
CLI=${IB3_CLI:-/workspace/build/cur/Ironbrew3.CLI.dll}
ROOT=/workspace/work/ironbrew3

WORK=/workspace/tmp/scan-$$
rm -rf "$WORK"; mkdir -p "$WORK"; ln -s "$ROOT/Lua" "$WORK/Lua"
cp "$SCRIPT" "$WORK/in.lua"
expected=$("$ROOT/Lua/luau" "$WORK/in.lua" 2>&1)

bad=""; count=0; s=$FROM
while [ "$s" -le "$TO" ]; do
  s=$((s+1))
  ( cd "$WORK" && env IB3_SEED=$((s-1)) "$@" /workspace/.dotnet/dotnet "$CLI" in.lua out.lua >/dev/null 2>&1 )
  got=$("$ROOT/Lua/luau" "$WORK/out.lua" 2>&1)
  if [ "$got" != "$expected" ]; then
    count=$((count+1))
    bad="$bad $((s-1))"
    [ "$count" -le 3 ] && echo "  seed $((s-1)): $(echo "$got" | head -2 | tr '\n' ' ')"
  fi
done
echo "$(basename "$SCRIPT") seeds $FROM..$TO [$*]: bad=$count :$bad"
rm -rf "$WORK"

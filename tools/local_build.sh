#!/bin/sh
# Local compile harness: the sandbox has no passwd entry, so `dotnet restore`/`dotnet build`
# cannot run NuGet. This drives Roslyn (csc) directly against reference assemblies from the
# SDK pack plus DLLs unpacked from the NuGet packages the project needs.
set -eu

export DOTNET_ROOT=/workspace/.dotnet
# The sandbox has no ICU; invariant globalization is enough for a compile check.
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
# No passwd entry for uid 1000: keep NuGet/Roslyn from asking for a temp dir per user.
export HOME=/workspace TMPDIR=/workspace/tmp
mkdir -p "$TMPDIR"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET=/workspace/.dotnet/dotnet
CSC=/workspace/.dotnet/sdk/9.0.321/Roslyn/bincore/csc.dll
REFDIR=$(ls -d /workspace/.dotnet/packs/Microsoft.NETCore.App.Ref/*/ref/net9.0 | head -1)
# GeneratedRegex needs the SDK source generator; csc run by hand does not pick it up.
GEN=$(ls /workspace/.dotnet/packs/Microsoft.NETCore.App.Ref/*/analyzers/dotnet/cs/System.Text.RegularExpressions.Generator.dll | head -1)
ANALYZER="-analyzer:$GEN"
PKGS=/workspace/.nugetpkgs/x
OUT=${1:-/workspace/build}
mkdir -p "$OUT"

cat > "$OUT/GlobalUsings.g.cs" <<'EOF'
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Net.Http;
global using System.Threading;
global using System.Threading.Tasks;
EOF

refs=""
for dll in "$REFDIR"/*.dll; do refs="$refs -r:$dll"; done
for dll in \
  "$PKGS/loretta.codeanalysis.common.0.2.14-nightly.5/lib/net8.0/Loretta.CodeAnalysis.dll" \
  "$PKGS/loretta.codeanalysis.lua.0.2.14-nightly.5/lib/net8.0/Loretta.CodeAnalysis.Lua.dll" \
  "$PKGS/loretta.codeanalysis.lua.experimental.0.2.14-nightly.4/lib/net8.0/Loretta.CodeAnalysis.Lua.Experimental.dll" \
  "$PKGS/bogus.35.6.3/lib/net6.0/Bogus.dll" \
  "$PKGS/tsu.2.2.2/lib/net5.0/Tsu.dll" ; do
  refs="$refs -r:$dll"
done

compile() {
  name="$1"; shift
  target="library"
  main=""
  if [ "$name" = "Ironbrew3.CLI" ]; then target="exe"; main="-main:Ironbrew3.Program"; fi
  # shellcheck disable=SC2086
  $DOTNET "$CSC" -nologo -target:$target $main -langversion:latest -nullable:enable \
    -unsafe- -warn:0 -deterministic $ANALYZER -out:"$OUT/$name.dll" \
    $refs -r:"$OUT/Ironbrew3.Core.dll" "$@" "$OUT/GlobalUsings.g.cs"
}

echo "== Ironbrew3.Core =="
# shellcheck disable=SC2086
$DOTNET "$CSC" -nologo -target:library -langversion:latest -nullable:enable -unsafe- -warn:0 \
  -deterministic $ANALYZER -out:"$OUT/Ironbrew3.Core.dll" $refs \
  $(find "$ROOT/src/Ironbrew3.Core" -name '*.cs') "$OUT/GlobalUsings.g.cs"
echo "core OK"

echo "== Ironbrew3.CLI =="
compile Ironbrew3.CLI $(find "$ROOT/src/Ironbrew3.CLI" -name '*.cs')
echo "cli OK"

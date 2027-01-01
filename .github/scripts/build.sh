#!/usr/bin/env bash
# Compiles the mod against the game in ./vs and packs it into ./out, then its test mods ("beside" in base.json) into ./out-beside.
#   build.sh [net10.0]
# The mod's own and not Base's: the project is in src/EmbalmedEats/. The second half is Base's (kit/.github/scripts/build.sh) in short.
set -uo pipefail
eval "$(python3 .github/scripts/modcfg.py)" || exit 1
tfm="${1:-net10.0}"
mkdir -p ci
rm -rf out out-beside build-out && mkdir -p out out-beside

build() { # project, where to
  dotnet build "$1" -c Release -p:VintageStoryPath="$PWD/vs" -p:TargetFramework="$tfm" -o "$2" 2>&1 | tee -a ci/build.log
  local status=${PIPESTATUS[0]}
  grep -E "warning|error" ci/build.log | sort -u > ci/build-warnings-errors.txt || true
  [ "$status" -eq 0 ] && return
  grep -E " error " ci/build.log | sed -E 's/ \[[^]]*\]$//' | sort -u | head -10 | while read -r line; do echo "::error::$line"; done
  echo "BUILD FAILED ($1)" >&2
  exit 1
}
: > ci/build.log
build "src/EmbalmedEats/$ASSEMBLY.csproj" "$PWD/build-out"

stage=$(mktemp -d)
cp "build-out/$ASSEMBLY.dll" modinfo.json "$stage/" || exit 1
for f in modicon.png moddb.json "build-out/$ASSEMBLY.pdb"; do [ -f "$f" ] && cp "$f" "$stage/"; done   # (moddb.json: the Mod DB page number)
cp -r assets "$stage/"
zip="$PWD/out/${ASSEMBLY}_v${VERSION}.zip"
(cd "$stage" && zip -qr "$zip" .) || exit 1
unzip -l "$zip" > ci/zip-contents.txt
echo "Packaged out/${ASSEMBLY}_v${VERSION}.zip"

for d in $BESIDE; do
  build "$(ls "$d"/*.csproj | head -1)" "$PWD/out-beside/built/$d"
  stage=$(mktemp -d)
  cp "$d/modinfo.json" "$stage/" || exit 1
  # its DLL and the libraries it brings, without what the game and the mod itself have: a second copy of those would be loaded too
  for f in "out-beside/built/$d"/*.dll; do
    n=${f##*/}
    [ "$n" = "$ASSEMBLY.dll" ] || [ -e "vs/$n" ] || [ -e "vs/Lib/$n" ] || [ -e "vs/Mods/$n" ] || cp "$f" "$stage/" || exit 1
  done
  ls "$stage"/*.dll > /dev/null 2>&1 || { echo "::error::$d made no DLL"; exit 1; }
  [ -d "$d/assets" ] && cp -r "$d/assets" "$stage/"
  (cd "$stage" && zip -qr "$OLDPWD/out-beside/$(basename "$d").zip" .) || exit 1
  echo "Packed out-beside/$(basename "$d").zip"
done

# The release holds the mod and nothing else: no test, no harness
wrong=$(unzip -Z1 "$zip" | grep -vE "^($ASSEMBLY\.(dll|pdb)|modinfo\.json|moddb\.json|modicon\.png|assets/|assets/(game|$MODID)/.*)$")
if [ -n "$wrong" ] || unzip -Z1 "$zip" | grep -i selftest; then echo "::error::the released zip holds something else than it should: $wrong"; rm -f "$zip"; exit 1; fi
if grep -qaF TestHarness "build-out/$ASSEMBLY.dll"; then echo "::error::there are tests in the released DLL"; rm -f "$zip"; exit 1; fi

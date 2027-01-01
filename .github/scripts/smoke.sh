#!/usr/bin/env bash
# Boots a real dedicated server with the mod, runs its self test from the console and shuts the server down.
#
#   smoke.sh           the mod alone; results in ci/alone/
#   smoke.sh doctor    with the newest Vintage Doctor (get-doctor.sh) and the mods in base.json's "friends" beside it;
#                      results in ci/doctor/, with what the Doctor says about the mod
#
# Both rounds use the same data folder. When the first one ran, the second loads the world it left: that is the test
# that an existing world still loads.
# Passes only if the server starts, the self test passes, no exception names the mod, no released code is gone and, with
# the Doctor, it finds no problem in the mod.
set -uo pipefail
ROUND=${1:-alone}
eval "$(python3 .github/scripts/modcfg.py)" || exit 1
ROOT=$PWD
OUT=$ROOT/ci/$ROUND
DATA=$ROOT/vsdata
CMDS=$ROOT/server-commands-$ROUND.txt
LOG=$OUT/server-stdout.log
rm -rf "$OUT" && mkdir -p "$OUT/server-logs"

zip=$(ls out/*.zip 2>/dev/null | head -1)
[ -n "$zip" ] || { echo "::error::no mod zip in out/"; exit 1; }
[ -d "$DATA/Saves" ] && world="the world of the round before" || world="a new world"
rm -rf "$DATA/Mods" "$DATA/Logs" "$DATA/selftest-codes.txt"
mkdir -p "$DATA/Mods"
cp "$zip" "$DATA/Mods/"
cp out-beside/*.zip "$DATA/Mods/" 2>/dev/null   # the repository's own small mods ("beside" in base.json)

if [ "$ROUND" = doctor ]; then
  doctor=$(DOCTOR_NOTE=ci/doctor-version.txt bash .github/scripts/get-doctor.sh)
  [ -n "$doctor" ] || { echo "::error::no Vintage Doctor to test with"; exit 1; }
  cp "$doctor" "$DATA/Mods/"
  : > ci/friends.txt
  for repo in $(python3 -c "import json;print(*json.load(open('base.json')).get('friends',[]))"); do
    bash .github/scripts/get-mod.sh "$repo" "$DATA/Mods" >> ci/friends.txt || echo "::warning::$repo could not be downloaded; tested without it"
  done
  cat ci/friends.txt
fi
ls "$DATA/Mods" > "$OUT/mods.txt"

export BASE_SELFTEST=1   # without it "selftest world" is refused; also for parts of the mod that only a test needs, such as trying its looks on copies
boot() {
  : > "$CMDS"
  (cd vs && tail -f "$CMDS" | dotnet VintagestoryServer.dll --dataPath "$DATA" > "$LOG" 2>&1) &
  # (on a busy machine the server's process may not be there yet at the first look, which would pass for a server that is gone)
  for _ in $(seq 1 50); do running && break; sleep 0.2; done
}
running() { pgrep -f VintagestoryServer.dll > /dev/null; }
said() { grep -qE "$1" "$LOG" "$DATA"/Logs/server-main.* 2>/dev/null; }
wait_for() { # pattern, seconds: 0 when it was written, 1 when the time is up, 2 when the server is gone
  local until=$((SECONDS + $2))
  while [ $SECONDS -lt $until ]; do
    said "$1" && return 0
    running || return 2
    sleep 2
  done
  return 1
}
# One command at a time: the console takes whatever has arrived as one command, so two lines written together become one
# that nobody knows.
send() { echo "$1" >> "$CMDS"; sleep "${2:-4}"; }

UP="Dedicated Server now running|Server now running|now running on Port"
started=no
# The server's port lies among those the machine hands out to any program that calls out (a download, for one). Keep it for the
# server from here on, and wait for whoever has it now: a closed connection holds its port for up to a minute.
PORT=42420
sudo -n sysctl -qw net.ipv4.ip_local_reserved_ports=$PORT 2>/dev/null
port_free() { [ -z "$(ss -Htan "sport = :$PORT" 2>/dev/null)" ]; }
for _ in $(seq 1 50); do port_free && break; sleep 2; done
port_free || { echo "port $PORT is still in use:"; ss -tanp "sport = :$PORT"; }
boot
wait_for "$UP" 900; up=$?
if [ $up != 0 ] && grep -qhs "Address already in use" "$LOG" "$DATA"/Logs/*; then
  echo "the server's port was in use by something else on the build machine: once more"
  pkill -f VintagestoryServer.dll; pkill -f "tail -f $CMDS"
  ss -tanp "sport = :$PORT"; sleep 65
  rm -rf "$DATA/Logs"
  boot
  wait_for "$UP" 900; up=$?
fi
if [ $up = 0 ]; then
  started=yes
  if [ "$ROUND" = doctor ]; then
    wait_for "\[vintagedoctor\] Check-up after start-up" 180 || echo "::warning::the Doctor's check-up after start-up never came"
  else
    sleep 5
  fi
  send "/$COMMAND status"
  send "$SELFTEST" 1
  wait_for "SELFTEST (PASS|FAIL) \(" "${SELFTEST_SECONDS:-420}" || echo "::error::the self test never finished"
  if [ "$ROUND" = doctor ]; then
    send "/doctor mod $MODID" 8
    cp "$DATA/ModData/vintagedoctor/startup-checkup.txt" "$OUT/doctor-checkup.txt" 2>/dev/null
    cp "$DATA/ModData/vintagedoctor/last-report-server.txt" "$OUT/doctor-mod-page.txt" 2>/dev/null
  fi
fi
send "/stop" 1
for _ in $(seq 1 45); do running || break; sleep 2; done
running && echo "::warning::the server did not stop by itself"
pkill -f VintagestoryServer.dll; pkill -f "tail -f $CMDS"

cp -r "$DATA"/Logs/. "$OUT/server-logs/" 2>/dev/null
cp "$DATA/ModConfig/$MODID.json" "$OUT/modconfig.json" 2>/dev/null
cp "$DATA/selftest-codes.txt" ci/codes.txt 2>/dev/null

{
  echo "round: $ROUND, on $world"
  echo "server started: $started"
  echo "--- self test ---"
  grep -hE "SELFTEST" "$OUT"/server-logs/server-main* 2>/dev/null | sort -u
  echo "--- errors and exceptions (all mods) ---"
  grep -hE "\[Error\]|\[Fatal\]|Exception" "$OUT"/server-logs/server-main* "$LOG" 2>/dev/null | sort -u | head -200
  echo "--- the mod's lines ---"
  grep -hiF -e "$MODID" -e "$MODNAME" "$OUT"/server-logs/server-main* 2>/dev/null | grep -v SELFTEST | head -200
} > "$OUT/summary.txt"
sed -n '1,/--- errors/p' "$OUT/summary.txt"

bad=0
fail() { echo "::error::($ROUND) $1"; echo "FAILED: $1" >> "$OUT/verdict.txt"; bad=1; }
grep -hE "SELFTEST FAILED" "$OUT/summary.txt" | sed -E 's/^.*SELFTEST FAILED: //' | sort -u | head -10 | while read -r line; do echo "::error::($ROUND) $line"; done
[ "$started" = yes ] || fail "the server did not start"
grep -qE "SELFTEST PASS \(" "$OUT/summary.txt" || fail "the self test did not pass"
grep -qE "SELFTEST FAIL" "$OUT/summary.txt" && fail "the self test has failures"
# An exception and the lines of its trace: the mod's namespace or id in them.
# (Counted, never "grep -q" at the end of a pipe: with pipefail that can stop the others early and miss it.)
named=$(cat "$OUT"/server-logs/server-main* "$LOG" 2>/dev/null | grep -v SELFTEST | grep -A12 "Exception" | grep -ciF -e "$MODID" -e " $NAMESPACE.")
[ "${named:-0}" -gt 0 ] && fail "an exception names the mod"
if [ -f tools/check_codes.py ] && [ -s ci/codes.txt ]; then
  python3 tools/check_codes.py ci/codes.txt > "$OUT/codes-check.txt" || { cat "$OUT/codes-check.txt"; fail "a released block or item is gone"; }
fi
if [ "$ROUND" = doctor ]; then
  python3 .github/scripts/doctor-verdict.py "$OUT/doctor-checkup.txt" "$MODNAME" > "$OUT/doctor-section.txt" || { cat "$OUT/doctor-section.txt"; fail "Vintage Doctor finds a problem in the mod"; }
fi
[ $bad = 0 ] && echo PASSED > "$OUT/verdict.txt"
cat "$OUT/verdict.txt"
exit $bad

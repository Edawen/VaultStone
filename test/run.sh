#!/bin/bash
# VaultStone - the automatic test. Copyright (c) 2026 Edward Teach Computing. SPDX-License-Identifier: AGPL-3.0-or-later
#
#   !!! DELETES ALL CHARACTERS AND THINGS OF THE SERVER IT RUNS ON. Only for a test server with its own databases. !!!
#
# Usage:  run.sh <server folder> <mods folder> <command that opens the database, for example "mariadb -uroot -psecret">
# Needs:  Linux, the .NET SDK, an ACE server that starts, VaultStone in the mods folder
#
# Three starts of the server. After each one it is killed the hard way (kill -9), like a crash or a power cut.
set -u
server=$1; mods=$2; sql=$3
here=$(cd "$(dirname "$0")" && pwd)

echo "This deletes all characters in the database ace_shard. Type yes to go on:"
read -r answer; [ "$answer" = yes ] || exit 1

dotnet build "$here/VaultTest" -c Release -p:AceDir="$server" -o "$mods/VaultTest" || exit 1
$sql -e "delete from ace_shard.character; delete from ace_shard.biota"

failed=0
for phase in 1 2 3; do
    log=$here/phase$phase.log
    : > "$log"
    # The server reads commands from the keyboard and stops when there is none, so give it one that never says anything.
    (cd "$server" && sleep 9999 | PHASE=$phase dotnet ACE.Server.dll > "$log" 2>&1) &
    for _ in $(seq 600); do sleep 1; grep -q "TEST DONE" "$log" && break; done
    pkill -9 -f ACE.Server.dll; pkill -f "sleep 9999"
    echo "--- phase $phase"; grep TEST "$log"
    grep -q "TEST DONE failures=0" "$log" || failed=1
done
rm -rf "$mods/VaultTest"                                   # or the next normal start would have the test in it
[ $failed = 0 ] && echo "ALL PASSED" || { echo "FAILED"; exit 1; }

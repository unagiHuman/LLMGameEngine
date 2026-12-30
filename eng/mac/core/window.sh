#!/bin/sh
# Close inherited pipes before returning to the CLI. Keep an exit receipt
# even when the process that started this window has already gone away.
set -eu
trap '' HUP
exec </dev/null >"$1/output.log" 2>"$1/errors.log"
run=$1
shift
set +e
"$@" &
game=$!
echo "$game" > "$run/pid.tmp"
mv "$run/pid.tmp" "$run/pid"
wait "$game"
code=$?
echo "$code" > "$run/exit.tmp"
mv "$run/exit.tmp" "$run/exit"
exit "$code"

#!/usr/bin/env bash
# Starts the published program the plain way and asks two things of it: that it logs its start with
# the version given, and that it is still running five seconds later. The log line alone is not
# enough: the first macOS build wrote it and then died putting its menu on the menu bar.
#
# usage: starts.sh <program> <version> [picture]
# On Linux the program gets an X server and a window manager of its own. On macOS it runs on the
# desktop it is given, and with a third argument a picture of that screen is saved while it runs;
# RUN_UNDER="arch -x86_64" starts the Intel half of a program made for both kinds of Mac.
set -u
program=$1
version=$2
picture=${3:-}
errors=$(mktemp)

if [ "$(uname)" = Linux ]; then
  log="$HOME/.local/share/BudsSwitch/budsswitch.log"
  rm -f "$log"
  xvfb-run -a bash -c "openbox & sleep 1; exec $program" 2> "$errors" &
else
  log="$HOME/Library/Application Support/BudsSwitch/budsswitch.log"
  rm -f "$log"
  ${RUN_UNDER:-} "$program" 2> "$errors" &
fi

started=
for _ in $(seq 1 40); do
  sleep 0.5
  if grep -qF "started, version $version." "$log" 2>/dev/null; then started=yes; break; fi
done
# WAIT_FOR names a later log line to wait for, up to a minute: the Intel half of a Mac program takes its
# time on a machine that has to translate it first.
if [ -n "${WAIT_FOR:-}" ]; then
  for _ in $(seq 1 120); do
    if grep -qF "$WAIT_FOR" "$log" 2>/dev/null; then break; fi
    sleep 0.5
  done
fi
sleep 5
# The program's own process, by the number it logged: its name differs with how it was started.
pid=$(sed -n 's/.*started, version [0-9.]*, pid \([0-9]*\).*/\1/p' "$log" 2>/dev/null | tail -1)
alive=
if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then alive=yes; fi
if [ -n "$picture" ] && [ "$(uname)" = Darwin ]; then screencapture -x "$picture" || true; fi
[ -n "$pid" ] && kill "$pid" 2>/dev/null

cat "$log" 2>/dev/null
cat "$errors"
[ -n "$started" ] || { echo "the program did not log 'started, version $version.'"; exit 1; }
[ -n "$alive" ] || { echo "the program stopped within five seconds of its start"; exit 1; }
echo "started and still running five seconds later (pid $pid)"

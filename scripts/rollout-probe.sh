#!/bin/sh
# Probe a running Hatch for a gap while it rolls out.
#
# Asks three paths once a second - `/`, `/api/hatch-revision`, and a JS
# bundle under `/assets/` (read once, at the start, since Vite names it with
# a content hash) - and prints a line for every answer that is not 2xx, then
# a final count when stopped. Run it against a base address from outside the
# deploy while a rollout is in flight, so the failures it reports are the gap
# a client outside the cluster or the Compose host would see.
#
# With the wall up, `/` answers 401 or 302 to a caller who has not signed
# in. That refusal is Hatch's own - it carries a `Hatch-Revision` header - so
# on `/` alone the probe counts it as an answer. A 401 or 302 with no such
# header is not Hatch answering, and fails. The board's own bundle is behind
# the wall, so the probe reads the sign-in shell at `/auth/`, which the wall
# lets through, and asks for that page's bundle instead. If it finds none it
# prints one line saying it skips the asset, and runs. No key is sent: a key
# reaches only `/api/*`.
#
# Usage: rollout-probe.sh <base-address>
#   e.g. rollout-probe.sh http://localhost:8080
#        rollout-probe.sh https://<your-host>
#
# Exit codes:
#   64  no base address was given
#   2   the base address did not answer at the start: no response, a 5xx, a
#       401 or 302 with no `Hatch-Revision` header, or, with the wall off,
#       a front page with no `/assets/` path in it
#   0   interrupted (Ctrl-C) or terminated, with every request answered
#   1   interrupted or terminated, with at least one failed answer
set -u

base=${1:-}
if [ -z "$base" ]; then
  echo "usage: rollout-probe.sh <base-address>" >&2
  exit 64
fi
base=${base%/}

headers=$(mktemp)

has_revision() {
  grep -qi '^hatch-revision:' "$headers"
}

start_body=$(curl -sS --max-time 5 -D "$headers" "$base/")
start_status=$(sed -n '1s#^HTTP/[0-9.]* \([0-9]*\).*#\1#p' "$headers")
walled=0
asset=
case $start_status in
  2??) ;;
  401|302)
    if ! has_revision; then
      echo "hatch: $base/ answered $start_status with no Hatch-Revision header, so it is not Hatch refusing" >&2
      rm -f "$headers"
      exit 2
    fi
    walled=1
    ;;
  *)
    echo "hatch: $base/ answered ${start_status:-no response} at the start, not 2xx" >&2
    echo "hatch: with the wall up, / may answer 401 or 302, but only with a Hatch-Revision header on the refusal" >&2
    rm -f "$headers"
    exit 2
    ;;
esac

if [ "$walled" -eq 1 ]; then
  echo "hatch: the wall is up; / answered $start_status with Hatch-Revision, which counts as an answer" >&2
  shell_status=$(curl -s --max-time 5 -o "$headers.shell" -w '%{http_code}' "$base/auth/" 2>/dev/null)
  case $shell_status in
    2??) asset=$(sed -n 's#.*src="\(/auth/assets/[^"]*\)".*#\1#p' "$headers.shell" | head -1) ;;
  esac
  rm -f "$headers.shell"
  if [ -z "$asset" ]; then
    echo "hatch: no bundle path the wall lets through; not asking for an asset" >&2
  fi
else
  asset=$(printf '%s' "$start_body" | sed -n 's#.*src="\(/assets/[^"]*\)".*#\1#p' | head -1)
  if [ -z "$asset" ]; then
    echo "hatch: no /assets/... path found in $base/'s body" >&2
    rm -f "$headers"
    exit 2
  fi
fi

paths="/ /api/hatch-revision"
[ -n "$asset" ] && paths="$paths $asset"

sent=0
failed=0

finish() {
  trap - EXIT INT TERM
  rm -f "$headers"
  echo "sent $sent, failed $failed"
  [ "$failed" -eq 0 ] && exit 0
  exit 1
}
trap finish EXIT INT TERM

while :; do
  for path in $paths; do
    status=$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 -D "$headers" "$base$path" 2>/dev/null)
    [ -n "$status" ] || status=000
    sent=$((sent + 1))
    case $status in
      2??) continue ;;
      401|302) if [ "$path" = "/" ] && has_revision; then continue; fi ;;
    esac
    failed=$((failed + 1))
    shown=$status
    [ "$shown" = "000" ] && shown=refused
    revision=$(sed -n 's/^[Hh]atch-[Rr]evision: *\(.*\)\r*$/\1/p' "$headers")
    revision=${revision:--}
    printf '%s %s %s Hatch-Revision: %s\n' "$(date -u +%H:%M:%S)" "$path" "$shown" "$revision"
  done
  sleep 1
done

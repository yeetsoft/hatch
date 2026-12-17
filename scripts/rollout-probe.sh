#!/bin/sh
# Probe a running Hatch for a gap while it rolls out.
#
# Asks three paths once a second - `/`, `/api/hatch-revision`, and the
# board's own JS bundle under `/assets/` (read from `/` once, at the start,
# since Vite names it with a content hash) - and prints a line for every
# answer that is not 2xx, then a final count when stopped. Run it against a
# base address from outside the deploy while a rollout is in flight, so the
# failures it reports are the gap a client outside the cluster or the
# Compose host would see.
#
# Usage: rollout-probe.sh <base-address>
#   e.g. rollout-probe.sh http://localhost:8080
#        rollout-probe.sh https://<your-host>
#
# Exit codes:
#   64  no base address was given
#   2   the base address did not answer `/` with 2xx at the start - most
#       often because the wall is up: `/` then answers 302 or 401, and this
#       probe needs a front page that answers without signing in
#   0   interrupted (Ctrl-C) or terminated, with every request answered 2xx
#   1   interrupted or terminated, with at least one non-2xx answer
set -u

base=${1:-}
if [ -z "$base" ]; then
  echo "usage: rollout-probe.sh <base-address>" >&2
  exit 64
fi
base=${base%/}

headers=$(mktemp)

start_body=$(curl -sS -D "$headers" "$base/")
start_status=$(sed -n '1s#^HTTP/[0-9.]* \([0-9]*\).*#\1#p' "$headers")
case $start_status in
  2??) ;;
  *)
    echo "hatch: $base/ answered ${start_status:-no response} at the start, not 2xx" >&2
    echo "hatch: this probe needs a front page that answers without signing in - with the wall up, / answers 302 or 401" >&2
    rm -f "$headers"
    exit 2
    ;;
esac

asset=$(printf '%s' "$start_body" | sed -n 's#.*src="\(/assets/[^"]*\)".*#\1#p' | head -1)
if [ -z "$asset" ]; then
  echo "hatch: no /assets/... path found in $base/'s body" >&2
  rm -f "$headers"
  exit 2
fi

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
  for path in / /api/hatch-revision "$asset"; do
    status=$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 -D "$headers" "$base$path" 2>/dev/null)
    [ -n "$status" ] || status=000
    sent=$((sent + 1))
    case $status in
      2??) continue ;;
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

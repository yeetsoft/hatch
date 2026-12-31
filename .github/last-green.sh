#!/usr/bin/env bash
# Usage: bash .github/last-green.sh <owner/repo> <workflow file> <branch>
#
# Prints the commit of the workflow's last green push run on the branch, or
# nothing when there is none (HA-4226). ci.yml measures a trunk push from it.
# A dropped or cancelled run is not green.
#
# Exits 1, with nothing on standard output, when gh fails or answers something
# that is not a commit. A failing `gh api` writes the error body to standard
# output, even with --jq, so what it said goes to standard error.
set -euo pipefail

if [ "$#" -ne 3 ]; then
  echo "usage: last-green.sh <owner/repo> <workflow file> <branch>" >&2
  exit 2
fi

if ! answer=$(gh api "repos/$1/actions/workflows/$2/runs?branch=$3&event=push&status=success&per_page=1" --jq '.workflow_runs[0].head_sha // empty'); then
  echo "last-green.sh: gh could not list the runs of $2: $answer" >&2
  exit 1
fi

[ -n "$answer" ] || exit 0

if [[ ! "$answer" =~ ^[0-9a-f]{40}$ ]]; then
  echo "last-green.sh: not a commit: $answer" >&2
  exit 1
fi

printf '%s\n' "$answer"

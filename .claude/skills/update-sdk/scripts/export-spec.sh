#!/usr/bin/env bash
# Export the SDK OpenAPI spec from hiro-ai-api's newest branch, report what changed against
# this repo's openapi.json, then replace it. Usage: export-spec.sh [staging|main]
set -euo pipefail

sdk=$(cd "$(dirname "$0")/../../../.." && pwd)
api=${HIRO_API_DIR:-$sdk/../hiro-ai-api}
branch=${1:-}
for p in python python3; do
  "$p" -c 'import sys; sys.exit(sys.version_info < (3, 8))' 2>/dev/null && py=$p && break
done

git -C "$api" fetch -q origin staging main
if [ -z "$branch" ]; then
  # The newest tip is the source: staging today, main if the API maintainers move to it.
  staging=$(git -C "$api" log -1 --format=%ct origin/staging)
  main=$(git -C "$api" log -1 --format=%ct origin/main)
  if [ "$staging" -ge "$main" ]; then branch=staging; else branch=main; fi
fi

wt="$api-sdk-export-$$"
out="$wt.json"
git -C "$api" worktree add -q --detach "$wt" "origin/$branch"
# `git worktree remove` fails on some Windows checkouts; deleting and pruning always works.
trap 'rm -rf "$wt" "$out"; git -C "$api" worktree prune' EXIT
echo "Source: $branch $(git -C "$wt" log -1 --format='%h %cd %s' --date=short)"

# The API imports the Linux-only `resource` module, so on Windows the export runs inside WSL.
export GH_TOKEN=${GH_TOKEN:-$(gh auth token)}
run=$(cd "$(dirname "$0")" && pwd)/run-export.sh
if command -v wsl.exe >/dev/null 2>&1; then
  export WT=$(cygpath -w "$wt") OUT=$(cygpath -w "$out") RUN=$(cygpath -w "$run")
  WSLENV=GH_TOKEN/u:WT/p:OUT/p:RUN/p wsl.exe bash -lc 'bash "$RUN"'
else
  WT=$wt OUT=$out bash "$run"
fi

"$py" "$(dirname "$0")/diff-spec.py" "$sdk" "$out"
cp "$out" "$sdk/openapi.json"

#!/usr/bin/env bash
# The hiro-ai-api export itself; export-spec.sh runs it (inside WSL on Windows) with WT, OUT
# and GH_TOKEN set.
# --all-extras: the app imports langchain. PYTHONPATH=.: the export loads
# tests/test_sdk_coverage.py, which imports tests.monorepo. GH_TOKEN: the private
# hiro-agent-sdk dependency; it is passed in the environment only, never written to disk.
set -euo pipefail
cd "$WT"
export GIT_CONFIG_COUNT=1
export GIT_CONFIG_KEY_0="url.https://x-access-token:${GH_TOKEN}@github.com/.insteadOf"
export GIT_CONFIG_VALUE_0=https://github.com/
export UV_LINK_MODE=copy
export UV_PROJECT_ENVIRONMENT="$HOME/.hiro-sdk-export-venv"
export PYTHONPATH=.
uv run --all-extras python scripts/export_sdk_openapi.py --output "$OUT"

#!/bin/bash
# Pinned OSWorld checkout and isolated Python environment. No VM or paid calls.
set -euo pipefail
cd "$(dirname "$0")/../.."
root="$PWD"
path="$root/.build/benchmark/osworld"
mkdir -p "$(dirname "$path")"
if [[ ! -d "$path/.git" ]]; then
    git clone --depth=1 --branch osworld-v2.1 https://github.com/xlang-ai/OSWorld-V2.git "$path"
fi
cd "$path"
[[ "$(git rev-parse HEAD)" == 3d778a3c9a34a079316f70df023b166700445792 ]] || { echo 'Unexpected OSWorld checkout' >&2; exit 1; }
uv sync --frozen --python 3.12
uv pip install --python .venv/bin/python pytest==8.4.2
.venv/bin/python -m pytest -q tests/test_benchmark_v21.py
cd "$root"
"$path/.venv/bin/python" -m pytest -q scripts/osworld/test_bench.py
if [[ "$(uname)" == Darwin ]]; then
    env -u AURAFALL_OSWORLD_DIR swift test -j 4 --filter osworldGuestBridge
    "$path/.venv/bin/python" scripts/osworld/smoke.py
fi
"$path/.venv/bin/python" scripts/osworld/bench.py status

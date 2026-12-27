# Aurafall on OSWorld 2.1

The [runner](../scripts/osworld/bench.py) uses the [official release](https://github.com/xlang-ai/OSWorld-V2/tree/osworld-v2.1) at `3d778a3c9a34a079316f70df023b166700445792`. The full split contains 108 tasks. The offline subset contains 82 and still requires gated data and a VM. Only compare scores from the same split, task IDs, step budget, provider and display settings.

## What runs

The [Swift test bridge](../Tests/AurafallTests/OSWorldTests.swift) starts Aurafall's Agent, local MCP server and Claude Code with the Sonnet or Opus preset. It forwards GUI tools to OSWorld's Ubuntu guest through the existing test hook. The agent receives guest screenshots, instructions and simulator replies. It gets no task source, evaluator logic or solution files through the bridge. The separate [reference agents](../scripts/osworld/reference.py) call an OpenAI or Anthropic model with the same screenshot format and guest actions. All use 1920×1080, structured computer_13 actions and the upstream evaluation loop.

This measures Aurafall's planner with a guest adapter. Native macOS accessibility, direct app launching, local Session shortcuts, voice, live frames and local pointer timing are outside its scope. The references are custom screenshot agents. Their scores cannot be attributed to Skydive, Claude's desktop app or a vendor's published setup. The Swift presets resolve Claude aliases through the local CLI. Record the actual versions and settings used on the day of the run.

## Check the installation

Run from the project root. This Mac already has the checkout in `.build/benchmark/osworld` with a dedicated Python 3.12 environment. To recreate it after a clean or on a new host, run `scripts/osworld/setup.sh` with Git and uv installed. On Mac, use the project's Swift toolchain.

```sh
scripts/osworld/osworld status
scripts/osworld/osworld smoke
```

The smoke check passes two synthetic frames through the official single-task loop, verifies the Swift guest click and checks trajectory and score persistence with a fixed dummy evaluator. It needs no model, VM or account. It produces no benchmark score.

## Prepare the benchmark host

1. On a dedicated x86-64 Linux machine with Docker and KVM, copy the project including scripts/osworld and run the setup script. The [pinned VM archive](https://raw.githubusercontent.com/xlang-ai/OSWorld-V2/osworld-v2.1/benchmark_releases/osworld-v2.1.json) alone is 14.9 GB. Allow additional space for extraction, assets, recordings and per-task screenshots. Alternatively use an authorized AWS setup in us-east-1 with the [upstream provider requirements](https://github.com/xlang-ai/OSWorld-V2/blob/osworld-v2.1/docs/PROVIDER_SETUP.md). The AWS runner starts billable resources. Check termination and volumes after a run.
2. Accept the [task](https://huggingface.co/datasets/xlangai/osworld_v2_tasks) and [asset](https://huggingface.co/datasets/xlangai/osworld_v2_assets_gated) agreements under your own account. On the host, run the following commands. Use a fresh data directory for this release. Keep the gated files private.

```sh
.build/benchmark/osworld/.venv/bin/hf auth login
scripts/osworld/osworld download tasks
scripts/osworld/osworld download assets
scripts/osworld/osworld status
```

3. For tasks using mocked websites, set `WEBSITE_HOST_SUFFIX` to your [OSWorld-web deployment](https://github.com/Task-Web/OSWorld-web/tree/osworld-v2.1). Configure `GITLAB_URL` and `GITLAB_PRIVATE_TOKEN` for [GitLab](https://github.com/Task-Web/gitlab) tasks. Check any task-specific simulator model requirements, including `OSWORLD_USER_SIM_API_KEY`. Keep deployment and simulator settings fixed.
4. On the Mac, ensure Claude Code is signed in and the test build is current. The Linux runner can use an existing authorized SSH connection to the Mac. Set `MAC_WORKER` to a command such as `ssh -T -o BatchMode=yes mac-host python3 /absolute/project/scripts/osworld/bridge.py`. The remote shell must find Swift and Claude, and stdout must be reserved for JSON. Test this path from Linux with `scripts/osworld/osworld smoke ssh -T -o BatchMode=yes mac-host python3 /absolute/project/scripts/osworld/bridge.py`. For AWS from the Mac, omit `--worker` and substitute `--provider aws`.
5. For reference runs, configure the relevant `OPENAI_API_KEY` or `ANTHROPIC_API_KEY` through the host's secret manager. Set `OPENAI_MODEL` or `ANTHROPIC_MODEL` to an available vision-capable model ID. Real runs send benchmark content and screenshots to the chosen provider and can incur usage charges. Keep credentials out of the guest, output folders and shell history.

## One matched task

Start with one trial per agent. The runner verifies task files against the release hashes before loading them. A remote Mac worker needs an absolute path because the runner changes into the OSWorld checkout.

```sh
runner=scripts/osworld/osworld
"$runner" run --provider docker --tasks 001 --agent aurafall:sonnet \
  --worker "${MAC_WORKER:?set MAC_WORKER}" --output build/001-aurafall
"$runner" run --provider docker --tasks 001 --agent "openai:${OPENAI_MODEL:?set OPENAI_MODEL}" \
  --output build/001-openai
"$runner" run --provider docker --tasks 001 --agent "anthropic:${ANTHROPIC_MODEL:?set ANTHROPIC_MODEL}" \
  --output build/001-anthropic
"$runner" compare build/001-aurafall build/001-openai
"$runner" compare build/001-aurafall build/001-anthropic
```

For Opus use `--agent aurafall:opus` and a separate output directory. To scale up, omit `--tasks 001` and set `--split offline` or `--split full` identically for each agent with fresh output folders. The default limit is 100 prediction steps per phase. Some predictions such as a drag require two guest actions. To resume interrupted runs, repeat the same command. Only completed metrics are reused. Start a new output folder after any code, backend, model or simulator change.

The report shows per-task partial scores, mean partial credit, percentage-point difference and win/tie/loss counts. It refuses incomplete pairs and unequal configurations. Wall times include environment reset, the official startup wait, model and worker startup, network transit and scoring. They cannot measure visual reaction time. Task metrics also store call counts and reported tokens. Aurafall only supplies token totals on completed phases, and provider accounting differs. Avoid interpreting these fields as a matched cost comparison.

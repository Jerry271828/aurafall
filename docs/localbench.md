# Local desktop benchmark

Run eight short synthetic tasks in an isolated headless Chromium workspace on a Mac. No VM, gated datasets, microphone, or personal documents are required. The model sees screenshots and the task instruction. Playwright sends its actions to a fresh browser context per trial with networking disabled. The model clients themselves need internet access and send simulated screenshots and text to the selected provider. Live runs consume provider quota and may incur charges.

## Run

This uses the existing Swift guest bridge and Python environment. On a fresh checkout run `scripts/osworld/setup.sh` and `.build/benchmark/osworld/.venv/bin/python -m playwright install chromium` once. The Mac launcher can also reuse an existing Playwright headless shell. Set `LOCALBENCH_CHROMIUM` for a specific executable. After changing Swift code, rebuild the bridge with `swift test --filter osworldGuestBridge`. The test is gated and only executes when a worker supplies its frame directory.

From the project root, run these checks without model calls.

```sh
scripts/localbench/run
.build/benchmark/osworld/.venv/bin/python -m pytest -q scripts/localbench
```

For a live comparison, sign in to Claude Code, choose an unused output folder and run the following.

```sh
scripts/localbench/run --agents aurafall:sonnet claude:sonnet --seed 17 --steps 8 --out build/local-pair
open build/local-pair/report.html
```

To limit usage, add `--tasks research files`. Try another seed to change the supplier order, code and invoice numbers. Other adapters include `aurafall:opus`, `claude:opus`, `openai:MODEL_ID` and `anthropic:MODEL_ID`. The last two require the corresponding API key and a vision-capable model. Keep credentials out of the command line. Compare only trials using the same task list, fixture, screen, step limit and seed.

## Interpret results

Each trial starts at 1024 × 680. The first committed choice or save is final. The evaluator checks the resulting event and exact saved text, even when the agent uses its final step to finish the task. Saying “done” without completing the task earns zero. One step is one adapter prediction, including waits, questions and completion. The guest adapter can internally retry malformed actions. A confirmation request receives a fixed refusal. Runtime errors stop the comparison after that task. The report refuses incomplete pairs.

The eight tasks cover offer comparison, document revision, an order total, file selection, a Mail-to-Notes transfer, an upgrade popup, exact dictation and cancellation. They use browser simulations. Voice cases present text, and the interruption appears after a click. They measure neither speech recognition nor real-time interruption latency. The file and transfer scenarios never operate on native apps. Scores do not transfer to OSWorld or any public leaderboard.

The Aurafall planner stays active for a whole task. The Claude reference runs a tool-free CLI invocation per decision with the last few actions and one image. The API adapters use their own client libraries. Wall times include model, network and process overhead. They compare complete setups and cannot isolate model speed. Token totals cover only mutually reported tasks, can include cached input and depend on provider conventions. Unfinished Aurafall trials have unknown token usage. Use multiple seeds and repeat runs before drawing performance conclusions.

`config.json` records the conditions and fixture hash. `results.json` records outcomes, timing, reported tokens and action traces. Regenerate the standalone HTML with `python3 scripts/localbench/report.py build/local-pair`. Review generated text before sharing.

### Check the effect of memory

The default Claude reference has access to action history and the current screenshot. Its prior screenshots disappear when it switches views. The optional `claude-notes` variant explicitly prompts the model to include a short note with each action. The next request sees this note in the same action history. This changes the prompt, so record these trials separately.

```sh
scripts/localbench/run --agents aurafall:sonnet claude-notes:sonnet claude-notes:opus --tasks handoff --steps 8 --out build/local-memory
```

### First local run

The Mac pilot used the Aurafall debug bridge from checkout `270e96a`, Claude Code 2.1.358, Chromium 159.0.8154.6, seed 17 and eight steps. Each setup ran once per task. Aurafall requested the Sonnet alias. The reference reported Claude Sonnet 5.6.

| Setup | Correct final states | Total seconds | Steps | Tokens on seven matched tasks |
|---|---:|---:|---:|---:|
| Aurafall with Sonnet | 8/8 | 56.05 | 34 | 263,405 |
| Standalone Sonnet | 7/8 | 156.35 | 36 | 407,644 |

Aurafall saved the correct code in the transfer task and reached the step cap before returning done. Its token count was unavailable for that task. The standalone reference switched between Mail and Notes repeatedly without saving. In the separate transfer-only trial, both Sonnet 5.6 and Opus 5.6 succeeded in six steps when prompted to retain a note, and Aurafall again saved the code within eight steps. The two runs overlapped briefly, and the second Aurafall process waited for SwiftPM. Treat all timings as observations of these configurations under local load.

## The randomized 100-task suite

`scripts/localbench/run --hundred --seed 17` exercises the scorer offline with a correct, wrong and untouched state for each case. The seed fixes ten variants each of offers, document editing, invoice math, file choice, code transfer, popups, dictation, interruption, calendars and inventory. These are repeated variations on ten templates. They do not represent 100 independent desktop skills.

The live commands below consume account quota. The shell unsets the Anthropic API key for these signed-in CLI runs. Start with one task such as `--tasks files-10` to estimate usage. Keep the same seed, build, adapter, model versions and limit for each agent.

```sh
env -u ANTHROPIC_API_KEY scripts/localbench/run --hundred --steps 10 --agents aurafall:sonnet --out build/test-aura
env -u ANTHROPIC_API_KEY scripts/localbench/run --hundred --steps 10 --agents claude-plan:sonnet --out build/test-sonnet
env -u ANTHROPIC_API_KEY scripts/localbench/run --hundred --steps 10 --agents claude-plan:opus --out build/test-opus
scripts/localbench/run --hundred --steps 10 --agents codex:gpt-6.3-astra --out build/test-gpt
python3 scripts/localbench/compare.py build/test-{aura,sonnet,opus,gpt} --out build/test-comparison
open build/test-comparison/report.html
```

Repeat a command with `--resume` to retry interrupted rows in its original directory. Completed successes and misses are both retained. The comparison rejects different fixtures, keyboard mappings, task sets, browsers, step budgets, duplicate agents and unfinished runs. The runner does not pin provider aliases or hash Swift binaries. Always start a new folder after changing the model, agent logic or build.

The CLI planners can queue a short plan and retain notes across screenshots. One step consumes one predicted tool or a queued action, including waits and termination. Queued actions use no model call. Aurafall uses a separate Swift process and MCP session for each task. Its guest prompt and tool catalog are restricted to simulator capabilities. The Mac app retains its complete tool list. The references use their own CLI sessions, prompts, reasoning settings and startup costs. Model time and account cost cannot be inferred from the wall clock or cached token totals.

For Gemini, use a single explicit task and one model such as `--agents gemini:gemini-helium-low --tasks stock-04`. The Antigravity CLI reads a temporary screenshot using its file viewer. Each decision can consume a large fraction of weekly quota. Check `agy usage` before launching. No Gemini trials run as part of the offline checks.

On macOS, version 2 translates Linux Ctrl+Left and Ctrl+Right to Option for word navigation. Resuming a version 1 manifest preserves the original mapping. To audit affected traces in a combined 100-case report offline, run the following commands. The replay reuses recorded actions even if a corrected screenshot would have led to a different model choice. It never updates live scores.

```sh
.build/benchmark/osworld/.venv/bin/python scripts/localbench/replay.py build/test-comparison
python3 scripts/localbench/report.py build/test-comparison
```

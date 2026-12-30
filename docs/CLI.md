# Command reference

Every subcommand and every flag `telekinesis` accepts. The one-shot verbs have
their own guide in [HEADLESS-CLI.md](HEADLESS-CLI.md) — this page is the
complete surface, including the developer-facing commands that only ever
appeared as scattered examples before.

`telekinesis --help` prints a summary of this page and exits 0; `--version`
prints the version. `--help` is also honoured **after a subcommand** —
`serve --help`, `probe --help`, `repl --help`, `doctor --help` all print it rather
than starting a server or a session.

The one exception is a **one-shot verb**, which owns its own arguments:
`telekinesis launch app.exe --help` forwards `--help` to the launched program, and
`telekinesis apps --help` still runs the verb. Those lines carry operands that must
never be hijacked.

On every other line a help word wins **unless it sits in a flag's value
position** — a help word directly after a flag is that flag's value, not a
request for help. So `assert --name help` really asserts on a control named
"help", and `probe --type "--help"` types that literal string.

The exception is a flag that takes no value (`--enable-actions`, `--read-only`,
`--dry-run`, …), where `serve --enable-actions --help` is genuinely asking for
help.

That rule exists because getting it wrong was not hypothetical: `assert` is the
0/1 CI probe, `--name` is a substring query, and `assert --role Button --name help`
is an ordinary assertion. Treating it as a help request made a failing CI gate
exit 0 silently.

Accepted spellings, in both positions: `--help`, `-h`, `-?`, `/?`, `help`.
For version: `--version`, `-v` (first argument only).

## How arguments are dispatched

Order matters, and it is not a conventional parser:

1. A **one-shot verb** as the *first* argument wins
   (`apps tree find read focused snapshot window check events click click-at invoke set-text type press take-back launch`).
   Matching the first argument only means an operand that happens to read
   `probe` is never hijacked.
2. Then `probe` and `repl` are matched **anywhere in the argument list**
   (`args.Contains`), so `telekinesis --enable-actions probe` works.
3. Then `run`, `pilot`, `pilot-eval`, `assert` and `serve` are matched as the
   *first* argument only.
4. Then `doctor`, `memory` and `setup` are matched **anywhere**.
5. Anything left is the **stdio MCP server**.

The `Contains`-matched steps (2 and 4) are the trap, and **putting the
subcommand first does not save you** — step 2 runs before `run`/`pilot`/`assert`/
`serve` are even considered:

```
telekinesis pilot probe --app pid:1     # runs PROBE, not pilot — "probe" was the goal
telekinesis run probe                   # runs PROBE, not the scenario file
```

The real rule: **no bare operand anywhere on the line may equal `probe`, `repl`,
`doctor`, `memory` or `setup`.** If one must (a pilot goal, a file name), pass it
after `--` where the one-shot verbs are concerned, or rename it — those five
tokens are matched positionally-agnostically and will win.

| Exit code | Meaning |
|---|---|
| `0` | success (or, for `assert`, the condition held) |
| `1` | failed — not ready, no match, connect error |
| `2` | usage error, or an action refused for want of `--enable-actions` |

## The safety gate

`--enable-actions` is required by every path that can change the machine, and it
is checked per-invocation. The one exception is the **stdio MCP server**, which
is full-power by default; `--read-only` is how you take actions away there. See
[REMOTE.md](REMOTE.md#the-safety-gate).

Because stdio defaults dangerous, a near-miss of `--read-only` (`--readonly`,
`--read_only`, `--read.only`, `-read-only`, `/read-only`, `--READ-ONLY`,
`--read-only=false`, or an em-dashed paste) makes the server **refuse to start**
with exit 2 rather than silently run with actions enabled
([#52](https://github.com/egarim/telekinesis/issues/52)). Unrelated arguments —
including the .NET host's own `--environment` and `--Logging:*` — pass through
untouched.

---

## `telekinesis --help` / `--version`

```
telekinesis --help          # summary of this page, exit 0
telekinesis --version       # e.g. "telekinesis 0.9.0"
```

The help text lists the subcommands and one-shot verbs and points back here; it
is deliberately not a second copy of this reference, because two copies drift.

## `telekinesis` — stdio MCP server

```
telekinesis [--read-only]
```

The default. Speaks MCP over stdin/stdout; nothing listens on the network. With
`--read-only`, action tools are not registered at all.

## One-shot verbs

```
telekinesis apps | tree | find | read | focused | snapshot | window | events   # perception
telekinesis launch | click | click-at | invoke | set-text | type | press | take-back
```

Every action verb needs `--enable-actions`. Operands are positional, in order —
`set-text "<query>" "<text>"` is two. `take-back "<typed>" ["<or this>"…]` deletes the letters right before the
cursor of the focused field, only when they are exactly one of these; otherwise it touches nothing. With `--check` it only says whether they are there (Linux only so far).

| Flag | Applies to | Default | Effect |
|---|---|---|---|
| `--app <id>` | `tree` `find` `read` `snapshot` `click` `invoke` `set-text` | focused app | scope to one application (`pid:N`) |
| `--depth N` | `tree` | **3** | tree depth |
| `--scope window\|page\|chrome` | `find` | `window` | restrict to page content or browser UI ([BROWSERS.md](BROWSERS.md#the-three-rules)) |
| `--button left\|middle\|right` | `click` only | `left` | pointer button; anything else exits 2. `click-at` is always a left click |
| `--action <name>` | `invoke` | native default | `invoke`, `expand`, `collapse`, `toggle`, `select` |
| `--enable-actions` | every action verb | — | required, per invocation |

Two parsing rules:

- **`--` ends flag parsing.** Everything after it is a verbatim operand. Use it
  when an operand would otherwise look like a flag.
- **`launch` forwards everything verbatim** (minus `--enable-actions`) so the
  launched program's own flags survive. Other verbs strip the value-taking flags
  above and their values.

Query syntax (`"Save"`, `"Button:Save"`), the Windows session-0 relay and its
limits, and worked SSH examples: [HEADLESS-CLI.md](HEADLESS-CLI.md).

## `telekinesis probe` — exercise the backend from a terminal

The backend-validation and X-ray tool. Connects, runs one thing, exits. No MCP
client involved.

```
telekinesis probe [--app <id>] [--find "<name>"] [--depth N] [flags]
```

| Flag | Effect |
|---|---|
| *(none)* | list applications |
| `--app <id>` | scope to one application (`pid:1234`) |
| `--depth N` | tree depth (default **2**) |
| `--find "<name>"` | semantic search |
| `--click "<name>"` | native invoke — needs `--enable-actions` |
| `--set-text "<text>"` | set a field's text and read it back — needs `--enable-actions` |
| `--set-value <number>` | set a range/slider value; **requires `--find`** to pick the target |
| `--type "<text>"` | type into the focused element — needs `--enable-actions` |
| `--keys "ctrl+s"` | send a key chord — needs `--enable-actions` |
| `--click-at "x,y"` | click absolute screen coordinates — needs `--enable-actions` |
| `--screenshot <file>` | capture the screen (or `--region`) to a PNG |
| `--parse` | run the screen through the OmniParser sidecar and print elements ([VISION.md](VISION.md)) |
| `--region "x,y,w,h"` | restrict `--screenshot` / `--parse` to a rectangle |
| `--overlay` | draw live labeled boxes over an app; **requires `--app`** ([XRAY-OVERLAY.md](XRAY-OVERLAY.md)) |
| `--for N` | seconds to keep `--overlay` up |
| `--recall` | show what perceptual memory has learned; **requires `--app`** |
| `--show` | with `--recall`, render the remembered targets |
| `--enable-actions` | required by every acting flag above |

Precedence when several are given: `--overlay`, then `--recall`, then
`--screenshot`, then `--parse`, then `--click-at`, then the tree/find/action
dispatch.

## `telekinesis repl` — persistent interactive session

```
telekinesis repl [--enable-actions]
```

Connects once, then reads commands from stdin and prints each command's elapsed
time. This is the honest way to measure action latency: a one-shot `probe` pays
process start, JIT and backend connect on every call, which drowns the
tens-of-milliseconds action itself.

| Command | Notes |
|---|---|
| `apps` | |
| `tree <app> [depth]` | depth default 3 |
| `find <app> <name>` | |
| `click <app> <name>` | needs `--enable-actions` |
| `expand <app> <name>` / `collapse` / `toggle` | needs `--enable-actions`; **not listed in the REPL's own banner** |
| `settext <app> <name> <text>` | needs `--enable-actions` |
| `setvalue <app> <name> <num>` | needs `--enable-actions` |
| `con-open [shell]` | console tier — see [CONSOLE.md](CONSOLE.md) |
| `con-write <id> <text>` | |
| `con-read <id>` | |
| `con-close <id>` | |
| `quit` / `exit` | |

Arguments are tokenized with quote support, so names with spaces work.

## `telekinesis run` — scripted scenarios

```
telekinesis run <scenario.json> [--enable-actions]
```

Executes a scripted, self-verifying demo with caption output and exits nonzero
on the first failure. File format and the shipped scenarios:
[SCENARIOS.md](SCENARIOS.md).

## `telekinesis assert` — boolean probe for CI

```
telekinesis assert [--role <Role>] [--name <name>] [--app <id>]
                   [--must-be visible|enabled|…] [--timeout-ms N]
```

Exit `0` when a matching element is found within the timeout, `1` otherwise.
`--timeout-ms` defaults to **3000**. Perception only — it never needs
`--enable-actions`, and it is available in every mode.

On Windows it relays into the console session exactly like the one-shot verbs
(see [HEADLESS-CLI.md](HEADLESS-CLI.md#the-windows-session-trap-and-the-relay)).

## `telekinesis pilot` — the model-driven UI brain

```
telekinesis pilot "<goal>" --app pid:N [--max-steps N] [--brain ollama|jev]
                  [--model name] [--brain-url url] [--dry-run] --enable-actions
```

A model plans one schema-constrained action per step over a compact candidate
list; every step is trace-logged. `--max-steps` defaults to **12**. `--dry-run`
plans without executing and is the only way to run it without
`--enable-actions`. Details: [PILOT.md](PILOT.md).

`--brain` selects the step policy and defaults to **`ollama`** (a local
Ollama-compatible model, which must be reachable). `jev` uses TypeSafe's
System-1 model instead and needs `TELEKINESIS_JEV_KEY`; it answers enumerated
questions rather than writing JSON, and **cannot perform the `type` verb** —
see [PILOT.md](PILOT.md#system-1-the-jev-brain).

```
telekinesis pilot-eval <trace.jsonl> [--brain ollama|jev] [--model name] [--brain-url url]
```

Replays a recorded trace through a brain without touching the UI and reports
agreement rate and latency (median, p95) — how you compare models without a
desktop.

## `telekinesis serve` — MCP over HTTP/SSE

```
telekinesis serve [--port N] [--enable-actions]
```

Binds **127.0.0.1 only**; there is intentionally no listen-on-all-interfaces
flag. Read-only unless `--enable-actions`. `--port` defaults to **3001**.

Two things worth knowing:

- **`--sse` is not a real flag.** Older examples write `serve --sse`; the code
  never looks for it, so plain `telekinesis serve` is the HTTP/SSE server and
  the `--sse` token is simply ignored. It is harmless, not required.
- **`--read-only` is not consulted here.** `serve` decides purely on
  `--enable-actions`, so `serve --read-only --enable-actions` serves *actions*.
  The default is already read-only; do not rely on `--read-only` to make it so.

Deployment posture: [REMOTE.md](REMOTE.md).

## `telekinesis doctor` — diagnose the environment

```
telekinesis doctor
```

Prints one line per check and exits `0` when ready, `1` otherwise. Reports the
backend and its checks, then — as advisory lines that never block readiness —
the OmniParser vision sidecar, the CDP tier and what answers at its endpoint,
every loaded provider plugin (external ones flagged `[!!]` because they run with
the server's full power), and each running browser with whether its page tree is
realized.

## `telekinesis memory` — perceptual memory

```
telekinesis memory                          # stats: cached parses, anchors, directory
telekinesis memory export --out <dir>       # dump as a training-ready dataset
```

`export` writes `dataset.jsonl` plus a `crops/` directory. See
[PERCEPTUAL-MEMORY.md](PERCEPTUAL-MEMORY.md).

## `telekinesis setup` — print platform setup steps

```
telekinesis setup
```

Prints the Linux udev rule for `/dev/uinput`, the accessibility-bus gsettings
command, and the macOS Accessibility permission step. Informational only — it
changes nothing.

## Environment variables

| Variable | Read by | Effect |
|---|---|---|
| `TELEKINESIS_ANDROID` | backend choice | `1` drives the only attached Android device through adb in place of this desktop; a serial picks one of several ([RUNNING-ON-ANDROID.md](RUNNING-ON-ANDROID.md)) |
| `TELEKINESIS_BRIDGE` | backend choice | A port on 127.0.0.1, or a full address: drives one app that describes itself there, in place of this desktop ([APP-BRIDGE.md](APP-BRIDGE.md)) |
| `TELEKINESIS_CDP` | CDP tier | `1` or `true` enables the browser DevTools tier ([BROWSERS.md](BROWSERS.md)) |
| `TELEKINESIS_CDP_PORT` | CDP tier | debugging port to attach to (default `9222`) |
| `TELEKINESIS_CONPTY` | console tier | `1` force-enables the experimental Windows ConPTY path ([CONSOLE.md](CONSOLE.md)) |
| `TELEKINESIS_SENTIORA` | console tier | `1` (exactly, like `TELEKINESIS_CONPTY`) selects the out-of-process Sentiora Terminal backend instead of the native PTY ([CONSOLE.md](CONSOLE.md#optional-backend-sentiora-terminal)) |
| `TELEKINESIS_SENTIORA_CMD` | console tier | explicit command line for the Sentiora runtime, e.g. `node /path/to/src/server.js` |
| `TELEKINESIS_SENTIORA_SERVER` | console tier | path to Sentiora's `server.js`, run under Node |
| `TELEKINESIS_SENTIORA_NODE` | console tier | Node executable for `TELEKINESIS_SENTIORA_SERVER` (default `node`) |
| `TELEKINESIS_CREDENTIAL_CMD` | `fill_credential` | host command that types the secret ([REMOTE.md](REMOTE.md#credentials--the-handoff-rule)) |
| `TELEKINESIS_SHOW_INTENT` | actions | `1` or `true` flashes each injected action's target before the input lands ([XRAY-OVERLAY.md](XRAY-OVERLAY.md)) |
| `TELEKINESIS_NO_RELAY` | Windows relay | `1` disables the console-session relay |
| `TELEKINESIS_RELAY_TIMEOUT` | Windows relay | relay timeout in seconds (default `60`) |
| `TELEKINESIS_OMNIPARSER_URL` | vision tier | OmniParser sidecar base URL ([VISION.md](VISION.md)) |
| `TELEKINESIS_LEARN` | perceptual memory | `1` or `true` records a perceptual anchor per action; opt-in because it costs a region capture each time ([PERCEPTUAL-MEMORY.md](PERCEPTUAL-MEMORY.md)) |
| `TELEKINESIS_MEMORY_DIR` | perceptual memory | overrides the store (default `%LOCALAPPDATA%/Telekinesis/perceptual-memory`) |
| `TELEKINESIS_BRAIN_URL` | `pilot` | Ollama-compatible endpoint ([PILOT.md](PILOT.md)) |
| `TELEKINESIS_BRAIN_MODEL` | `pilot` | default model name |
| `TELEKINESIS_JEV_KEY` | `pilot --brain jev` | TypeSafe API key; without it the brain refuses to start |
| `TELEKINESIS_JEV_URL` | `pilot --brain jev` | endpoint override (default `https://api.typesafe.ai/v1/systemone`) |
| `TELEKINESIS_JEV_MODEL` | `pilot --brain jev` | model name (default `jev-latest`) |
| `XDG_STATE_HOME` | audit log, pilot traces | overrides the state directory — both `telekinesis/audit.log` and the `pilot` trace files land under it |
| `SHELL` | `console_open` | the default shell on Linux/macOS (falls back to `/bin/sh`) |

That is the complete set — every `GetEnvironmentVariable` call in the tree.
Boolean-ish variables accept `1` or `true`; anything else reads as off.
The console tier's two backend switches (`TELEKINESIS_CONPTY`, `TELEKINESIS_SENTIORA`)
are stricter and accept only `1`. With no `TELEKINESIS_SENTIORA_*` variable set, the
Sentiora backend also consults `PATH` (and `PATHEXT` on Windows) for a
`sentiora-terminal` executable.

`TK_CRED_FIELD`, `TK_CRED_APP` and `TK_CRED_ELEMENT` are set *by* Telekinesis
for the credential provider it invokes — they are outputs, not settings.

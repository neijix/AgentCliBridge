# Changelog

The C# line on `main`, tagged `dotnet-v<semver>`. The Python line lives on the `python` branch
with its own `v*` tags; this file does not cover it.

## [dotnet-v0.12.2] — 2026-12-28

### Fixed
- `ModelRanking.ParseLeaderboard` reads the public leaderboard page in its new shape (`release.slug`, `outputSpeed`);
  it found no model in it, so `LeaderboardCache` without a key had no live figures.
- `ModelRanking.ParseLeaderboard`: a row whose label names no effort (`(persistent)`) no longer keeps the `high` figures
  from the row that states `high`.

## [dotnet-v0.12.1] — 2026-12-28

### Fixed
- `LeaderboardCache`: a reply that reaches `MaxBytes` is a failed fetch and the last good table is kept; it was cut at
  the cap and the truncated text could be cached as a good table.
- `ArtificialAnalysisApi.PageRequest` refuses a key that is not printable ASCII with an `ArgumentException` that does
  not name it; `LeaderboardCache` then reads the public page.

## [dotnet-v0.12.0] — 2026-12-28

### Added
- `LeaderboardCache` (public, `D3sk.AgentCli.Ranking`): fetches and caches the Artificial Analysis figures. With a
  key from the host's callback it reads the data API (at most once per 30 minutes, sooner when the key changed or
  `Expire` is called), else the public leaderboard page; the table is kept 6 hours in a file the host names, and a
  failed or empty fetch keeps the last good one. `Latest` never waits on the network, `RefreshAsync` reads again.
  The key is never stored or logged.

### Fixed
- `ModelCatalog` is safe to use from several threads: a host that listed its agents while a background `Refresh` ran
  could fail with `Operations that change non-concurrent collections must have exclusive access`, or get a list with
  models missing. A listing never waits for a CLI or the network, and a `Forget` during a fetch drops that fetch's
  answer.
- A blank `claudeGateway` means no gateway, as null does: with `""`, every `Refresh` forgot Claude Code's models and
  read its config again.

## [dotnet-v0.11.0] — 2026-12-23

### Added
- Claude Code offers the newest model of each family it knows (`claude-opus-5-6` the day it ships), without a
  library release: `ModelCatalog.Refresh` takes `claudeConfig`, the path of Claude Code's own `.claude.json`
  (`ClaudeConfigModels.ConfigPath`), and reads the models that file names (`additionalModelCostsCache`,
  `additionalModelOptionsCache`), newest per family, dated snapshots left out. They come after the curated list and the
  ones it lacks are flagged new. Read only when there is no gateway, again after an hour or `Forget`; null reads nothing.

## [dotnet-v0.10.1] — 2026-12-09

### Fixed
- A turn no longer hangs when the CLI writes more than a pipe holds before it reads a prompt longer than a pipe holds
  (Claude Code 2.1.340 writes its SessionStart hook events first; a resumed chat's prompt can be long). `ChildTurn` wrote
  the live prompt (and `ChildCommand.StdinText`) on the path that drains stdout, so both sides waited forever, a later
  message waited behind the prompt, and Stop could not end the CLI. The input is now written on its own, the tree is
  killed before the input closes on Stop, and closing the input never waits on a pending write.

## [dotnet-v0.10.0] — 2026-12-06

**Breaking for hosts.** The library no longer names any private tool: the host passes the names of its web
scout and of its local model server. A host that passed nothing before must now pass them, or it has no scout.

### Added
- `ScoutTool` (public record): the host's web scout. Its constructor takes, in order, the shell `command`,
  the `displayName` used in prompts and messages, the leftover `mcpServer` name, the `checkoutFolder` name, the Python
  `module`, the `folderEnv` and `socketEnv` variable names and the `keychainEntry` that holds the scout's key.
  It validates and throws `ArgumentException` otherwise: `command` is dot-separated non-empty labels of `[a-z0-9_-]`
  starting with a letter or digit (3 to 63 characters in all, it forms the `<command>.local` host label); `module`
  matches `^[a-z0-9][a-z0-9._-]*$`; `mcpServer` matches `^[a-z0-9][a-z0-9_-]*$` (Claude Code turns any other character of a
  server name into an underscore); `checkoutFolder` matches `^[A-Za-z0-9][A-Za-z0-9._-]*$`; `folderEnv` and `socketEnv`
  match `^[A-Z][A-Z0-9_]*$`; `displayName` and `keychainEntry` are non-blank text with no control or format character
  and no quote, backtick or backslash.
- `AgentTurnRequest.ScoutTool`: with no `WebScout`, it builds the default `ScoutPolicy`; a given `WebScout` arms with its own tool.
- `ScoutPolicy.Tool`: the tool the policy was built with.
- `MlxOptions.KeychainEntry`, `ServerName` and `SetupCommand` (required). Each is checked like the `ScoutTool` text values: non-blank, no control or format character, no quote, backtick or backslash (`ArgumentException`). The messages
  name them (no-key: keychain entry and setup command; refused key: setup command; not running: server name).

### Changed
- `ScoutPolicy`'s constructor takes a `ScoutTool` (first parameter). Its shim, allow/ask/deny rules, Off-mode MCP
  denials (`mcp__<server>__search|fetch`) and briefings come from the tool. The allow rules are added only when a
  checkout is found (no checkout, no web), and the risky-fetch denials and the security layer match the host's command anywhere in the line (fail closed: `$(cmd …)`, backticks, `bash -c "cmd …"`, any separator). The command must be at least 3 characters (`ArgumentException` otherwise); a longer command can still match inside another word, an accepted limitation.
- `ScoutPolicy.FetchUrl(command)` is an instance member (it reads the policy's tool); it was static.
- `ScoutLocator.DefaultCandidates`, `FindCheckout` and `Locate` take the `ScoutTool` as first parameter.
- `WebScoutClient`'s constructor takes the `ScoutTool` after the endpoint; the request's `Host` label is `<command>.local`.
- `TurnRecorder.Observe` returns `bool` (true when it logged a withheld fetch) instead of `void`. `InjectionGuard`
  and `SecurityLog` keep their public signatures; arming gives the guard and the recorder the armed policy's tool,
  overriding any a host-given one had.
- `MlxOptions.SocketPath` is `string?` and no longer has a default (not required): `MlxLink.ConnectAsync` throws `InvalidOperationException` naming it only when it is needed, that is with no `HttpsBase` on a platform with socket transport.
- Without a tool (no `ScoutTool`, no `WebScout`, `NoWebScout` false) no scout is armed, but a Claude turn still
  denies the native `WebSearch` and `WebFetch`; `NoWebScout = true` behaves as before. The name-independent checks
  (the generic `webscout` word, `--allow-risky`, downloaders) stay on, and the host's scout command is recognized too.
- Used directly (not through an armed turn), `InjectionGuard` and `TurnRecorder` only run the name-independent checks for the host's scout; arming sets it.
- The chat page, XML docs and messages say "the web scout" and "the local model server".

### Removed
- `IScoutKeySource.EntryName`: the keychain entry is the `ScoutTool`'s `KeychainEntry`.
- `ScoutLocator.CheckoutName`, `Module` and `SocketEnv`: they come from the `ScoutTool`.
- `ScoutPolicy.Command`: use `ScoutPolicy.Tool.Command`.
- `MlxOptions.KeychainEntry` and `KeychainAccount` constants and the default socket path: the host gives them. The host's `KeySource` owns the keychain account entirely; there is no replacement member for `KeychainAccount`.


## [dotnet-v0.9.0] — 2026-12-02

### Added
- `ScoutPolicy.FetchUrl(command)`: the url a plain web scout `fetch` command reads ("" when it is not one), the recognizer the security layer already used, for a host that shows the pages a turn read. Nothing changes for a host that does not call it.

## [dotnet-v0.8.0] — 2026-11-23

### Added
- `ChildRunOptions.WaitForBackgroundTasks` (on `AgentTurnRequest.Run`), off by default and for Claude turns only (another CLI
  ignores it): a Claude `result` that comes while the latest `background_tasks_changed` still lists a task (of any kind, a
  shell command too), or while a finished task's `task_notification` has not yet been taken up by the CLI (the follow-up it
  runs on that notice comes right after the `result`), failed or not, no longer ends the turn. No turn deadline starts and the CLI's stdin and the host's `TurnInput` stay open,
  so `Say` and `Answer` still reach the CLI; the CLI's own follow-up reply (text, tool events, its `result`) is part of the
  same turn, before `Completed`, its text after the first reply's with a paragraph break between them. A notice is counted per task: it waits for the reply that
  takes it (the CLI's echo of the notice inside a reply, or its follow-up's `result`, whose `origin.runId` names the task), never for an
  `init` or a reply to the user's message; a notice of a task that was never listed open, or that the model stopped itself
  (`status: stopped`), waits for nothing. The wait has three exits: a
  `result` with no task listed and no notice waiting (the turn then ends as before: grace, exit grace, tree kill); the CLI
  exiting by itself (the input closes with the turn; a task still holding the CLI's stdout is cut at the grace); the host
  cancelling the turn (the tree is killed and `OperationCanceledException` is thrown as before). There is no time limit once
  the list is empty and no bound on a failed `result` either: a host that wants one cancels the turn. The option takes
  effect through `AgentTurn`, not through `ChildTurn.RunAsync` alone. `CLAUDE_CODE_PRINT_BG_WAIT_CEILING_MS` stays `0`. Nothing changes for a host that does not ask.

## [dotnet-v0.7.0] — 2026-11-17

### Added
- `ArtificialAnalysisApi`: the Artificial Analysis data API v2 model list (`/api/v2/language/models/free`,
  any key tier). `PageRequest(apiKey, page)` builds an authenticated GET; `ReadAll(fetchPage)` reads every
  page (at most `MaxPages`) into one `MetricsTable`. The host owns the transport and the key, and credits
  Artificial Analysis where it shows the figures. It rates models the leaderboard page leaves out
  (Beam 1.0, GLM-5.3-Flash, Nemotron 3.5 Super VL, DeepSeek V4.1 Flash 1017, ...).
- `ModelRanking.ParseLeaderboard` also reads one API v2 page (`{"data": [...]}`, the index under
  `evaluations`, the speed under `performance`).

### Changed
- The page files follow the Python line's `agent_cli_bridge/ui/` at rev `a379df29`: the components'
  buttons (`.acb-btn`) are styled once, in `palette.css`, instead of in both `chatbox.css` and
  `settings.css`; `stream.js` keeps its names private in a block instead of a wrapper function.
  A host that shows the chat box or Settings › Models / Agents already loads `palette.css`.

## [dotnet-v0.5.0] — 2026-11-15

### Added
- The package carries the 19 web page files (`chatbox.css`, `components.js`, `composer.js`, ... `stream.js`),
  byte-identical to the Python line's `agent_cli_bridge/ui/` at rev `8ed5e7c`. A project referencing
  the package finds them as files under `acb/` in its build and publish output
  (`buildTransitive/D3sk.AgentCli.targets`; `<CopyAgentCliPageFiles>false</CopyAgentCliPageFiles>` opts out).
- The UI tests (`tests/ui/*.test.cjs`, run against `src/D3sk.AgentCli/ui`) and a `node --test` step in `check.sh` / `check.ps1`.

### Changed
- Claude Code's curated list includes `claude-fable-5-2` (Fable 5.2); the `fable` alias maps to that family for ranking and effort. Cursor's shortlist includes `claude-fable-5-2-high`.

## [dotnet-v0.4.0] — 2026-11-14

### Added
- `ClaudeGateway.Url(home, env)` and `ClaudeGateway.Headers(home, env)`: the company gateway a Claude
  home talks to and the headers Claude Code sends it (`GatewayHeaders`, an ordered, case-insensitive
  map; the token or API key replaces a custom header of the same name).
- `ClaudeAccountKind.Of(home, env)`: which account a Claude home runs on — `personal` or `work`
  (gateway, cloud provider, Team/Enterprise) — with a short detail.
- `CatalogIo.FetchJson(url, headers)` and a `ModelCatalog` constructor whose fetch takes the headers.

### Changed
- `ModelCatalog.Refresh` takes an optional `claudeGatewayHeaders`. They are sent only over https;
  a plain-http gateway, loopback included, is read without credentials as before. Source-compatible;
  a consumer built against 0.3.0 must recompile.

### Fixed
- A Claude gateway that never answers no longer throws out of `ModelCatalog.Refresh`: it counts as
  unreachable and is asked again a minute later.
- A gateway header value that is not ASCII is refused before the request (a catalog failure, retried
  later) instead of failing as an unreachable network.
- A leading `~` in `CLAUDE_CONFIG_DIR` is the given home, as Python `expanduser` reads it.

## [dotnet-v0.3.0] — 2026-11-13

### Changed
- The local model client names the local model server: a keychain entry, a user-only socket, and messages
  that say its setup command (since 0.10.0 the host gives all of them, see `MlxOptions`).
- Antigravity: the auto and don't-ask modes run `--mode auto` (accept-edits still asked before a
  terminal command, which print mode soft-denied).
- The publish workflow also targets nuget.org, by Trusted Publishing (no stored key).

## [dotnet-v0.2.0] — 2026-11-07

### Added
- `Notice(Text, Kind)` stream event: a display-only note for the person watching, never part of the
  reply and never saved. Wire frame `notice` (`message`, optional `notice_kind`).
- `MlxChat` yields a `Notice` ("Loading {model}…", kind `loading`) when the server has not begun
  answering within `MlxOptions.LoadNoticeDelay` (default 2 s). Additive: no existing event changes.

## [dotnet-v0.1.0] — 2026-11-04

First release of `D3sk.AgentCli`, the C# port of AgentCliBridge's CLI runner.

### Added
- Child turn runner: spawn with a given environment only, line streaming, result grace, timeout,
  process-tree kill, stderr tail; host-built child environment with prefix drops and shims.
- Agent specs, argv and stdout parsers for Claude Code, Cursor Agent, Gemini CLI, Antigravity,
  Copilot, Grok and OpenCode, equal to the Python line's frozen `v0.3.0` stream captures.
- Agent registry, availability rules and one run-a-turn entry returning the event stream.
- Live control: approvals, AskUserQuestion answers, mode switches and input while running.
- Injection guard with a stop event and a private security log.
- Claude accounts, per-CLI sign-in flows and the auth-expired signal.
- CLI status (installed and newest versions), install, update and uninstall through saved
  vendor installers.
- Model catalog (lists, merge, cache, TTLs, effort flags) and ranking with display names and prices.
- Web scout and local MLX clients over keyed user-only channels, never plain HTTP; Strata counts
  as a local model.

# Backlog

Deferred work for **Cirreum.Services.Wasm**. Items here are tracked but not yet ready
to ship — either because the cost outweighs the benefit in isolation, or
because they're waiting on a forcing function (a related change, a consumer
upgrade, a coordinated multi-repo rollout).

## How this file works

- Each item is a `###` heading so it can be linked to and parsed.
- Each item declares **`SemVer:`** (`Patch` | `Minor` | `Major` | `Unspecified`),
  **`Trigger:`** (the human-readable condition that will make it ready), and
  **`Noted:`** (the date the item was added). Write them one per line, with or
  without a leading `- ` bullet — both parse:

  ```markdown
  ### A short imperative title

  **SemVer:** Patch
  **Trigger:** What will make this ready.
  **Noted:** 2026-01-01

  What the work is and why it was deferred.
  ```
- The Cirreum DevOps release scripts (`PatchRelease`, `MinorRelease`,
  `MajorRelease`) surface items at-or-below the requested bump level so the
  operator can decide whether to fold them in before tagging.
- Items that ship: move from this file to `docs/CHANGELOG.md` under
  `[Unreleased]`. Items that grow into design discussions: promote to an ADR.

## Queued

### Instant session updates between tabs

**SemVer:** Minor
**Trigger:** an application using `Scope = Browser` needs a background tab to reflect another
tab's activity or expiry immediately — a warning that dismisses itself, for example.
**Noted:** 2026-11-29

With a shared session, a tab reads the stored record at its own checkpoints: when its timer
fires, when it is shown or focused, and when the user next touches it. Until then it shows what
it last knew. That is correct — no decision is made on stale data — but not immediate.

Making it immediate means listening for the browser's `storage` event (or a broadcast channel)
in the activity script and reporting it through `ISessionActivitySource` as a third signal,
handled as returning to the tab is: read the record, then evaluate.

### Start presence monitoring without a startup task in every application

**SemVer:** Minor
**Trigger:** The Infrastructure layer of the .NET 11 move.
**Noted:** 2026-12-19

`DefaultUserPresenceMonitor` is background work with its own loop, and nothing in the framework starts it. LapCast, CORR
Event Management and the demo each carry the same `StartPresenceMonitoring` startup task. Without it the presence never
updates, and nothing says why. Let the framework start the monitor when a presence service is configured. An interval of
`0` already means disabled, and starting twice is harmless, so the applications can delete their task when they like.

Two ways:

- A hosted service, which .NET 11 supports in the browser. It is the right concept, but `AddHostedService` registers a
  singleton, and the monitor, `IUserPresenceState` and `IUserState` are scoped. A scope of its own would update a presence
  state that no component sees. Find out first whether a hosted service can reach the scope of the application.
- A startup task in this package that starts the monitor. It runs in the scope of the application, and works on .NET 10.

# CLAUDE.md — Cirreum.Services.Wasm

Context for editing this repository. Read it before touching state, notification, or session
code — it records the traps, not the API.

For what this package *is* and what it registers, see [README.md](README.md). For what changed
and why, see [docs/CHANGELOG.md](docs/CHANGELOG.md).

---

## Namespace split: feature states versus machinery

Mirrors the split `Cirreum.Contracts` applies to the interfaces. Put a new type on the right side
of it:

| | Namespace | Files |
|---|---|---|
| **Feature states** — what an application consumes | `Cirreum` (project root) | `ActivityState`, `BrowserDocumentState`, `NotificationState`, `ThemeState` |
| **Machinery** — what state types are built on | `Cirreum.State` (`State/`) | `StateManager`, `StateContainer`, `PersistableStateContainer`, `RemoteState`, `StateBuilder`, the Memory/Session/Local containers, persistence and serialization helpers |

Feature states keep `using Cirreum.State;` because `ScopedNotificationState` — their base, and
machinery — correctly stayed behind. That is expected, not an oversight.

The rule of thumb: if an application injects it by name, it belongs at the root. If an application
only ever derives from or configures it, it belongs in `Cirreum.State`.

---

## Notification traps

### Synchronous by design

`StateManager` notifies subscribers **synchronously**. In Blazor WebAssembly, JavaScript runs on
the same thread as .NET, so synchronous JS interop costs nothing in task scheduling — the
synchronous path is load-bearing for performance here, not an oversight to be "fixed" with async.

### `NotifySubscribers` — which overload

```csharp
// Parameterless — resolves from DI. For external callers.
stateManager.NotifySubscribers<IThemeState>();

// Instance overload — inside OnStateHasChanged, always.
protected override void OnStateHasChanged() {
    stateManager.NotifySubscribers<IMyState>(this);   // pass `this`
}
```

**Always pass `this` inside `OnStateHasChanged`.** DI may not resolve the same instance that was
just mutated — especially under testing or non-singleton registration — so the parameterless
overload can notify subscribers about a *different* object than the one that changed.

### `CreateNotificationScope` — do not apply defensively

`ScopedNotificationState` lives in `Cirreum.Domain`; these rules govern the state types here that
build on it.

**Single mutation** → `NotifyStateChanged()`:

```csharp
public void SetValue(string value) {
    this._value = value;
    this.NotifyStateChanged();
}
```

**Multiple mutations in one method** → `CreateNotificationScope()`, which coalesces to a single
notification on exit:

```csharp
public void Reset() {
    using var _ = this.CreateNotificationScope();
    this._value = "";
    this._timestamp = null;
}
```

**Never wrap a single-mutation method in a scope "just in case."** It breaks callers who batch:

```csharp
using var _ = state.CreateNotificationScope();
state.SetA(a);
state.SetB(b);   // fires TWICE if SetA and SetB each open their own scope
```

The caller owns the batching decision. A method that mutates once should notify once.

---

## Session traps

### The clock decides, the timers only prompt

A session is three facts — the user id, the sign-in time, the last-activity time — and
`SessionClock.Read` turns those and the current time into a status. `SessionManager` holds the
facts and has one timer, which exists to *prompt* the next reading and carries no state of its
own. A browser stops running timers in a suspended tab, so anything that treats a timer firing as
"the status changed" or "there is still time" lets a session outlive its deadline.

- Never change the status except through `Evaluate`, `Expire`, or `StopSession`.
- Never extend without reading the clock first: activity that arrives after the deadline expires
  the session, it does not extend it.
- Schedule the timer to the next status change, measured from the facts, never for a fixed length.
- Read time through the injected `TimeProvider`, never `DateTimeOffset.UtcNow` or `new Timer`.
  The tests drive a manual clock that can move without firing timers; that is the case to cover.
- Wall-clock time is deliberate. It keeps counting while a machine sleeps, which a monotonic
  counter may not.

### Two limits, each with its own warning

`SessionOptions.Idle` and `SessionOptions.Absolute` are separate sealed types on purpose: they
are siblings, and the tracking flags belong to idle alone. Do not give them a shared base.

- A limit that is not configured is never reached. `SessionClock` treats its time left as
  unbounded; nothing branches on "which mode".
- Each limit warns inside its own period. In `Warning`, `Limit` and `TimeRemaining` describe the
  limit being warned of, which is not always the one that falls first.
- The next check is the earlier of: a limit being reached, and a limit that is not yet warning
  beginning to. Schedule on anything less and a warning that changes hands is missed.
- Activity ends an idle warning and never an absolute one. Activity that leaves the status
  unchanged is stored at the usual interval, not on every call.
- Idle is on unless set to `null`. Configuration cannot express that `null`; do not add a
  "disabled" flag or a zero-means-off value to make it expressible.

### A declared prompt

`BeginWarningPrompt()` makes passive activity — input and HTTP calls — stop answering an idle
warning while a prompt is showing. It is narrow on purpose.

- It applies only when the clock reads `Warning` for `Idle`. Under an absolute warning, and
  when `Active`, activity must keep counting, or a working user is signed out for idleness.
- `PassiveActivity` reads the clock rather than trusting the status, so a session past its
  deadline still expires on the next input.
- `ExtendSession()` and returning to the tab never go through it.

### Input and returning are different signals

`ISessionActivitySource` reports two things from the page, and `sessionActivityMonitor.ts` keeps
them apart: **input** (`OnActivity`) extends the session; **returning** to the tab — shown,
resumed, focused (`OnReturn`) — only reads the clock.

- Never route a return through `Touch` or `RecordActivity`. It would let switching tabs dismiss
  the warning, and it would skip the check whenever input tracking is off.
- The source starts with a session and stops when the session goes `Inactive`. It keeps running
  while `Expired`: with a shared store, a return is how an expired tab learns of a newer session.
- Input listeners are attached only when input can extend the session. Return listeners always.
- The script is private to this package. Nothing outside it loads or calls it.

### The stored record, and other tabs

The facts are kept in an `ISessionRecordStore` so a reload resumes the session. With
`Scope = Browser` the store is local storage and other tabs write it.

- **Read before deciding.** When the store is shared, this tab's facts may be stale. Anything that
  would expire or revive the session reads the record first (`RefreshAsync`).
- **The record can be behind too.** Activity is stored at intervals, and other tabs decide idle
  expiry from the record. `Evaluate` brings it up to date as the idle warning begins. Remove
  that and a background tab ends the session up to an interval early — just as the user answers
  the prompt.
- **Only a new session creates a record.** A write that finds the record gone, or another
  user's, stops: the user signed out in another tab. Putting the record back hands a finished
  session, or an expired marker, to the next sign-in.
- **Expired is final for a session.** A write never replaces an expired record of the same
  session with a live one; only a newer `StartedAt` does.
- **`StartedAt` orders sessions; `SignedInAt` measures the absolute limit.** They differ once a
  session is continued after an idle expiry, which starts a session without a sign-in. Compare
  records by `StartedAt`. Never reset `SignedInAt` on a continue, and never allow one once the
  absolute limit has been reached.
- **A republished user is not a sign-in.** `IUserState` is published again on token renewal and
  profile enrichment. The same user id on a session that is not `Inactive` changes nothing.
- **Unauthenticated clears the record.** The client publishes an unauthenticated user when
  authentication settles as anonymous and on sign-out. Without that clear, the next sign-in in the
  same tab would resume a stale or expired session.
- **Storage is asynchronous and the public methods are not.** Store calls are started and
  observed, never awaited by a caller. `_generation` identifies the session a continuation
  belongs to; check it after every await and drop the continuation if it moved.
- **`ISessionManager` is registered by implementation type** so Startup finds it as
  `IAutoInitialize`. Do not turn that registration into a factory.
- **The session manager exists in every application, monitoring or not.** It implements
  `IAutoInitialize`, so the startup scan registers it whether or not `AddSessionMonitoring` was
  called. Anything its constructor takes must be registered by `AddCoreServices`, not only by
  `AddSessionMonitoring`. 2.0.0 shipped without that and no application without monitoring could
  start; `SessionManagerWithoutMonitoringTests` covers it.

---

## StateManager implementation notes

- One subscriber dictionary, `_subscribers`, holding `Action<TState>` delegates
- Version-tracked caching for subscriber-list retrieval
- Source-generated logging via `[LoggerMessage]` in the nested `static partial class Log`

---

## Cross-package boundaries

| Concern | Lives in |
|---|---|
| `IApplicationState` | `Cirreum.Kernel` |
| `IStateManager`, the feature state contracts | `Cirreum.Contracts` |
| `ScopedNotificationState` | `Cirreum.Domain` |
| `CommonClaimsPrincipalFactory` | `Cirreum.Runtime.Wasm` |
| `MsalClaimsPrincipalFactory` / `OidcClaimsPrincipalFactory` | `Cirreum.Runtime.Wasm.Msal` / `.Oidc` |

This package is Infrastructure: it references `Cirreum.Domain` and below, plus `Cirreum.Startup`
and `Cirreum.Storage.Browser`. **It cannot reference Runtime packages.** Under
`UseLocalComponents=true`, the `Cirreum.Domain` package reference becomes a project reference at
`Core/Cirreum.Domain`.

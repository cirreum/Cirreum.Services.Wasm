# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.3] - 2026-12-19

### Fixed

- **A user's presence was missing for up to a whole refresh interval after signing in.** Monitoring starts before the
  sign-in is known, so the first update was skipped and the next came an interval later, one minute by default. The
  monitor now updates the presence as soon as a user signs in.
- **The minimum refresh interval is enforced as documented.** The monitor accepted any interval from 6 milliseconds. An
  interval of 5 seconds or less now falls back to the default of one minute, with a warning.
- Removed a retry delay that never ran. A failed update reports the presence as unknown, and is tried again at the next
  interval, as before.

## [2.0.2] - 2026-12-14

### Updated

- Updated NuGet packages (.NET 10.0.16 security servicing wave).

## [2.0.1] - 2026-11-30

### Fixed

- **An application that does not call `AddSessionMonitoring` failed to start on 2.0.0.** The
  startup scan registers the session manager in every application, and in 2.0.0 the manager
  gained two dependencies that only `AddSessionMonitoring` registered, so the container could
  not construct it (`Unable to resolve service for type 'ISessionRecordStore'`). Both are now
  registered with the core services, and `AddSessionMonitoring` replaces the record store with
  the one its options describe. An application that calls `AddSessionMonitoring` was not
  affected. A workaround of `AddSessionMonitoring(o => o.Enabled = false)` can be removed.

## [2.0.0] - 2026-11-29

### Breaking

- **Session stages are removed.** `SessionStage`, `SessionOptions.Stages`,
  `ISessionManager.SessionStageChanged`, `ISessionManager.CurrentStage`, and the stage metadata
  helpers (`GetDomThrottleMultiplier`, `GetWarningThreshold`, `GetBackgroundTaskInterval`, and their
  `With…` counterparts) are gone. A session now has a `Status` — `Inactive`, `Active`, `Warning`, or
  `Expired` — raised through `StatusChanged`.
- **Session limits are configured as two objects.** `SessionOptions.Idle` (`IdleLimitOptions`)
  and `SessionOptions.Absolute` (`AbsoluteLimitOptions`) each carry a `Timeout` and a `Warning`,
  both `TimeSpan`. `SessionOptions.TimeoutMinutes` is replaced by `Idle.Timeout`, and
  `TrackUserActivity`, `TrackApiCalls`, and `RequireExplicitKeepAlive` move under `Idle`, the only
  limit they affect. `Idle` defaults to a 30-minute timeout with a 3-minute warning; `Absolute`
  defaults to `null`. Either may be `null`, not both.
- **A configuration section holding a setting that moved is rejected.**
  `AddSessionMonitoring(IConfigurationSection)` throws when the section has `TimeoutMinutes`,
  `TrackUserActivity`, `TrackApiCalls`, or `RequireExplicitKeepAlive`, naming the key that
  replaces it. Binding would otherwise ignore the old key and run on the default.
- **`ISessionManager` has five new required members:** `Status`, `Limit`, `RecordActivity()`,
  `BeginWarningPrompt()`, and `EndSession()`. An implementation of the interface must add them.
- **`ISessionManager.SessionExpired` is `Action<SessionLimit>`.** It passes the limit that was
  reached. It was `Action`.
- **Activity and keep-alive are separate calls.** `RecordActivity()` reports ordinary activity; it
  honours `Idle.TrackUserActivity` and `Idle.RequireExplicitKeepAlive`. `ExtendSession()` is the
  user's explicit request and always counts on a live session. Code that called `ExtendSession()`
  to report ordinary activity should call `RecordActivity()`.
- **Session monitoring observes the page itself.** `AddSessionMonitoring` now registers what
  loads the activity script and listens to it, so keyboard, pointer, and scroll input extend the
  session whenever `Idle.TrackUserActivity` is `true` — its default — with nothing else to add.
  Previously the script did nothing until another component loaded and drove it. An application
  that enabled session monitoring without such a component, and so extended sessions on HTTP
  calls only, sets `Idle.TrackUserActivity = false` to keep that behaviour.
- **The activity script is no longer an API.** `sessionActivityMonitor.js` exported an
  `ActivityMonitor` object (`init`, `start`, `stop`, `updateThrottling`,
  `updateThrottlingMultiplier`, `getCurrentThrottling`, `destroy`) for a caller to drive. The
  package now drives it, and those exports are removed.
- **An expired session stays expired by default.** `ExtendSession()` after expiry started a new
  session without a new sign-in. With the default `ExpiryBehavior = RequireSignIn` it does
  nothing, and a new session starts when the user signs in again. Set
  `ExpiryBehavior = AllowContinue` for the previous behaviour. Continuing answers an idle expiry
  only: the absolute limit stays measured from the sign-in, and a session that has reached it
  stays expired until the user signs in again.
- **A reload resumes the session by default.** A page load started a new session with a full
  window. With the default `ResumeAfterReload = true` the session is stored in the browser, so a
  reload continues it or finds it expired. Set `ResumeAfterReload = false` for the previous
  behaviour.
- **`SessionOptions.SessionTimeoutMessage` is removed.** What the user is told — before expiry,
  after it, and for which limit — belongs to whatever shows it.

### Added

- **An absolute limit** — `SessionOptions.Absolute` ends a session a set time after sign-in
  regardless of activity, alone or alongside the idle limit.
- **A warning period for each limit** — `Idle.Warning` and `Absolute.Warning`. Each limit warns
  inside its own period, so an idle warning can be short and an absolute one long enough to save
  work in. A warning is at least `SessionOptions.MinimumWarning` (20 seconds) and shorter than its
  timeout. A timeout is at most `SessionOptions.MaximumTimeout` (365 days); a session without a
  limit sets that limit to `null`.
- **`ISessionManager.Limit`** — `Idle` or `Absolute`: in `Warning`, the limit being warned of;
  when `Expired`, `Absolute` once the absolute limit has been reached and `Idle` until then;
  otherwise the one that falls first. A warning for
  the absolute limit cannot be answered by extending the session, and this is how a prompt knows
  not to offer it. `TimeRemaining` is the time until that limit.
- **`ISessionManager.BeginWarningPrompt()`** — declares that a prompt is asking the user to
  answer a warning. Until the returned object is disposed, input and HTTP calls do not extend a
  session that is in its idle warning; only `ExtendSession()` does. Without it, moving the
  pointer over a prompt answers the warning and closes it. Outside an idle warning, activity
  extends the session as usual.
- **`SessionOptions.Scope`** — `Tab` (default) gives each tab its own session; `Browser` shares one
  across every tab and window of the application, so activity in one keeps the others alive and
  expiry in one expires them all. Use `Browser` when the sign-in is shared the same way.
- **`SessionOptions.ResumeAfterReload`** and **`SessionOptions.ExpiryBehavior`**, as described
  above.
- **`ISessionManager.EndSession()`** — ends the session and removes its stored record. Call it
  before sending a user to sign in again without signing out.

### Changed

- **The idle timeout is measured from the last activity.** Activity was only counted during the
  final stage of the window — the last 10% by default — so a session ended one timeout after it
  last restarted, and a user who stopped at minute 26 of 30 was signed out four minutes later.
  Activity now counts whenever it happens, and the session ends `Idle.Timeout` after the last of
  it.
- **Input is reported at one fixed rate** — at most once every five seconds — instead of a rate
  that changed with the stage. Input is `keydown`, `pointerdown`, `pointermove`, `wheel`, and
  scrolling inside any container. No input listeners are attached when there is no idle limit,
  when `Idle.TrackUserActivity` is `false`, or when `Idle.RequireExplicitKeepAlive` is `true`.
- **Returning to the tab checks the session and is not activity.** When the page is shown,
  resumed, or focused again, the session is read against the clock at once, under every
  configuration. It does not extend the session or dismiss the warning; only input, an HTTP call,
  or `ExtendSession()` does.

### Security

- **The idle timeout holds in a suspended tab.** The session moved through its stages on timers,
  and a browser stops running timers in a backgrounded or frozen tab. A session could sit past its
  deadline for hours; when the tab woke, the overdue timer started the warning stage with a full
  new window, and any activity extended the session. A session's status is now read from the
  clock — who signed in, when, and when they were last active — and the single remaining timer
  only prompts the next reading. A session past its deadline expires the moment anything runs
  again, and activity that arrives after the deadline does not extend it.
- **The idle timeout holds across a reload.** A reload, or the browser restoring a tab it had
  discarded to save memory, started a new session with a full window. See `ResumeAfterReload`.
- **A clock found more than a minute behind a recorded time expires the session.**

### Updated

- Updated NuGet packages (.NET 10.0.15 servicing wave).

### Migration

See [MIGRATION-v2.md](MIGRATION-v2.md).

## [1.1.11] - 2026-10-26

### Updated

- **`Cirreum.Domain`** — `5.1.0` → `5.1.1` (re-pinned against `Cirreum.Contracts` 6.2.0, host invocations). Where referenced, **`Cirreum.Messaging.Distributed`** — `2.0.6` → `2.1.0` (envelope `Subject`).

## [1.1.10] - 2026-10-25

### Updated

- Updated NuGet packages.

## [1.1.9] - 2026-08-29

### Updated

- Updated NuGet packages.

## [1.1.8] - 2026-08-25

### Updated

- Updated NuGet packages.

## [1.1.7] - 2026-08-24

### Updated

- Updated NuGet packages.

## [1.1.6] - 2026-08-20

### Updated

- Updated NuGet packages.

## [1.1.5] - 2026-08-19

### Updated

- Updated NuGet packages.

## [1.1.4] - 2026-08-17

### Updated

- Updated NuGet packages.

## [1.1.3] - 2026-08-04

### Updated

- Updated NuGet packages (Cirreum spine 4.2.0 wave: `Cirreum.Contracts` 4.2.0 / `Cirreum.Domain` 4.2.0 and current patch releases).

## [1.1.2] - 2026-07-31

### Updated

- Updated NuGet packages (Cirreum spine 4.0.1 wave: `Cirreum.Contracts` 4.0.1 / `Cirreum.Domain` 4.0.1 / `Cirreum.Kernel` 2.0.1 / `Cirreum.AuthenticationProvider` 2.0.3).

## [1.1.1] - 2026-07-30

### Updated

- Re-pinned `Cirreum.Domain` `2.0.0` → `3.0.0` — restores operation-authorization enforcement
  (the fail-open intercept fix shipped in Domain 2.0.1/3.0.0) and adopts the `IPolicyAuthorizer`
  vocabulary; see Cirreum.Domain `MIGRATION-v3.md`.

## [1.1.0] - 2026-07-27

### Changed

- **`PageState` → `BrowserDocumentState`**, following the `IPageState` → `IBrowserDocumentState`
  rename in `Cirreum.Contracts` 2.0.0, along with its `PageTitle*` members → `DocumentTitle*`. The
  type governs the browser document hosting the application — title, application name, PWA display
  mode — none of which are properties of a Blazor *page*, and "page" already means a routable
  component. The registration description was wrong for the same reason ("Page navigation and routing
  state") and now says what it does. The implementation is internal, so this is not a public API
  change.

- **The feature state implementations move to the root `Cirreum` namespace**, following their
  contracts: `ActivityState`, `BrowserDocumentState`, `NotificationState`, `ThemeState`. The
  machinery stays in `Cirreum.State` — `StateManager`, `StateContainer`,
  `PersistableStateContainer`, `RemoteState`, `StateBuilder`, the persistence helpers — which is
  the same split `Cirreum.Contracts` applied to the interfaces. All four are internal, so no public
  API changes.

### Updated

- Re-pinned to the `2.0.0` foundations.

### Fixed

- `AuthenticationLibraryType`'s documentation referenced `IdentityProviderType`, removed in
  `Cirreum.Kernel` 2.0.0, which would leave a dangling `cref` once this package re-pins. Its
  remarks now state the distinction directly: this names the client-side *library*, not the
  identity provider behind it, since several providers are reached through the same library. For
  the provider itself, `UserProfile.Issuer` identifies it exactly.

## [1.0.35] - 2026-07-24

### Updated

- Updated NuGet packages.

## [1.0.34] - 2026-07-24

### Updated

- Updated NuGet packages.

## [1.0.33] - 2026-07-20

### Updated

- Updated NuGet packages.

## [1.0.32] - 2026-07-19

### Updated

- Updated NuGet packages.

## [1.0.28] - 2026-07-04

### Updated

- Updated NuGet packages.

## [1.0.27] - 2026-07-04

### Updated

- Updated NuGet packages.

## [1.0.26] - 2026-07-04

### Updated

- Updated NuGet packages.

## [1.0.25] - 2026-05-10

### Updated

- Updated NuGet packages.

## [1.0.24] - 2026-05-07

### Updated

- Updated NuGet packages.

## [1.0.23] - 2026-05-01

### Updated

- Updated NuGet packages.

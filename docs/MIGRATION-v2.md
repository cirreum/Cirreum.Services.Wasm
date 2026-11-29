# Cirreum.Services.Wasm v2.0.0 — Migration Guide

> **From:** v1.x &nbsp;•&nbsp; **To:** v2.0.0

## Why v2

Session monitoring is the only area that changed.

The idle timeout was driven by timers that moved a session through configurable percentage
"stages". A browser stops running timers in a backgrounded or frozen tab, so a session could
outlive its deadline by hours and then be extended by the activity that woke it. Looking at that
turned up more gaps against how a session timeout is normally expected to behave: activity only
counted in the last stage of the window, a reload started a new session, an expired session
could be continued without signing in, and input counted only if a separate component was added.

v2 rebuilds session monitoring on a simpler model — the session's status is read from the clock —
with an idle limit, an absolute limit, or both, each with its own warning period. Its defaults
follow the norm, and every previous behaviour that an application may have chosen deliberately
is still available as an option.

**If your application does not call `AddSessionMonitoring`, nothing in this release affects it.**

---

## Breaking Changes — Find/Replace Table

### Options

| v1.x | v2.0 | Notes |
|---|---|---|
| `options.TimeoutMinutes = 30` | `options.Idle!.Timeout = TimeSpan.FromMinutes(30)` | `Idle` is set by default; `!` because it may be `null`. |
| `options.Stages` | `options.Idle!.Warning = TimeSpan.FromMinutes(3)` | One setting per limit: when its warning period begins. |
| `options.TrackUserActivity` | `options.Idle!.TrackUserActivity` | |
| `options.TrackApiCalls` | `options.Idle!.TrackApiCalls` | |
| `options.RequireExplicitKeepAlive` | `options.Idle!.RequireExplicitKeepAlive` | |
| `options.SessionTimeoutMessage` | removed | Set the text on whatever shows it. |
| — | `options.Absolute = null` | No absolute limit unless set. |
| — | `options.ResumeAfterReload = true` | **Default changes behaviour.** |
| — | `options.ExpiryBehavior = RequireSignIn` | **Default changes behaviour.** |
| — | `options.Scope = Tab` | |

### Configuration files

| v1.x key | v2.0 key | Value |
|---|---|---|
| `TimeoutMinutes` | `Idle:Timeout` | A duration: `"00:30:00"`, not `30`. |
| `TrackUserActivity` | `Idle:TrackUserActivity` | |
| `TrackApiCalls` | `Idle:TrackApiCalls` | |
| `RequireExplicitKeepAlive` | `Idle:RequireExplicitKeepAlive` | |

`AddSessionMonitoring(IConfigurationSection)` throws at startup when the section still holds a
key from the left column, and names its replacement. It does not start on the default instead.

### Stages become a status

| v1.x | v2.0 | Notes |
|---|---|---|
| `ISessionManager.SessionStageChanged` | `ISessionManager.StatusChanged` | `Action<SessionStatus>` |
| `ISessionManager.CurrentStage` | `ISessionManager.Status` | |
| `stage.Name == "WatchZone"` | `status == SessionStatus.Warning` | |
| `CurrentStage is null` (after expiry) | `Status == SessionStatus.Expired` | |
| `SessionStage`, `SessionStageExtensions` | removed | |
| `stage.GetDomThrottleMultiplier()` and the other stage metadata helpers | removed | Input is reported at one fixed rate. |

### Events

| v1.x | v2.0 | Notes |
|---|---|---|
| `SessionExpired += () => …` | `SessionExpired += limit => …` | `Action<SessionLimit>`: the limit that was reached. |

### Activity and keep-alive

| v1.x | v2.0 | Notes |
|---|---|---|
| `ExtendSession()` called on ordinary user activity | `RecordActivity()` | Honours `Idle.TrackUserActivity` and `Idle.RequireExplicitKeepAlive`. |
| `ExtendSession()` called from a "stay signed in" button | `ExtendSession()` | Unchanged while the session is live. |
| `ExtendSession()` called after `SessionExpired` to continue | `ExtendSession()` with `ExpiryBehavior = AllowContinue` | Does nothing under the default `RequireSignIn`, or once the absolute limit has been reached. |

### Watching the page

| v1.x | v2.0 | Notes |
|---|---|---|
| A component that loads `sessionActivityMonitor.js` and drives `ActivityMonitor` | nothing | `AddSessionMonitoring` observes the page. Remove the component. |
| No such component, to extend on HTTP calls only | `Idle.TrackUserActivity = false` | **Default changes behaviour:** input now extends the session without one. |
| `ActivityMonitor.init`, `start`, `stop`, `updateThrottling`, `updateThrottlingMultiplier`, `getCurrentThrottling`, `destroy` | removed | The script is driven by the package and is not an API. |
| Throttle settings | removed | Input is reported at most once every five seconds. |
| An activity signal of the application's own | `ISessionManager.RecordActivity()` | |

---

## New Capabilities

### Two limits, each with its own warning

```csharp
builder.Services.AddSessionMonitoring(options => {
    // Signed out after 15 idle minutes, warned 3 minutes ahead.
    options.Idle = new() { Timeout = TimeSpan.FromMinutes(15), Warning = TimeSpan.FromMinutes(3) };
    // Signed out 8 hours after sign-in whatever the activity, warned 10 minutes ahead.
    options.Absolute = new() { Timeout = TimeSpan.FromHours(8), Warning = TimeSpan.FromMinutes(10) };
});
```

The same in configuration:

```json
"Session": {
  "Idle":     { "Timeout": "00:15:00", "Warning": "00:03:00" },
  "Absolute": { "Timeout": "08:00:00", "Warning": "00:10:00" }
}
```

Use one limit, the other, or both:

| | `Idle` | `Absolute` |
|---|---|---|
| Idle only (the default) | default or set | `null` |
| Both | default or set | set |
| Absolute only | `null` | set |

`Idle` stays in force unless it is set to `null`, so adding an absolute limit never removes the
idle one. Setting `Idle` to `null` is done in code; a configuration file cannot express it.

A warning is at least 20 seconds and shorter than its timeout, and a timeout is at most 365
days. There is no setting that turns a warning off: an application that wants none does not
show one.

### Knowing which limit

A warning for the absolute limit cannot be answered by extending the session. `Limit` says which
limit the session is warning of, and `TimeRemaining` is the time until it:

```csharp
sessionManager.StatusChanged += status => {
    if (status != SessionStatus.Warning) {
        return;
    }
    if (sessionManager.Limit == SessionLimit.Idle) {
        ShowStaySignedIn(sessionManager.TimeRemaining);     // ExtendSession() answers this
    } else {
        ShowSessionEnding(sessionManager.TimeRemaining);    // nothing does; time to save work
    }
};
```

`Limit` can change while the status stays `Warning` — a user who answers an idle warning close to
the absolute limit is then warned of that one — so read it again when showing a countdown.

### A prompt the user has to answer

Input during an idle warning is activity, so it ends the warning — which closes a prompt as the
user reaches for its button. A prompt that should stay until it is answered says it is showing:

```csharp
private IDisposable? _prompt;

sessionManager.StatusChanged += status => {
    var idleWarning = status == SessionStatus.Warning && sessionManager.Limit == SessionLimit.Idle;
    if (idleWarning) {
        _prompt ??= sessionManager.BeginWarningPrompt();   // only ExtendSession() answers it now
    } else {
        _prompt?.Dispose();
        _prompt = null;
    }
};
```

An application with no prompt does not call it, and activity answers the warning as before.

### A status to read, not only events to catch

```csharp
// Before — a component created after the session expired never learned of it
sessionManager.SessionExpired += OnSessionExpired;

// After
sessionManager.SessionExpired += OnSessionExpired;
if (sessionManager.Status == SessionStatus.Expired) {
    OnSessionExpired(sessionManager.Limit);
}
```

### One session across tabs

```csharp
builder.Services.AddSessionMonitoring(options => options.Scope = SessionScope.Browser);
```

Use this when the sign-in itself is shared across tabs — for example a token cache kept in local
storage. With a shared sign-in and a per-tab session, a tab left in the background reaches its
deadline and signs the user out of the tab they are working in.

A tab learns of another tab's activity or expiry at its next check — when its timer fires, when
it is shown or focused, or when the user next touches it — not instantly.

---

## Migration Walkthrough

### 1. Update the package reference

```xml
<PackageReference Include="Cirreum.Services.Wasm" Version="2.0.0" />
```

### 2. Move the settings to their limit

```csharp
// Before
builder.Services.AddSessionMonitoring(options => {
    options.TimeoutMinutes = 20;
    options.TrackApiCalls = false;
});

// After
builder.Services.AddSessionMonitoring(options => {
    options.Idle = new() {
        Timeout = TimeSpan.FromMinutes(20),
        TrackApiCalls = false
    };
});
```

Custom `Stages` are replaced by `Idle.Warning`. A stage list whose last stage began at 80% of a
30-minute timeout becomes `Warning = TimeSpan.FromMinutes(6)`.

If the options come from a configuration file, rename the keys as the table above shows.

### 3. Decide the behaviours that changed by default

Each line restores what v1 did. Leave it out to take the new default.

```csharp
builder.Services.AddSessionMonitoring(options => {
    options.ResumeAfterReload = false;                             // v1: every page load started a new session
    options.ExpiryBehavior = SessionExpiryBehavior.AllowContinue;  // v1: ExtendSession() revived an expired session
    options.Idle!.TrackUserActivity = false;                       // v1 without an activity component: input did not count
});
```

One change cannot be turned back: the idle timeout is now measured from the last activity. In v1
activity only counted during the final stage, so a session ended one timeout after it last
restarted. Sessions for users who stop partway through the window now last longer — up to the
full timeout after their last activity — and none lasts longer than `Idle.Timeout` idle.

Showing, resuming, or focusing the tab is not activity. It checks the session against the clock
and leaves the deadline where it was.

### 4. Replace stage handling with status handling

```csharp
// Before
sessionManager.SessionStageChanged += stage => {
    if (stage.Name == "WatchZone") {
        ShowSessionExpiryWarning();
    }
};

// After
sessionManager.StatusChanged += status => {
    switch (status) {
        case SessionStatus.Warning: ShowSessionExpiryWarning(); break;
        case SessionStatus.Active:  HideSessionExpiryWarning(); break;
    }
};
```

### 5. Handle expiry for the behaviour you chose

The session manager reports expiry; it does not sign anyone out. Under `RequireSignIn`, expiry
is the point for the application, or a component it places, to do so. If you send the user to
sign in again *without* signing them out first, call `EndSession()` before you do, so the next
sign-in starts a new session:

```csharp
sessionManager.SessionExpired += limit => {
    sessionManager.EndSession();
    navigation.NavigateToLogin("authentication/login");
};
```

A sign-out needs no such call: the stored session is removed when the user is no longer signed in.

### 6. Verify

```powershell
dotnet build
dotnet test
```

Then check the behaviours by hand: leave the application idle past the timeout in a background
tab and return to it; reload it while idle; and, with `Scope = Browser`, work in one tab while
another sits idle.

---

## What Didn't Change

- `AddSessionMonitoring(...)` and both of its overloads.
- `SessionStarted`, `TimeRemaining`, and `SessionId`.
- `LogoutUrl` and `Enabled`.
- `SessionHttpHandler`.
- Everything outside session monitoring: state management, storage, notifications, and the rest.

## What This Is and Is Not

Session monitoring is a client-side control. It decides what the application shows and when it
signs the user out. It does not revoke a token, and a user who edits browser storage can defeat
it. The server authorizes every call; configure matching limits at the identity provider
alongside these.

## Downstream Package Impact

A package that implements `ISessionManager`, subscribes to `SessionStageChanged` or
`SessionExpired`, or reads `CurrentStage` must follow the tables above. A package that drives the
activity script removes that code. A package that reads or documents `SessionOptions` members
follows the options table. A package that only calls `AddSessionMonitoring` and passes the
delegate through needs the version bump alone.

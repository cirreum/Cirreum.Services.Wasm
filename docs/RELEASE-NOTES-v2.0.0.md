# Cirreum.Services.Wasm 2.0.0 — A session timeout that reads the clock

## Why this release exists

An application reported that its 30-minute idle timeout did not fire in a background tab. The
session survived for hours, and on returning the user was shown the warning and could carry on.

The cause was that the session moved through its stages on timers, and a browser stops running
timers in a backgrounded or frozen tab. Fixing that properly meant asking what the timers were
for, and the answer was: very little. This release replaces the stage machinery with a session
whose status is read from the clock, and brings its behaviour in line with what a session
timeout is normally expected to do.

## What's new

### Status is read, not counted down

A session is three facts: who signed in, when, and when they were last active. Its status —
`Active`, `Warning`, or `Expired` — is computed from those against the current time. One timer
remains, and its only job is to prompt the next reading.

A timer that fires late, or not at all while a tab is suspended, can no longer change the answer.
A session past its deadline expires the moment anything runs again, and activity that arrives
after the deadline does not extend it.

### Two limits, each with its own warning

A session can run under an idle limit, an absolute limit, or both.

```csharp
builder.Services.AddSessionMonitoring(options => {
    options.Idle = new() { Timeout = TimeSpan.FromMinutes(15), Warning = TimeSpan.FromMinutes(3) };
    options.Absolute = new() { Timeout = TimeSpan.FromHours(8), Warning = TimeSpan.FromMinutes(10) };
});
```

The two warnings are different in kind, which is why each limit has its own. An idle warning
asks whether the user is still there, and any activity answers it. An absolute warning says the
session is ending, and nothing moves it; its purpose is time to save work.

`ISessionManager.Limit` says which one a warning is for, and `SessionExpired` passes the limit
that was reached:

```csharp
sessionManager.StatusChanged += status => {
    switch (status) {
        case SessionStatus.Warning when sessionManager.Limit == SessionLimit.Idle:
            ShowStaySignedIn(sessionManager.TimeRemaining);
            break;
        case SessionStatus.Warning:
            ShowSessionEnding(sessionManager.TimeRemaining);
            break;
        case SessionStatus.Active:
            HideWarning();
            break;
    }
};

sessionManager.SessionExpired += limit => SignOut(limit);
```

The idle limit is on by default, at 30 minutes with a 3-minute warning. Adding an absolute limit
does not remove it.

A prompt that must be answered calls `BeginWarningPrompt()` while it is showing. Until it is
released, input and HTTP calls do not answer an idle warning, so moving the pointer over the
prompt does not close it; only `ExtendSession()` does.

### The idle timeout is measured from the last activity

Previously activity only counted in the final stage of the window, so a session ended one
timeout after it last restarted. It now ends `Idle.Timeout` after the last activity, whenever
that was.

### One call turns it on

`AddSessionMonitoring` now watches the page itself. Keyboard, pointer, and scroll input extend
the session with nothing else to add; `Idle.TrackUserActivity = false` turns that off. Previously
the activity script did nothing until a separate component loaded and drove it, so an
application could enable session monitoring and still not have input counted.

Returning to a tab is treated for what it is. Showing, resuming, or focusing the page checks the
session against the clock immediately, under every configuration, and does not extend it.

### A reload no longer resets it

The session is stored in the browser. A reload — the user's, or the browser restoring a tab it
discarded to save memory — resumes the session with the time that remains, or finds it expired.

### Expiry is final unless the application says otherwise

An expired session stays expired until the user signs in again. Extending is for the idle
warning period, before the deadline.

### Options for the application's policy

| Option | Default | |
|---|---|---|
| `Idle` | 30 min, 3 min warning | The idle limit and what counts as activity. `null` for none. |
| `Absolute` | none | A limit from sign-in that activity cannot move. |
| `ResumeAfterReload` | `true` | `false` starts a new session on every load. |
| `ExpiryBehavior` | `RequireSignIn` | `AllowContinue` lets `ExtendSession()` start a new session after an idle expiry. |
| `Scope` | `Tab` | `Browser` shares one session across every tab and window. |

### Less of it

`SessionStage`, the configurable stage list, the stage metadata helpers, the stage validation,
the activity debounce, and the activity script's public `ActivityMonitor` API are gone. Input is
reported at one fixed rate.

## How it pairs with the identity provider

Session monitoring is a client-side control: a courtesy to the user and a compliance measure,
not a security boundary. It reports; it does not sign anyone out or revoke a token, and the
server authorizes every call. Set matching limits at the identity provider as well, so the two
agree.

`Scope = Browser` exists for applications whose sign-in is shared across tabs. A shared sign-in
with a per-tab session lets an idle background tab sign the user out of the tab they are using.

## Compatibility

Breaking for applications that use session monitoring. The timeout and tracking settings move
under `Idle` and become durations, two defaults change behaviour (`ResumeAfterReload`,
`ExpiryBehavior`), input is counted without a separate component, the stage surface is replaced
by `Status`, `SessionExpired` passes the limit, and `ISessionManager` gains required members.

A configuration section that still holds a setting under its old name is rejected at startup
with the name that replaces it.

Nothing outside session monitoring changes.

## See also

- [MIGRATION-v2.md](MIGRATION-v2.md)
- [CHANGELOG.md](CHANGELOG.md)

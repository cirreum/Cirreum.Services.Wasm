namespace Cirreum.Authorization;

using Cirreum.Security;
using Cirreum.Startup;
using Cirreum.State;
using Microsoft.Extensions.Logging;

/// <summary>
/// Monitors the signed-in user's session for idle and absolute timeout.
/// </summary>
/// <remarks>
/// <para>
/// The session is three facts — who signed in, when, and when they were last active — and its
/// status is read from those against the clock by <see cref="SessionClock"/>. The one timer
/// exists to prompt the next reading, never to decide it.
/// </para>
/// <para>
/// The facts are kept in an <see cref="ISessionRecordStore"/> so a reload resumes the session.
/// When the store is shared, other tabs change it, so it is read again before any decision
/// that would expire or revive the session.
/// </para>
/// </remarks>
sealed class SessionManager(
	SessionOptions options,
	IStateManager stateManager,
	ISessionRecordStore store,
	ISessionActivitySource activitySource,
	ILogger<SessionManager> logger,
	TimeProvider? timeProvider = null
) : ISessionManager, IAutoInitialize, IDisposable {

	// Activity is stored at most this often; a reload can find the session up to this much
	// more idle than it was.
	private static readonly TimeSpan WriteInterval = TimeSpan.FromSeconds(15);

	// A timer cannot be set further ahead than about 49 days. A check that comes early only
	// reads the clock again, so the next one is never set further ahead than this.
	private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

	private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
	private readonly SessionLimits _limits = SessionLimits.From(options);

	// Whether anything but an explicit request extends the session, and which things do.
	private readonly bool _inputExtends = options.Idle is { TrackUserActivity: true, RequireExplicitKeepAlive: false };
	private readonly bool _httpExtends = options.Idle is { TrackApiCalls: true, RequireExplicitKeepAlive: false };

	private bool _isDisposed;
	private bool _httpSubscribed;
	private bool _activitySourceStarted;
	private int _warningPrompts;
	private IDisposable? _userSubscription;
	private IUserState? _user;
	private ITimer? _timer;

	private SessionStatus _status = SessionStatus.Inactive;
	// When this session started, which tells one session from the next, and when the user
	// signed in, from which the absolute limit is measured. They differ once a session has
	// been continued after an idle expiry: that starts a session without a sign-in.
	private DateTimeOffset _startedAt;
	private DateTimeOffset _signedInAt;
	private DateTimeOffset _lastActivityAt;
	private DateTimeOffset _lastWriteAt;

	// The last-activity time the stored record holds. Activity is stored at intervals, so the
	// record can be behind what this tab knows.
	private DateTimeOffset _storedActivityAt;

	// Incremented whenever the session is replaced or ended, so a store read that completes
	// afterwards is recognised as stale and dropped.
	private int _generation;

	// -------------------------------------------------------------------------
	// IAutoInitialize
	// -------------------------------------------------------------------------

	public ValueTask InitializeAsync() {
		if (options.Enabled) {
			this._userSubscription = stateManager.Subscribe<IUserState>(this.OnUserChanged);
		}
		return default;
	}

	private void OnUserChanged(IUserState? user) {

		if (user is null || !user.IsAuthenticated) {
			// Signed out, or settled as anonymous. Whatever was stored belongs to a sign-in
			// that is over, so the next sign-in starts clean.
			logger.LogUserSignedOut();
			this.StopSession();
			this._user = null;
			this.Observe(store.ClearAsync().AsTask());
			return;
		}

		if (this._user is not null
			&& this._user.Id == user.Id
			&& this._status != SessionStatus.Inactive) {
			// The same user's state published again (a token renewal, an enriched profile).
			// That is not a sign-in and must not restart or revive the session.
			this._user = user;
			return;
		}

		this._user = user;
		this.Observe(this.BeginSessionAsync(user));
	}

	private async Task BeginSessionAsync(IUserState user) {

		var generation = ++this._generation;
		var record = await store.ReadAsync();
		if (generation != this._generation || this._isDisposed) {
			return;
		}

		this.SubscribeHttpActivity();
		this.StartActivitySource();

		if (record is null || record.UserId != user.Id) {
			logger.LogSessionStarted(user.Name);
			this.StartNewSession();
			return;
		}

		// A reload, or a tab the browser discarded and restored. The session is the one that
		// was stored; loading the page again is not activity.
		this._startedAt = record.StartedAt;
		this._signedInAt = record.SignedInAt;
		this._lastActivityAt = record.LastActivityAt;
		this._storedActivityAt = record.LastActivityAt;
		this._lastWriteAt = this._time.GetUtcNow();

		if (record.Expired) {
			this.Expire(persist: false);
			return;
		}

		if (this.Evaluate()) {
			logger.LogSessionResumed(user.Name);
			this.RaiseSessionStarted();
		}
	}

	// -------------------------------------------------------------------------
	// ISessionManager
	// -------------------------------------------------------------------------

	public event Action? SessionStarted;
	public event Action<SessionLimit>? SessionExpired;
	public event Action<SessionStatus>? StatusChanged;

	public string SessionId { get; } = Guid.NewGuid().ToString();

	public SessionStatus Status => this._status;

	public SessionLimit Limit => this._status switch {
		SessionStatus.Inactive => this._limits.IdleTimeout is null ? SessionLimit.Absolute : SessionLimit.Idle,
		SessionStatus.Expired => SessionClock.ReachedLimit(this._time.GetUtcNow(), this._signedInAt, this._limits),
		_ => this.Read().Limit
	};

	public TimeSpan TimeRemaining {
		get {
			if (this._status is SessionStatus.Inactive or SessionStatus.Expired) {
				return TimeSpan.Zero;
			}
			var remaining = this.Read().Remaining;
			return TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
		}
	}

	public void RecordActivity() {
		if (this._inputExtends) {
			this.PassiveActivity();
		}
	}

	public IDisposable BeginWarningPrompt() {
		this._warningPrompts++;
		return new SessionPromptHold(() => this._warningPrompts--);
	}

	public void ExtendSession() {
		if (this._isDisposed || this._user?.IsAuthenticated != true) {
			return;
		}

		if (this._status == SessionStatus.Expired
			&& options.ExpiryBehavior == SessionExpiryBehavior.AllowContinue) {
			// Continuing answers an idle expiry. The absolute limit is measured from sign-in,
			// and continuing is not one: once it is reached, only signing in again will do.
			if (this.Limit == SessionLimit.Absolute) {
				return;
			}
			logger.LogSessionContinued(this._user.Name);
			this._generation++;
			this.StartNewSession(signedIn: false);
			return;
		}

		this.Touch(persistNow: true);
	}

	public void EndSession() {
		if (this._isDisposed) {
			return;
		}
		this.StopSession();
		this.Observe(store.ClearAsync().AsTask());
	}

	// -------------------------------------------------------------------------
	// Activity
	// -------------------------------------------------------------------------

	private void OnHttpActivity() {
		if (this._httpExtends) {
			this.PassiveActivity();
		}
	}

	/// <summary>
	/// Activity the user did not perform in order to stay signed in: input and HTTP calls.
	/// </summary>
	private void PassiveActivity() {

		// A prompt is asking the user to answer an idle warning, and only their answer counts.
		// The clock is read rather than the status trusted, so a session already past its
		// deadline, or one now warned of its absolute limit, is handled as usual.
		if (this._warningPrompts > 0
			&& this._status == SessionStatus.Warning
			&& this.Read() is { Status: SessionStatus.Warning, Limit: SessionLimit.Idle }) {
			return;
		}

		this.Touch(persistNow: false);
	}

	/// <summary>
	/// The page was shown, resumed, or focused again. Timers may not have run while it was
	/// away, so the session is checked against the clock now. Returning is not activity.
	/// </summary>
	private void OnPageReturned() {

		if (this._isDisposed
			|| this._user?.IsAuthenticated != true
			|| this._status == SessionStatus.Inactive) {
			return;
		}

		if (store.IsShared) {
			// Also how an expired tab learns that another tab has started a new session.
			this.Observe(this.RefreshAsync(touch: false, persistNow: false));
			return;
		}

		if (this._status != SessionStatus.Expired) {
			this.Evaluate();
		}
	}

	private void Touch(bool persistNow) {

		if (this._isDisposed
			|| this._user?.IsAuthenticated != true
			|| this._status == SessionStatus.Inactive) {
			return;
		}

		if (this._status == SessionStatus.Expired) {
			// Activity never revives an expired session. Another tab may have started a new
			// one, though, and this is the moment this tab would learn of it.
			if (store.IsShared) {
				this.Observe(this.RefreshAsync(touch: false, persistNow: false));
			}
			return;
		}

		if (this.Read().Status == SessionStatus.Expired) {
			// Past the deadline by this tab's reckoning. With a shared store another tab may
			// have been active since, so the record is read before the session is ended.
			if (store.IsShared) {
				this.Observe(this.RefreshAsync(touch: true, persistNow));
			} else {
				this.Expire(persist: true);
			}
			return;
		}

		this.ApplyActivity(persistNow);
	}

	private void ApplyActivity(bool persistNow) {

		var now = this._time.GetUtcNow();
		var wasWarning = this._status == SessionStatus.Warning;

		this._lastActivityAt = now;
		this._user?.UpdateActivity();

		if (wasWarning) {
			// Activity can end an idle warning, so the clock is re-read now. Outside the
			// warning period the pending check picks the new time up.
			this.Evaluate();
		}

		// Leaving the warning period is a status change other tabs act on, so it is stored at
		// once. Activity that leaves the status as it was — under an absolute warning, which
		// activity cannot end — is stored at the usual interval.
		var leftWarning = wasWarning && this._status == SessionStatus.Active;
		if (persistNow || leftWarning || now - this._lastWriteAt >= WriteInterval) {
			this.Persist();
		}
	}

	// -------------------------------------------------------------------------
	// Evaluation
	// -------------------------------------------------------------------------

	private SessionReading Read() => SessionClock.Read(
		this._time.GetUtcNow(),
		this._signedInAt,
		this._lastActivityAt,
		this._limits);

	/// <summary>
	/// Brings the status in line with the clock and schedules the next check.
	/// </summary>
	/// <returns><see langword="true"/> when the session is live.</returns>
	private bool Evaluate() {

		var reading = this.Read();
		if (reading.Status == SessionStatus.Expired) {
			this.Expire(persist: true);
			return false;
		}

		var due = reading.NextCheck < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1)
			: reading.NextCheck > LongestWait ? LongestWait
			: reading.NextCheck;

		this._timer?.Dispose();
		this._timer = this._time.CreateTimer(
			(_) => this.OnTimer(),
			null,
			due,
			Timeout.InfiniteTimeSpan);

		if (reading is { Status: SessionStatus.Warning, Limit: SessionLimit.Idle }
			&& this._lastActivityAt > this._storedActivityAt) {
			// Other tabs decide whether a shared session has gone idle from the stored record,
			// and activity is stored only at intervals. As the idle deadline nears, the record
			// is brought up to what this tab knows, so no tab ends the session early.
			this.Persist();
		}

		this.SetStatus(reading.Status);
		return true;
	}

	private void OnTimer() {
		if (this._isDisposed || this._status is SessionStatus.Inactive or SessionStatus.Expired) {
			return;
		}
		if (store.IsShared) {
			this.Observe(this.RefreshAsync(touch: false, persistNow: false));
		} else {
			this.Evaluate();
		}
	}

	/// <summary>
	/// Reads the shared record, takes on what other tabs have changed, and evaluates.
	/// </summary>
	private async Task RefreshAsync(bool touch, bool persistNow) {

		var generation = this._generation;
		var record = await store.ReadAsync();
		if (generation != this._generation || this._isDisposed || this._user is null) {
			return;
		}

		if (record is not null && record.UserId == this._user.Id) {

			if (record.StartedAt > this._startedAt) {
				// Another tab started a newer session for this user.
				this._startedAt = record.StartedAt;
				this._signedInAt = record.SignedInAt;
				this._lastActivityAt = record.LastActivityAt;
				this._storedActivityAt = record.LastActivityAt;
				if (record.Expired) {
					this.Expire(persist: false);
					return;
				}
				var wasExpired = this._status == SessionStatus.Expired;
				if (wasExpired) {
					this._status = SessionStatus.Inactive;
				}
				if (this.Evaluate() && wasExpired) {
					this.RaiseSessionStarted();
				}
				return;
			}

			if (record.StartedAt == this._startedAt) {
				// Taken on before anything else, expiry included: which limit ended the
				// session is worked out from when the user was last active in any tab.
				this.TakeOnStoredActivity(record.LastActivityAt);
				if (record.Expired) {
					// Expired is final for a sign-in, whichever tab saw it first.
					this.Expire(persist: false);
					return;
				}
			}
		}

		if (this._status is SessionStatus.Inactive or SessionStatus.Expired) {
			return;
		}

		if (this.Evaluate() && touch) {
			this.ApplyActivity(persistNow);
		}
	}

	// -------------------------------------------------------------------------
	// Lifecycle
	// -------------------------------------------------------------------------

	/// <summary>
	/// Starts a session now.
	/// </summary>
	/// <param name="signedIn">
	/// <see langword="true"/> when the user has signed in, which is where the absolute limit is
	/// measured from; <see langword="false"/> when a session is continued after an idle expiry,
	/// which leaves that where it was.
	/// </param>
	private void StartNewSession(bool signedIn = true) {
		var now = this._time.GetUtcNow();
		this._startedAt = now;
		if (signedIn) {
			this._signedInAt = now;
		}
		this._lastActivityAt = now;
		this._user?.UpdateActivity();
		if (this._status == SessionStatus.Expired) {
			this._status = SessionStatus.Inactive;
		}
		this.Persist(creating: true);
		if (this.Evaluate()) {
			this.RaiseSessionStarted();
		}
	}

	private void Expire(bool persist) {
		if (this._status == SessionStatus.Expired) {
			return;
		}
		this.StopTimer();
		logger.LogSessionExpired(this._user?.Name ?? "unknown");
		if (persist) {
			this.Persist(expired: true);
		}

		// Read before the status is announced: a subscriber may end the session in response,
		// and the limit is then no longer there to be read.
		var limit = SessionClock.ReachedLimit(this._time.GetUtcNow(), this._signedInAt, this._limits);
		this.SetStatus(SessionStatus.Expired);
		this.RaiseSessionExpired(limit);
	}

	private void TakeOnStoredActivity(DateTimeOffset storedActivityAt) {
		if (storedActivityAt > this._storedActivityAt) {
			this._storedActivityAt = storedActivityAt;
		}
		if (storedActivityAt > this._lastActivityAt) {
			this._lastActivityAt = storedActivityAt;
		}
	}

	private void StopSession() {
		this._generation++;
		this.StopTimer();
		this.UnsubscribeHttpActivity();
		this.StopActivitySource();
		this.SetStatus(SessionStatus.Inactive);
	}

	private void StopTimer() {
		this._timer?.Dispose();
		this._timer = null;
	}

	private void SetStatus(SessionStatus status) {
		if (this._status == status) {
			return;
		}
		this._status = status;
		logger.LogSessionStatusChanged(status, this._user?.Name);
		try {
			StatusChanged?.Invoke(status);
		} catch (Exception ex) {
			logger.LogStatusChangedError(ex, status);
		}
	}

	private void Persist(bool expired = false, bool creating = false) {
		if (this._user is null) {
			return;
		}
		this._lastWriteAt = this._time.GetUtcNow();
		this._storedActivityAt = this._lastActivityAt;
		var record = new SessionRecord(this._user.Id, this._startedAt, this._signedInAt, this._lastActivityAt, expired);
		this.Observe(this.WriteAsync(record, creating));
	}

	private async Task WriteAsync(SessionRecord record, bool creating) {

		if (store.IsShared && !creating) {
			// Other tabs change the shared record, so it is read before it is replaced.
			var generation = this._generation;
			var current = await store.ReadAsync();
			if (generation != this._generation || this._isDisposed) {
				return;
			}

			if (current is null || current.UserId != record.UserId) {
				// The record was removed — the user signed out in another tab — or belongs to
				// someone else now. Only a new session creates a record; putting this one
				// back would hand a session that is over to the next sign-in.
				return;
			}

			if (current.StartedAt > record.StartedAt) {
				// Another tab has moved on to a newer session.
				return;
			}

			if (current.StartedAt == record.StartedAt) {
				if (current.Expired) {
					// Expired is final for a sign-in, whichever tab saw it first.
					if (!record.Expired) {
						this.TakeOnStoredActivity(current.LastActivityAt);
						this.Expire(persist: false);
					}
					return;
				}
				if (current.LastActivityAt > record.LastActivityAt) {
					record = record with { LastActivityAt = current.LastActivityAt };
				}
			}
		}

		await store.WriteAsync(record);
	}

	private void SubscribeHttpActivity() {
		if (this._httpExtends && !this._httpSubscribed) {
			SessionHttpHandler.HttpActivityDetected += this.OnHttpActivity;
			this._httpSubscribed = true;
		}
	}

	private void UnsubscribeHttpActivity() {
		if (this._httpSubscribed) {
			SessionHttpHandler.HttpActivityDetected -= this.OnHttpActivity;
			this._httpSubscribed = false;
		}
	}

	// The source keeps running after expiry: with a shared store, returning to an expired tab
	// is how it learns that another tab has started a new session.
	private void StartActivitySource() {
		if (this._activitySourceStarted) {
			return;
		}
		this._activitySourceStarted = true;
		this.Observe(activitySource.StartAsync(
			this.OnPageReturned,
			this._inputExtends ? this.RecordActivity : null).AsTask());
	}

	private void StopActivitySource() {
		if (!this._activitySourceStarted) {
			return;
		}
		this._activitySourceStarted = false;
		this.Observe(activitySource.StopAsync().AsTask());
	}

	// -------------------------------------------------------------------------
	// Events
	// -------------------------------------------------------------------------

	private void RaiseSessionStarted() {
		try {
			SessionStarted?.Invoke();
		} catch (Exception ex) {
			logger.LogSessionStartedError(ex);
		}
	}

	private void RaiseSessionExpired(SessionLimit limit) {
		try {
			SessionExpired?.Invoke(limit);
		} catch (Exception ex) {
			logger.LogSessionExpiredError(ex);
		}
	}

	/// <summary>
	/// Runs <paramref name="task"/> without awaiting it, logging a failure instead of losing it.
	/// </summary>
	private void Observe(Task task) {
		if (task.IsCompletedSuccessfully) {
			return;
		}
		_ = ObserveAsync(task, logger);

		static async Task ObserveAsync(Task task, ILogger logger) {
			try {
				await task;
			} catch (Exception ex) {
				logger.LogSessionTaskError(ex);
			}
		}
	}

	// -------------------------------------------------------------------------
	// IDisposable
	// -------------------------------------------------------------------------

	public void Dispose() {
		if (this._isDisposed) {
			return;
		}
		this.StopSession();
		this._isDisposed = true;
		this._userSubscription?.Dispose();
		this._userSubscription = null;
		this._user = null;
	}

}

namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// A session lasts for the idle timeout after the last activity, and its status is read from
/// the clock. A browser stops running timers in a suspended tab, so a session whose deadline
/// passes there must expire the moment anything runs again.
/// </summary>
public sealed class SessionManagerTests {

	private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	// -------------------------------------------------------------------------
	// The idle lifetime
	// -------------------------------------------------------------------------

	[Fact]
	public void Session_starts_active_when_a_user_signs_in() {
		using var tab = new SessionTab();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Timeout);
		tab.Statuses.Should().Equal(SessionStatus.Active);
		tab.Started.Should().Be(1);
	}

	[Fact]
	public void Idle_session_warns_then_expires() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(27));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.TimeRemaining.Should().Be(Minutes(3));

		tab.Time.Advance(Minutes(3));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Manager.TimeRemaining.Should().Be(TimeSpan.Zero);

		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Warning, SessionStatus.Expired);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Timeout_is_measured_from_the_last_activity_not_from_the_start() {
		using var tab = new SessionTab();

		// Active at minute 26, then nothing. The session ends 30 minutes after that.
		tab.Time.Advance(Minutes(26));
		tab.Manager.RecordActivity();

		tab.Time.Advance(Minutes(26));
		tab.Manager.Status.Should().Be(SessionStatus.Active, "at minute 52 only 26 idle minutes have passed");

		tab.Time.Advance(Minutes(1));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);

		tab.Time.Advance(Minutes(3));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Activity_in_the_warning_period_returns_the_session_to_active() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(28));
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Timeout);
		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Warning, SessionStatus.Active);
	}

	// -------------------------------------------------------------------------
	// Suspended tabs
	// -------------------------------------------------------------------------

	[Fact]
	public void Timer_that_fires_after_the_deadline_expires_the_session_without_a_warning() {
		using var tab = new SessionTab();

		// The tab is suspended for two hours; no timer runs.
		tab.Time.Suspend(TimeSpan.FromHours(2));
		tab.Manager.Status.Should().Be(SessionStatus.Active, "nothing has run yet");

		// The tab wakes and the overdue timer finally fires.
		tab.Time.Resume();

		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Expired);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Activity_after_the_deadline_expires_the_session_and_does_not_extend_it() {
		using var tab = new SessionTab();

		tab.Time.Suspend(TimeSpan.FromHours(2));

		// The first thing to run on wake-up is user activity, ahead of any timer.
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Manager.TimeRemaining.Should().Be(TimeSpan.Zero);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Late_timer_inside_the_warning_period_leaves_only_the_time_that_remains() {
		using var tab = new SessionTab();

		tab.Time.Suspend(Minutes(28));
		tab.Time.Resume();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.TimeRemaining.Should().Be(Minutes(2));

		tab.Time.Advance(Minutes(2) - TimeSpan.FromSeconds(1));
		tab.Expired.Should().Be(0);
		tab.Time.Advance(TimeSpan.FromSeconds(1));
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Session_expires_only_once() {
		using var tab = new SessionTab();

		tab.Time.Suspend(TimeSpan.FromHours(2));
		tab.Time.Resume();
		tab.Manager.RecordActivity();
		tab.Manager.ExtendSession();
		tab.Time.Advance(TimeSpan.FromHours(1));

		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Clock_set_back_slightly_does_not_expire_the_session() {
		using var tab = new SessionTab();

		tab.Time.SetBack(TimeSpan.FromSeconds(30));
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
	}

	[Fact]
	public void Clock_set_back_before_the_session_started_expires_it() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(5));
		tab.Time.SetBack(Minutes(20));
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	// -------------------------------------------------------------------------
	// What counts as activity
	// -------------------------------------------------------------------------

	[Fact]
	public void Explicit_keep_alive_mode_ignores_recorded_activity() {
		using var tab = new SessionTab(o => o.Idle!.RequireExplicitKeepAlive = true);

		tab.Time.Advance(Minutes(20));
		tab.Manager.RecordActivity();
		tab.Time.Advance(Minutes(10));

		tab.Manager.Status.Should().Be(SessionStatus.Expired, "only ExtendSession counts in this mode");
	}

	[Fact]
	public void Explicit_keep_alive_mode_honours_ExtendSession() {
		using var tab = new SessionTab(o => o.Idle!.RequireExplicitKeepAlive = true);

		tab.Time.Advance(Minutes(20));
		tab.Manager.ExtendSession();
		tab.Time.Advance(Minutes(20));

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Minutes(10));
	}

	[Fact]
	public void Recorded_activity_is_ignored_when_user_activity_is_not_tracked() {
		using var tab = new SessionTab(o => o.Idle!.TrackUserActivity = false);

		tab.Time.Advance(Minutes(20));
		tab.Manager.RecordActivity();
		tab.Time.Advance(Minutes(10));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public async Task Http_calls_count_as_activity_when_tracked() {
		using var tab = new SessionTab(o => o.Idle!.TrackApiCalls = true);
		using var handler = new SessionHttpHandler { InnerHandler = new StubHandler() };
		using var client = new HttpMessageInvoker(handler);

		tab.Time.Advance(Minutes(20));
		await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://api.example/ping"), CancellationToken.None);

		tab.Manager.TimeRemaining.Should().Be(Timeout);
	}

	// -------------------------------------------------------------------------
	// After expiry
	// -------------------------------------------------------------------------

	[Fact]
	public void Expired_session_stays_expired_by_default() {
		using var tab = new SessionTab();

		tab.Time.Advance(Timeout);
		tab.Manager.ExtendSession();
		tab.Manager.RecordActivity();
		tab.Time.Advance(Minutes(5));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Started.Should().Be(1);
	}

	[Fact]
	public void Republishing_the_same_user_does_not_revive_an_expired_session() {
		using var tab = new SessionTab();

		tab.Time.Advance(Timeout);

		// A token renewal or profile refresh publishes the user's state again.
		tab.SignIn();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Started.Should().Be(1);
	}

	[Fact]
	public void Republishing_the_same_user_does_not_restart_a_live_session() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(20));
		tab.SignIn();

		tab.Manager.TimeRemaining.Should().Be(Minutes(10));
		tab.Started.Should().Be(1);
	}

	[Fact]
	public void AllowContinue_lets_ExtendSession_start_a_new_session_after_expiry() {
		using var tab = new SessionTab(o => o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue);

		tab.Time.Advance(Timeout);
		tab.Manager.Status.Should().Be(SessionStatus.Expired);

		tab.Manager.ExtendSession();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Timeout);
		tab.Started.Should().Be(2);
	}

	[Fact]
	public void AllowContinue_does_not_let_recorded_activity_restart_an_expired_session() {
		using var tab = new SessionTab(o => o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue);

		tab.Time.Advance(Timeout);
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Signing_out_and_in_again_starts_a_new_session() {
		using var tab = new SessionTab();

		tab.Time.Advance(Timeout);
		tab.Manager.Status.Should().Be(SessionStatus.Expired);

		tab.SignOut();
		tab.Manager.Status.Should().Be(SessionStatus.Inactive);
		tab.Storage.Value.Should().BeNull();

		tab.SignIn();
		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Timeout);
	}

	[Fact]
	public void EndSession_clears_the_session_so_the_next_sign_in_starts_a_new_one() {
		using var tab = new SessionTab();

		tab.Time.Advance(Timeout);
		tab.Manager.EndSession();

		tab.Manager.Status.Should().Be(SessionStatus.Inactive);
		tab.Storage.Value.Should().BeNull();

		// The user comes back from signing in again, without having signed out.
		tab.SignIn();
		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Started.Should().Be(2);
	}

	// -------------------------------------------------------------------------
	// Absolute timeout
	// -------------------------------------------------------------------------

	[Fact]
	public void Absolute_timeout_ends_an_active_session() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(60), Warning = TimeSpan.FromMinutes(3) });

		// Active every ten minutes, so the idle timeout is never reached.
		for (var i = 0; i < 5; i++) {
			tab.Time.Advance(Minutes(10));
			tab.Manager.RecordActivity();
		}
		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Minutes(10));

		tab.Time.Advance(Minutes(7));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);

		tab.Manager.RecordActivity();
		tab.Manager.Status.Should().Be(SessionStatus.Warning, "activity cannot move the absolute deadline");

		tab.Time.Advance(Minutes(3));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	// -------------------------------------------------------------------------
	// Reloads
	// -------------------------------------------------------------------------

	[Fact]
	public void Reload_resumes_the_session_and_is_not_activity() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();

		using (var before = new SessionTab(storage: storage, time: time)) {
			time.Advance(Minutes(10));
			before.Manager.ExtendSession();
			time.Advance(Minutes(5));
		}

		// The page reloads: a new manager, the same storage, the user restored.
		using var after = new SessionTab(storage: storage, time: time);

		after.Manager.Status.Should().Be(SessionStatus.Active);
		after.Manager.TimeRemaining.Should().Be(Minutes(25), "the last activity was five minutes before the reload");
		after.Started.Should().Be(1);
	}

	[Fact]
	public void Reload_after_the_deadline_comes_back_expired() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();

		using (new SessionTab(storage: storage, time: time)) {
			// The browser discards the tab; nothing runs for 45 minutes.
			time.Suspend(Minutes(45));
		}

		using var after = new SessionTab(storage: storage, time: time);

		after.Manager.Status.Should().Be(SessionStatus.Expired);
		after.Expired.Should().Be(1);
		after.Started.Should().Be(0);
	}

	[Fact]
	public void Reload_of_an_expired_session_stays_expired() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();

		using (new SessionTab(storage: storage, time: time)) {
			time.Advance(Timeout);
		}

		using var after = new SessionTab(storage: storage, time: time);

		after.Manager.Status.Should().Be(SessionStatus.Expired);
		after.Manager.ExtendSession();
		after.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Reload_starts_a_new_session_when_resuming_is_turned_off() {
		var time = new ManualTimeProvider();

		using (new SessionTab(time: time, persistent: false)) {
			time.Suspend(Minutes(45));
		}

		using var after = new SessionTab(time: time, persistent: false);

		after.Manager.Status.Should().Be(SessionStatus.Active);
		after.Manager.TimeRemaining.Should().Be(Timeout);
	}

	[Fact]
	public void Stored_session_of_a_different_user_is_not_resumed() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();

		using (new SessionTab(storage: storage, time: time, signInAs: "someone-else")) {
			time.Suspend(Minutes(45));
		}

		using var after = new SessionTab(storage: storage, time: time);

		after.Manager.Status.Should().Be(SessionStatus.Active);
		after.Manager.TimeRemaining.Should().Be(Timeout);
	}

	[Fact]
	public void Unreadable_stored_record_starts_a_new_session() {
		var storage = new SessionStorageArea { Value = "not a session record" };

		using var tab = new SessionTab(storage: storage);

		tab.Manager.Status.Should().Be(SessionStatus.Active);
	}

	[Fact]
	public void Activity_is_stored_at_a_limited_rate() {
		using var tab = new SessionTab();
		var writesAtStart = tab.Storage.Writes;

		// Activity reported every five seconds for a minute.
		for (var i = 0; i < 12; i++) {
			tab.Time.Advance(TimeSpan.FromSeconds(5));
			tab.Manager.RecordActivity();
		}

		(tab.Storage.Writes - writesAtStart).Should().BeInRange(3, 4);
	}

	// -------------------------------------------------------------------------
	// Sessions shared across tabs
	// -------------------------------------------------------------------------

	[Fact]
	public void Activity_in_one_tab_keeps_a_shared_session_alive_in_another() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var idle = new SessionTab(storage: storage, time: time, shared: true);
		using var busy = new SessionTab(storage: storage, time: time, shared: true);

		time.Advance(Minutes(20));
		busy.Manager.ExtendSession();
		time.Advance(Minutes(20));

		// Minute 40: the idle tab's own deadline passed at minute 30.
		idle.Manager.Status.Should().Be(SessionStatus.Active);
		idle.Manager.TimeRemaining.Should().Be(Minutes(10));
		idle.Expired.Should().Be(0);
	}

	[Fact]
	public void Shared_session_expires_in_every_tab() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var first = new SessionTab(storage: storage, time: time, shared: true);
		using var second = new SessionTab(storage: storage, time: time, shared: true);

		time.Advance(Timeout);

		first.Manager.Status.Should().Be(SessionStatus.Expired);
		second.Manager.Status.Should().Be(SessionStatus.Expired);
		first.Expired.Should().Be(1);
		second.Expired.Should().Be(1);
	}

	[Fact]
	public void Returning_to_a_suspended_tab_does_not_end_a_session_another_tab_kept_alive() {
		var storage = new SessionStorageArea();
		var busyTime = new ManualTimeProvider();
		var suspendedTime = new ManualTimeProvider();
		using var suspended = new SessionTab(storage: storage, time: suspendedTime, shared: true);
		using var busy = new SessionTab(storage: storage, time: busyTime, shared: true);

		// The user works in one tab for 40 minutes while the other is suspended.
		busyTime.Advance(Minutes(20));
		busy.Manager.ExtendSession();
		busyTime.Advance(Minutes(20));
		suspendedTime.Suspend(Minutes(40));

		// They switch back to the suspended tab.
		suspended.Manager.RecordActivity();

		suspended.Manager.Status.Should().Be(SessionStatus.Active);
		suspended.Expired.Should().Be(0);
		busy.Manager.Status.Should().Be(SessionStatus.Active);
	}

	[Fact]
	public void Tab_that_wakes_late_finds_a_shared_session_already_expired() {
		var storage = new SessionStorageArea();
		var awakeTime = new ManualTimeProvider();
		var suspendedTime = new ManualTimeProvider();
		using var suspended = new SessionTab(storage: storage, time: suspendedTime, shared: true);
		using var awake = new SessionTab(storage: storage, time: awakeTime, shared: true);

		awakeTime.Advance(Timeout);
		awake.Manager.Status.Should().Be(SessionStatus.Expired);

		suspendedTime.Suspend(Timeout);
		suspended.Manager.RecordActivity();

		suspended.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Activity_in_one_tab_cannot_revive_a_shared_session_another_tab_expired() {
		var storage = new SessionStorageArea();
		var awakeTime = new ManualTimeProvider();
		var behindTime = new ManualTimeProvider();
		using var behind = new SessionTab(storage: storage, time: behindTime, shared: true);
		using var awake = new SessionTab(storage: storage, time: awakeTime, shared: true);

		awakeTime.Advance(Timeout);
		awake.Manager.Status.Should().Be(SessionStatus.Expired);

		// This tab's clock reading is still inside the window when it reports activity.
		behindTime.Suspend(Minutes(10));
		behind.Manager.ExtendSession();

		behind.Manager.Status.Should().Be(SessionStatus.Expired);
		SessionRecord.Parse(storage.Value)!.Expired.Should().BeTrue("expired is final for a sign-in");
	}

	[Fact]
	public void Continuing_in_one_tab_revives_the_shared_session_in_another() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		void AllowContinue(SessionOptions o) => o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue;
		using var other = new SessionTab(AllowContinue, storage, time, shared: true);
		using var continued = new SessionTab(AllowContinue, storage, time, shared: true);

		time.Advance(Timeout);
		other.Manager.Status.Should().Be(SessionStatus.Expired);

		time.Advance(Minutes(1));
		continued.Manager.ExtendSession();
		continued.Manager.Status.Should().Be(SessionStatus.Active);

		// The other tab learns of the new session when the user next touches it.
		other.Manager.RecordActivity();

		other.Manager.Status.Should().Be(SessionStatus.Active);
		other.Started.Should().Be(2);
	}

	// Here, beside the other test that sends through the handler: its activity event is static,
	// so tests that use it must not run in parallel with each other.
	[Fact]
	public async Task Http_call_does_not_answer_an_idle_warning_while_a_prompt_is_declared() {
		using var tab = new SessionTab(o => o.Idle!.TrackApiCalls = true);
		using var handler = new SessionHttpHandler { InnerHandler = new StubHandler() };
		using var client = new HttpMessageInvoker(handler);
		tab.Time.Advance(Minutes(28));

		using var prompt = tab.Manager.BeginWarningPrompt();
		await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://api.example/ping"), CancellationToken.None);

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.TimeRemaining.Should().Be(Minutes(2));
	}

	private sealed class StubHandler : HttpMessageHandler {
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
	}

}

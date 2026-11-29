namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// A session can run under an idle limit, an absolute limit, or both. Each limit has its own
/// warning period, and the session says which one it is warning of or was ended by.
/// </summary>
public sealed class SessionTwoLimitTests {

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	/// <summary>
	/// Fifteen idle minutes with a three-minute warning, and eight hours with a ten-minute one.
	/// </summary>
	private static void WorkingDay(SessionOptions o) {
		o.Idle = new() { Timeout = Minutes(15), Warning = Minutes(3), TrackApiCalls = false };
		o.Absolute = new() { Timeout = TimeSpan.FromHours(8), Warning = Minutes(10) };
	}

	private static void AbsoluteOnly(SessionOptions o) {
		o.Idle = null;
		o.Absolute = new() { Timeout = Minutes(60), Warning = Minutes(5) };
	}

	/// <summary>
	/// The user works steadily, never idle for more than ten minutes.
	/// </summary>
	private static void WorkUntil(SessionTab tab, TimeSpan elapsed) {
		var start = tab.Time.GetUtcNow();
		while (tab.Time.GetUtcNow() - start < elapsed) {
			var step = elapsed - (tab.Time.GetUtcNow() - start);
			tab.Time.Advance(step < Minutes(10) ? step : Minutes(10));
			tab.Manager.RecordActivity();
		}
	}

	// -------------------------------------------------------------------------
	// Both limits
	// -------------------------------------------------------------------------

	[Fact]
	public void Idle_warning_comes_in_its_own_period_and_extending_answers_it() {
		using var tab = new SessionTab(WorkingDay);

		tab.Time.Advance(Minutes(12));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);
		tab.Manager.TimeRemaining.Should().Be(Minutes(3));

		tab.Manager.ExtendSession();
		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Minutes(15));
	}

	[Fact]
	public void Absolute_warning_comes_in_its_own_longer_period() {
		using var tab = new SessionTab(WorkingDay);

		WorkUntil(tab, TimeSpan.FromHours(8) - Minutes(11));
		tab.Manager.Status.Should().Be(SessionStatus.Active);

		tab.Time.Advance(Minutes(1));
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(10));
	}

	[Fact]
	public void Activity_and_extending_do_not_answer_an_absolute_warning() {
		using var tab = new SessionTab(WorkingDay);
		WorkUntil(tab, TimeSpan.FromHours(8) - Minutes(8));

		tab.Manager.RecordActivity();
		tab.Manager.ExtendSession();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(8));
	}

	[Fact]
	public void Idle_limit_still_ends_a_session_that_is_inside_the_absolute_warning() {
		using var tab = new SessionTab(WorkingDay);
		WorkUntil(tab, TimeSpan.FromHours(8) - Minutes(40));

		// The user walks away 40 minutes before the absolute limit.
		tab.Time.Advance(Minutes(12));
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);

		tab.Time.Advance(Minutes(3));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.ExpiredBy.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Warning_moves_from_the_absolute_limit_to_the_idle_one_when_the_user_stops() {
		using var tab = new SessionTab(WorkingDay);

		// Last active 20 minutes before the absolute limit: idle ends five minutes before it.
		WorkUntil(tab, TimeSpan.FromHours(8) - Minutes(20));

		tab.Time.Advance(Minutes(10.5));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute, "idle has 4.5 minutes left and is not yet warning");
		tab.Manager.TimeRemaining.Should().Be(Minutes(9.5));

		tab.Time.Advance(Minutes(2));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle, "idle is now the nearer limit and inside its own period");
		tab.Manager.TimeRemaining.Should().Be(Minutes(2.5));

		tab.Time.Advance(Minutes(2.5));
		tab.ExpiredBy.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Session_expired_names_the_absolute_limit() {
		using var tab = new SessionTab(WorkingDay);

		WorkUntil(tab, TimeSpan.FromHours(8));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Expired.Should().Be(1);
		tab.ExpiredBy.Should().Be(SessionLimit.Absolute);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
	}

	[Fact]
	public void Session_expired_names_the_idle_limit() {
		using var tab = new SessionTab(WorkingDay);

		tab.Time.Advance(Minutes(15));

		tab.ExpiredBy.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Activity_inside_an_absolute_warning_is_stored_at_the_usual_interval() {
		using var tab = new SessionTab(WorkingDay);
		WorkUntil(tab, TimeSpan.FromHours(8) - Minutes(8));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		var writes = tab.Storage.Writes;

		// Activity cannot end this warning, so there is no status change to tell other tabs of.
		for (var i = 0; i < 5; i++) {
			tab.Time.Advance(TimeSpan.FromSeconds(1));
			tab.Manager.RecordActivity();
		}

		tab.Storage.Writes.Should().Be(writes);
	}

	// -------------------------------------------------------------------------
	// The absolute limit alone
	// -------------------------------------------------------------------------

	[Fact]
	public void Absolute_only_session_ignores_idleness() {
		using var tab = new SessionTab(AbsoluteOnly);

		tab.Time.Advance(Minutes(54));

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(6));
	}

	[Fact]
	public void Absolute_only_session_warns_then_expires() {
		using var tab = new SessionTab(AbsoluteOnly);

		tab.Time.Advance(Minutes(55));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);

		tab.Manager.ExtendSession();
		tab.Manager.Status.Should().Be(SessionStatus.Warning, "there is no idle limit to extend");

		tab.Time.Advance(Minutes(5));
		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Warning, SessionStatus.Expired);
		tab.ExpiredBy.Should().Be(SessionLimit.Absolute);
	}

	[Fact]
	public void Absolute_only_session_does_not_watch_input() {
		using var tab = new SessionTab(AbsoluteOnly);

		tab.Page.IsRunning.Should().BeTrue("returning to the tab is still observed");
		tab.Page.WatchesInput.Should().BeFalse();
	}

	[Fact]
	public void Absolute_only_session_expires_at_once_on_returning_to_a_suspended_tab() {
		using var tab = new SessionTab(AbsoluteOnly);

		tab.Time.Suspend(TimeSpan.FromHours(2));
		tab.Page.ReturnToPage();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Limit_is_absolute_before_sign_in_when_there_is_no_idle_limit() {
		using var tab = new SessionTab(AbsoluteOnly, signInAs: null);

		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
	}

}

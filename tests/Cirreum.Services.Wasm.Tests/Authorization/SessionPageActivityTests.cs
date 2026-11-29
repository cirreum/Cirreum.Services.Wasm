namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The session manager observes the page itself. Input extends the session; returning to the
/// tab only checks the session against the clock.
/// </summary>
public sealed class SessionPageActivityTests {

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	// -------------------------------------------------------------------------
	// Lifetime of the observation
	// -------------------------------------------------------------------------

	[Fact]
	public void Page_is_not_observed_before_a_user_signs_in() {
		using var tab = new SessionTab(signInAs: null);

		tab.Page.IsRunning.Should().BeFalse();
		tab.Page.Starts.Should().Be(0);
	}

	[Fact]
	public void Page_is_observed_once_a_session_starts() {
		using var tab = new SessionTab();

		tab.Page.IsRunning.Should().BeTrue();
		tab.Page.WatchesInput.Should().BeTrue();
	}

	[Fact]
	public void Republished_user_does_not_restart_the_observation() {
		using var tab = new SessionTab();

		tab.SignIn();
		tab.SignIn();

		tab.Page.Starts.Should().Be(1);
	}

	[Fact]
	public void Observation_stops_at_sign_out_and_starts_again_at_the_next_sign_in() {
		using var tab = new SessionTab();

		tab.SignOut();
		tab.Page.IsRunning.Should().BeFalse();

		tab.SignIn();
		tab.Page.IsRunning.Should().BeTrue();
	}

	[Fact]
	public void Observation_stops_when_the_session_is_ended() {
		using var tab = new SessionTab();

		tab.Manager.EndSession();

		tab.Page.IsRunning.Should().BeFalse();
	}

	[Fact]
	public void Observation_stops_when_the_manager_is_disposed() {
		var tab = new SessionTab();

		tab.Dispose();

		tab.Page.IsRunning.Should().BeFalse();
	}

	[Fact]
	public void Observation_continues_after_expiry() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(30));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Page.IsRunning.Should().BeTrue();
	}

	// -------------------------------------------------------------------------
	// Input
	// -------------------------------------------------------------------------

	[Fact]
	public void Input_extends_the_session() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(20));
		tab.Page.UserInput();
		tab.Time.Advance(Minutes(20));

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Minutes(10));
	}

	[Fact]
	public void Input_is_not_watched_when_user_activity_is_not_tracked() {
		using var tab = new SessionTab(o => o.Idle!.TrackUserActivity = false);

		tab.Page.IsRunning.Should().BeTrue("returning to the tab is still observed");
		tab.Page.WatchesInput.Should().BeFalse();
	}

	[Fact]
	public void Input_is_not_watched_when_only_an_explicit_keep_alive_extends() {
		using var tab = new SessionTab(o => o.Idle!.RequireExplicitKeepAlive = true);

		tab.Page.IsRunning.Should().BeTrue("returning to the tab is still observed");
		tab.Page.WatchesInput.Should().BeFalse();
	}

	// -------------------------------------------------------------------------
	// Returning to the tab
	// -------------------------------------------------------------------------

	[Fact]
	public void Returning_to_the_tab_does_not_extend_the_session() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(20));
		tab.Page.ReturnToPage();

		tab.Manager.TimeRemaining.Should().Be(Minutes(10));

		tab.Time.Advance(Minutes(10));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Returning_to_the_tab_does_not_dismiss_the_warning() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(28));
		tab.Page.ReturnToPage();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Warning);
	}

	[Fact]
	public void Returning_to_a_suspended_tab_past_its_deadline_expires_the_session_at_once() {
		using var tab = new SessionTab();

		// The tab is suspended for two hours; no timer runs. Then the user comes back.
		tab.Time.Suspend(TimeSpan.FromHours(2));
		tab.Page.ReturnToPage();

		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Expired);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Returning_to_a_suspended_tab_inside_the_warning_period_shows_the_warning_at_once() {
		using var tab = new SessionTab();

		tab.Time.Suspend(Minutes(28));
		tab.Page.ReturnToPage();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.TimeRemaining.Should().Be(Minutes(2));
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, true)]
	public void Returning_checks_the_clock_whatever_extends_the_session(bool trackUserActivity, bool requireExplicitKeepAlive) {
		using var tab = new SessionTab(o => {
			o.Idle!.TrackUserActivity = trackUserActivity;
			o.Idle!.RequireExplicitKeepAlive = requireExplicitKeepAlive;
		});

		tab.Time.Suspend(TimeSpan.FromHours(2));
		tab.Page.ReturnToPage();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Returning_to_an_expired_tab_leaves_it_expired() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(30));
		tab.Page.ReturnToPage();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Expired.Should().Be(1);
	}

	[Fact]
	public void Returning_to_a_tab_takes_on_activity_from_another_tab() {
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

		suspended.Page.ReturnToPage();

		suspended.Manager.Status.Should().Be(SessionStatus.Active);
		suspended.Manager.TimeRemaining.Should().Be(Minutes(10), "returning took on the other tab's activity and added none of its own");
		suspended.Expired.Should().Be(0);
	}

	[Fact]
	public void Returning_to_an_expired_tab_takes_on_a_session_another_tab_started() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var first = new SessionTab(o => o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue, storage: storage, time: time, shared: true);
		using var second = new SessionTab(o => o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue, storage: storage, time: time, shared: true);

		time.Advance(Minutes(30));
		first.Manager.Status.Should().Be(SessionStatus.Expired);
		time.Advance(Minutes(1));
		second.Manager.ExtendSession();
		second.Manager.Status.Should().Be(SessionStatus.Active);

		first.Page.ReturnToPage();

		first.Manager.Status.Should().Be(SessionStatus.Active);
	}

	// -------------------------------------------------------------------------
	// Registration
	// -------------------------------------------------------------------------

	[Fact]
	public void Session_monitoring_registers_the_browser_activity_source() {
		var services = new ServiceCollection().AddSessionMonitoring();

		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionActivitySource))
			.Which.ImplementationType.Should().Be(typeof(BrowserSessionActivitySource));
	}

}

namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Cases found by reviewing the session code for ways it could do the wrong thing.
/// </summary>
public sealed class SessionReviewTests {

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	private static void WithAbsolute(SessionOptions o) =>
		o.Absolute = new() { Timeout = Minutes(60), Warning = Minutes(3) };

	// -------------------------------------------------------------------------
	// Shared session: activity that has not been stored yet
	// -------------------------------------------------------------------------

	[Fact]
	public void Background_tab_does_not_expire_a_shared_session_on_activity_the_busy_tab_has_not_stored_yet() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var busy = new SessionTab(storage: storage, time: time, shared: true);
		using var background = new SessionTab(storage: storage, time: time, shared: true);

		// The user works in the busy tab at minute 10, and again ten seconds later. The second
		// burst falls inside the interval at which activity is stored, so only the first is.
		time.Advance(Minutes(10));
		busy.Manager.RecordActivity();
		time.Advance(TimeSpan.FromSeconds(10));
		busy.Manager.RecordActivity();

		// The busy tab's deadline is 40:10. Five seconds before it, the user answers the warning.
		time.Advance(Minutes(30) - TimeSpan.FromSeconds(5));
		busy.Manager.Status.Should().Be(SessionStatus.Warning);
		busy.Manager.ExtendSession();

		busy.Manager.Status.Should().Be(SessionStatus.Active, "the user answered before the deadline");
		busy.Expired.Should().Be(0);
		background.Expired.Should().Be(0);
	}

	// -------------------------------------------------------------------------
	// The limit reported at expiry
	// -------------------------------------------------------------------------

	[Fact]
	public void Tab_that_learns_of_an_expiry_from_another_tab_reports_the_limit_that_was_reached() {
		var storage = new SessionStorageArea();
		var busyTime = new ManualTimeProvider();
		var suspendedTime = new ManualTimeProvider();
		using var suspended = new SessionTab(WithAbsolute, storage: storage, time: suspendedTime, shared: true);
		using var busy = new SessionTab(WithAbsolute, storage: storage, time: busyTime, shared: true);

		// The user works in one tab until the absolute limit ends the session at minute 60.
		for (var i = 0; i < 6; i++) {
			busyTime.Advance(Minutes(10));
			busy.Manager.RecordActivity();
		}
		busy.ExpiredBy.Should().Be(SessionLimit.Absolute);

		// The other tab was suspended throughout and last knew of activity at minute 0.
		suspendedTime.Suspend(Minutes(90));
		suspended.Page.ReturnToPage();

		suspended.Manager.Status.Should().Be(SessionStatus.Expired);
		suspended.ExpiredBy.Should().Be(SessionLimit.Absolute);
		suspended.Manager.Limit.Should().Be(SessionLimit.Absolute);
	}

	[Fact]
	public void Session_expired_reports_the_limit_even_when_a_status_subscriber_ends_the_session_first() {
		using var tab = new SessionTab(WithAbsolute);
		tab.Manager.StatusChanged += status => {
			if (status == SessionStatus.Expired) {
				tab.Manager.EndSession();
			}
		};

		for (var i = 0; i < 6; i++) {
			tab.Time.Advance(Minutes(10));
			tab.Manager.RecordActivity();
		}

		tab.Expired.Should().Be(1);
		tab.ExpiredBy.Should().Be(SessionLimit.Absolute);
	}

	// -------------------------------------------------------------------------
	// Continuing after expiry
	// -------------------------------------------------------------------------

	[Fact]
	public void Continuing_is_not_offered_past_the_absolute_limit() {
		using var tab = new SessionTab(o => {
			WithAbsolute(o);
			o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue;
		});
		for (var i = 0; i < 6; i++) {
			tab.Time.Advance(Minutes(10));
			tab.Manager.RecordActivity();
		}
		tab.ExpiredBy.Should().Be(SessionLimit.Absolute);

		tab.Manager.ExtendSession();

		tab.Manager.Status.Should().Be(SessionStatus.Expired, "the absolute limit is measured from sign-in, and there has been none");
		tab.Expired.Should().Be(1, "nothing was started, so nothing expired a second time");
		tab.Started.Should().Be(1);
	}

	// -------------------------------------------------------------------------
	// Very long limits
	// -------------------------------------------------------------------------

	[Fact]
	public void Limit_longer_than_a_timer_can_wait_is_checked_in_shorter_steps() {
		// A timer cannot be set more than about 49 days ahead; the real clock rejects it.
		var stateManager = Substitute.For<Cirreum.State.IStateManager>();
		Action<Cirreum.Security.IUserState>? publish = null;
		stateManager
			.Subscribe(Arg.Do<Action<Cirreum.Security.IUserState>>(handler => publish = handler))
			.Returns(Substitute.For<IDisposable>());
		var options = new SessionOptions {
			Enabled = true,
			Idle = new() { Timeout = TimeSpan.FromDays(90), Warning = Minutes(3), TrackApiCalls = false }
		};
		using var manager = new SessionManager(
			options,
			stateManager,
			new InMemorySessionRecordStore(),
			new FakeSessionActivitySource(),
			Microsoft.Extensions.Logging.Abstractions.NullLogger<SessionManager>.Instance,
			TimeProvider.System);
		manager.InitializeAsync().AsTask().GetAwaiter().GetResult();

		var user = Substitute.For<Cirreum.Security.IUserState>();
		user.IsAuthenticated.Returns(true);
		user.Id.Returns("user-1");
		user.Name.Returns("Pat Example");
		publish!(user);

		manager.Status.Should().Be(SessionStatus.Active);
	}

	// -------------------------------------------------------------------------
	// Registration
	// -------------------------------------------------------------------------

	[Fact]
	public void Registering_session_monitoring_twice_registers_one_manager_and_one_http_handler() {
		var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
		Cirreum.HostingExtensions.AddSessionMonitoring(services);
		Cirreum.HostingExtensions.AddSessionMonitoring(services, o => o.Idle!.Timeout = Minutes(20));

		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionManager));
		services.Should().ContainSingle(d => d.ServiceType == typeof(SessionHttpHandler));
		services.Should().ContainSingle(d => d.ServiceType == typeof(SessionOptions))
			.Which.ImplementationInstance.Should().BeOfType<SessionOptions>()
			.Which.Idle!.Timeout.Should().Be(Minutes(20), "the later call's options are the ones in force");
	}

	// -------------------------------------------------------------------------
	// Shared session: the record removed by another tab
	// -------------------------------------------------------------------------

	[Fact]
	public void Tab_left_behind_by_a_sign_out_elsewhere_does_not_leave_an_expired_record_for_the_next_sign_in() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var first = new SessionTab(storage: storage, time: time, shared: true);
		using var leftBehind = new SessionTab(storage: storage, time: time, shared: true);

		// The user signs out in one tab. The other has not noticed and still holds its session.
		time.Advance(Minutes(10));
		first.SignOut();
		storage.Value.Should().BeNull();

		// The tab left behind runs out its idle timeout.
		time.Advance(Minutes(25));
		leftBehind.Manager.Status.Should().Be(SessionStatus.Expired);
		storage.Value.Should().BeNull("a session that was over is not put back in the shared record");

		// The user signs in again.
		time.Advance(Minutes(5));
		first.SignIn();

		first.Manager.Status.Should().Be(SessionStatus.Active);
		first.Manager.TimeRemaining.Should().Be(Minutes(30));
	}

	[Fact]
	public void Tab_left_behind_by_a_sign_out_elsewhere_does_not_put_its_session_back_with_its_activity() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		using var first = new SessionTab(storage: storage, time: time, shared: true);
		using var leftBehind = new SessionTab(storage: storage, time: time, shared: true);

		time.Advance(Minutes(10));
		first.SignOut();

		time.Advance(Minutes(5));
		leftBehind.Manager.ExtendSession();

		storage.Value.Should().BeNull();
	}

	// -------------------------------------------------------------------------
	// Values at the edge of what time can hold
	// -------------------------------------------------------------------------

	[Theory]
	[InlineData("1|0|0|0|0|user-1")]
	[InlineData("1|1|1|1|0|user-1")]
	[InlineData("1|3155378975999999999|3155378975999999999|3155378975999999999|0|user-1")]
	public void Record_with_a_time_no_session_could_have_is_not_a_record(string text) {
		SessionRecord.Parse(text).Should().BeNull();
	}

	[Fact]
	public void Reading_does_not_fail_on_times_at_the_start_of_the_range() {
		var limits = new SessionLimits(Minutes(30), Minutes(3), Minutes(60), Minutes(3));

		var reading = SessionClock.Read(DateTimeOffset.MinValue, DateTimeOffset.MinValue, DateTimeOffset.MinValue, limits);

		reading.Status.Should().Be(SessionStatus.Active);
	}

	[Theory]
	[InlineData(366)]
	[InlineData(100000)]
	public void Timeout_longer_than_the_maximum_is_rejected(int days) {
		var idle = () => new Microsoft.Extensions.DependencyInjection.ServiceCollection()
			.AddSessionMonitoring(o => o.Idle!.Timeout = TimeSpan.FromDays(days));
		var absolute = () => new Microsoft.Extensions.DependencyInjection.ServiceCollection()
			.AddSessionMonitoring(o => o.Absolute = new() { Timeout = TimeSpan.FromDays(days) });

		idle.Should().Throw<ArgumentException>().WithMessage("*Idle.Timeout must be no more than 365 days*");
		absolute.Should().Throw<ArgumentException>().WithMessage("*Absolute.Timeout must be no more than 365 days*");
	}

	[Fact]
	public void Timeout_of_the_whole_range_is_rejected_rather_than_overflowing_later() {
		var register = () => new Microsoft.Extensions.DependencyInjection.ServiceCollection()
			.AddSessionMonitoring(o => o.Idle!.Timeout = TimeSpan.MaxValue);

		register.Should().Throw<ArgumentException>().WithMessage("*set Idle to null*");
	}

	// -------------------------------------------------------------------------
	// Continuing answers an idle expiry only
	// -------------------------------------------------------------------------

	private static void ContinueWithAbsolute(SessionOptions o) {
		WithAbsolute(o);
		o.ExpiryBehavior = SessionExpiryBehavior.AllowContinue;
	}

	[Fact]
	public void Continuing_after_an_idle_expiry_does_not_move_the_absolute_limit() {
		using var tab = new SessionTab(ContinueWithAbsolute);

		tab.Time.Advance(Minutes(30));
		tab.ExpiredBy.Should().Be(SessionLimit.Idle);

		tab.Time.Advance(Minutes(5));
		tab.Manager.ExtendSession();
		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Started.Should().Be(2);

		// Minute 35. The absolute limit is still at minute 60, counted from the sign-in.
		for (var i = 0; i < 2; i++) {
			tab.Time.Advance(Minutes(10));
			tab.Manager.RecordActivity();
		}
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(5));

		tab.Time.Advance(Minutes(5));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.ExpiredBy.Should().Be(SessionLimit.Absolute);
	}

	[Fact]
	public void Idle_expiry_left_until_the_absolute_limit_has_passed_can_no_longer_be_continued() {
		using var tab = new SessionTab(ContinueWithAbsolute);

		tab.Time.Advance(Minutes(30));
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);

		// The user comes back after the absolute limit at minute 60.
		tab.Time.Advance(Minutes(45));
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);

		tab.Manager.ExtendSession();
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Expired.Should().Be(1, "nothing was started, so nothing expired a second time");
	}

	[Fact]
	public void Continued_session_keeps_its_sign_in_time_across_a_reload() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();

		using (var before = new SessionTab(ContinueWithAbsolute, storage: storage, time: time)) {
			time.Advance(Minutes(30));
			time.Advance(Minutes(5));
			before.Manager.ExtendSession();
			before.Manager.Status.Should().Be(SessionStatus.Active);
		}

		using var after = new SessionTab(ContinueWithAbsolute, storage: storage, time: time);
		time.Advance(Minutes(20));
		after.Manager.RecordActivity();

		// Minute 55: five minutes from the absolute limit, which the reload did not move either.
		after.Manager.Limit.Should().Be(SessionLimit.Absolute);
		after.Manager.TimeRemaining.Should().Be(Minutes(5));
	}

	[Fact]
	public void Session_continued_in_one_tab_is_taken_on_by_another_with_its_sign_in_time() {
		var storage = new SessionStorageArea();
		var time = new ManualTimeProvider();
		Action<SessionOptions> configure = o => {
			ContinueWithAbsolute(o);
		};
		using var first = new SessionTab(configure, storage: storage, time: time, shared: true);
		using var second = new SessionTab(configure, storage: storage, time: time, shared: true);

		time.Advance(Minutes(30));
		second.Manager.Status.Should().Be(SessionStatus.Expired);
		time.Advance(Minutes(5));
		first.Manager.ExtendSession();

		second.Page.ReturnToPage();
		second.Manager.Status.Should().Be(SessionStatus.Active);

		time.Advance(Minutes(20));
		first.Manager.RecordActivity();
		second.Page.ReturnToPage();
		second.Manager.Limit.Should().Be(SessionLimit.Absolute);
		second.Manager.TimeRemaining.Should().Be(Minutes(5));
	}

	[Fact]
	public void Record_keeps_when_the_session_started_apart_from_when_the_user_signed_in() {
		var signedIn = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
		var record = new SessionRecord("user-1", signedIn.AddMinutes(35), signedIn, signedIn.AddMinutes(40), Expired: false);

		SessionRecord.Parse(record.Serialize()).Should().Be(record);
	}

}

namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// <c>Limit</c> names the timeout that ends the session next, or ended it, so that a prompt
/// knows whether extending the session can help.
/// </summary>
public sealed class SessionLimitTests {

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	[Fact]
	public void Limit_is_idle_when_no_absolute_timeout_is_set() {
		using var tab = new SessionTab();

		tab.Manager.Limit.Should().Be(SessionLimit.Idle);

		tab.Time.Advance(Minutes(28));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);

		tab.Time.Advance(Minutes(2));
		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Limit_is_idle_while_the_idle_timeout_falls_first() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(60), Warning = TimeSpan.FromMinutes(3) });

		tab.Time.Advance(Minutes(28));

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Limit_is_absolute_once_activity_has_pushed_the_idle_timeout_past_it() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(60), Warning = TimeSpan.FromMinutes(3) });

		tab.Time.Advance(Minutes(25));
		tab.Manager.RecordActivity();
		tab.Manager.Limit.Should().Be(SessionLimit.Idle, "idle ends at minute 55, before the absolute limit at 60");

		tab.Time.Advance(Minutes(10));
		tab.Manager.RecordActivity();
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute, "idle would now end at minute 65");
	}

	[Fact]
	public void Limit_stays_absolute_after_an_absolute_expiry() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(60), Warning = TimeSpan.FromMinutes(3) });

		for (var i = 0; i < 5; i++) {
			tab.Time.Advance(Minutes(10));
			tab.Manager.RecordActivity();
		}
		tab.Time.Advance(Minutes(10));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
	}

	[Fact]
	public void Limit_stays_idle_after_an_idle_expiry_under_an_absolute_timeout() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(60), Warning = TimeSpan.FromMinutes(3) });

		tab.Time.Advance(Minutes(30));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Extending_in_the_warning_period_can_leave_the_absolute_timeout_as_the_limit() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(31), Warning = TimeSpan.FromMinutes(3) });

		// Idle from sign-in: the idle timeout falls at minute 30, its warning at 27.
		tab.Time.Advance(Minutes(28.5));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);

		// Extending at minute 28.5 moves the idle timeout to 58.5; the absolute one is 2.5 minutes away.
		tab.Manager.ExtendSession();

		tab.Manager.Status.Should().Be(SessionStatus.Warning, "the absolute timeout is inside the warning period");
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(2.5));
		tab.Statuses.Should().Equal(SessionStatus.Active, SessionStatus.Warning);
	}

	[Fact]
	public void Limit_is_absolute_when_both_timeouts_fall_together() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(30), Warning = TimeSpan.FromMinutes(3) });

		tab.Manager.Limit.Should().Be(SessionLimit.Absolute, "extending cannot move the deadline");
	}

	[Fact]
	public void Limit_is_idle_when_no_session_is_running() {
		using var tab = new SessionTab(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(30), Warning = TimeSpan.FromMinutes(3) }, signInAs: null);

		tab.Manager.Status.Should().Be(SessionStatus.Inactive);
		tab.Manager.Limit.Should().Be(SessionLimit.Idle);
	}

}

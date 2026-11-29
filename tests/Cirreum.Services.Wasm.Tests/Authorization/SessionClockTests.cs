namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// The status of a session is a function of three instants and the configured durations.
/// </summary>
public sealed class SessionClockTests {

	private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
	private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);
	private static readonly TimeSpan Warning = TimeSpan.FromMinutes(3);

	private static SessionReading Read(
		double minutesSinceStart,
		double lastActivityMinute = 0,
		double? absoluteMinutes = null,
		double absoluteWarningMinutes = 3,
		bool idle = true) =>
		SessionClock.Read(
			Start.AddMinutes(minutesSinceStart),
			Start,
			Start.AddMinutes(lastActivityMinute),
			new SessionLimits(
				idle ? Idle : null,
				Warning,
				absoluteMinutes is { } m ? TimeSpan.FromMinutes(m) : null,
				TimeSpan.FromMinutes(absoluteWarningMinutes)));

	[Fact]
	public void New_session_is_active_with_the_full_timeout_remaining() {
		var reading = Read(0);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.Remaining.Should().Be(Idle);
		reading.NextCheck.Should().Be(Idle - Warning, "the next change is entering the warning period");
	}

	[Theory]
	[InlineData(26.99, SessionStatus.Active)]
	[InlineData(27, SessionStatus.Warning)]
	[InlineData(29.99, SessionStatus.Warning)]
	[InlineData(30, SessionStatus.Expired)]
	[InlineData(600, SessionStatus.Expired)]
	public void Status_follows_the_time_since_the_last_activity(double minute, SessionStatus expected) {
		Read(minute).Status.Should().Be(expected);
	}

	[Fact]
	public void Warning_reading_is_checked_again_at_the_deadline() {
		var reading = Read(28);

		reading.Remaining.Should().Be(TimeSpan.FromMinutes(2));
		reading.NextCheck.Should().Be(TimeSpan.FromMinutes(2));
	}

	[Fact]
	public void Expired_reading_has_nothing_remaining() {
		var reading = Read(45);

		reading.Remaining.Should().Be(TimeSpan.Zero);
		reading.NextCheck.Should().Be(TimeSpan.Zero);
	}

	[Fact]
	public void Activity_moves_the_idle_deadline() {
		var reading = Read(40, lastActivityMinute: 26);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(16));
	}

	[Fact]
	public void Absolute_deadline_applies_when_it_is_nearer_than_the_idle_deadline() {
		var reading = Read(50, lastActivityMinute: 49, absoluteMinutes: 60);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(10));
	}

	[Fact]
	public void Absolute_deadline_expires_a_session_with_recent_activity() {
		Read(60, lastActivityMinute: 59, absoluteMinutes: 60).Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Absolute_deadline_does_not_shorten_a_session_whose_idle_deadline_is_nearer() {
		var reading = Read(10, absoluteMinutes: 600);

		reading.Remaining.Should().Be(TimeSpan.FromMinutes(20));
	}

	// -------------------------------------------------------------------------
	// Each limit warns inside its own period
	// -------------------------------------------------------------------------

	[Fact]
	public void Absolute_limit_warns_inside_its_own_longer_period() {
		// Active throughout; the absolute limit at minute 60 warns ten minutes ahead.
		var reading = Read(52, lastActivityMinute: 52, absoluteMinutes: 60, absoluteWarningMinutes: 10);

		reading.Status.Should().Be(SessionStatus.Warning);
		reading.Limit.Should().Be(SessionLimit.Absolute);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(8));
	}

	[Fact]
	public void Idle_limit_does_not_warn_inside_the_absolute_limits_period() {
		// Ten idle minutes: seven before the idle warning, which the absolute period does not bring forward.
		var reading = Read(10, absoluteMinutes: 600, absoluteWarningMinutes: 25);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.Limit.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Warning_reports_the_limit_that_is_warning_when_the_other_is_nearer_but_is_not() {
		// Minute 51, last active at 25: idle ends at 55 (4 left, not yet warning);
		// absolute ends at 60 (9 left, warning from 50).
		var reading = Read(51, lastActivityMinute: 25, absoluteMinutes: 60, absoluteWarningMinutes: 10);

		reading.Status.Should().Be(SessionStatus.Warning);
		reading.Limit.Should().Be(SessionLimit.Absolute);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(9));
		reading.NextCheck.Should().Be(TimeSpan.FromMinutes(1), "the idle limit begins to warn in a minute");
	}

	[Fact]
	public void Warning_reports_the_nearer_limit_when_both_are_warning() {
		// Minute 53, last active at 25: idle ends at 55 (2 left), absolute at 60 (7 left).
		var reading = Read(53, lastActivityMinute: 25, absoluteMinutes: 60, absoluteWarningMinutes: 10);

		reading.Status.Should().Be(SessionStatus.Warning);
		reading.Limit.Should().Be(SessionLimit.Idle);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(2));
		reading.NextCheck.Should().Be(TimeSpan.FromMinutes(2));
	}

	[Fact]
	public void Active_reading_is_checked_again_when_the_first_warning_period_begins() {
		// Idle would warn at minute 27; the absolute limit at 40 warns from minute 20.
		var reading = Read(5, absoluteMinutes: 40, absoluteWarningMinutes: 20);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.NextCheck.Should().Be(TimeSpan.FromMinutes(15));
	}

	[Fact]
	public void Expired_reading_names_the_limit_that_was_reached() {
		Read(45).Limit.Should().Be(SessionLimit.Idle);
		Read(60, lastActivityMinute: 59, absoluteMinutes: 60).Limit.Should().Be(SessionLimit.Absolute);
	}

	// -------------------------------------------------------------------------
	// A session with no idle limit
	// -------------------------------------------------------------------------

	[Fact]
	public void Without_an_idle_limit_only_the_absolute_limit_counts() {
		var reading = Read(45, absoluteMinutes: 60, idle: false);

		reading.Status.Should().Be(SessionStatus.Active, "45 idle minutes do not matter");
		reading.Limit.Should().Be(SessionLimit.Absolute);
		reading.Remaining.Should().Be(TimeSpan.FromMinutes(15));
		reading.NextCheck.Should().Be(TimeSpan.FromMinutes(12));
	}

	[Theory]
	[InlineData(56.99, SessionStatus.Active)]
	[InlineData(57, SessionStatus.Warning)]
	[InlineData(60, SessionStatus.Expired)]
	public void Without_an_idle_limit_status_follows_the_time_since_sign_in(double minute, SessionStatus expected) {
		Read(minute, absoluteMinutes: 60, idle: false).Status.Should().Be(expected);
	}

	[Fact]
	public void Clock_slightly_behind_the_last_activity_reads_as_no_time_passed() {
		var reading = Read(9.5, lastActivityMinute: 10);

		reading.Status.Should().Be(SessionStatus.Active);
		reading.Remaining.Should().Be(Idle);
	}

	[Fact]
	public void Clock_far_behind_the_last_activity_reads_as_expired() {
		Read(5, lastActivityMinute: 10).Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Clock_far_behind_the_sign_in_reads_as_expired() {
		Read(-5, lastActivityMinute: -5).Status.Should().Be(SessionStatus.Expired);
	}

}

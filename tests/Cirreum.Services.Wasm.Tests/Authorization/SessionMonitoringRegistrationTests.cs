namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// <c>AddSessionMonitoring</c> rejects option combinations that cannot work and chooses the
/// record store the options describe.
/// </summary>
public sealed class SessionMonitoringRegistrationTests {

	private static Action Register(Action<SessionOptions> configure) =>
		() => new ServiceCollection().AddSessionMonitoring(configure);

	private static IConfigurationSection Section(params (string Key, string? Value)[] settings) =>
		new ConfigurationBuilder()
			.AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>($"Session:{s.Key}", s.Value)))
			.Build()
			.GetSection("Session");

	private static SessionOptions Bound(IConfigurationSection section) =>
		new ServiceCollection()
			.AddSessionMonitoring(section)
			.BuildServiceProvider()
			.GetRequiredService<SessionOptions>();

	// -------------------------------------------------------------------------
	// Defaults
	// -------------------------------------------------------------------------

	[Fact]
	public void Defaults_follow_the_norm() {
		var options = new SessionOptions();

		options.Idle.Should().NotBeNull();
		options.Idle!.Timeout.Should().Be(TimeSpan.FromMinutes(30));
		options.Idle.Warning.Should().Be(TimeSpan.FromMinutes(3));
		options.Idle.TrackUserActivity.Should().BeTrue();
		options.Idle.TrackApiCalls.Should().BeTrue();
		options.Idle.RequireExplicitKeepAlive.Should().BeFalse();
		options.Absolute.Should().BeNull();
		options.ResumeAfterReload.Should().BeTrue();
		options.ExpiryBehavior.Should().Be(SessionExpiryBehavior.RequireSignIn);
		options.Scope.Should().Be(SessionScope.Tab);
	}

	[Fact]
	public void Default_options_are_accepted() {
		Register(_ => { }).Should().NotThrow();
	}

	[Fact]
	public void Absolute_limit_warns_five_minutes_ahead_unless_told_otherwise() {
		new AbsoluteLimitOptions { Timeout = TimeSpan.FromHours(8) }.Warning.Should().Be(TimeSpan.FromMinutes(5));
	}

	// -------------------------------------------------------------------------
	// One limit, the other, or both
	// -------------------------------------------------------------------------

	[Fact]
	public void Both_limits_are_accepted() {
		Register(o => {
			o.Idle = new() { Timeout = TimeSpan.FromMinutes(15), Warning = TimeSpan.FromMinutes(3) };
			o.Absolute = new() { Timeout = TimeSpan.FromHours(8), Warning = TimeSpan.FromMinutes(10) };
		}).Should().NotThrow();
	}

	[Fact]
	public void Absolute_limit_alone_is_accepted() {
		Register(o => {
			o.Idle = null;
			o.Absolute = new() { Timeout = TimeSpan.FromHours(8) };
		}).Should().NotThrow();
	}

	[Fact]
	public void No_limit_at_all_is_rejected() {
		Register(o => o.Idle = null).Should().Throw<ArgumentException>().WithMessage("*Idle, Absolute, or both*");
	}

	// -------------------------------------------------------------------------
	// Each limit's durations
	// -------------------------------------------------------------------------

	[Theory]
	[InlineData(0)]
	[InlineData(-5)]
	public void Idle_timeout_must_be_positive(int minutes) {
		Register(o => o.Idle!.Timeout = TimeSpan.FromMinutes(minutes))
			.Should().Throw<ArgumentException>().WithMessage("*Idle.Timeout*");
	}

	[Theory]
	[InlineData(0)]
	[InlineData(19)]
	[InlineData(-60)]
	public void Idle_warning_must_be_at_least_the_minimum(int seconds) {
		Register(o => o.Idle!.Warning = TimeSpan.FromSeconds(seconds))
			.Should().Throw<ArgumentException>().WithMessage("*Idle.Warning must be at least 20 seconds*");
	}

	[Fact]
	public void Idle_warning_of_the_minimum_is_accepted() {
		Register(o => o.Idle!.Warning = SessionOptions.MinimumWarning).Should().NotThrow();
	}

	[Theory]
	[InlineData(30)]
	[InlineData(45)]
	public void Idle_warning_must_be_shorter_than_its_timeout(int minutes) {
		Register(o => o.Idle!.Warning = TimeSpan.FromMinutes(minutes))
			.Should().Throw<ArgumentException>().WithMessage("*Idle.Warning must be shorter than Idle.Timeout*");
	}

	[Theory]
	[InlineData(0)]
	[InlineData(-60)]
	public void Absolute_timeout_must_be_positive(int minutes) {
		Register(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(minutes) })
			.Should().Throw<ArgumentException>().WithMessage("*Absolute.Timeout*");
	}

	[Fact]
	public void Absolute_warning_must_be_at_least_the_minimum() {
		Register(o => o.Absolute = new() { Timeout = TimeSpan.FromHours(8), Warning = TimeSpan.FromSeconds(5) })
			.Should().Throw<ArgumentException>().WithMessage("*Absolute.Warning must be at least 20 seconds*");
	}

	[Fact]
	public void Absolute_warning_must_be_shorter_than_its_timeout() {
		Register(o => o.Absolute = new() { Timeout = TimeSpan.FromMinutes(4) })
			.Should().Throw<ArgumentException>().WithMessage("*Absolute.Warning must be shorter than Absolute.Timeout*");
	}

	// -------------------------------------------------------------------------
	// Other combinations
	// -------------------------------------------------------------------------

	[Fact]
	public void Browser_scope_requires_resuming_after_reload() {
		Register(o => {
			o.Scope = SessionScope.Browser;
			o.ResumeAfterReload = false;
		}).Should().Throw<ArgumentException>().WithMessage("*ResumeAfterReload*");
	}

	[Fact]
	public void Session_manager_is_registered_by_its_implementation_type() {
		var services = new ServiceCollection().AddSessionMonitoring();

		// Startup discovers IAutoInitialize services by implementation type; a factory
		// registration would leave the session manager uninitialized.
		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionManager))
			.Which.ImplementationType.Should().Be(typeof(SessionManager));
	}

	[Theory]
	[InlineData(true, false, true)]
	[InlineData(false, false, false)]
	[InlineData(true, true, false)]
	public void Http_handler_is_registered_only_when_http_calls_can_extend_the_session(
		bool trackApiCalls,
		bool requireExplicitKeepAlive,
		bool expected) {
		var services = new ServiceCollection().AddSessionMonitoring(o => {
			o.Idle!.TrackApiCalls = trackApiCalls;
			o.Idle.RequireExplicitKeepAlive = requireExplicitKeepAlive;
		});

		services.Any(d => d.ServiceType == typeof(SessionHttpHandler)).Should().Be(expected);
	}

	[Fact]
	public void Http_handler_is_not_registered_without_an_idle_limit() {
		var services = new ServiceCollection().AddSessionMonitoring(o => {
			o.Idle = null;
			o.Absolute = new() { Timeout = TimeSpan.FromHours(8) };
		});

		services.Should().NotContain(d => d.ServiceType == typeof(SessionHttpHandler));
	}

	// -------------------------------------------------------------------------
	// Configuration
	// -------------------------------------------------------------------------

	[Fact]
	public void Limits_bind_from_configuration() {
		var options = Bound(Section(
			("Idle:Timeout", "00:15:00"),
			("Idle:Warning", "00:00:30"),
			("Idle:TrackApiCalls", "false"),
			("Absolute:Timeout", "08:00:00"),
			("Absolute:Warning", "00:10:00"),
			("Scope", "Browser")));

		options.Idle!.Timeout.Should().Be(TimeSpan.FromMinutes(15));
		options.Idle.Warning.Should().Be(TimeSpan.FromSeconds(30));
		options.Idle.TrackApiCalls.Should().BeFalse();
		options.Idle.TrackUserActivity.Should().BeTrue("a setting left out keeps its default");
		options.Absolute!.Timeout.Should().Be(TimeSpan.FromHours(8));
		options.Absolute.Warning.Should().Be(TimeSpan.FromMinutes(10));
		options.Scope.Should().Be(SessionScope.Browser);
	}

	[Fact]
	public void Idle_limit_keeps_its_defaults_when_configuration_sets_only_the_absolute_one() {
		var options = Bound(Section(("Absolute:Timeout", "08:00:00")));

		options.Idle!.Timeout.Should().Be(TimeSpan.FromMinutes(30));
		options.Absolute!.Timeout.Should().Be(TimeSpan.FromHours(8));
		options.Absolute.Warning.Should().Be(TimeSpan.FromMinutes(5));
	}

	[Theory]
	[InlineData("TimeoutMinutes", "45", "Idle:Timeout")]
	[InlineData("TrackUserActivity", "false", "Idle:TrackUserActivity")]
	[InlineData("TrackApiCalls", "false", "Idle:TrackApiCalls")]
	[InlineData("RequireExplicitKeepAlive", "true", "Idle:RequireExplicitKeepAlive")]
	public void Setting_that_is_no_longer_read_is_rejected_rather_than_ignored(string key, string value, string replacement) {
		var section = Section((key, value));

		var register = () => new ServiceCollection().AddSessionMonitoring(section);

		register.Should().Throw<ArgumentException>()
			.WithMessage($"*Session:{key}*no longer read*Session:{replacement}*");
	}

}

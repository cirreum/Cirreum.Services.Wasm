namespace Cirreum.Services.Wasm.Tests.Presence;

using Cirreum.Presence;
using Cirreum.Security;
using Cirreum.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Monitoring starts before the sign-in is known, so the monitor has to react to the sign-in
/// itself rather than leave the presence empty until the next refresh interval.
/// </summary>
public sealed class DefaultUserPresenceMonitorTests {

	private readonly ManualTimeProvider _time = new();
	private readonly IUserPresenceService _service = Substitute.For<IUserPresenceService>();
	private readonly IUserPresenceState _presence = Substitute.For<IUserPresenceState>();
	private readonly IStateManager _stateManager = Substitute.For<IStateManager>();
	private readonly IDisposable _subscription = Substitute.For<IDisposable>();
	private Action<IUserState>? _publish;

	private DefaultUserPresenceMonitor Create(IUserState user, int interval = 60_000) {
		this._stateManager.Get<IUserState>().Returns(user);
		this._stateManager
			.Subscribe(Arg.Do<Action<IUserState>>(handler => this._publish = handler))
			.Returns(this._subscription);
		return new(
			Options.Create(new UserPresenceMonitorOptions { RefreshInterval = interval }),
			this._service,
			this._presence,
			this._stateManager,
			NullLogger<DefaultUserPresenceMonitor>.Instance,
			this._time);
	}

	private static IUserState User(string? id) {
		var user = Substitute.For<IUserState>();
		user.IsAuthenticated.Returns(id is not null);
		user.Id.Returns(id ?? "");
		return user;
	}

	private int Updates => this._service.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IUserPresenceService.UpdateUserPresence));

	[Fact]
	public async Task A_sign_in_updates_the_presence_without_waiting_for_the_interval() {
		await using var monitor = this.Create(User(null));
		await monitor.StartMonitoringPresence();
		this.Updates.Should().Be(1);

		this._publish!(User("ada"));

		this.Updates.Should().Be(2);
	}

	[Fact]
	public async Task The_same_user_published_again_does_not_update_the_presence() {
		await using var monitor = this.Create(User(null));
		await monitor.StartMonitoringPresence();
		this._publish!(User("ada"));

		this._publish!(User("ada"));
		this._publish!(User("ada"));

		this.Updates.Should().Be(2);
	}

	[Fact]
	public async Task A_user_signed_in_before_monitoring_starts_is_updated_once() {
		await using var monitor = this.Create(User("ada"));
		await monitor.StartMonitoringPresence();

		this._publish!(User("ada"));

		this.Updates.Should().Be(1);
	}

	[Fact]
	public async Task A_sign_out_does_not_update_the_presence_and_the_next_sign_in_does() {
		await using var monitor = this.Create(User("ada"));
		await monitor.StartMonitoringPresence();

		this._publish!(User(null));
		this.Updates.Should().Be(1);

		this._publish!(User("ada"));
		this.Updates.Should().Be(2);
	}

	[Fact]
	public async Task The_presence_is_updated_at_every_interval() {
		await using var monitor = this.Create(User("ada"), interval: 10_000);
		await monitor.StartMonitoringPresence();

		this._time.Advance(TimeSpan.FromMilliseconds(9_999));
		this.Updates.Should().Be(1);

		this._time.Advance(TimeSpan.FromMilliseconds(1));
		this.Updates.Should().Be(2);
	}

	[Fact]
	public async Task A_failed_update_reports_unknown_and_the_next_interval_tries_again() {
		this._service.UpdateUserPresence().Returns(Task.FromException(new HttpRequestException("offline")), Task.CompletedTask);
		await using var monitor = this.Create(User("ada"));

		await monitor.StartMonitoringPresence();
		this._presence.Received(1).SetPresence(Arg.Is<UserPresence>(p => p.Status == PresenceStatus.Unknown));

		this._time.Advance(TimeSpan.FromMinutes(1));
		this.Updates.Should().Be(2);
		this._presence.ReceivedCalls().Should().HaveCount(1);
	}

	[Theory]
	[InlineData(-1)]
	[InlineData(6)]
	[InlineData(UserPresenceMonitorOptions.MinimumRefreshInterval)]
	public async Task An_interval_at_or_below_the_minimum_uses_the_default(int interval) {
		await using var monitor = this.Create(User("ada"), interval);
		await monitor.StartMonitoringPresence();

		this._time.Advance(TimeSpan.FromMilliseconds(UserPresenceMonitorOptions.DefaultRefreshInterval - 1));
		this.Updates.Should().Be(1);

		this._time.Advance(TimeSpan.FromMilliseconds(1));
		this.Updates.Should().Be(2);
	}

	[Fact]
	public async Task An_interval_of_zero_disables_monitoring() {
		await using var monitor = this.Create(User("ada"), interval: 0);

		await monitor.StartMonitoringPresence();

		monitor.IsMonitoring.Should().BeFalse();
		this.Updates.Should().Be(0);
		this._publish.Should().BeNull();
	}

	[Fact]
	public async Task Stopping_ends_the_updates() {
		await using var monitor = this.Create(User(null));
		await monitor.StartMonitoringPresence();

		await monitor.StopMonitoringPresence();
		this._time.Advance(TimeSpan.FromMinutes(5));

		this.Updates.Should().Be(1);
		this._subscription.Received(1).Dispose();
		monitor.IsMonitoring.Should().BeFalse();
	}

}
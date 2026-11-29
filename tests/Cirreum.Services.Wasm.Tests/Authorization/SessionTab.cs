namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Cirreum.Security;
using Cirreum.State;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// One browser tab running the application: its own session manager and clock, over storage
/// that may be shared with other tabs.
/// </summary>
internal sealed class SessionTab : IDisposable {

	public const string DefaultUserId = "user-1";

	private readonly Action<IUserState> _publishUser;

	public ManualTimeProvider Time { get; }
	public SessionStorageArea Storage { get; }
	public FakeSessionActivitySource Page { get; } = new();
	public SessionManager Manager { get; }
	public List<SessionStatus> Statuses { get; } = [];
	public int Started { get; private set; }
	public int Expired { get; private set; }
	public SessionLimit? ExpiredBy { get; private set; }

	public SessionTab(
		Action<SessionOptions>? configure = null,
		SessionStorageArea? storage = null,
		ManualTimeProvider? time = null,
		bool shared = false,
		bool persistent = true,
		string? signInAs = DefaultUserId) {

		this.Time = time ?? new ManualTimeProvider();
		this.Storage = storage ?? new SessionStorageArea();

		var options = new SessionOptions {
			Enabled = true,
			Idle = new() {
				Timeout = TimeSpan.FromMinutes(30),
				Warning = TimeSpan.FromMinutes(3),
				TrackApiCalls = false
			},
			Scope = shared ? SessionScope.Browser : SessionScope.Tab
		};
		configure?.Invoke(options);

		Action<IUserState>? userChanged = null;
		var stateManager = Substitute.For<IStateManager>();
		stateManager
			.Subscribe(Arg.Do<Action<IUserState>>(handler => userChanged = handler))
			.Returns(Substitute.For<IDisposable>());

		ISessionRecordStore store = persistent
			? new FakeSessionRecordStore(this.Storage, shared)
			: new InMemorySessionRecordStore();

		this.Manager = new SessionManager(options, stateManager, store, this.Page, NullLogger<SessionManager>.Instance, this.Time);
		this.Manager.StatusChanged += this.Statuses.Add;
		this.Manager.SessionStarted += () => this.Started++;
		this.Manager.SessionExpired += limit => { this.Expired++; this.ExpiredBy = limit; };
		this.Manager.InitializeAsync().AsTask().GetAwaiter().GetResult();
		this._publishUser = userChanged!;

		if (signInAs is not null) {
			this.SignIn(signInAs);
		}
	}

	/// <summary>
	/// Publishes an authenticated user, as the application does after sign-in, after a
	/// reload restores the user, and whenever the user's state is refreshed.
	/// </summary>
	public void SignIn(string userId = DefaultUserId) {
		var user = Substitute.For<IUserState>();
		user.IsAuthenticated.Returns(true);
		user.Id.Returns(userId);
		user.Name.Returns("Pat Example");
		this._publishUser(user);
	}

	/// <summary>
	/// Publishes an unauthenticated user, as the application does after sign-out or when
	/// authentication settles as anonymous.
	/// </summary>
	public void SignOut() {
		var user = Substitute.For<IUserState>();
		user.IsAuthenticated.Returns(false);
		this._publishUser(user);
	}

	public void Dispose() => this.Manager.Dispose();

}

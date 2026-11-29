namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// The page as the session manager hears of it: user input, and the tab being shown,
/// resumed or focused again.
/// </summary>
internal sealed class FakeSessionActivitySource : ISessionActivitySource {

	private Action? _onReturn;
	private Action? _onActivity;

	public bool IsRunning { get; private set; }
	public bool WatchesInput => this._onActivity is not null;
	public int Starts { get; private set; }
	public int Stops { get; private set; }

	public ValueTask StartAsync(Action onReturn, Action? onActivity) {
		this._onReturn = onReturn;
		this._onActivity = onActivity;
		this.IsRunning = true;
		this.Starts++;
		return default;
	}

	public ValueTask StopAsync() {
		this._onReturn = null;
		this._onActivity = null;
		this.IsRunning = false;
		this.Stops++;
		return default;
	}

	/// <summary>
	/// The user typed, clicked, moved the pointer or scrolled.
	/// </summary>
	public void UserInput() => this._onActivity?.Invoke();

	/// <summary>
	/// The tab was shown, resumed or focused again.
	/// </summary>
	public void ReturnToPage() => this._onReturn?.Invoke();

}

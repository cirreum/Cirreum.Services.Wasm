namespace Cirreum.Authorization;

/// <summary>
/// Releases a warning prompt's hold on the session when disposed. Disposing more than once
/// releases it once.
/// </summary>
internal sealed class SessionPromptHold(Action release) : IDisposable {

	private Action? _release = release;

	public void Dispose() {
		var release = this._release;
		this._release = null;
		release?.Invoke();
	}

}

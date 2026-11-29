namespace Cirreum.Authorization;

using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// Observes the page through the session activity script.
/// </summary>
/// <remarks>
/// A failure to load or call the script is logged and leaves the session running on its timer
/// and on the other activity it is told of.
/// </remarks>
internal sealed class BrowserSessionActivitySource(
	IJSRuntime js,
	ILogger<BrowserSessionActivitySource> logger
) : ISessionActivitySource, IAsyncDisposable {

	private const string ModuleUri = "./_content/Cirreum.Services.Wasm/sessionActivityMonitor.js";

	private IJSObjectReference? _module;
	private DotNetObjectReference<BrowserSessionActivitySource>? _self;
	private Action? _onReturn;
	private Action? _onActivity;

	// What the caller last asked for. The script loads asynchronously, so a stop can arrive
	// before the start it cancels has reached the script.
	private bool _wanted;

	public async ValueTask StartAsync(Action onReturn, Action? onActivity) {

		this._onReturn = onReturn;
		this._onActivity = onActivity;
		this._wanted = true;

		try {
			if (this._module is null) {
				var module = await js.InvokeAsync<IJSObjectReference>("import", ModuleUri);
				if (this._module is null) {
					this._module = module;
				} else {
					await module.DisposeAsync();
				}
			}
			if (this._wanted) {
				this._self ??= DotNetObjectReference.Create(this);
				await this._module.InvokeVoidAsync("start", this._self, this._onActivity is not null);
			}
		} catch (Exception ex) {
			logger.LogSessionActivitySourceError(ex);
		}
	}

	public async ValueTask StopAsync() {

		this._wanted = false;
		this._onReturn = null;
		this._onActivity = null;

		if (this._module is null) {
			return;
		}
		try {
			await this._module.InvokeVoidAsync("stop");
		} catch (Exception ex) {
			logger.LogSessionActivitySourceError(ex);
		}
	}

	/// <summary>
	/// Called by the script when the user provides input.
	/// </summary>
	[JSInvokable]
	public void OnActivity() => this._onActivity?.Invoke();

	/// <summary>
	/// Called by the script when the page is shown, resumed, or focused again.
	/// </summary>
	[JSInvokable]
	public void OnReturn() => this._onReturn?.Invoke();

	public async ValueTask DisposeAsync() {
		await this.StopAsync();
		if (this._module is not null) {
			try {
				await this._module.DisposeAsync();
			} catch (Exception ex) {
				logger.LogSessionActivitySourceError(ex);
			}
			this._module = null;
		}
		this._self?.Dispose();
		this._self = null;
	}

}

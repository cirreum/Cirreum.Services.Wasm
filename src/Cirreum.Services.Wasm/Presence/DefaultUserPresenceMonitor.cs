namespace Cirreum.Presence;

using Cirreum.Security;
using Cirreum.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Provider-agnostic monitor for user presence, compatible with Blazor WASM.
/// </summary>
/// <remarks>
/// The presence is updated when monitoring starts, when a user signs in, and then at every
/// refresh interval. Monitoring usually starts before the sign-in is known: the application
/// starts again when the identity provider redirects back to it, and reads the user afterwards.
/// </remarks>
sealed class DefaultUserPresenceMonitor(
	IOptions<UserPresenceMonitorOptions> userPresenceMonitorOptions,
	IUserPresenceService presenceService,
	IUserPresenceState presenceState,
	IStateManager stateManager,
	ILogger<DefaultUserPresenceMonitor> logger,
	TimeProvider? timeProvider = null
) : IUserPresenceMonitor, IAsyncDisposable {

	private readonly UserPresenceMonitorOptions _monitorOptions = userPresenceMonitorOptions.Value;
	private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
	private CancellationTokenSource? _cancellationTokenSource;
	private Task? _monitoringTask;
	private IDisposable? _userSubscription;
	private string? _signedInUserId;
	private bool _isDisposed;

	/// <inheritdoc/>
	public bool IsMonitoring { get; private set; }

	/// <inheritdoc/>
	public async Task StartMonitoringPresence() {

		if (this.IsMonitoring) {
			return;
		}

		try {

			var interval = this._monitorOptions.RefreshInterval;
			if (interval == 0) {
				// disabled...
				logger.LogDebug("Presence monitoring disabled (interval = 0)");
				return;
			}

			if (interval <= UserPresenceMonitorOptions.MinimumRefreshInterval) {
				// fallback to default value
				logger.LogWarning(
						"Configured refresh interval {ConfiguredInterval}ms is not above the minimum of {MinThreshold}ms. Using default interval of {DefaultInterval}ms",
						interval,
						UserPresenceMonitorOptions.MinimumRefreshInterval,
						UserPresenceMonitorOptions.DefaultRefreshInterval
					);
				interval = UserPresenceMonitorOptions.DefaultRefreshInterval;
			}

			this._cancellationTokenSource = new CancellationTokenSource();
			var token = this._cancellationTokenSource.Token;

			this._signedInUserId = SignedInUserId(stateManager.Get<IUserState>());
			this._userSubscription = stateManager.Subscribe<IUserState>(this.OnUserChanged);

			// Start the monitoring loop
			if (logger.IsEnabled(LogLevel.Debug)) {
				logger.LogDebug("Starting presence monitoring with interval: {Interval}ms", interval);
			}
			this._monitoringTask = this.MonitorPresenceLoop(TimeSpan.FromMilliseconds(interval), token);
			this.IsMonitoring = true;

		} catch (Exception ex) {
			logger.LogError(ex, "Failed to start presence monitoring");
			await this.Shutdown();
			throw;
		}

	}

	private async Task MonitorPresenceLoop(TimeSpan interval, CancellationToken cancellationToken) {
		try {
			while (!cancellationToken.IsCancellationRequested) {
				await this.UpdatePresenceAsync();
				await Task.Delay(interval, this._time, cancellationToken);
			}
		} catch (OperationCanceledException) {
			// Monitoring was stopped
		}
	}

	private void OnUserChanged(IUserState user) {

		// The same user is published again for a token renewal or an enriched profile. Only a
		// sign-in needs an update ahead of the interval.
		var userId = SignedInUserId(user);
		if (userId == this._signedInUserId) {
			return;
		}

		this._signedInUserId = userId;
		if (userId is not null) {
			// Not awaited: the sign-in does not wait for the presence. It handles its own errors.
			_ = this.UpdatePresenceAsync();
		}

	}

	private static string? SignedInUserId(IUserState user) => user.IsAuthenticated ? user.Id : null;

	/// <inheritdoc/>
	public async Task StopMonitoringPresence() {

		if (!this.IsMonitoring) {
			return;
		}

		logger.LogDebug("Stopping presence monitoring");

		try {
			await this.Shutdown();
		} finally {
			this.IsMonitoring = false;
		}

	}

	private async Task Shutdown() {

		this._userSubscription?.Dispose();
		this._userSubscription = null;

		if (this._cancellationTokenSource != null) {
			await this._cancellationTokenSource.CancelAsync();
			this._cancellationTokenSource.Dispose();
			this._cancellationTokenSource = null;
		}

		if (this._monitoringTask != null) {
			try {
				using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
				await this._monitoringTask.WaitAsync(timeoutCts.Token);
			} catch (OperationCanceledException) {
				logger.LogWarning("Timeout while waiting for monitoring task to complete");
			}
			this._monitoringTask = null;
		}
	}

	private async Task UpdatePresenceAsync() {

		if (this._isDisposed || (this._cancellationTokenSource?.Token.IsCancellationRequested ?? true)) {
			return;
		}

		// A failure is not retried here: the next interval is the retry.
		try {
			await presenceService.UpdateUserPresence();
		} catch (Exception ex) {
			logger.LogError(ex, "Error updating user presence.");
			presenceState.SetPresence(new UserPresence(
				Status: PresenceStatus.Unknown,
				Activity: null,
				Message: null
			));
		}
	}

	public async ValueTask DisposeAsync() {
		if (this._isDisposed) {
			return;
		}

		await this.StopMonitoringPresence();
		this._isDisposed = true;

	}

}
namespace Cirreum.Authorization;

/// <summary>
/// Reports what the user does in the page to the session manager.
/// </summary>
internal interface ISessionActivitySource {

	/// <summary>
	/// Starts reporting.
	/// </summary>
	/// <param name="onReturn">
	/// Called when the page is shown, resumed, or focused again.
	/// </param>
	/// <param name="onActivity">
	/// Called, at a throttled rate, when the user provides input; <see langword="null"/> to leave
	/// input unobserved.
	/// </param>
	ValueTask StartAsync(Action onReturn, Action? onActivity);

	/// <summary>
	/// Stops reporting.
	/// </summary>
	ValueTask StopAsync();

}

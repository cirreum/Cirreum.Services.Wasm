namespace Cirreum.Authorization;

/// <summary>
/// The limits a session runs under, taken from <see cref="SessionOptions"/>.
/// </summary>
/// <param name="IdleTimeout">The idle timeout, or <see langword="null"/> for no idle limit.</param>
/// <param name="IdleWarning">The warning period before the idle limit.</param>
/// <param name="AbsoluteTimeout">The absolute timeout, or <see langword="null"/> for no absolute limit.</param>
/// <param name="AbsoluteWarning">The warning period before the absolute limit.</param>
internal readonly record struct SessionLimits(
	TimeSpan? IdleTimeout,
	TimeSpan IdleWarning,
	TimeSpan? AbsoluteTimeout,
	TimeSpan AbsoluteWarning) {

	internal static SessionLimits From(SessionOptions options) => new(
		options.Idle?.Timeout,
		options.Idle?.Warning ?? TimeSpan.Zero,
		options.Absolute?.Timeout,
		options.Absolute?.Warning ?? TimeSpan.Zero);

}

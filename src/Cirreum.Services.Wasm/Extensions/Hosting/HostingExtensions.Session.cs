namespace Cirreum;

using Cirreum.Authorization;
using Cirreum.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

public static partial class HostingExtensions {

	/// <summary>
	/// Adds session monitoring services.
	/// </summary>
	/// <param name="services">The <see cref="IServiceCollection"/> to which the session monitoring services will be added.</param>
	/// <param name="configure">An optional delegate to configure the <see cref="SessionOptions"/>. If not provided, default options will be used.</param>
	/// <remarks>
	/// This method registers the necessary services for monitoring session activity, including HTTP
	/// monitoring and session-specific configuration. By default, session monitoring is enabled, but the
	/// behavior can be customized using the <paramref name="configure"/> delegate. HTTP monitoring is only
	/// registered when <see cref="IdleLimitOptions.TrackApiCalls"/> is enabled to avoid unnecessary overhead.
	/// </remarks>
	/// <returns>The <see cref="IServiceCollection"/> for method chaining.</returns>
	public static IServiceCollection AddSessionMonitoring(
		this IServiceCollection services,
		Action<SessionOptions>? configure = null) {

		// Ensure we have ClientState
		services.AddClientState();

		// Configure options
		var options = new SessionOptions {
			Enabled = true
		};
		configure?.Invoke(options);

		// Validate configuration
		ValidateOptions(options);

		// Register the configured options as a Singleton
		services.Replace(ServiceDescriptor.Singleton(options));

		// Where the session record is kept between page loads: nowhere, the tab's session
		// storage, or local storage shared by every tab of the application.
		services.Replace(ServiceDescriptor.Scoped<ISessionRecordStore>(sp => {
			if (!options.ResumeAfterReload) {
				return new InMemorySessionRecordStore();
			}
			var isShared = options.Scope == SessionScope.Browser;
			IAsyncStorageService storage = isShared
				? sp.GetRequiredService<ILocalStorageService>()
				: sp.GetRequiredService<ISessionStorageService>();
			return new BrowserSessionRecordStore(
				storage,
				isShared,
				sp.GetRequiredService<ILogger<BrowserSessionRecordStore>>());
		}));

		// What the user does in the page, as the session manager hears of it
		services.TryAddScoped<ISessionActivitySource, BrowserSessionActivitySource>();

		// Register Session Management scoped. Registered once however often this is called:
		// a second registration would be a second manager, with its own timer and its own writes.
		services.TryAddScoped<ISessionManager, SessionManager>();

		// Register HTTP monitoring if enabled, and once for the same reason
		if (options.Idle is { TrackApiCalls: true, RequireExplicitKeepAlive: false }
			&& !services.Any(d => d.ServiceType == typeof(SessionHttpHandler))) {
			services.AddScoped<SessionHttpHandler>();
			services.ConfigureAll<HttpClientFactoryOptions>(options => {
				options.HttpMessageHandlerBuilderActions.Add(builder => {
					builder.AdditionalHandlers.Add(
						builder.Services.GetRequiredService<SessionHttpHandler>()
					);
				});
			});
		}

		return services;

	}

	/// <summary>
	/// Adds session monitoring services configured from a configuration section.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configurationSection">The configuration section to bind to <see cref="SessionOptions"/>.</param>
	/// <returns>The <see cref="IServiceCollection"/> for method chaining.</returns>
	/// <exception cref="ArgumentException">
	/// The section holds a setting from an earlier version that is no longer read.
	/// </exception>
	public static IServiceCollection AddSessionMonitoring(
		this IServiceCollection services,
		IConfigurationSection configurationSection) {

		ThrowIfSupersededSettings(configurationSection);

		return services.AddSessionMonitoring(options => {
			configurationSection.Bind(options);
		});
	}

	// Settings that moved under Idle or changed type. Binding ignores a key it does not
	// recognise, which would leave a configured timeout silently replaced by the default.
	private static readonly (string Key, string Replacement)[] SupersededSettings = [
		("TimeoutMinutes", "Idle:Timeout"),
		("TrackUserActivity", "Idle:TrackUserActivity"),
		("TrackApiCalls", "Idle:TrackApiCalls"),
		("RequireExplicitKeepAlive", "Idle:RequireExplicitKeepAlive")
	];

	private static void ThrowIfSupersededSettings(IConfigurationSection section) {
		foreach (var (key, replacement) in SupersededSettings) {
			if (section.GetSection(key).Exists()) {
				throw new ArgumentException(
					$"Session setting '{section.Path}:{key}' is no longer read. Use '{section.Path}:{replacement}'.",
					nameof(section));
			}
		}
	}

	private static void ValidateOptions(SessionOptions options) {

		if (options.Idle is null && options.Absolute is null) {
			throw new ArgumentException(
				"Session monitoring needs a limit: set Idle, Absolute, or both",
				nameof(options));
		}

		if (options.Idle is { } idle) {
			ValidateLimit("Idle", idle.Timeout, idle.Warning, nameof(options));
		}

		if (options.Absolute is { } absolute) {
			ValidateLimit("Absolute", absolute.Timeout, absolute.Warning, nameof(options));
		}

		if (options.Scope == SessionScope.Browser && !options.ResumeAfterReload) {
			throw new ArgumentException(
				"A session shared across the browser is stored in the browser, so Scope = Browser requires ResumeAfterReload",
				nameof(options));
		}

		if (string.IsNullOrWhiteSpace(options.LogoutUrl)) {
			throw new ArgumentException("LogoutUrl cannot be null or empty", nameof(options));
		}

	}

	private static void ValidateLimit(string name, TimeSpan timeout, TimeSpan warning, string paramName) {

		if (timeout <= TimeSpan.Zero) {
			throw new ArgumentException($"{name}.Timeout must be greater than zero", paramName);
		}

		if (timeout > SessionOptions.MaximumTimeout) {
			throw new ArgumentException(
				$"{name}.Timeout must be no more than {SessionOptions.MaximumTimeout.TotalDays:0} days. To run without the {name.ToLowerInvariant()} limit, set {name} to null",
				paramName);
		}

		if (warning < SessionOptions.MinimumWarning) {
			throw new ArgumentException(
				$"{name}.Warning must be at least {SessionOptions.MinimumWarning.TotalSeconds:0} seconds",
				paramName);
		}

		if (warning >= timeout) {
			throw new ArgumentException($"{name}.Warning must be shorter than {name}.Timeout", paramName);
		}

	}

}
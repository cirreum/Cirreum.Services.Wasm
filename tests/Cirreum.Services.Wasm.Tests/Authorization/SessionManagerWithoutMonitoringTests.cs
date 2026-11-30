namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Cirreum.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using NSubstitute;

/// <summary>
/// An application that never calls <c>AddSessionMonitoring</c> still has a session manager:
/// the startup scan registers it, so everything it needs must be registered without it.
/// </summary>
public sealed class SessionManagerWithoutMonitoringTests {

	private static ServiceCollection AppServices() {
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton(Substitute.For<IJSRuntime>());
		Cirreum.HostingExtensions.AddCoreServices(services);
		Cirreum.HostingExtensions.AddClientState(services);
		return services;
	}

	private static ServiceCollection Scanned(ServiceCollection services) {
		services.AddApplicationInitializers(ServiceLifetime.Scoped);
		return services;
	}

	[Fact]
	public void The_startup_scan_registers_the_session_manager() {
		var services = Scanned(AppServices());

		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionManager));
	}

	[Fact]
	public async Task The_session_manager_resolves_and_is_inactive() {
		await using var provider = Scanned(AppServices()).BuildServiceProvider();
		await using var scope = provider.CreateAsyncScope();

		var manager = scope.ServiceProvider.GetRequiredService<ISessionManager>();

		manager.Status.Should().Be(SessionStatus.Inactive);
	}

	[Fact]
	public async Task Initializing_without_monitoring_starts_nothing() {
		await using var provider = Scanned(AppServices()).BuildServiceProvider();
		await using var scope = provider.CreateAsyncScope();
		var manager = scope.ServiceProvider.GetRequiredService<ISessionManager>();

		await ((IAutoInitialize)manager).InitializeAsync();

		manager.Status.Should().Be(SessionStatus.Inactive);
		scope.ServiceProvider.GetRequiredService<IJSRuntime>().ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public void Monitoring_added_afterwards_replaces_the_default_record_store() {
		var services = AppServices();
		Cirreum.HostingExtensions.AddSessionMonitoring(services);

		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionRecordStore));
		services.Should().ContainSingle(d => d.ServiceType == typeof(ISessionActivitySource));
		services.Single(d => d.ServiceType == typeof(ISessionRecordStore))
			.ImplementationFactory.Should().NotBeNull();
	}

}

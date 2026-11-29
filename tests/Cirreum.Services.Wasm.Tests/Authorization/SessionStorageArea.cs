namespace Cirreum.Services.Wasm.Tests.Authorization;

/// <summary>
/// A browser storage area holding the session record. Tabs given the same instance share it.
/// </summary>
internal sealed class SessionStorageArea {

	public string? Value { get; set; }

	public int Writes { get; set; }

}

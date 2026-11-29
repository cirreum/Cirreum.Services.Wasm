namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;
using Cirreum.Storage;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The stored record survives a round trip, anything else in its place is ignored, and a
/// storage failure is reported as no record.
/// </summary>
public sealed class SessionRecordTests {

	private static readonly DateTimeOffset SignedIn = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

	[Theory]
	[InlineData("user-1", false)]
	[InlineData("user-1", true)]
	[InlineData("auth0|64f0c2|with|separators", false)]
	[InlineData("b3f1c2d4-0000-4000-8000-000000000001", true)]
	public void Record_round_trips(string userId, bool expired) {
		var record = new SessionRecord(userId, SignedIn, SignedIn, SignedIn.AddMinutes(12.5), expired);

		SessionRecord.Parse(record.Serialize()).Should().Be(record);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not a session record")]
	[InlineData("1|123|456|0")]
	[InlineData("1|123|456|0|")]
	[InlineData("2|123|456|0|user-1")]
	[InlineData("1|abc|456|0|user-1")]
	[InlineData("1|123|-456|0|user-1")]
	[InlineData("1|123|456|2|user-1")]
	[InlineData("1|123|99999999999999999999|0|user-1")]
	public void Anything_else_is_not_a_record(string? text) {
		SessionRecord.Parse(text).Should().BeNull();
	}

	[Fact]
	public async Task Store_writes_reads_and_clears_through_the_storage_service() {
		var storage = Substitute.For<IAsyncStorageService>();
		string? stored = null;
		storage.SetItemAsStringAsync(BrowserSessionRecordStore.StorageKey, Arg.Do<string>(v => stored = v)).Returns(Task.CompletedTask);
		storage.GetItemAsStringAsync(BrowserSessionRecordStore.StorageKey).Returns(_ => Task.FromResult(stored));
		storage.RemoveItemAsync(BrowserSessionRecordStore.StorageKey).Returns(_ => { stored = null; return Task.CompletedTask; });
		var store = new BrowserSessionRecordStore(storage, isShared: false, NullLogger<BrowserSessionRecordStore>.Instance);
		var record = new SessionRecord("user-1", SignedIn, SignedIn, SignedIn.AddMinutes(5), Expired: false);

		await store.WriteAsync(record);
		(await store.ReadAsync()).Should().Be(record);

		await store.ClearAsync();
		(await store.ReadAsync()).Should().BeNull();
	}

	[Fact]
	public async Task Storage_failure_is_reported_as_no_record() {
		var storage = Substitute.For<IAsyncStorageService>();
		storage.GetItemAsStringAsync(Arg.Any<string>()).Returns<Task<string?>>(_ => throw new InvalidOperationException("storage unavailable"));
		storage.SetItemAsStringAsync(Arg.Any<string>(), Arg.Any<string>()).Returns<Task>(_ => throw new InvalidOperationException("quota exceeded"));
		storage.RemoveItemAsync(Arg.Any<string>()).Returns<Task>(_ => throw new InvalidOperationException("storage unavailable"));
		var store = new BrowserSessionRecordStore(storage, isShared: true, NullLogger<BrowserSessionRecordStore>.Instance);

		(await store.ReadAsync()).Should().BeNull();
		await store.Invoking(s => s.WriteAsync(new SessionRecord("user-1", SignedIn, SignedIn, SignedIn, false)).AsTask()).Should().NotThrowAsync();
		await store.Invoking(s => s.ClearAsync().AsTask()).Should().NotThrowAsync();
		store.IsShared.Should().BeTrue();
	}

}

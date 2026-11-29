namespace Cirreum.Services.Wasm.Tests;

/// <summary>
/// A clock moved by the test. Time can pass with timers firing as they come due
/// (<see cref="Advance"/>), or without any timer firing (<see cref="Suspend"/>) — the state a
/// browser leaves a suspended tab in.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider {

	private readonly List<ManualTimer> _timers = [];
	private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

	public override DateTimeOffset GetUtcNow() => this._now;

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) {
		var timer = new ManualTimer(this, callback, state, this._now + dueTime);
		this._timers.Add(timer);
		return timer;
	}

	/// <summary>
	/// Moves the clock forward, firing each timer at the moment it comes due.
	/// </summary>
	public void Advance(TimeSpan duration) {
		var target = this._now + duration;
		while (this.NextDue(target) is { } timer) {
			this._now = timer.DueAt;
			this.Fire(timer);
		}
		this._now = target;
	}

	/// <summary>
	/// Moves the clock without firing any timer.
	/// </summary>
	public void Suspend(TimeSpan duration) => this._now += duration;

	/// <summary>
	/// Moves the clock backwards without firing any timer.
	/// </summary>
	public void SetBack(TimeSpan duration) => this._now -= duration;

	/// <summary>
	/// Fires every timer that is already overdue, earliest first, at the current time.
	/// </summary>
	public void Resume() {
		while (this.NextDue(this._now) is { } timer) {
			this.Fire(timer);
		}
	}

	private ManualTimer? NextDue(DateTimeOffset limit) =>
		this._timers.Where(t => t.DueAt <= limit).OrderBy(t => t.DueAt).FirstOrDefault();

	private void Fire(ManualTimer timer) {
		this._timers.Remove(timer);
		timer.Invoke();
	}

	private sealed class ManualTimer(
		ManualTimeProvider owner,
		TimerCallback callback,
		object? state,
		DateTimeOffset dueAt
	) : ITimer {

		public DateTimeOffset DueAt { get; private set; } = dueAt;

		public void Invoke() => callback(state);

		public bool Change(TimeSpan dueTime, TimeSpan period) {
			this.DueAt = owner._now + dueTime;
			if (!owner._timers.Contains(this)) {
				owner._timers.Add(this);
			}
			return true;
		}

		public void Dispose() => owner._timers.Remove(this);

		public ValueTask DisposeAsync() {
			this.Dispose();
			return ValueTask.CompletedTask;
		}

	}

}

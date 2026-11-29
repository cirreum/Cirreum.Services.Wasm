namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// While a prompt is asking the user to answer an idle warning, moving the pointer over it is
/// not an answer. Only an explicit request to extend is.
/// </summary>
public sealed class SessionWarningPromptTests {

	private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

	private static void WithAbsolute(SessionOptions o) =>
		o.Absolute = new() { Timeout = Minutes(60), Warning = Minutes(10) };

	[Fact]
	public void Input_answers_an_idle_warning_when_no_prompt_is_declared() {
		using var tab = new SessionTab();

		tab.Time.Advance(Minutes(28));
		tab.Page.UserInput();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
	}

	[Fact]
	public void Input_does_not_answer_an_idle_warning_while_a_prompt_is_declared() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));

		using var prompt = tab.Manager.BeginWarningPrompt();
		tab.Page.UserInput();
		tab.Manager.RecordActivity();

		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.TimeRemaining.Should().Be(Minutes(2));
	}

	[Fact]
	public void Extending_answers_an_idle_warning_while_a_prompt_is_declared() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));

		using var prompt = tab.Manager.BeginWarningPrompt();
		tab.Manager.ExtendSession();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
		tab.Manager.TimeRemaining.Should().Be(Minutes(30));
	}

	[Fact]
	public void Unanswered_prompt_lets_the_session_expire_whatever_the_input() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));

		using var prompt = tab.Manager.BeginWarningPrompt();
		tab.Time.Advance(Minutes(1));
		tab.Page.UserInput();
		tab.Time.Advance(Minutes(1));

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
		tab.ExpiredBy.Should().Be(SessionLimit.Idle);
	}

	[Fact]
	public void Input_past_the_deadline_expires_the_session_while_a_prompt_is_declared() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));
		using var prompt = tab.Manager.BeginWarningPrompt();

		// The tab is suspended past the deadline; no timer runs. Then the pointer moves.
		tab.Time.Suspend(Minutes(10));
		tab.Page.UserInput();

		tab.Manager.Status.Should().Be(SessionStatus.Expired);
	}

	[Fact]
	public void Input_counts_again_once_the_prompt_ends() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));

		var prompt = tab.Manager.BeginWarningPrompt();
		prompt.Dispose();
		tab.Page.UserInput();

		tab.Manager.Status.Should().Be(SessionStatus.Active);
	}

	[Fact]
	public void Declared_prompt_does_not_stop_input_extending_an_active_session() {
		using var tab = new SessionTab();

		using var prompt = tab.Manager.BeginWarningPrompt();
		tab.Time.Advance(Minutes(20));
		tab.Page.UserInput();

		tab.Manager.TimeRemaining.Should().Be(Minutes(30));
	}

	[Fact]
	public void Declared_prompt_does_not_stop_input_keeping_the_idle_limit_away_during_an_absolute_warning() {
		using var tab = new SessionTab(WithAbsolute);

		// Last active at minute 25: idle ends at 55 and warns from 52. The absolute limit at 60
		// warns from 50, so at minute 51 the warning is the absolute one.
		tab.Time.Advance(Minutes(25));
		tab.Manager.RecordActivity();
		tab.Time.Advance(Minutes(26));
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);

		using var prompt = tab.Manager.BeginWarningPrompt();
		tab.Page.UserInput();
		tab.Time.Advance(Minutes(5));

		// Minute 56. Had the input been ignored, the idle limit would have ended the session at 55.
		tab.Manager.Status.Should().Be(SessionStatus.Warning);
		tab.Manager.Limit.Should().Be(SessionLimit.Absolute);
		tab.Manager.TimeRemaining.Should().Be(Minutes(4));
	}

	[Fact]
	public void Each_prompt_is_counted_and_ending_one_twice_ends_it_once() {
		using var tab = new SessionTab();
		tab.Time.Advance(Minutes(28));

		var first = tab.Manager.BeginWarningPrompt();
		var second = tab.Manager.BeginWarningPrompt();
		first.Dispose();
		first.Dispose();

		tab.Page.UserInput();
		tab.Manager.Status.Should().Be(SessionStatus.Warning, "the second prompt is still declared");

		second.Dispose();
		tab.Page.UserInput();
		tab.Manager.Status.Should().Be(SessionStatus.Active);
	}

}

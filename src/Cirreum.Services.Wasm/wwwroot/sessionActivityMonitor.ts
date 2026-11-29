// Tells the session manager what the user does in the page. Two signals, kept apart:
//   OnActivity - the user provided input. Extends the session.
//   OnReturn   - the page was shown, resumed or focused again. Checks the session against
//                the clock, and is not activity.

// The session's timeout is measured in minutes, so one activity report every few seconds is
// all the precision it can use.
const throttleMs = 5000;

// Input that shows a person is present. Pointer events cover mouse, pen and touch.
const inputEvents = ['keydown', 'pointerdown', 'pointermove', 'wheel'];

let dotNetRef: any = null;
let watchingInput = false;
let lastReport = 0;

function invoke(method: string): void {
	// The reference is disposed with the application; a call that loses that race is of no interest.
	dotNetRef?.invokeMethodAsync(method).catch(() => { });
}

function onInput(): void {
	const now = Date.now();
	if (now - lastReport > throttleMs) {
		lastReport = now;
		invoke('OnActivity');
	}
}

// Timers do not run while a tab is suspended, so a session can pass its deadline unnoticed.
// The moment the page is shown, resumed or focused again is reported unthrottled, so the
// session is checked before anything else happens.
function onReturn(): void {
	invoke('OnReturn');
}

function onVisibilityChange(): void {
	if (document.visibilityState === 'visible') {
		invoke('OnReturn');
	}
}

/**
 * Starts reporting to .NET.
 * @param ref .NET object reference exposing JS-invokable OnActivity and OnReturn methods
 * @param watchInput Whether user input is reported as activity
 */
export function start(ref: any, watchInput: boolean): void {
	stop();
	dotNetRef = ref;
	lastReport = 0;

	if (watchInput) {
		watchingInput = true;
		inputEvents.forEach(event => {
			document.addEventListener(event, onInput, { passive: true });
		});
		// Scroll events do not bubble; capturing sees the ones from inner scroll containers.
		document.addEventListener('scroll', onInput, { passive: true, capture: true });
	}

	document.addEventListener('visibilitychange', onVisibilityChange);
	document.addEventListener('resume', onReturn);
	window.addEventListener('focus', onReturn);
}

/**
 * Stops reporting.
 */
export function stop(): void {
	if (dotNetRef === null) {
		return;
	}
	dotNetRef = null;

	if (watchingInput) {
		watchingInput = false;
		inputEvents.forEach(event => {
			document.removeEventListener(event, onInput);
		});
		document.removeEventListener('scroll', onInput, { capture: true });
	}

	document.removeEventListener('visibilitychange', onVisibilityChange);
	document.removeEventListener('resume', onReturn);
	window.removeEventListener('focus', onReturn);
}

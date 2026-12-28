/**
 * Switches between the list, an entry and its form on one page. The address changes without a request, so it also works
 * offline, and Next updates useSearchParams.
 */

/** Opens a view of the current page. The browser's back button returns to the one before. */
export function openView(query: string) {
    window.history.pushState({ openedInApp: true }, '', window.location.pathname + query);
    window.scrollTo(0, 0);
}

/** Shows another view in place of the current one, so that back does not return to it. */
export function replaceView(query: string) {
    belowDialog(() => {
        window.history.replaceState({ openedInApp: window.history.state?.openedInApp }, '', window.location.pathname + query);
        window.scrollTo(0, 0);
    });
}

/** Goes back to the view this one was opened from. After a direct link or a login there is none, then to `fallback`. */
export function leaveView(fallback: string) {
    belowDialog(() => {
        if (window.history.state?.openedInApp) window.history.back();
        else replaceView(fallback);
    });
}

const DIALOG_STEP = 'feedbackForm';

/** Whether the current step of the history is the one of the open feedback form. */
export const isDialogStep = () => !!window.history.state?.[DIALOG_STEP];

/** Adds a step for the feedback form, with the address of the page below. */
export function addDialogStep() {
    window.history.pushState({ ...window.history.state, [DIALOG_STEP]: true }, '', window.location.href);
}

let leftStep: unknown;

/** Goes back from the step of the feedback form. The history follows a little later, so a second call until then does nothing. */
export function leaveDialogStep() {
    if (leftStep === window.history.state) return;
    leftStep = window.history.state;
    window.history.back();
}

/** A view can change while the feedback form is open above it. The form closes first, and keeps its input. */
function belowDialog(change: () => void) {
    if (!isDialogStep()) return change();
    window.addEventListener('popstate', change, { once: true });
    leaveDialogStep();
}

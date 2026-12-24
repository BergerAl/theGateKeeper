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
    window.history.replaceState({ openedInApp: window.history.state?.openedInApp }, '', window.location.pathname + query);
    window.scrollTo(0, 0);
}

/** Goes back to the view this one was opened from. After a direct link or a login there is none, then to `fallback`. */
export function leaveView(fallback: string) {
    if (window.history.state?.openedInApp) window.history.back();
    else replaceView(fallback);
}

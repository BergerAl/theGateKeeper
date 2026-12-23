/** What Keycloak adds to the address after a login. No page may use these names for its own parameters. */
const LOGIN_PARAMS = new Set(['code', 'state', 'session_state', 'iss', 'error', 'error_description', 'error_uri']);

const isLoginParam = (part: string) => [...new URLSearchParams(part).keys()].some(key => LOGIN_PARAMS.has(key));

/** Path, query and hash without the login parameters. Everything else stays exactly as it was written. */
function addressWithoutLoginParams({ pathname, search, hash }: Pick<URL, 'pathname' | 'search' | 'hash'>): string {
    const query = search.slice(1).split('&').filter(part => part && !isLoginParam(part)).join('&');
    return pathname + (query && `?${query}`) + (isLoginParam(hash.slice(1)) ? '' : hash);
}

/** Pass this to signinRedirect, so that the user comes back to the current address after the login. */
export function loginReturnState(): { returnTo: string } {
    return { returnTo: addressWithoutLoginParams(window.location) };
}

/** Removes the login parameters from the address bar and returns the address that is left. */
export function cleanAddressBar(): string {
    const { pathname, search, hash } = window.location;
    const address = addressWithoutLoginParams(window.location);
    if (address !== pathname + search + hash) {
        window.history.replaceState(null, '', address);
    }
    return address;
}

/**
 * The address to open after the login, from the state of loginReturnState. Undefined when it is not a path on this
 * site. It is checked after parsing, because the parser drops tabs and line breaks, resolves dots and turns
 * backslashes into slashes: "/\t/evil", "/.//evil" and "/\evil" all end up as "//evil", which is another site.
 */
export function safeReturnAddress(loginState: unknown): string | undefined {
    const returnTo = (loginState as { returnTo?: unknown } | null | undefined)?.returnTo;
    if (typeof returnTo !== 'string' || !returnTo.startsWith('/')) return undefined;
    try {
        const url = new URL(returnTo, window.location.origin);
        if (url.origin !== window.location.origin || url.pathname.startsWith('//')) return undefined;
        return addressWithoutLoginParams(url);
    } catch {
        return undefined;
    }
}

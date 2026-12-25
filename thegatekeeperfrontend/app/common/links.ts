/** Whether the form can send it. The backend checks more. */
export function isLink(text: string): boolean {
    try {
        return /^https:\/\/[^/]/i.test(text) && !!new URL(text);
    } catch {
        return false;
    }
}

/** The site a link leads to. Undefined for an address the browser does not understand, which must not break the page. */
export function siteOf(link: string): string | undefined {
    try {
        const { protocol, hostname } = new URL(link);
        return protocol === 'https:' ? hostname : undefined;
    } catch {
        return undefined;
    }
}

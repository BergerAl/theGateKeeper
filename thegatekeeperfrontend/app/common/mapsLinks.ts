import { PlaceDtoV1 } from '@/types';
import { isLink, siteOf } from './links';

/**
 * Whether the backend will take it (GoogleMapsLink.cs). Only the list of country domains is not known here. A second
 * link inside was pasted behind the first one, and nobody can tell where the first one ends.
 */
function isMapsLink(text: string): boolean {
    if (!isLink(text) || /^https:\/\/[^/?#]*@|.https?:\/\/|\\/i.test(text)) return false;
    const { hostname, pathname, port } = new URL(text);
    if (port) return false;
    if (hostname === 'maps.app.goo.gl') return pathname.length > 1;
    if (hostname === 'goo.gl') return pathname.startsWith('/maps/');
    const google = /^(www\.|maps\.)?google\.(com|cat|[a-z]{2}|com?\.[a-z]{2})$/.exec(hostname);
    return !!google && (/^\/maps(\/|$)/.test(pathname) || (google[1] === 'maps.' && pathname === '/'));
}

/**
 * The first Google Maps link of a text. The share dialog of Google Maps often puts the name and the address in front of
 * it. Quotes and punctuation around the link do not belong to it. A bracket stays when it was opened in the link.
 */
function pickMapsLink(text: string): string | undefined {
    for (const [found] of text.matchAll(/https:\/\/[^\s<>"\u00AD\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]+/gi)) {
        const link = found.replace(found.includes('(')
            ? /[.,;:!?'\]}\u00AB\u00BB\u2018-\u201F\u2026\u2039\u203A]+$/
            : /[.,;:!?'\]})\u00AB\u00BB\u2018-\u201F\u2026\u2039\u203A]+$/, '');
        if (isMapsLink(link)) return link;
    }
    return undefined;
}

/** The link to save. Undefined when there is text around it, because then it is not known where the link ends. */
export const readMapsLink = (value: string): string | undefined => /\s/.test(value.trim()) ? undefined : pickMapsLink(value);

/**
 * What the field holds after an input. People tap into the filled field and paste behind the old link, so the added
 * text decides: a link in it replaces everything. Without one, or when it is not clear what was added, the text stays
 * as it is and `readMapsLink` refuses it.
 */
export function changeMapsLink(old: string, next: string): string {
    if (next.startsWith(old)) return pickMapsLink(next.slice(old.length)) ?? next;
    if (next.endsWith(old)) return pickMapsLink(next.slice(0, -old.length)) ?? next;
    const startsWithLink = /^\s*https:/i;
    return startsWithLink.test(old) && startsWithLink.test(next) ? next : pickMapsLink(next) ?? next;
}

/** Opens the stored link, or without one a search for the name and the city. */
export function mapsAddress({ name, city, mapsLink }: Pick<PlaceDtoV1, 'name' | 'city' | 'mapsLink'>): string {
    if (mapsLink && siteOf(mapsLink)) return mapsLink;
    return `https://www.google.com/maps/search/?${new URLSearchParams({ api: '1', query: [name, city].filter(Boolean).join(', ') })}`;
}

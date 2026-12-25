import { PlaceDtoV1 } from '@/types';
import { isLink, siteOf } from './links';

/** Whether it looks like a link to Google Maps. The backend knows every Google domain and decides (GoogleMapsLink.cs). */
function isMapsLink(text: string): boolean {
    if (!isLink(text)) return false;
    const { hostname, pathname } = new URL(text);
    return hostname === 'maps.app.goo.gl'
        || (hostname === 'goo.gl' && pathname.startsWith('/maps/'))
        || /^maps\.google\.[a-z.]+$/.test(hostname)
        || (/^(www\.)?google\.[a-z.]+$/.test(hostname) && /^\/maps(\/|$)/.test(pathname));
}

/** The first Google Maps link of a text. The share dialog of Google Maps often puts the name and the address in front of it. */
export function pickMapsLink(text: string): string | undefined {
    const trimmed = text.trim();
    if (!/\s/.test(trimmed) && isMapsLink(trimmed)) return trimmed;
    for (const [found] of text.matchAll(/https:\/\/[^\s<>"\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]+/gi)) {
        const link = found.replace(/[.,;:!?'*_\]}]+$/, '');
        const picked = link.includes('(') ? link : link.replace(/[).,]+$/, '');
        if (isMapsLink(picked)) return picked;
    }
    return undefined;
}

/** Opens the stored link, or without one a search for the name and the city. */
export function mapsAddress({ name, city, mapsLink }: Pick<PlaceDtoV1, 'name' | 'city' | 'mapsLink'>): string {
    if (mapsLink && siteOf(mapsLink)) return mapsLink;
    return `https://www.google.com/maps/search/?${new URLSearchParams({ api: '1', query: [name, city].filter(Boolean).join(', ') })}`;
}

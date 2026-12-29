/**
 * Calendar days as text (2026-12-25), without a time and a time zone. toISOString would give the day in UTC, which in
 * Germany is still yesterday during the first hours after midnight.
 */

/** Today on this device. */
export function today(): string {
    const now = new Date();
    const pad = (value: number, length: number) => String(value).padStart(length, '0');
    return `${pad(now.getFullYear(), 4)}-${pad(now.getMonth() + 1, 2)}-${pad(now.getDate(), 2)}`;
}

export function formatDay(day: string): string {
    const date = new Date(`${day}T00:00:00Z`);
    return Number.isNaN(date.getTime()) ? day : date.toLocaleDateString('en-GB', { dateStyle: 'medium', timeZone: 'UTC' });
}

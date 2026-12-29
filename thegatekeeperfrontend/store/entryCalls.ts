import { domainUrlPrefix } from './backEndCalls';

export type EntryKind = 'recipe' | 'place';

/** What every entry has, whatever its kind. */
export interface Entry {
    id: string;
    version: number;
    tags: string[];
    notes: string;
    groupId: string | null;
    groupName: string | null;
    isMine: boolean;
    mayDeleteAndMove: boolean;
    updatedAt: string;
}

/** What a list knows about an entry. */
export type EntrySummary = Pick<Entry, 'id' | 'tags' | 'groupId' | 'groupName'>;

/** The limits of the backend (EntryText.cs), which checks them again. */
export const entryLimits = { notes: 5000, tags: 10, tag: 30, link: 2000, search: 100 };

/** A failed call. Without a status the server was not reached. */
export class EntryError<E = unknown> extends Error {
    constructor(
        message: string,
        /** The token that was used, to try again only with a new one. */
        readonly token: string | undefined,
        readonly status?: number,
        /** The entry as it is now, when a change was based on an older version. */
        readonly current?: E,
    ) {
        super(message);
    }
}

export const toEntryError = <E>(error: unknown): EntryError<E> =>
    error instanceof EntryError ? error : new EntryError<E>('The request failed. Please try again later.', undefined, 0);

/** The fields that hold a link. */
const linkFields = ['sourceLink', 'mapsLink', 'link'];

/**
 * Letters with accents as one character. Some devices type them as two, and the backend cannot convert them (see
 * EntryText.ToSearchForm), so that the search would not find them. A link stays as it was pasted.
 */
const toBody = (body: object) => JSON.stringify(body, (key, value: unknown) =>
    typeof value === 'string' && !linkFields.includes(key) ? value.normalize('NFC') : value);

const TIME_LIMIT_MS = 30_000;

interface CallOptions {
    body?: object;
    signal?: AbortSignal;
}

export const callEntries = <T = void>(kind: EntryKind, token: string | undefined, method: string, path: string, options?: CallOptions): Promise<T> =>
    callApi<T>(token, method, `/api/${kind}s${path}`,
        `The server did not answer. The ${kind} may already have been ${method === 'DELETE' ? 'deleted' : 'saved'}, so please check the list before you try again.`, options);

/**
 * A phone that loses its connection can leave a call open for minutes. It ends after the time limit, answer included.
 * `noAnswer` is the message for a change that may have been stored although no answer came.
 */
export async function callApi<T = void>(token: string | undefined, method: string, address: string, noAnswer: string, options: CallOptions = {}): Promise<T> {
    const unreachable = 'The server is not reachable. Please check your connection.';
    const call = new AbortController();
    let timedOut = false;
    const timer = setTimeout(() => {
        timedOut = true;
        call.abort();
    }, TIME_LIMIT_MS);
    const abort = () => call.abort();
    options.signal?.addEventListener('abort', abort);

    let response: Response | undefined;
    let text: string;
    try {
        response = await fetch(domainUrlPrefix() + address, {
            method,
            headers: {
                Authorization: `Bearer ${token}`,
                ...(options.body && { 'Content-Type': 'application/json' }),
            },
            body: options.body && toBody(options.body),
            signal: call.signal,
        });
        text = await response.text();
    } catch {
        throw new EntryError(method !== 'GET' && (timedOut || response?.ok) ? noAnswer : unreachable, token);
    } finally {
        clearTimeout(timer);
        options.signal?.removeEventListener('abort', abort);
    }

    let answer: unknown;
    try {
        answer = JSON.parse(text);
    } catch {
        // No content, or an error page of nginx.
    }
    if (response.ok) return answer as T;

    // The answers of nginx while the backend is away.
    if ([502, 503, 504].includes(response.status)) throw new EntryError(unreachable, token, response.status);
    if (response.status === 401) throw new EntryError('Your login was not accepted or has expired. Please log in again.', token, 401);
    const problem = answer as { message?: string, detail?: string, current?: unknown } | undefined;
    throw new EntryError(problem?.message ?? problem?.detail ?? 'The request failed. Please try again later.', token, response.status, problem?.current);
}

export const entryPath = (id: string) => `/${encodeURIComponent(id)}`;

/** The filters every list has. `scope` is empty for all entries, "personal", or the id of a group. */
export interface EntryFilters {
    search: string;
    scope: string;
    tag: string;
}

/** The address of one page of a list. `more` holds the filters of one kind; empty ones are left out. */
export function searchPath({ search, scope, tag }: EntryFilters, more: Record<string, string>, before?: string): string {
    const query = new URLSearchParams();
    const all = {
        search: search.trim().normalize('NFC'),
        ...(scope === 'personal' ? { personal: 'true' } : { groupId: scope }),
        tag,
        ...more,
        before,
    };
    for (const [name, value] of Object.entries(all)) {
        if (value) query.set(name, value);
    }
    // Not query.size, which Safari 16 does not have.
    const text = query.toString();
    return text && `?${text}`;
}

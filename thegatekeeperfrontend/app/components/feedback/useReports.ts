import { useCallback, useEffect, useRef, useState } from 'react';
import { EntryError, toEntryError } from '@/store/entryCalls';
import { useAppSelector } from '@/store/hooks';

interface ReportPage<R> {
    reports: R[];
    hasMore: boolean;
}

/** A list of reports. It loads again after a new report and when the user comes back to the app, for example from a push message. */
export function useReports<R>(
    /** Another function means another list, for example after a filter changed. */
    loadPage: (token: string | undefined, before?: string, signal?: AbortSignal) => Promise<ReportPage<R>>,
    /** The same function on every call. */
    idOf: (report: R) => string,
    accessToken: string | undefined,
) {
    const sentCount = useAppSelector(state => state.feedbackSlice.sentCount);
    const [page, setPage] = useState<ReportPage<R>>();
    const [error, setError] = useState<EntryError>();
    const [busy, setBusy] = useState(false);
    const token = useRef(accessToken);
    token.current = accessToken;
    const running = useRef<AbortController>(undefined);
    /** How many reports of which list are on the screen. */
    const shown = useRef({ loadPage, count: 0 });

    /** Loads at least `count` reports, or the page after the ones in `previous`. */
    const load = useCallback(async (count: number, previous: R[]) => {
        running.current?.abort();
        const own = running.current = new AbortController();
        setBusy(true);
        setError(undefined);
        try {
            let reports = previous;
            let hasMore: boolean;
            do {
                const last = reports.at(-1);
                const next = await loadPage(token.current, last && idOf(last), own.signal);
                reports = [...reports, ...next.reports];
                hasMore = next.hasMore;
            } while (hasMore && reports.length < count);
            if (own.signal.aborted) return;
            shown.current = { loadPage, count: reports.length };
            setPage({ reports, hasMore });
        } catch (err) {
            if (own.signal.aborted) return;
            setError(toEntryError(err));
        }
        running.current = undefined;
        setBusy(false);
    }, [loadPage, idOf]);

    const reload = useCallback(() => load(shown.current.loadPage === loadPage ? shown.current.count : 0, []), [load, loadPage]);

    useEffect(() => { reload(); }, [reload, sentCount]);
    useEffect(() => () => running.current?.abort(), []);

    useEffect(() => {
        if (error?.status === 401 && accessToken !== error.token) reload();
    }, [accessToken, error, reload]);

    useEffect(() => {
        const onReturn = () => {
            if (document.visibilityState === 'visible' && !running.current) reload();
        };
        document.addEventListener('visibilitychange', onReturn);
        window.addEventListener('focus', onReturn);
        return () => {
            document.removeEventListener('visibilitychange', onReturn);
            window.removeEventListener('focus', onReturn);
        };
    }, [reload]);

    /** Shows a stored change at once. A report without a new value is gone. It keeps its place, also when it no longer matches the filters. */
    const patch = useCallback((id: string, stored: R | undefined) => {
        setPage(old => old && { ...old, reports: old.reports.flatMap(report => idOf(report) !== id ? [report] : stored ? [stored] : []) });
        // A running call may have read the report before the change.
        if (running.current) reload();
    }, [idOf, reload]);

    return { page, error, busy, reload, patch, loadMore: () => { if (page) load(0, page.reports); } };
}

export type ReportsState<R> = ReturnType<typeof useReports<R>>;

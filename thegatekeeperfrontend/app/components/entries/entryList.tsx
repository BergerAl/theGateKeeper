import React, { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import Chip from '@mui/material/Chip';
import CircularProgress from '@mui/material/CircularProgress';
import InputAdornment from '@mui/material/InputAdornment';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import AddIcon from '@mui/icons-material/Add';
import SearchIcon from '@mui/icons-material/Search';
import { EntryError, EntryFilters, EntryKind, EntrySummary, toEntryError } from '@/store/entryCalls';
import { useAppSelector } from '@/store/hooks';
import { openView } from '../../common/pageHistory';
import { EntryProblem } from './entryProblem';

const TYPING_PAUSE_MS = 300;

interface EntryListPage<S extends EntrySummary> {
    entries: S[];
    hasMore: boolean;
}

/** The list with its filters. It lives in the page, so that both are still there after a look at one entry. */
export function useEntryList<S extends EntrySummary, F extends EntryFilters>(
    /** The same function and object on every call, as `noFilters`. */
    search: (token: string | undefined, filters: F, before?: string, signal?: AbortSignal) => Promise<EntryListPage<S>>,
    noFilters: F,
    accessToken: string | undefined,
    isVisible: boolean,
) {
    const [filters, setFilters] = useState(noFilters);
    const [page, setPage] = useState<EntryListPage<S>>();
    const [error, setError] = useState<EntryError>();
    const [busy, setBusy] = useState(false);
    const [knownTags, setKnownTags] = useState<string[]>([]);
    const [revision, setRevision] = useState(0);
    /** How often the list was loaded, to see what is older than that. */
    const [loads, setLoads] = useState(0);
    const token = useRef(accessToken);
    token.current = accessToken;
    const shown = useRef<{ request: string, count: number }>({ request: '', count: 0 });
    const running = useRef<AbortController>(undefined);
    const isLoading = useRef(false);

    /** Loads at least `count` entries, or the page after the ones in `previous`. */
    const load = useCallback(async (wanted: F, count: number, previous: S[]) => {
        running.current?.abort();
        const own = running.current = new AbortController();
        isLoading.current = true;
        setBusy(true);
        setError(undefined);
        try {
            let entries = previous;
            let hasMore: boolean;
            do {
                const next = await search(token.current, wanted, entries.at(-1)?.id, own.signal);
                entries = [...entries, ...next.entries];
                hasMore = next.hasMore;
            } while (hasMore && entries.length < count);
            if (own.signal.aborted) return;
            shown.current.count = entries.length;
            setPage({ entries, hasMore });
            setLoads(old => old + 1);
            setKnownTags(old => [...new Set([...old, ...entries.flatMap(entry => entry.tags)])].sort((a, b) => a.localeCompare(b)));
        } catch (err) {
            if (own.signal.aborted) return;
            setError(toEntryError(err));
        }
        isLoading.current = false;
        setBusy(false);
    }, [search]);

    const request = JSON.stringify([filters, revision]);
    useEffect(() => {
        if (!isVisible || shown.current.request === request) return;
        const isSameList = shown.current.request.startsWith(JSON.stringify([filters]).slice(0, -1));
        const start = () => {
            shown.current.request = request;
            load(filters, isSameList ? shown.current.count : 0, []);
        };
        const timer = setTimeout(start, shown.current.request && !isSameList ? TYPING_PAUSE_MS : 0);
        return () => clearTimeout(timer);
    }, [filters, isVisible, load, request]);

    useEffect(() => () => running.current?.abort(), []);

    const retry = useCallback(() => load(filters, 0, []), [filters, load]);
    useEffect(() => {
        if (error?.status === 401 && accessToken !== error.token) retry();
    }, [accessToken, error, retry]);

    /** Loads again the next time the list is visible. */
    const refresh = useCallback(() => setRevision(old => old + 1), []);

    /** Shows a stored change of one entry at once. The entry keeps its place, also when it no longer matches the filters. */
    const patch = useCallback((id: string, fields: Partial<S>) => {
        // A running call may have read the entry before the change.
        if (isLoading.current) refresh();
        setPage(old => old && { ...old, entries: old.entries.map(entry => entry.id === id ? { ...entry, ...fields } : entry) });
    }, [refresh]);

    return {
        filters,
        setFilters,
        page,
        error,
        busy,
        knownTags,
        loads,
        retry,
        loadMore: () => { if (page) load(filters, 0, page.entries); },
        refresh,
        patch,
    };
}

export type EntryListState<S extends EntrySummary, F extends EntryFilters> = ReturnType<typeof useEntryList<S, F>>;

interface EntryCardProps {
    entry: EntrySummary;
    title: string;
    /** One line under the title. */
    summary: string;
    /** Stands at the end of the title. */
    icon?: React.ReactNode;
    /** What can be done without opening the entry. It stands under the link to it. */
    children?: React.ReactNode;
}

export const EntryCard: React.FC<EntryCardProps> = ({ entry, title, summary, icon, children }) => {
    const query = `?id=${encodeURIComponent(entry.id)}`;
    return (
        <Card component="li" variant="outlined" sx={{ bgcolor: 'transparent' }}>
            <CardActionArea
                component="a"
                href={query}
                onClick={(event: React.MouseEvent) => {
                    if (event.ctrlKey || event.metaKey || event.shiftKey) return;
                    event.preventDefault();
                    openView(query);
                }}
                sx={{ px: 1.5, py: 1.25 }}
            >
                <Box sx={{ display: 'flex', gap: 1 }}>
                    <Typography component="h2" sx={{ flex: 1, minWidth: 0, fontWeight: 'bold', overflowWrap: 'anywhere' }}>{title}</Typography>
                    {icon}
                </Box>
                {summary && <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>{summary}</Typography>}
                {(entry.groupId || entry.tags.length > 0) && (
                    <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, mt: 0.75 }}>
                        {entry.groupId && <Chip size="small" color="primary" label={entry.groupName ?? 'Group'} />}
                        {entry.tags.map(tag => <Chip key={tag} size="small" variant="outlined" label={tag} />)}
                    </Box>
                )}
            </CardActionArea>
            {children}
        </Card>
    );
};

/** A select in the row of filters. */
export const FilterField: React.FC<{ label: string, value: string, onChange: (value: string) => void, children: React.ReactNode }> = ({ label, value, onChange, children }) => (
    <TextField
        select
        size="small"
        label={label}
        value={value}
        onChange={event => onChange(event.target.value)}
        slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
        sx={{ flex: 1, minWidth: 0 }}
    >
        {children}
    </TextField>
);

export function ScopeFilter<S extends EntrySummary, F extends EntryFilters>({ list: { filters, setFilters } }: { list: EntryListState<S, F> }) {
    const myGroups = useAppSelector(state => state.groupsSlice.myGroups);

    // The user can leave a group while it is selected.
    useEffect(() => {
        if (myGroups) setFilters(old => !old.scope || old.scope === 'personal' || myGroups.some(group => group.id === old.scope) ? old : { ...old, scope: '' });
    }, [myGroups, setFilters]);

    return (
        <FilterField
            label="Show"
            value={filters.scope === 'personal' || myGroups?.some(group => group.id === filters.scope) ? filters.scope : ''}
            onChange={scope => setFilters(old => ({ ...old, scope }))}
        >
            <MenuItem value="">All</MenuItem>
            <MenuItem value="personal">Personal</MenuItem>
            {myGroups?.map(group => <MenuItem key={group.id} value={group.id} sx={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{group.name}</MenuItem>)}
        </FilterField>
    );
}

export function TagFilter<S extends EntrySummary, F extends EntryFilters>({ list: { filters, setFilters, knownTags } }: { list: EntryListState<S, F> }) {
    const tags = filters.tag && !knownTags.includes(filters.tag) ? [filters.tag, ...knownTags] : knownTags;
    return (
        <FilterField label="Tag" value={filters.tag} onChange={tag => setFilters(old => ({ ...old, tag }))}>
            <MenuItem value="">All tags</MenuItem>
            {tags.map(tag => <MenuItem key={tag} value={tag}>{tag}</MenuItem>)}
        </FilterField>
    );
}

interface EntryListProps<S extends EntrySummary, F extends EntryFilters> {
    kind: EntryKind;
    title: string;
    list: EntryListState<S, F>;
    isVisible: boolean;
    /** What the search looks at. */
    searchHint: string;
    filterFields: React.ReactNode;
    renderCard: (entry: S) => React.ReactNode;
}

export function EntryList<S extends EntrySummary, F extends EntryFilters>({ kind, title, list, isVisible, searchHint, filterFields, renderCard }: EntryListProps<S, F>) {
    const { filters, setFilters, page, error, busy, retry, loadMore } = list;
    const isFiltered = Object.values(filters).some(value => typeof value === 'string' ? value.trim() : value);

    // The list stays drawn while an entry is open. Coming back shows the place it was left at.
    const scrollTop = useRef(0);
    useLayoutEffect(() => {
        if (!isVisible) return;
        window.scrollTo(0, scrollTop.current);
        const onScroll = () => { scrollTop.current = window.scrollY; };
        window.addEventListener('scroll', onScroll);
        return () => window.removeEventListener('scroll', onScroll);
    }, [isVisible]);

    return (
        <Box hidden={!isVisible}>
            <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', mb: 1.5 }}>
                <Typography variant="h5" component="h1" color="primary">{title}</Typography>
                <Button variant="contained" startIcon={<AddIcon />} onClick={() => openView('?new=1')} sx={{ minHeight: 44 }}>Add {kind}</Button>
            </Box>
            <TextField
                fullWidth
                size="small"
                type="search"
                placeholder={searchHint}
                value={filters.search}
                onChange={event => setFilters(old => ({ ...old, search: event.target.value }))}
                slotProps={{
                    htmlInput: { 'aria-label': `Search ${kind}s`, enterKeyHint: 'search' },
                    input: { startAdornment: <InputAdornment position="start"><SearchIcon /></InputAdornment> },
                }}
            />
            {filterFields}
            {error && <EntryProblem error={error} onRetry={retry} />}
            {!page && !error && <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>}
            {page?.entries.length === 0 && !error && (
                <Typography sx={{ textAlign: 'center', mt: 4 }}>
                    {isFiltered ? `No ${kind} matches your search.` : `There are no ${kind}s yet. Add the first one.`}
                </Typography>
            )}
            {page && (
                <Box component="ul" aria-busy={busy} sx={{ display: 'grid', gap: 1, p: 0, m: 0, listStyle: 'none', opacity: busy ? 0.6 : 1 }}>
                    {page.entries.map(renderCard)}
                </Box>
            )}
            {page?.hasMore && <Button fullWidth disabled={busy} onClick={loadMore} sx={{ mt: 1, minHeight: 44 }}>Load more</Button>}
        </Box>
    );
}

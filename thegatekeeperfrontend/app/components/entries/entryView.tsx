import React, { useCallback, useEffect, useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import IconButton from '@mui/material/IconButton';
import Typography from '@mui/material/Typography';
import ArrowBackIcon from '@mui/icons-material/ArrowBack';
import DeleteIcon from '@mui/icons-material/Delete';
import EditIcon from '@mui/icons-material/Edit';
import { Entry, EntryError, EntryKind, toEntryError } from '@/store/entryCalls';
import { leaveView, openView } from '../../common/pageHistory';
import { useFeedbackBlock } from '../../common/useFeedbackBlock';
import { EntryProblem } from './entryProblem';

/** Loads an entry, and once more with a new token after the old one was refused. A known entry is shown at once. */
export function useEntry<E extends Entry>(
    id: string,
    accessToken: string | undefined,
    /** The same function on every call. */
    loadEntry: (token: string | undefined, id: string) => Promise<E>,
    known?: E,
) {
    const [entry, setEntry] = useState(known);
    const [error, setError] = useState<EntryError>();
    const token = useRef(accessToken);
    token.current = accessToken;
    const request = useRef(0);

    const load = useCallback(async () => {
        const own = ++request.current;
        setError(undefined);
        try {
            const loaded = await loadEntry(token.current, id);
            if (own === request.current) setEntry(loaded);
        } catch (err) {
            if (own === request.current) setError(toEntryError(err));
        }
    }, [id, loadEntry]);

    useEffect(() => {
        load();
        return () => { request.current++; };
    }, [load]);

    useEffect(() => {
        if (error?.status === 401 && accessToken !== error.token) load();
    }, [load, error, accessToken]);

    /** Shows what the server has stored just now. A call that is still running may have read the entry before that. */
    const replaceEntry = useCallback((stored: E) => {
        request.current++;
        setEntry(stored);
    }, []);

    return { entry, setEntry: replaceEntry, error, load };
}

export const Loading: React.FC = () => <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>;

export const EntryNotFound: React.FC<{ kind: EntryKind }> = ({ kind }) => (
    <Box sx={{ textAlign: 'center', mt: 4 }}>
        <Typography gutterBottom>This {kind} does not exist, or you do not have access to it.</Typography>
        <Button variant="contained" onClick={() => leaveView('')}>All {kind}s</Button>
    </Box>
);

export interface EntryViewProps<E extends Entry> {
    id: string;
    accessToken: string | undefined;
    known?: E;
    /** The list has to load again. */
    onChanged: () => void;
}

interface EntryViewType<E extends Entry> {
    kind: EntryKind;
    /** Leads back to the list. */
    listTitle: string;
    load: (token: string | undefined, id: string) => Promise<E>;
    remove: (token: string | undefined, id: string) => Promise<unknown>;
}

/** One entry with the actions on it. */
export function useEntryView<E extends Entry>(
    { id, accessToken, known, onChanged }: EntryViewProps<E>,
    /** The same object on every call. */
    type: EntryViewType<E>,
) {
    const { entry, setEntry, error, load } = useEntry(id, accessToken, type.load, known);
    const [actionError, setActionError] = useState<EntryError<E>>();
    const [busy, setBusy] = useState(false);

    useFeedbackBlock(busy, `This ${type.kind} is being changed. Please open Feedback again in a moment.`);

    const isMounted = useRef(false);
    useEffect(() => {
        isMounted.current = true;
        return () => { isMounted.current = false; };
    }, []);

    const isGone = error?.status === 404 || actionError?.status === 404;
    useEffect(() => {
        if (isGone) onChanged();
    }, [isGone, onChanged]);

    const run = async (action: () => Promise<unknown>, onDone: () => void) => {
        setBusy(true);
        setActionError(undefined);
        try {
            await action();
            onChanged();
            // The user may have opened something else in the meantime.
            if (isMounted.current) onDone();
        } catch (err) {
            const failure = toEntryError<E>(err);
            // Without an answer the change may be stored all the same.
            if (failure.status === undefined) onChanged();
            if (failure.current) setEntry(failure.current);
            setActionError(failure);
        }
        setBusy(false);
    };

    return {
        ...type, id, entry, setEntry, error, load, actionError, setActionError, busy, isGone, run,
        remove: () => run(() => type.remove(accessToken, id), () => leaveView('')),
    };
}

/** The frame around one entry. */
export function EntryView<E extends Entry>({ view, title, actions, children }: {
    view: ReturnType<typeof useEntryView<E>>,
    title: (entry: E) => string,
    /** More buttons in the bar at the top. */
    actions?: (entry: E) => React.ReactNode,
    children: (entry: E) => React.ReactNode,
}) {
    const { kind, listTitle, id, entry, error, load, actionError, busy, isGone, remove } = view;
    const [deleting, setDeleting] = useState(false);

    if (isGone) return <EntryNotFound kind={kind} />;
    if (!entry) return error ? <EntryProblem error={error} onRetry={load} /> : <Loading />;

    return (
        <>
            <Box sx={{ display: 'flex', alignItems: 'center', mx: -1, mb: 1 }}>
                <Button startIcon={<ArrowBackIcon />} onClick={() => leaveView('')} sx={{ mr: 'auto', minHeight: 44 }}>{listTitle}</Button>
                {actions?.(entry)}
                <IconButton aria-label={`Change ${kind}`} disabled={busy} onClick={() => openView(`?id=${encodeURIComponent(id)}&edit=1`)} sx={{ p: 1.25 }}><EditIcon /></IconButton>
                {entry.mayDeleteAndMove && (
                    <IconButton aria-label={`Delete ${kind}`} disabled={busy} onClick={() => setDeleting(true)} sx={{ p: 1.25 }}><DeleteIcon /></IconButton>
                )}
            </Box>
            {(actionError ?? error) && <EntryProblem error={(actionError ?? error)!} onRetry={actionError ? undefined : load} />}
            {children(entry)}

            <Dialog open={deleting} onClose={() => setDeleting(false)} fullWidth maxWidth="xs">
                <DialogTitle sx={{ overflowWrap: 'anywhere' }}>Delete &quot;{title(entry)}&quot;?</DialogTitle>
                <DialogContent>
                    <DialogContentText>
                        {entry.groupId && `It also disappears for everyone in ${entry.groupName ?? 'the group'}. `}You cannot undo this.
                    </DialogContentText>
                </DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => setDeleting(false)}>Cancel</Button>
                    <Button
                        color="error"
                        variant="contained"
                        onClick={() => {
                            setDeleting(false);
                            remove();
                        }}
                    >
                        Delete
                    </Button>
                </DialogActions>
            </Dialog>
        </>
    );
}

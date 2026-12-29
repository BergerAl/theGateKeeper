import React, { useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Autocomplete from '@mui/material/Autocomplete';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { Entry, EntryError, toEntryError } from '@/store/entryCalls';
import { useAppSelector } from '@/store/hooks';
import { MyGroupDtoV1 } from '@/types';
import { EntryFormType, EntryProblems, EntryValues, loadDraft, removeDraft, saveDraft } from '../../common/entryDraft';
import { useFeedbackBlock } from '../../common/useFeedbackBlock';
import { useLeaveGuard } from '../../common/useLeaveGuard';
import { EntryProblem } from './entryProblem';

const noGroups: MyGroupDtoV1[] = [];

export interface EntryFormProps<E extends Entry> {
    /** The entry to change, or undefined for a new one. */
    entryId?: string;
    /** As loaded just now. Undefined for a new entry, or when it is gone while the user still has unsaved input. */
    entry?: E;
    accessToken: string | undefined;
    userId: string;
    knownTags: string[];
    /** The list has to load again. Runs also when the form is no longer on the screen. */
    onChanged: () => void;
    /** Shows the stored entry. */
    onSaved: (entry: E) => void;
    onClose: () => void;
    /** See useLeaveGuard. */
    onHold: (hold: boolean) => void;
}

type EntryFormState<E extends Entry, V extends EntryValues> = ReturnType<typeof useEntryForm<E, V>>;

/** The input with everything that keeps it safe: drafts, leaving, conflicts, lost groups and deleted entries. */
export function useEntryForm<E extends Entry, V extends EntryValues>(
    { entryId, entry, accessToken, userId, onChanged, onSaved, onClose, onHold }: EntryFormProps<E>,
    /** The same object on every call. */
    type: EntryFormType<E, V>,
) {
    const { kind } = type;
    const myGroups = useAppSelector(state => state.groupsSlice.myGroups) ?? noGroups;
    const [draft] = useState(() => loadDraft(type, entryId, userId));
    const [initial, setInitial] = useState(() => type.toValues(entry));
    const [values, setValues] = useState(() => draft?.values ?? initial);
    /** The entry the input is based on, also when a newer one exists by now. */
    const [base, setBase] = useState(() => ({
        version: draft ? draft.version : entry?.version ?? null,
        groupId: draft ? draft.originalGroupId : initial.groupId,
    }));
    const [current, setCurrent] = useState(entry);
    const [conflict, setConflict] = useState(() => draft && entry && draft.version !== entry.version ? entry : undefined);
    const [isGone, setIsGone] = useState(!!entryId && !entry);
    const [showNewer, setShowNewer] = useState(false);
    const [showDiscard, setShowDiscard] = useState(false);
    const [showRestored, setShowRestored] = useState(!!draft);
    const [problems, setProblems] = useState<EntryProblems>();
    const [error, setError] = useState<EntryError<E>>();
    const [busy, setBusy] = useState(false);
    const rootRef = useRef<HTMLDivElement>(null);

    const isDirty = JSON.stringify(type.toComparable(values)) !== JSON.stringify(type.toComparable(initial));
    const { pending, stay, release } = useLeaveGuard(isDirty || busy, onHold);

    useFeedbackBlock(busy, `This ${kind} is being saved. Please open Feedback again in a moment.`);

    const isMounted = useRef(false);
    useEffect(() => {
        isMounted.current = true;
        return () => { isMounted.current = false; };
    }, []);

    // Written with every change: the login leaves the page, and a phone can close it at any time.
    useEffect(() => {
        if (isDirty) saveDraft(kind, entryId, { userId, version: base.version, originalGroupId: base.groupId, values });
        else removeDraft(kind, entryId);
    }, [isDirty, kind, entryId, userId, base, values]);

    useEffect(() => {
        if (problems) rootRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
    }, [problems]);

    const change = (fields: Partial<V>) => {
        setValues(old => ({ ...old, ...fields }));
        setProblems(undefined);
    };

    const save = async (input: V, version: number | null, asNew: boolean) => {
        const found = type.findProblems(input);
        setProblems(found);
        if (busy || found) return;
        setBusy(true);
        setError(undefined);
        try {
            const saved = entryId && !asNew
                ? await type.change(accessToken, entryId, input, version)
                : await type.create(accessToken, input);
            removeDraft(kind, entryId);
            onChanged();
            if (!isMounted.current) return;
            release();
            onSaved(saved);
        } catch (err) {
            const failure = toEntryError<E>(err);
            if (failure.current) setConflict(failure.current);
            else if (failure.status === 404) {
                setIsGone(true);
                onChanged();
            }
            else {
                setError(failure);
                // Without an answer it may be stored all the same.
                if (failure.status === undefined) onChanged();
                // Not a member of the chosen group any more, or not allowed to move the entry there.
                if (failure.status === 403) setValues(old => ({ ...old, groupId: asNew || !entryId ? '' : base.groupId }));
            }
            setBusy(false);
        }
    };

    const saveInsteadOfNewer = (newer: E) => {
        // Somebody else may have moved the entry. Keep that, unless the user chose a group and may move it.
        const newerGroupId = newer.groupId ?? '';
        const keepsChoice = newer.mayDeleteAndMove && values.groupId !== base.groupId;
        const input = { ...values, groupId: keepsChoice ? values.groupId : newerGroupId };
        setValues(input);
        setInitial(type.toValues(newer));
        setBase({ version: newer.version, groupId: newerGroupId });
        setCurrent(newer);
        setConflict(undefined);
        save(input, newer.version, false);
    };

    const saveAsNew = () => {
        const input = { ...values, groupId: myGroups.some(group => group.id === values.groupId) ? values.groupId : '' };
        setValues(input);
        save(input, null, true);
    };

    const discard = () => {
        release();
        removeDraft(kind, entryId);
        onClose();
    };

    return {
        kind, entryId, values, change, problems, busy, error, myGroups, current, isNew: !entryId || isGone, isGone, isDirty, rootRef,
        conflict, showNewer, setShowNewer, saveInsteadOfNewer, saveAsNew,
        showRestored, setShowRestored, showDiscard, setShowDiscard, pending, stay, release, discard, onClose,
        save: () => save(values, base.version, false),
    };
}

/** The frame around the fields of a form. */
export function EntryForm<E extends Entry, V extends EntryValues>({ form, renderEntry, children }: {
    form: EntryFormState<E, V>,
    /** Shows the newer version after a conflict. */
    renderEntry: (entry: E) => React.ReactNode,
    children: React.ReactNode,
}) {
    const {
        kind, entryId, values, problems, busy, error, isGone, isDirty, rootRef,
        conflict, showNewer, setShowNewer, saveInsteadOfNewer, saveAsNew,
        showRestored, setShowRestored, showDiscard, setShowDiscard, pending, stay, release, discard, onClose, save,
    } = form;
    return (
        <Box ref={rootRef}>
            <Typography variant="h5" component="h1" color="primary" sx={{ mb: 2 }}>{entryId ? `Change ${kind}` : `New ${kind}`}</Typography>
            {showRestored && (
                <Alert severity="info" sx={{ mb: 2 }} onClose={() => setShowRestored(false)}>Your unsaved input is back. It is not saved yet.</Alert>
            )}
            <Box component="fieldset" disabled={busy} sx={{ border: 0, p: 0, m: 0, minWidth: 0 }}>
                {children}
            </Box>

            <Box sx={{ position: 'sticky', bottom: 0, zIndex: 2, mt: 3, mx: -2, px: 2, py: 1, bgcolor: 'background.paper', borderTop: 1, borderColor: 'divider' }}>
                {error && <EntryProblem error={error} beforeLogin={release}>{error.status === 403
                    ? ` "Personal or group" is set back to ${values.groupId ? 'its group' : 'Personal'}. Please check it and save again.`
                    : error.status !== 400 && ' Your input is still here.'}</EntryProblem>}
                {conflict && !isGone && (
                    <Alert severity="warning" sx={{ mb: 1 }}>
                        There is a newer version of this {kind}, so yours was not saved. Your input is still here.
                        <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, mt: 1 }}>
                            <Button size="small" variant="contained" onClick={() => setShowNewer(true)}>Show newer version</Button>
                            <Button size="small" variant="outlined" color="inherit" disabled={busy} onClick={() => saveInsteadOfNewer(conflict)}>Replace it with mine</Button>
                        </Box>
                    </Alert>
                )}
                {isGone && (
                    <Alert severity="warning" sx={{ mb: 1 }}>
                        This {kind} was deleted, or you can no longer open it. Your input is still here, and you can save it as a new {kind}.
                    </Alert>
                )}
                {problems && <Alert severity="error" sx={{ mb: 1 }}>Please check the marked fields.</Alert>}
                <Box sx={{ display: 'flex', gap: 1 }}>
                    <Button fullWidth variant="outlined" disabled={busy} onClick={() => isDirty ? setShowDiscard(true) : onClose()} sx={{ minHeight: 44 }}>Cancel</Button>
                    {isGone
                        ? <Button fullWidth variant="contained" disabled={busy} onClick={saveAsNew} sx={{ minHeight: 44 }}>Save as new</Button>
                        : <Button fullWidth variant="contained" disabled={busy || !!conflict} onClick={save} sx={{ minHeight: 44 }}>{busy ? 'Saving…' : 'Save'}</Button>}
                </Box>
            </Box>

            <Dialog open={!!pending || showDiscard} onClose={() => { stay(); setShowDiscard(false); }} fullWidth maxWidth="xs">
                <DialogTitle>Discard your input?</DialogTitle>
                <DialogContent><DialogContentText>{busy ? `Your ${kind} is being saved right now. Please wait a moment.` : 'What you changed here is not saved yet.'}</DialogContentText></DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => { stay(); setShowDiscard(false); }}>Keep editing</Button>
                    <Button
                        color="error"
                        variant="contained"
                        disabled={busy}
                        onClick={() => {
                            if (!pending) return discard();
                            removeDraft(kind, entryId);
                            pending();
                        }}
                    >
                        Discard
                    </Button>
                </DialogActions>
            </Dialog>

            {conflict && (
                <Dialog open={showNewer} onClose={() => setShowNewer(false)} fullWidth maxWidth="sm" scroll="paper" aria-label="Newer version">
                    <DialogContent>{renderEntry(conflict)}</DialogContent>
                    <DialogActions>
                        <Button color="error" disabled={busy} onClick={discard}>Discard mine</Button>
                        <Button autoFocus variant="contained" onClick={() => setShowNewer(false)}>Back to my input</Button>
                    </DialogActions>
                </Dialog>
            )}
        </Box>
    );
}

/** Personal, or one of the groups of the user. */
export function GroupField<E extends Entry, V extends EntryValues>({ form }: { form: EntryFormState<E, V> }) {
    const { kind, values, change, busy, current, myGroups, isNew } = form;
    const mayMove = isNew || !!current?.mayDeleteAndMove;
    const mayMakePersonal = isNew || !!current?.isMine;
    const knowsGroup = !values.groupId || myGroups.some(group => group.id === values.groupId);
    return (
        <TextField
            select
            label="Personal or group"
            value={values.groupId}
            disabled={busy || !mayMove}
            helperText={!mayMove
                ? `Only the person who added this ${kind} or the admin can move it.`
                : values.groupId ? 'Every member can read and change it.' : 'Only you can see it.'}
            onChange={event => change({ groupId: event.target.value } as Partial<V>)}
            slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
        >
            <MenuItem value="" disabled={!mayMakePersonal}>Personal</MenuItem>
            {myGroups.map(group => <MenuItem key={group.id} value={group.id} sx={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{group.name}</MenuItem>)}
            {!knowsGroup && <MenuItem value={values.groupId} disabled>{current?.groupId === values.groupId && current.groupName || 'A group you are no longer in'}</MenuItem>}
        </TextField>
    );
}

export function NotesField<E extends Entry, V extends EntryValues>({ form: { values, change, problems } }: { form: EntryFormState<E, V> }) {
    return (
        <TextField
            multiline
            minRows={2}
            label="Notes"
            value={values.notes}
            error={!!problems?.notes}
            helperText={problems?.notes}
            onChange={event => change({ notes: event.target.value } as Partial<V>)}
        />
    );
}

export function TagsField<E extends Entry, V extends EntryValues>({ form: { values, change, problems, busy }, knownTags }: { form: EntryFormState<E, V>, knownTags: string[] }) {
    return (
        <Autocomplete
            multiple
            freeSolo
            autoSelect
            disabled={busy}
            options={knownTags}
            value={values.tags}
            onChange={(_, tags) => change({
                tags: [...new Set(tags.flatMap(tag => tag.split(',')).map(tag => tag.trim().normalize('NFC').toLowerCase()).filter(Boolean))],
            } as Partial<V>)}
            renderInput={params => <TextField {...params} label="Tags" error={!!problems?.tags} helperText={problems?.tags ?? 'Press Enter after each tag'} />}
        />
    );
}

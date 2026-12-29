"use client"
import React, { Suspense, useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import { useAuth } from 'react-oidc-context';
import Box from '@mui/material/Box';
import { Entry, EntryFilters, EntrySummary } from '@/store/entryCalls';
import { EntryFormType, EntryValues, loadDraft, removeDraftsOfOthers } from '../../common/entryDraft';
import { leaveView, replaceView } from '../../common/pageHistory';
import { PageGuard } from '../pageGuard';
import { EntryFormProps } from './entryForm';
import { EntryListState, useEntryList } from './entryList';
import { EntryProblem } from './entryProblem';
import { EntryNotFound, EntryViewProps, Loading, useEntry } from './entryView';

/** The parts of the page of one kind. They stay the same as long as the page is open. */
interface EntryPageProps<E extends Entry, S extends EntrySummary, F extends EntryFilters, V extends EntryValues> {
    type: EntryFormType<E, V>;
    load: (token: string | undefined, id: string) => Promise<E>;
    search: Parameters<typeof useEntryList<S, F>>[0];
    noFilters: F;
    List: React.ComponentType<{ list: EntryListState<S, F>, isVisible: boolean, accessToken: string | undefined }>;
    Form: React.ComponentType<EntryFormProps<E>>;
    View: React.ComponentType<EntryViewProps<E>>;
}

interface ChangeEntryProps<E extends Entry, V extends EntryValues> {
    type: EntryFormType<E, V>;
    entryId: string;
    load: (token: string | undefined, id: string) => Promise<E>;
    Form: React.ComponentType<EntryFormProps<E>>;
    form: EntryFormProps<E>;
}

/** Loads the latest version first. Unsaved input opens also when the entry is gone. */
function ChangeEntry<E extends Entry, V extends EntryValues>({ type, entryId, load: loadEntry, Form, form }: ChangeEntryProps<E, V>) {
    const { entry, error, load } = useEntry(entryId, form.accessToken, loadEntry);
    // The version the form opened with. The entry does not load again behind the user's back.
    if (entry) return <Form {...form} entryId={entryId} entry={entry} />;
    if (error?.status === 404) return loadDraft(type, entryId, form.userId) ? <Form {...form} entryId={entryId} /> : <EntryNotFound kind={type.kind} />;
    return error ? <EntryProblem error={error} onRetry={load} /> : <Loading />;
}

/** The list, one entry (?id=…) or the form (?id=…&edit=1 or ?new=1). */
function Entries<E extends Entry, S extends EntrySummary, F extends EntryFilters, V extends EntryValues>(
    { type, load, search, noFilters, List, Form, View, userId, accessToken }: EntryPageProps<E, S, F, V> & { userId: string, accessToken: string | undefined },
) {
    const address = useSearchParams();
    // Set while the form has unsaved input, which keeps it on the screen until the user agreed to leave.
    const [heldQuery, setHeldQuery] = useState<string>();
    const onHold = useCallback((hold: boolean) => setHeldQuery(hold ? window.location.search : undefined), []);
    const params = heldQuery === undefined ? address : new URLSearchParams(heldQuery);
    const id = params.get('id') ?? undefined;
    const isForm = params.has('new') || (!!id && params.has('edit'));
    const isList = !id && !isForm;
    const list = useEntryList(search, noFilters, accessToken, isList);
    const [saved, setSaved] = useState<E>();

    useEffect(() => removeDraftsOfOthers(userId), [userId]);

    const form: EntryFormProps<E> = {
        accessToken,
        userId,
        knownTags: list.knownTags,
        onHold,
        onChanged: list.refresh,
        onSaved: entry => {
            setSaved(entry);
            // A change goes back to the entry it started from. A new entry takes the place of its form.
            if (entry.id === id) leaveView(`?id=${id}`);
            else replaceView(`?id=${entry.id}`);
        },
        onClose: () => leaveView(id ? `?id=${encodeURIComponent(id)}` : ''),
    };

    return (
        <Box component="main" sx={{ maxWidth: 720, mx: 'auto', p: 2, color: 'text.primary' }}>
            <List list={list} isVisible={isList} accessToken={accessToken} />
            {isForm && (id ? <ChangeEntry key={id} type={type} entryId={id} load={load} Form={Form} form={form} /> : <Form key="new" {...form} />)}
            {id && !isForm && <View key={id} id={id} accessToken={accessToken} known={saved?.id === id ? saved : undefined} onChanged={list.refresh} />}
        </Box>
    );
}

export function EntryPage<E extends Entry, S extends EntrySummary, F extends EntryFilters, V extends EntryValues>(props: EntryPageProps<E, S, F, V>) {
    const { user } = useAuth();
    const userId = user?.profile.sub;
    return (
        <PageGuard requires="collections" loginPrompt={`Please log in to see your ${props.type.kind}s.`}>
            <Suspense fallback={<Loading />}>
                {userId && <Entries key={userId} {...props} userId={userId} accessToken={user.access_token} />}
            </Suspense>
        </PageGuard>
    );
}

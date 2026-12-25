import { Entry, EntryKind, entryLimits } from '@/store/entryCalls';

/** What every form holds, as typed. The group id is empty for a personal entry. */
export interface EntryValues {
    notes: string;
    tags: string[];
    groupId: string;
}

let lastKey = 0;
/** Identifies a row on the screen while it moves. */
export const newKey = () => ++lastKey;

/** Messages by field. */
export type EntryProblems = Record<string, string | undefined>;

/** Collects what the user can correct before anything is sent. The fields accept longer text, so that nothing pasted gets lost. */
export class ProblemFinder {
    private readonly problems: EntryProblems = {};

    add(field: string, message: string) {
        this.problems[field] = message;
    }

    checkLength(field: string, text: string, max: number) {
        const { length } = text.trim().normalize('NFC');
        if (length > max) this.add(field, `${length} of at most ${max} characters`);
    }

    checkNotesAndTags({ notes, tags }: EntryValues) {
        this.checkLength('notes', notes, entryLimits.notes);
        const longTag = tags.find(tag => tag.normalize('NFC').length > entryLimits.tag);
        if (longTag) this.add('tags', `A tag can have at most ${entryLimits.tag} characters: ${longTag}`);
        if (tags.length > entryLimits.tags) this.add('tags', `${tags.length} of at most ${entryLimits.tags} tags`);
    }

    get result() {
        return Object.keys(this.problems).length > 0 ? this.problems : undefined;
    }
}

/** What the form of one kind does differently. */
export interface EntryFormType<E extends Entry, V extends EntryValues> {
    kind: EntryKind;
    toValues: (entry?: E) => V;
    /** What would be saved, to see changes. Added rows that are still empty are no change. */
    toComparable: (values: V) => unknown;
    /** For values of an earlier page load, whose keys can collide with new ones. */
    withNewKeys: (values: V) => V;
    findProblems: (values: V) => EntryProblems | undefined;
    create: (token: string | undefined, values: V) => Promise<E>;
    change: (token: string | undefined, id: string, values: V, version: number | null) => Promise<E>;
}

/** Unsaved input. `version` is the version of the entry it is based on. */
export interface EntryDraft<V extends EntryValues> {
    userId: string;
    version: number | null;
    /** The group of the entry when the form opened, to see whether the user chose another one. */
    originalGroupId: string;
    values: V;
}

const KEYS = /^(recipe|place)-draft:/;
const keyOf = (kind: EntryKind, id: string | undefined) => `${kind}-draft:${id ?? 'new'}`;

/**
 * Keeps unsaved input in this tab, so that it survives a login, which leaves the page, and a reload. It is removed
 * after saving or discarding. The browser removes the rest when the tab closes.
 */
export function saveDraft(kind: EntryKind, id: string | undefined, draft: EntryDraft<EntryValues>) {
    try {
        sessionStorage.setItem(keyOf(kind, id), JSON.stringify(draft));
    } catch {
        // Full or switched off: the form still holds the input.
    }
}

export function removeDraft(kind: EntryKind, id: string | undefined) {
    try {
        sessionStorage.removeItem(keyOf(kind, id));
    } catch {
        // Nothing was stored.
    }
}

export function loadDraft<E extends Entry, V extends EntryValues>(type: EntryFormType<E, V>, id: string | undefined, userId: string): EntryDraft<V> | undefined {
    try {
        const draft = JSON.parse(sessionStorage.getItem(keyOf(type.kind, id)) ?? 'null') as EntryDraft<V> | null;
        if (draft?.userId !== userId) return undefined;
        // An older version of the app may have stored other fields. The form needs all of them.
        const { values } = draft;
        const isComplete = Object.entries(type.toValues()).every(([field, empty]) => {
            const value = values[field as keyof V];
            return typeof value === typeof empty && Array.isArray(value) === Array.isArray(empty);
        });
        return isComplete ? { ...draft, values: type.withNewKeys(values) } : undefined;
    } catch {
        return undefined;
    }
}

/** Nobody finds the input of the person who was logged in before in this tab. */
export function removeDraftsOfOthers(userId: string) {
    try {
        for (const key of Object.keys(sessionStorage).filter(k => KEYS.test(k))) {
            const owner = (JSON.parse(sessionStorage.getItem(key) ?? 'null') as EntryDraft<EntryValues> | null)?.userId;
            if (owner !== userId) sessionStorage.removeItem(key);
        }
    } catch {
        // Not readable, so nothing to find.
    }
}

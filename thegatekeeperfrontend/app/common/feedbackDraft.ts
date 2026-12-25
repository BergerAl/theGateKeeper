import { feedbackLimits } from '@/store/feedbackCalls';
import { AdminFeedbackDtoV1 } from '@/types';
import { appRoutes, normalizePath } from './routes';

/** What the form holds, as typed. */
export interface FeedbackValues {
    type: string;
    title: string;
    description: string;
}

export const emptyFeedback: FeedbackValues = { type: 'issue', title: '', description: '' };

export interface FeedbackDraft {
    userId: string;
    values: FeedbackValues;
    /** The page to open the form on again after the login, which leaves the app. */
    reopenOn?: string;
}

/**
 * What the admin has typed about one report. `version` is the version of the report it is based on. `item` is the
 * report as last seen, to show the input also when the report is not in the list any more.
 */
export interface AnswerDraft {
    userId: string;
    version: number;
    status: string;
    answer: string;
    item: AdminFeedbackDtoV1;
}

const FORM_KEY = 'feedback-draft';
const ANSWER_KEY = 'feedback-answer-draft:';

/** Input is kept in this tab like the one of recipes and places (see entryDraft.ts). */
function save(key: string, draft: FeedbackDraft | AnswerDraft | undefined) {
    try {
        if (draft) sessionStorage.setItem(key, JSON.stringify(draft));
        else sessionStorage.removeItem(key);
    } catch {
        // Full or switched off: the page still holds the input.
    }
}

/** Input of somebody else who was logged in before in this tab is removed. */
function load<D extends { userId: string }>(key: string, userId: string, isComplete: (draft: D) => boolean): D | undefined {
    try {
        const draft = JSON.parse(sessionStorage.getItem(key) ?? 'null') as D | null;
        if (draft && draft.userId === userId && isComplete(draft)) return draft;
        sessionStorage.removeItem(key);
    } catch {
        // Not readable, so nothing to find.
    }
    return undefined;
}

export const saveFeedbackDraft = (draft: FeedbackDraft | undefined) => save(FORM_KEY, draft);
export const loadFeedbackDraft = (userId: string) => load<FeedbackDraft>(FORM_KEY, userId, ({ values }) =>
    [values?.type, values?.title, values?.description].every(value => typeof value === 'string'));

export const saveAnswerDraft = (reportId: string, draft: AnswerDraft | undefined) => save(ANSWER_KEY + reportId, draft);
export const loadAnswerDraft = (reportId: string, userId: string) => load<AnswerDraft>(ANSWER_KEY + reportId, userId, draft =>
    typeof draft.version === 'number' && typeof draft.status === 'string' && typeof draft.answer === 'string' && typeof draft.item?.report?.id === 'string');

/** The reports this user has unsaved input for. */
export function loadUnsavedItems(userId: string): AdminFeedbackDtoV1[] {
    try {
        return Object.keys(sessionStorage).filter(key => key.startsWith(ANSWER_KEY))
            .flatMap(key => loadAnswerDraft(key.slice(ANSWER_KEY.length), userId)?.item ?? []);
    } catch {
        return [];
    }
}

/**
 * The page as it is sent: only the path. Search words, the ids of recipes and places and the login code are in the
 * part of the address behind it, which stays here. The backend drops the same.
 */
export const reportedPage = (pathname: string) => pathname.length <= feedbackLimits.page && /^\/(?:[\w-]+\/)*[\w-]*$/.test(pathname) ? pathname : '';

export const reportedBrowser = () => navigator.userAgent.slice(0, feedbackLimits.browser);

/** For people: "Recipes (/recipes/)". */
export function pageName(page: string): string {
    if (!page) return 'unknown';
    const route = appRoutes.find(({ path }) => path === normalizePath(page));
    return route ? `${route.label} (${page})` : page;
}

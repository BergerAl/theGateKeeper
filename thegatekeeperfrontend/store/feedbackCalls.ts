import { AdminFeedbackDtoV1, AdminFeedbackPageDtoV1, FeedbackDecisionDtoV1, FeedbackDtoV1, FeedbackInputDtoV1, FeedbackPageDtoV1 } from '../types';
import { callApi, entryPath } from './entryCalls';

/** The limits of the backend (FeedbackInput.cs), which checks them again. */
export const feedbackLimits = { title: 120, description: 5000, answer: 5000, page: 100, browser: 300 };

export const feedbackTypes = { issue: 'Issue', wish: 'Wish' };
export const feedbackStatuses = { new: 'New', planned: 'Planned', done: 'Done', declined: 'Declined' };

/** An empty filter means all. */
export interface FeedbackFilters {
    type: string;
    status: string;
}

const address = '/api/feedback';

const withQuery = (path: string, values: Record<string, string | undefined>) => {
    const query = new URLSearchParams();
    for (const [name, value] of Object.entries(values)) {
        if (value) query.set(name, value);
    }
    const text = query.toString();
    return address + path + (text && `?${text}`);
};

export const sendFeedback = (token: string | undefined, body: FeedbackInputDtoV1) => callApi<FeedbackDtoV1>(token, 'POST', address,
    'The server did not answer. Your report may already have been sent, so please check your reports before you try again.', { body });

export const loadMyFeedback = (token: string | undefined, before?: string, signal?: AbortSignal) =>
    callApi<FeedbackPageDtoV1>(token, 'GET', withQuery('/mine', { before }), '', { signal });

export const loadAllFeedback = (token: string | undefined, filters: FeedbackFilters, before?: string, signal?: AbortSignal) =>
    callApi<AdminFeedbackPageDtoV1>(token, 'GET', withQuery('', { ...filters, before }), '', { signal });

/** Sending the same change twice does no harm. */
export const decideFeedback = (token: string | undefined, id: string, body: FeedbackDecisionDtoV1) => callApi<AdminFeedbackDtoV1>(token, 'PUT', address + entryPath(id),
    'The server did not answer. Please save again.', { body });

export const deleteFeedback = (token: string | undefined, id: string) => callApi(token, 'DELETE', address + entryPath(id),
    'The server did not answer. The report may already have been deleted, so please load the list again.');

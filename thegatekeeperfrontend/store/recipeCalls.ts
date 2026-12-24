import { RecipeConflictDtoV1, RecipeDtoV1, RecipeFavouriteDtoV1, RecipeInputDtoV1, RecipePageDtoV1 } from '../types';
import { domainUrlPrefix } from './backEndCalls';

/** The limits of the backend (RecipeInput.cs), which checks them again. */
export const recipeLimits = {
    title: 120,
    servings: 100,
    minutes: 7 * 24 * 60,
    ingredients: 100,
    amount: 20,
    unit: 20,
    ingredient: 100,
    steps: 50,
    step: 1000,
    notes: 5000,
    tags: 10,
    tag: 30,
    link: 2000,
    search: 100,
};

/** A failed call. Without a status the server was not reached. */
export class RecipeError extends Error {
    constructor(
        message: string,
        /** The token that was used, to try again only with a new one. */
        readonly token: string | undefined,
        readonly status?: number,
        /** The recipe as it is now, when a change was based on an older version. */
        readonly current?: RecipeDtoV1,
    ) {
        super(message);
    }
}

export const toRecipeError = (error: unknown) =>
    error instanceof RecipeError ? error : new RecipeError('The request failed. Please try again later.', undefined, 0);

/**
 * Letters with accents as one character. Some devices type them as two, and the backend cannot convert them (see
 * RecipeInput.ToSearchForm), so that the search would not find them. A link stays as it was pasted.
 */
const toBody = (body: RecipeInputDtoV1 | RecipeFavouriteDtoV1) => JSON.stringify(body, (key, value: unknown) =>
    typeof value === 'string' && key !== 'sourceLink' ? value.normalize('NFC') : value);

const TIME_LIMIT_MS = 30_000;

/** A phone that loses its connection can leave a call open for minutes. It ends after the time limit, answer included. */
async function callRecipes<T = void>(token: string | undefined, method: string, path: string, options: { body?: RecipeInputDtoV1 | RecipeFavouriteDtoV1, signal?: AbortSignal } = {}): Promise<T> {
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
        response = await fetch(`${domainUrlPrefix()}/api/recipes${path}`, {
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
        throw new RecipeError(method !== 'GET' && (timedOut || response?.ok)
            ? `The server did not answer. The recipe may already have been ${method === 'DELETE' ? 'deleted' : 'saved'}, so please check the list before you try again.`
            : unreachable, token);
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
    if ([502, 503, 504].includes(response.status)) throw new RecipeError(unreachable, token, response.status);
    if (response.status === 401) throw new RecipeError('Your login has expired. Please log in again.', token, 401);
    const problem = answer as (Partial<RecipeConflictDtoV1> & { detail?: string }) | undefined;
    throw new RecipeError(problem?.message ?? problem?.detail ?? 'The request failed. Please try again later.', token, response.status, problem?.current);
}

const recipePath = (id: string) => `/${encodeURIComponent(id)}`;

/** `scope` is empty for all recipes, "personal", or the id of a group. */
export interface RecipeFilters {
    search: string;
    scope: string;
    tag: string;
    favourite: boolean;
}

export async function searchRecipes(token: string | undefined, filters: RecipeFilters, before?: string, signal?: AbortSignal): Promise<RecipePageDtoV1> {
    const query = new URLSearchParams();
    if (filters.search.trim()) query.set('search', filters.search.trim().normalize('NFC'));
    if (filters.scope === 'personal') query.set('personal', 'true');
    else if (filters.scope) query.set('groupId', filters.scope);
    if (filters.tag) query.set('tag', filters.tag);
    if (filters.favourite) query.set('favourite', 'true');
    if (before) query.set('before', before);
    // Not query.size, which Safari 16 does not have.
    const text = query.toString();
    return callRecipes(token, 'GET', text && `?${text}`, { signal });
}

export const loadRecipe = (token: string | undefined, id: string) => callRecipes<RecipeDtoV1>(token, 'GET', recipePath(id));
export const createRecipe = (token: string | undefined, body: RecipeInputDtoV1) => callRecipes<RecipeDtoV1>(token, 'POST', '', { body });
export const changeRecipe = (token: string | undefined, id: string, body: RecipeInputDtoV1) => callRecipes<RecipeDtoV1>(token, 'PUT', recipePath(id), { body });
export const setRecipeFavourite = (token: string | undefined, id: string, favourite: boolean) => callRecipes(token, 'PUT', `${recipePath(id)}/favourite`, { body: { favourite } });
export const deleteRecipe = (token: string | undefined, id: string) => callRecipes(token, 'DELETE', recipePath(id));

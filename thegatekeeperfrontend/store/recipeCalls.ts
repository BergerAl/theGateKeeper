import { RecipeDtoV1, RecipeInputDtoV1, RecipePageDtoV1, RecipeSummaryDtoV1 } from '../types';
import { callEntries, EntryFilters, entryPath, searchPath } from './entryCalls';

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
};

export interface RecipeFilters extends EntryFilters {
    favourite: boolean;
}

export async function searchRecipes(token: string | undefined, filters: RecipeFilters, before?: string, signal?: AbortSignal): Promise<{ entries: RecipeSummaryDtoV1[], hasMore: boolean }> {
    const path = searchPath(filters, { favourite: filters.favourite ? 'true' : '' }, before);
    const { recipes, hasMore } = await callEntries<RecipePageDtoV1>('recipe', token, 'GET', path, { signal });
    return { entries: recipes, hasMore };
}

export const loadRecipe = (token: string | undefined, id: string) => callEntries<RecipeDtoV1>('recipe', token, 'GET', entryPath(id));
export const createRecipe = (token: string | undefined, body: RecipeInputDtoV1) => callEntries<RecipeDtoV1>('recipe', token, 'POST', '', { body });
export const changeRecipe = (token: string | undefined, id: string, body: RecipeInputDtoV1) => callEntries<RecipeDtoV1>('recipe', token, 'PUT', entryPath(id), { body });
export const setRecipeFavourite = (token: string | undefined, id: string, favourite: boolean) => callEntries('recipe', token, 'PUT', `${entryPath(id)}/favourite`, { body: { favourite } });
export const deleteRecipe = (token: string | undefined, id: string) => callEntries('recipe', token, 'DELETE', entryPath(id));

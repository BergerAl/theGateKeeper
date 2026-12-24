import { RecipeDtoV1, RecipeInputDtoV1 } from '@/types';
import { recipeLimits } from '@/store/recipeCalls';

/** `key` identifies a row on the screen while it moves. */
export interface IngredientRow { key: number; amount: string; unit: string; name: string }
export interface StepRow { key: number; text: string }

/** What the form holds: numbers as typed, and an empty group id for a personal recipe. */
export interface RecipeValues {
    title: string;
    servings: string;
    preparationMinutes: string;
    cookingMinutes: string;
    ingredients: IngredientRow[];
    steps: StepRow[];
    notes: string;
    tags: string[];
    sourceLink: string;
    groupId: string;
}

let lastKey = 0;
export const newIngredient = (): IngredientRow => ({ key: ++lastKey, amount: '', unit: '', name: '' });
export const newStep = (text = ''): StepRow => ({ key: ++lastKey, text });

export function toValues(recipe?: RecipeDtoV1): RecipeValues {
    return {
        title: recipe?.title ?? '',
        servings: recipe?.servings?.toString() ?? '',
        preparationMinutes: recipe?.preparationMinutes?.toString() ?? '',
        cookingMinutes: recipe?.cookingMinutes?.toString() ?? '',
        ingredients: recipe?.ingredients.map(({ amount, unit, name }) => ({ ...newIngredient(), amount: amount ?? '', unit: unit ?? '', name: name ?? '' })) ?? [newIngredient()],
        steps: recipe?.steps.map(text => newStep(text)) ?? [newStep()],
        notes: recipe?.notes ?? '',
        tags: recipe?.tags ?? [],
        sourceLink: recipe?.sourceLink ?? '',
        groupId: recipe?.groupId ?? '',
    };
}

const toNumber = (text: string) => text.trim() ? Number(text) : null;

export function toInput(values: RecipeValues, version: number | null): RecipeInputDtoV1 {
    return {
        title: values.title,
        servings: toNumber(values.servings),
        preparationMinutes: toNumber(values.preparationMinutes),
        cookingMinutes: toNumber(values.cookingMinutes),
        ingredients: values.ingredients.map(({ amount, unit, name }) => ({ amount, unit, name })),
        steps: values.steps.map(step => step.text),
        notes: values.notes,
        tags: values.tags,
        sourceLink: values.sourceLink.trim() || null,
        groupId: values.groupId || null,
        version,
    };
}

/** Compares what would be saved. Added rows that are still empty are no change. */
export function isSameInput(a: RecipeValues, b: RecipeValues): boolean {
    const comparable = (values: RecipeValues) => JSON.stringify({
        ...values,
        ingredients: values.ingredients.map(({ amount, unit, name }) => [amount, unit, name]).filter(row => row.some(text => text.trim())),
        steps: values.steps.map(step => step.text).filter(text => text.trim()),
    });
    return comparable(a) === comparable(b);
}

export type RecipeProblems = Partial<Record<'title' | 'servings' | 'preparationMinutes' | 'cookingMinutes' | 'sourceLink', string>> & { ingredientKeys?: number[] };

/** What the user can correct before anything is sent. */
export function findProblems(values: RecipeValues): RecipeProblems | undefined {
    const problems: RecipeProblems = {};
    const checkNumber = (field: 'servings' | 'preparationMinutes' | 'cookingMinutes', min: number, max: number) => {
        const text = values[field].trim();
        if (text && !(/^\d+$/.test(text) && Number(text) >= min && Number(text) <= max)) problems[field] = `${min} to ${max}`;
    };
    if (!values.title.trim()) problems.title = 'Please enter a title';
    checkNumber('servings', 1, recipeLimits.servings);
    checkNumber('preparationMinutes', 0, recipeLimits.minutes);
    checkNumber('cookingMinutes', 0, recipeLimits.minutes);
    if (values.sourceLink.trim() && !/^https:\/\/[^/]/i.test(values.sourceLink.trim())) problems.sourceLink = 'The link must start with https://';
    const nameless = values.ingredients.filter(row => (row.amount.trim() || row.unit.trim()) && !row.name.trim()).map(row => row.key);
    if (nameless.length > 0) problems.ingredientKeys = nameless;
    return Object.keys(problems).length > 0 ? problems : undefined;
}

/** Unsaved input. `version` is the version of the recipe it is based on. */
export interface RecipeDraft {
    userId: string;
    version: number | null;
    /** The group of the recipe when the form opened, to see whether the user chose another one. */
    originalGroupId: string;
    values: RecipeValues;
}

const PREFIX = 'recipe-draft:';
const keyOf = (recipeId: string | undefined) => PREFIX + (recipeId ?? 'new');

/**
 * Keeps unsaved input in this tab, so that it survives a login, which leaves the page, and a reload. It is removed
 * after saving or discarding. The browser removes the rest when the tab closes.
 */
export function saveDraft(recipeId: string | undefined, draft: RecipeDraft) {
    try {
        sessionStorage.setItem(keyOf(recipeId), JSON.stringify(draft));
    } catch {
        // Full or switched off: the form still holds the input.
    }
}

export function removeDraft(recipeId: string | undefined) {
    try {
        sessionStorage.removeItem(keyOf(recipeId));
    } catch {
        // Nothing was stored.
    }
}

export function loadDraft(recipeId: string | undefined, userId: string): RecipeDraft | undefined {
    try {
        const draft = JSON.parse(sessionStorage.getItem(keyOf(recipeId)) ?? 'null') as RecipeDraft | null;
        if (draft?.userId !== userId) return undefined;
        // The keys of an earlier page load can collide with new ones.
        const { ingredients, steps } = draft.values;
        return { ...draft, values: { ...draft.values, ingredients: ingredients.map(row => ({ ...row, key: ++lastKey })), steps: steps.map(row => newStep(row.text)) } };
    } catch {
        return undefined;
    }
}

/** Nobody finds the input of the person who was logged in before in this tab. */
export function removeDraftsOfOthers(userId: string) {
    try {
        for (const key of Object.keys(sessionStorage).filter(k => k.startsWith(PREFIX))) {
            const owner = (JSON.parse(sessionStorage.getItem(key) ?? 'null') as RecipeDraft | null)?.userId;
            if (owner !== userId) sessionStorage.removeItem(key);
        }
    } catch {
        // Not readable, so nothing to find.
    }
}

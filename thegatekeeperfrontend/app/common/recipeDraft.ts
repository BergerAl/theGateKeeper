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

/** Messages by field: the name of a value, `step-<key>`, or `name-<key>`, `amount-<key>` and `unit-<key>` of an ingredient. */
export type RecipeProblems = Record<string, string | undefined>;

function isLink(text: string): boolean {
    try {
        return /^https:\/\/[^/]/i.test(text) && !!new URL(text);
    } catch {
        return false;
    }
}

/** What the user can correct before anything is sent. The fields accept longer text, so that nothing pasted gets lost. */
export function findProblems(values: RecipeValues): RecipeProblems | undefined {
    const problems: RecipeProblems = {};
    const checkLength = (field: string, text: string, max: number) => {
        const { length } = text.trim().normalize('NFC');
        if (length > max) problems[field] = `${length} of at most ${max} characters`;
    };
    const checkNumber = (field: 'servings' | 'preparationMinutes' | 'cookingMinutes', min: number, max: number) => {
        const text = values[field].trim();
        if (text && !(/^\d+$/.test(text) && Number(text) >= min && Number(text) <= max)) problems[field] = `${min} to ${max}`;
    };
    if (!values.title.trim()) problems.title = 'Please enter a title';
    checkLength('title', values.title, recipeLimits.title);
    checkNumber('servings', 1, recipeLimits.servings);
    checkNumber('preparationMinutes', 0, recipeLimits.minutes);
    checkNumber('cookingMinutes', 0, recipeLimits.minutes);
    for (const { key, amount, unit, name } of values.ingredients) {
        if ((amount.trim() || unit.trim()) && !name.trim()) problems[`name-${key}`] = 'Please enter a name';
        checkLength(`name-${key}`, name, recipeLimits.ingredient);
        checkLength(`amount-${key}`, amount, recipeLimits.amount);
        checkLength(`unit-${key}`, unit, recipeLimits.unit);
    }
    for (const { key, text } of values.steps) checkLength(`step-${key}`, text, recipeLimits.step);
    checkLength('notes', values.notes, recipeLimits.notes);
    const longTag = values.tags.find(tag => tag.normalize('NFC').length > recipeLimits.tag);
    if (longTag) problems.tags = `A tag can have at most ${recipeLimits.tag} characters: ${longTag}`;
    if (values.tags.length > recipeLimits.tags) problems.tags = `${values.tags.length} of at most ${recipeLimits.tags} tags`;
    if (values.sourceLink.trim() && !isLink(values.sourceLink.trim())) problems.sourceLink = 'Please enter a complete address that starts with https://';
    checkLength('sourceLink', values.sourceLink, recipeLimits.link);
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

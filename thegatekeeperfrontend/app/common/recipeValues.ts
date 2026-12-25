import { RecipeDtoV1, RecipeInputDtoV1 } from '@/types';
import { entryLimits } from '@/store/entryCalls';
import { changeRecipe, createRecipe, recipeLimits } from '@/store/recipeCalls';
import { EntryFormType, EntryValues, newKey, ProblemFinder } from './entryDraft';
import { isLink } from './links';

/** `key` identifies a row on the screen while it moves. */
export interface IngredientRow { key: number; amount: string; unit: string; name: string }
export interface StepRow { key: number; text: string }

/** What the form holds: numbers as typed, and an empty group id for a personal recipe. */
export interface RecipeValues extends EntryValues {
    title: string;
    servings: string;
    preparationMinutes: string;
    cookingMinutes: string;
    ingredients: IngredientRow[];
    steps: StepRow[];
    sourceLink: string;
}

export const newIngredient = (): IngredientRow => ({ key: newKey(), amount: '', unit: '', name: '' });
export const newStep = (text = ''): StepRow => ({ key: newKey(), text });

function toValues(recipe?: RecipeDtoV1): RecipeValues {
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

function toInput(values: RecipeValues, version: number | null): RecipeInputDtoV1 {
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

function findProblems(values: RecipeValues) {
    const finder = new ProblemFinder();
    const checkNumber = (field: 'servings' | 'preparationMinutes' | 'cookingMinutes', min: number, max: number) => {
        const text = values[field].trim();
        if (text && !(/^\d+$/.test(text) && Number(text) >= min && Number(text) <= max)) finder.add(field, `${min} to ${max}`);
    };
    if (!values.title.trim()) finder.add('title', 'Please enter a title');
    finder.checkLength('title', values.title, recipeLimits.title);
    checkNumber('servings', 1, recipeLimits.servings);
    checkNumber('preparationMinutes', 0, recipeLimits.minutes);
    checkNumber('cookingMinutes', 0, recipeLimits.minutes);
    for (const { key, amount, unit, name } of values.ingredients) {
        if ((amount.trim() || unit.trim()) && !name.trim()) finder.add(`name-${key}`, 'Please enter a name');
        finder.checkLength(`name-${key}`, name, recipeLimits.ingredient);
        finder.checkLength(`amount-${key}`, amount, recipeLimits.amount);
        finder.checkLength(`unit-${key}`, unit, recipeLimits.unit);
    }
    for (const { key, text } of values.steps) finder.checkLength(`step-${key}`, text, recipeLimits.step);
    finder.checkNotesAndTags(values);
    if (values.sourceLink.trim() && !isLink(values.sourceLink.trim())) finder.add('sourceLink', 'Please enter a complete address that starts with https://');
    finder.checkLength('sourceLink', values.sourceLink, entryLimits.link);
    return finder.result;
}

/** The problems are named like the values, `step-<key>`, or `name-<key>`, `amount-<key>` and `unit-<key>` of an ingredient. */
export const recipeFormType: EntryFormType<RecipeDtoV1, RecipeValues> = {
    kind: 'recipe',
    toValues,
    toComparable: values => ({
        ...values,
        ingredients: values.ingredients.map(({ amount, unit, name }) => [amount, unit, name]).filter(row => row.some(text => text.trim())),
        steps: values.steps.map(step => step.text).filter(text => text.trim()),
    }),
    withNewKeys: values => ({
        ...values,
        ingredients: values.ingredients.map(row => ({ ...row, key: newKey() })),
        steps: values.steps.map(row => newStep(row.text)),
    }),
    findProblems,
    create: (token, values) => createRecipe(token, toInput(values, null)),
    change: (token, id, values, version) => changeRecipe(token, id, toInput(values, version)),
};

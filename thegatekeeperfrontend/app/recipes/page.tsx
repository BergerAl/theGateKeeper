"use client"
import { Suspense, useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import { useAuth } from 'react-oidc-context';
import Box from '@mui/material/Box';
import CircularProgress from '@mui/material/CircularProgress';
import { RecipeDtoV1 } from '@/types';
import { loadDraft, removeDraftsOfOthers } from '../common/recipeDraft';
import { leaveView, replaceView } from '../common/pageHistory';
import { PageGuard } from '../components/pageGuard';
import { RecipeForm } from '../components/recipes/recipeForm';
import { RecipeList, useRecipeList } from '../components/recipes/recipeList';
import { RecipeProblem } from '../components/recipes/recipeProblem';
import { RecipeNotFound, RecipeView, useRecipe } from '../components/recipes/recipeView';

const Loading = () => <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>;

type FormProps = Omit<React.ComponentProps<typeof RecipeForm>, 'recipe' | 'recipeId'>;

/** Loads the latest version first. Unsaved input opens also when the recipe is gone. */
const ChangeRecipe = ({ recipeId, ...form }: FormProps & { recipeId: string }) => {
    const { recipe, error, load } = useRecipe(recipeId, form.accessToken);
    // The version the form opened with. The recipe does not load again behind the user's back.
    if (recipe) return <RecipeForm {...form} recipeId={recipeId} recipe={recipe} />;
    if (error?.status === 404) return loadDraft(recipeId, form.userId) ? <RecipeForm {...form} recipeId={recipeId} /> : <RecipeNotFound />;
    return error ? <RecipeProblem error={error} onRetry={load} /> : <Loading />;
};

/** The list, one recipe (?id=…) or the form (?id=…&edit=1 or ?new=1). */
const Recipes = ({ userId, accessToken }: { userId: string, accessToken: string | undefined }) => {
    const address = useSearchParams();
    // Set while the form has unsaved input, which keeps it on the screen until the user agreed to leave.
    const [heldQuery, setHeldQuery] = useState<string>();
    const onHold = useCallback((hold: boolean) => setHeldQuery(hold ? window.location.search : undefined), []);
    const params = heldQuery === undefined ? address : new URLSearchParams(heldQuery);
    const id = params.get('id') ?? undefined;
    const isForm = params.has('new') || (!!id && params.has('edit'));
    const isList = !id && !isForm;
    const list = useRecipeList(accessToken, isList);
    const [saved, setSaved] = useState<RecipeDtoV1>();

    useEffect(() => removeDraftsOfOthers(userId), [userId]);

    const form: FormProps = {
        accessToken,
        userId,
        knownTags: list.knownTags,
        onHold,
        onChanged: list.refresh,
        onSaved: recipe => {
            setSaved(recipe);
            // A change goes back to the recipe it started from. A new recipe takes the place of its form.
            if (recipe.id === id) leaveView(`?id=${id}`);
            else replaceView(`?id=${recipe.id}`);
        },
        onClose: () => leaveView(id ? `?id=${encodeURIComponent(id)}` : ''),
    };

    return (
        <Box component="main" sx={{ maxWidth: 720, mx: 'auto', p: 2, color: 'text.primary' }}>
            <RecipeList list={list} isVisible={isList} />
            {isForm && (id ? <ChangeRecipe key={id} recipeId={id} {...form} /> : <RecipeForm key="new" {...form} />)}
            {id && !isForm && <RecipeView key={id} id={id} accessToken={accessToken} known={saved?.id === id ? saved : undefined} onChanged={list.refresh} />}
        </Box>
    );
};

export default function RecipesPage() {
    const { user } = useAuth();
    const userId = user?.profile.sub;
    return (
        <PageGuard requires="collections" loginPrompt="Please log in to see your recipes.">
            <Suspense fallback={<Loading />}>
                {userId && <Recipes key={userId} userId={userId} accessToken={user.access_token} />}
            </Suspense>
        </PageGuard>
    );
}

import React, { useCallback, useEffect, useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import IconButton from '@mui/material/IconButton';
import Typography from '@mui/material/Typography';
import ArrowBackIcon from '@mui/icons-material/ArrowBack';
import DeleteIcon from '@mui/icons-material/Delete';
import EditIcon from '@mui/icons-material/Edit';
import StarIcon from '@mui/icons-material/Star';
import StarBorderIcon from '@mui/icons-material/StarBorder';
import { deleteRecipe, loadRecipe, RecipeError, setRecipeFavourite, toRecipeError } from '@/store/recipeCalls';
import { RecipeDtoV1 } from '@/types';
import { leaveView, openView } from '../../common/pageHistory';
import { RecipeDetails } from './recipeDetails';
import { RecipeProblem } from './recipeProblem';

/** Loads a recipe, and once more with a new token after the old one was refused. A known recipe is shown at once. */
export function useRecipe(id: string, accessToken: string | undefined, known?: RecipeDtoV1) {
    const [recipe, setRecipe] = useState(known);
    const [error, setError] = useState<RecipeError>();
    const token = useRef(accessToken);
    token.current = accessToken;
    const request = useRef(0);

    const load = useCallback(async () => {
        const own = ++request.current;
        setError(undefined);
        try {
            const loaded = await loadRecipe(token.current, id);
            if (own === request.current) setRecipe(loaded);
        } catch (err) {
            if (own === request.current) setError(toRecipeError(err));
        }
    }, [id]);

    useEffect(() => {
        load();
        return () => { request.current++; };
    }, [load]);

    useEffect(() => {
        if (error?.status === 401 && accessToken !== error.token) load();
    }, [load, error, accessToken]);

    return { recipe, setRecipe, error, load };
}

export const RecipeNotFound: React.FC = () => (
    <Box sx={{ textAlign: 'center', mt: 4 }}>
        <Typography gutterBottom>This recipe does not exist, or you do not have access to it.</Typography>
        <Button variant="contained" onClick={() => leaveView('')}>All recipes</Button>
    </Box>
);

interface RecipeViewProps {
    id: string;
    accessToken: string | undefined;
    known?: RecipeDtoV1;
    /** The list has to load again. */
    onChanged: () => void;
}

export const RecipeView: React.FC<RecipeViewProps> = ({ id, accessToken, known, onChanged }) => {
    const { recipe, setRecipe, error, load } = useRecipe(id, accessToken, known);
    const [actionError, setActionError] = useState<RecipeError>();
    const [busy, setBusy] = useState(false);
    const [deleting, setDeleting] = useState(false);

    const isMounted = useRef(false);
    useEffect(() => {
        isMounted.current = true;
        return () => { isMounted.current = false; };
    }, []);

    const isGone = error?.status === 404 || actionError?.status === 404;
    useEffect(() => {
        if (isGone) onChanged();
    }, [isGone, onChanged]);

    const run = async (action: () => Promise<unknown>, onDone: () => void) => {
        setBusy(true);
        setActionError(undefined);
        try {
            await action();
            onChanged();
            // The user may have opened something else in the meantime.
            if (isMounted.current) onDone();
        } catch (err) {
            const failure = toRecipeError(err);
            // Without an answer the change may be stored all the same.
            if (failure.status === undefined) onChanged();
            setActionError(failure);
        }
        setBusy(false);
    };

    if (isGone) return <RecipeNotFound />;
    if (!recipe) {
        return error
            ? <RecipeProblem error={error} onRetry={load} />
            : <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>;
    }

    return (
        <>
            <Box sx={{ display: 'flex', alignItems: 'center', mx: -1, mb: 1 }}>
                <Button startIcon={<ArrowBackIcon />} onClick={() => leaveView('')} sx={{ mr: 'auto', minHeight: 44 }}>Recipes</Button>
                <IconButton
                    aria-label="Favourite"
                    aria-pressed={recipe.favourite}
                    disabled={busy}
                    color="primary"
                    onClick={() => run(() => setRecipeFavourite(accessToken, id, !recipe.favourite), () => setRecipe({ ...recipe, favourite: !recipe.favourite }))}
                    sx={{ p: 1.25 }}
                >
                    {recipe.favourite ? <StarIcon /> : <StarBorderIcon />}
                </IconButton>
                <IconButton aria-label="Change recipe" disabled={busy} onClick={() => openView(`?id=${encodeURIComponent(id)}&edit=1`)} sx={{ p: 1.25 }}><EditIcon /></IconButton>
                {recipe.mayDeleteAndMove && (
                    <IconButton aria-label="Delete recipe" disabled={busy} onClick={() => setDeleting(true)} sx={{ p: 1.25 }}><DeleteIcon /></IconButton>
                )}
            </Box>
            {(actionError ?? error) && <RecipeProblem error={(actionError ?? error)!} onRetry={actionError ? undefined : load} />}
            <RecipeDetails recipe={recipe} />

            <Dialog open={deleting} onClose={() => setDeleting(false)} fullWidth maxWidth="xs">
                <DialogTitle sx={{ overflowWrap: 'anywhere' }}>Delete &quot;{recipe.title}&quot;?</DialogTitle>
                <DialogContent>
                    <DialogContentText>
                        {recipe.groupId && `It also disappears for everyone in ${recipe.groupName ?? 'the group'}. `}You cannot undo this.
                    </DialogContentText>
                </DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => setDeleting(false)}>Cancel</Button>
                    <Button
                        color="error"
                        variant="contained"
                        onClick={() => {
                            setDeleting(false);
                            run(() => deleteRecipe(accessToken, id), () => leaveView(''));
                        }}
                    >
                        Delete
                    </Button>
                </DialogActions>
            </Dialog>
        </>
    );
};

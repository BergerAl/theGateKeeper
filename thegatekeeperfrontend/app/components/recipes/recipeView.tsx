import React from 'react';
import IconButton from '@mui/material/IconButton';
import StarIcon from '@mui/icons-material/Star';
import StarBorderIcon from '@mui/icons-material/StarBorder';
import { deleteRecipe, loadRecipe, setRecipeFavourite } from '@/store/recipeCalls';
import { RecipeDtoV1 } from '@/types';
import { EntryView, EntryViewProps, useEntryView } from '../entries/entryView';
import { RecipeDetails } from './recipeDetails';

const recipeViewType = { kind: 'recipe', listTitle: 'Recipes', load: loadRecipe, remove: deleteRecipe } as const;

export const RecipeView: React.FC<EntryViewProps<RecipeDtoV1>> = props => {
    const view = useEntryView(props, recipeViewType);
    return (
        <EntryView
            view={view}
            title={recipe => recipe.title}
            actions={recipe => (
                <IconButton
                    aria-label="Favourite"
                    aria-pressed={recipe.favourite}
                    disabled={view.busy}
                    color="primary"
                    onClick={() => view.run(
                        () => setRecipeFavourite(props.accessToken, recipe.id, !recipe.favourite),
                        () => view.setEntry({ ...recipe, favourite: !recipe.favourite }),
                    )}
                    sx={{ p: 1.25 }}
                >
                    {recipe.favourite ? <StarIcon /> : <StarBorderIcon />}
                </IconButton>
            )}
        >
            {recipe => <RecipeDetails recipe={recipe} />}
        </EntryView>
    );
};

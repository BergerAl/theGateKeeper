import React from 'react';
import Box from '@mui/material/Box';
import ToggleButton from '@mui/material/ToggleButton';
import StarIcon from '@mui/icons-material/Star';
import StarBorderIcon from '@mui/icons-material/StarBorder';
import { RecipeFilters } from '@/store/recipeCalls';
import { RecipeSummaryDtoV1 } from '@/types';
import { EntryCard, EntryList, EntryListState, ScopeFilter, TagFilter } from '../entries/entryList';
import { describeRecipe } from './recipeDetails';

export const noRecipeFilters: RecipeFilters = { search: '', scope: '', tag: '', favourite: false };

export const RecipeList: React.FC<{ list: EntryListState<RecipeSummaryDtoV1, RecipeFilters>, isVisible: boolean }> = ({ list, isVisible }) => {
    const { filters, setFilters } = list;
    return (
        <EntryList
            kind="recipe"
            title="Recipes"
            list={list}
            isVisible={isVisible}
            searchHint="Title, tag or ingredient"
            filterFields={(
                <Box sx={{ display: 'flex', gap: 1, my: 1.5 }}>
                    <ScopeFilter list={list} />
                    <TagFilter list={list} />
                    <ToggleButton value="favourite" size="small" color="primary" aria-label="Only favourites" selected={filters.favourite} onChange={() => setFilters(old => ({ ...old, favourite: !old.favourite }))} sx={{ width: 44 }}>
                        {filters.favourite ? <StarIcon /> : <StarBorderIcon />}
                    </ToggleButton>
                </Box>
            )}
            renderCard={recipe => (
                <EntryCard
                    key={recipe.id}
                    entry={recipe}
                    title={recipe.title}
                    summary={describeRecipe(recipe)}
                    icon={recipe.favourite && <StarIcon color="primary" titleAccess="Favourite" />}
                />
            )}
        />
    );
};

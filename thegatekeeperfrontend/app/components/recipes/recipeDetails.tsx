import React from 'react';
import Box from '@mui/material/Box';
import { RecipeDtoV1, RecipeSummaryDtoV1 } from '@/types';
import { EntryDetails, ExternalLink, Heading, large } from '../entries/entryDetails';

export function formatMinutes(minutes: number): string {
    const hours = Math.floor(minutes / 60);
    return [hours > 0 && `${hours} h`, (minutes % 60 > 0 || hours === 0) && `${minutes % 60} min`].filter(Boolean).join(' ');
}

/** Servings and times on one line, empty when the recipe says nothing about them. */
export function describeRecipe({ servings, preparationMinutes, cookingMinutes }: Pick<RecipeSummaryDtoV1, 'servings' | 'preparationMinutes' | 'cookingMinutes'>): string {
    return [
        servings !== null && `${servings} ${servings === 1 ? 'serving' : 'servings'}`,
        preparationMinutes !== null && `${formatMinutes(preparationMinutes)} preparation`,
        cookingMinutes !== null && `${formatMinutes(cookingMinutes)} cooking`,
    ].filter(Boolean).join(' · ');
}

export const RecipeDetails: React.FC<{ recipe: RecipeDtoV1 }> = ({ recipe }) => (
    <EntryDetails
        entry={recipe}
        title={recipe.title}
        summary={describeRecipe(recipe)}
        links={recipe.sourceLink && <>
            <Heading>Source</Heading>
            <ExternalLink link={recipe.sourceLink} />
        </>}
    >
        {recipe.ingredients.length > 0 && <>
            <Heading>Ingredients</Heading>
            <Box component="ul" sx={{ listStyle: 'none', p: 0, m: 0 }}>
                {recipe.ingredients.map((ingredient, index) => (
                    <Box component="li" key={index} sx={{ ...large, display: 'flex', gap: 1.5, py: 0.75, borderBottom: 1, borderColor: 'divider' }}>
                        <Box component="span" sx={{ width: '6.5rem', flexShrink: 0, fontWeight: 'bold' }}>{[ingredient.amount, ingredient.unit].filter(Boolean).join(' ')}</Box>
                        <Box component="span" sx={{ minWidth: 0 }}>{ingredient.name}</Box>
                    </Box>
                ))}
            </Box>
        </>}
        {recipe.steps.length > 0 && <>
            <Heading>Steps</Heading>
            <Box component="ol" sx={{ pl: '1.9rem', m: 0 }}>
                {recipe.steps.map((step, index) => (
                    <Box component="li" key={index} sx={{ ...large, whiteSpace: 'pre-wrap', mb: 1.5, pl: 0.5, '&::marker': { fontWeight: 'bold', color: 'primary.main' } }}>{step}</Box>
                ))}
            </Box>
        </>}
    </EntryDetails>
);

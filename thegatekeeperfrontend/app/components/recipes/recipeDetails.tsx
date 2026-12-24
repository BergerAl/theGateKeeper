import React from 'react';
import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Link from '@mui/material/Link';
import Typography from '@mui/material/Typography';
import { RecipeDtoV1, RecipeSummaryDtoV1 } from '@/types';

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

/** The site a link leads to. Undefined for an address the browser does not understand, which must not break the page. */
function siteOf(link: string): string | undefined {
    try {
        const { protocol, hostname } = new URL(link);
        return protocol === 'https:' ? hostname : undefined;
    } catch {
        return undefined;
    }
}

const Heading: React.FC<{ children: React.ReactNode }> = ({ children }) =>
    <Typography variant="h6" component="h2" color="primary" sx={{ mt: 3, mb: 0.5 }}>{children}</Typography>;

/** The content of a recipe, large enough to read from the kitchen counter. Every text is plain text. */
export const RecipeDetails: React.FC<{ recipe: RecipeDtoV1 }> = ({ recipe }) => {
    const summary = describeRecipe(recipe);
    const site = recipe.sourceLink ? siteOf(recipe.sourceLink) : undefined;
    const large = { fontSize: '1.15rem', lineHeight: 1.5 };

    return (
        <Box sx={{ typography: 'body1', overflowWrap: 'anywhere' }}>
            <Typography variant="h5" component="h1" sx={{ fontWeight: 'bold' }}>{recipe.title}</Typography>
            {summary && <Typography color="text.secondary" sx={{ mt: 0.5 }}>{summary}</Typography>}
            <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, mt: 1 }}>
                <Chip size="small" color={recipe.groupId ? 'primary' : 'default'} label={recipe.groupId ? recipe.groupName ?? 'Group' : 'Personal'} />
                {recipe.tags.map(tag => <Chip key={tag} size="small" variant="outlined" label={tag} />)}
            </Box>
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
            {recipe.notes && <>
                <Heading>Notes</Heading>
                <Typography sx={{ ...large, whiteSpace: 'pre-wrap' }}>{recipe.notes}</Typography>
            </>}
            {recipe.sourceLink && <>
                <Heading>Source</Heading>
                {site
                    ? <Link href={recipe.sourceLink} target="_blank" rel="noopener noreferrer" sx={{ display: 'inline-block', py: 0.5 }}>{site}</Link>
                    : <Typography>{recipe.sourceLink}</Typography>}
            </>}
            <Typography variant="body2" color="text.secondary" sx={{ mt: 3 }}>
                Last changed {new Date(recipe.updatedAt).toLocaleDateString('en-GB', { dateStyle: 'medium' })}
            </Typography>
        </Box>
    );
};

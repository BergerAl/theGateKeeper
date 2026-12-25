"use client"
import { loadRecipe, searchRecipes } from '@/store/recipeCalls';
import { EntryPage } from '../components/entries/entryPage';
import { RecipeForm } from '../components/recipes/recipeForm';
import { noRecipeFilters, RecipeList } from '../components/recipes/recipeList';
import { RecipeView } from '../components/recipes/recipeView';

export default function RecipesPage() {
    return <EntryPage kind="recipe" load={loadRecipe} search={searchRecipes} noFilters={noRecipeFilters} List={RecipeList} Form={RecipeForm} View={RecipeView} />;
}

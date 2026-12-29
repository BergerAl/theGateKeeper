"use client"
import { loadRecipe, searchRecipes } from '@/store/recipeCalls';
import { recipeFormType } from '../common/recipeValues';
import { EntryPage } from '../components/entries/entryPage';
import { RecipeForm } from '../components/recipes/recipeForm';
import { noRecipeFilters, RecipeList } from '../components/recipes/recipeList';
import { RecipeView } from '../components/recipes/recipeView';

export default function RecipesPage() {
    return <EntryPage type={recipeFormType} load={loadRecipe} search={searchRecipes} noFilters={noRecipeFilters} List={RecipeList} Form={RecipeForm} View={RecipeView} />;
}

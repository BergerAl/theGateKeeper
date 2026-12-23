"use client"
import Box from '@mui/material/Box';
import Typography from '@mui/material/Typography';
import { PageGuard } from "../components/pageGuard";

export default function RecipesPage() {
  return (
    <PageGuard requires="collections" loginPrompt="Please log in to see your recipes.">
      <Box component="main" sx={{ p: 2 }}>
        <Typography variant="h5" component="h1" color="primary" gutterBottom>Recipes</Typography>
        <Typography color="primary">There are no recipes here yet. You will be able to add them later.</Typography>
      </Box>
    </PageGuard>
  );
}

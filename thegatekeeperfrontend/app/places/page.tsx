"use client"
import Box from '@mui/material/Box';
import Typography from '@mui/material/Typography';
import { PageGuard } from "../components/pageGuard";

export default function PlacesPage() {
  return (
    <PageGuard requires="collections" loginPrompt="Please log in to see your places.">
      <Box component="main" sx={{ p: 2 }}>
        <Typography variant="h5" component="h1" color="primary" gutterBottom>Places</Typography>
        <Typography color="primary">There are no places here yet. You will be able to add them later.</Typography>
      </Box>
    </PageGuard>
  );
}

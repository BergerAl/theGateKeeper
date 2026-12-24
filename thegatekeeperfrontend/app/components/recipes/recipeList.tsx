import React, { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import Chip from '@mui/material/Chip';
import CircularProgress from '@mui/material/CircularProgress';
import InputAdornment from '@mui/material/InputAdornment';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import ToggleButton from '@mui/material/ToggleButton';
import Typography from '@mui/material/Typography';
import AddIcon from '@mui/icons-material/Add';
import SearchIcon from '@mui/icons-material/Search';
import StarIcon from '@mui/icons-material/Star';
import StarBorderIcon from '@mui/icons-material/StarBorder';
import { useAppSelector } from '@/store/hooks';
import { RecipeError, RecipeFilters, recipeLimits, searchRecipes, toRecipeError } from '@/store/recipeCalls';
import { RecipePageDtoV1, RecipeSummaryDtoV1 } from '@/types';
import { openView } from '../../common/pageHistory';
import { describeRecipe } from './recipeDetails';
import { RecipeProblem } from './recipeProblem';

const noFilters: RecipeFilters = { search: '', scope: '', tag: '', favourite: false };
const TYPING_PAUSE_MS = 300;

/** The list with its filters. It lives in the page, so that both are still there after a look at one recipe. */
export function useRecipeList(accessToken: string | undefined, isVisible: boolean) {
    const [filters, setFilters] = useState(noFilters);
    const [page, setPage] = useState<RecipePageDtoV1>();
    const [error, setError] = useState<RecipeError>();
    const [busy, setBusy] = useState(false);
    const [knownTags, setKnownTags] = useState<string[]>([]);
    const [revision, setRevision] = useState(0);
    const token = useRef(accessToken);
    token.current = accessToken;
    const shown = useRef<{ request: string, count: number }>({ request: '', count: 0 });
    const running = useRef<AbortController>(undefined);

    /** Loads at least `count` recipes, or the page after the ones in `previous`. */
    const load = useCallback(async (wanted: RecipeFilters, count: number, previous: RecipeSummaryDtoV1[]) => {
        running.current?.abort();
        const own = running.current = new AbortController();
        setBusy(true);
        setError(undefined);
        try {
            let recipes = previous;
            let hasMore: boolean;
            do {
                const next = await searchRecipes(token.current, wanted, recipes.at(-1)?.id, own.signal);
                recipes = [...recipes, ...next.recipes];
                hasMore = next.hasMore;
            } while (hasMore && recipes.length < count);
            if (own.signal.aborted) return;
            shown.current.count = recipes.length;
            setPage({ recipes, hasMore });
            setKnownTags(old => [...new Set([...old, ...recipes.flatMap(recipe => recipe.tags)])].sort((a, b) => a.localeCompare(b)));
        } catch (err) {
            if (own.signal.aborted) return;
            setError(toRecipeError(err));
        }
        setBusy(false);
    }, []);

    const request = JSON.stringify([filters, revision]);
    useEffect(() => {
        if (!isVisible || shown.current.request === request) return;
        const isSameList = shown.current.request.startsWith(JSON.stringify([filters]).slice(0, -1));
        const start = () => {
            shown.current.request = request;
            load(filters, isSameList ? shown.current.count : 0, []);
        };
        const timer = setTimeout(start, shown.current.request && !isSameList ? TYPING_PAUSE_MS : 0);
        return () => clearTimeout(timer);
    }, [filters, isVisible, load, request]);

    useEffect(() => () => running.current?.abort(), []);

    const retry = useCallback(() => load(filters, 0, []), [filters, load]);
    useEffect(() => {
        if (error?.status === 401 && accessToken !== error.token) retry();
    }, [accessToken, error, retry]);

    return {
        filters,
        setFilters,
        page,
        error,
        busy,
        knownTags,
        retry,
        loadMore: () => page && load(filters, 0, page.recipes),
        /** Loads again the next time the list is visible. */
        refresh: useCallback(() => setRevision(old => old + 1), []),
    };
}

const RecipeCard: React.FC<{ recipe: RecipeSummaryDtoV1 }> = ({ recipe }) => {
    const summary = describeRecipe(recipe);
    const query = `?id=${encodeURIComponent(recipe.id)}`;
    return (
        <Card component="li" variant="outlined" sx={{ bgcolor: 'transparent' }}>
            <CardActionArea
                component="a"
                href={query}
                onClick={(event: React.MouseEvent) => {
                    if (event.ctrlKey || event.metaKey || event.shiftKey) return;
                    event.preventDefault();
                    openView(query);
                }}
                sx={{ px: 1.5, py: 1.25 }}
            >
                <Box sx={{ display: 'flex', gap: 1 }}>
                    <Typography component="h2" sx={{ flex: 1, minWidth: 0, fontWeight: 'bold', overflowWrap: 'anywhere' }}>{recipe.title}</Typography>
                    {recipe.favourite && <StarIcon color="primary" titleAccess="Favourite" />}
                </Box>
                {summary && <Typography variant="body2" color="text.secondary">{summary}</Typography>}
                {(recipe.groupId || recipe.tags.length > 0) && (
                    <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, mt: 0.75 }}>
                        {recipe.groupId && <Chip size="small" color="primary" label={recipe.groupName ?? 'Group'} />}
                        {recipe.tags.map(tag => <Chip key={tag} size="small" variant="outlined" label={tag} />)}
                    </Box>
                )}
            </CardActionArea>
        </Card>
    );
};

export const RecipeList: React.FC<{ list: ReturnType<typeof useRecipeList>, isVisible: boolean }> = ({ list, isVisible }) => {
    const { filters, setFilters, page, error, busy, knownTags, retry, loadMore } = list;
    const myGroups = useAppSelector(state => state.groupsSlice.myGroups);
    const change = (fields: Partial<RecipeFilters>) => setFilters(old => ({ ...old, ...fields }));
    const isFiltered = !!(filters.search.trim() || filters.scope || filters.tag || filters.favourite);
    const tags = filters.tag && !knownTags.includes(filters.tag) ? [filters.tag, ...knownTags] : knownTags;

    // The user can leave a group while it is selected.
    useEffect(() => {
        if (myGroups) setFilters(old => !old.scope || old.scope === 'personal' || myGroups.some(group => group.id === old.scope) ? old : { ...old, scope: '' });
    }, [myGroups, setFilters]);

    // The list stays drawn while a recipe is open. Coming back shows the place it was left at.
    const scrollTop = useRef(0);
    useLayoutEffect(() => {
        if (!isVisible) return;
        window.scrollTo(0, scrollTop.current);
        const onScroll = () => { scrollTop.current = window.scrollY; };
        window.addEventListener('scroll', onScroll);
        return () => window.removeEventListener('scroll', onScroll);
    }, [isVisible]);

    return (
        <Box hidden={!isVisible}>
            <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', mb: 1.5 }}>
                <Typography variant="h5" component="h1" color="primary">Recipes</Typography>
                <Button variant="contained" startIcon={<AddIcon />} onClick={() => openView('?new=1')} sx={{ minHeight: 44 }}>Add recipe</Button>
            </Box>
            <TextField
                fullWidth
                size="small"
                type="search"
                placeholder="Title, tag or ingredient"
                value={filters.search}
                onChange={event => change({ search: event.target.value })}
                slotProps={{
                    htmlInput: { 'aria-label': 'Search recipes', maxLength: recipeLimits.search, enterKeyHint: 'search' },
                    input: { startAdornment: <InputAdornment position="start"><SearchIcon /></InputAdornment> },
                }}
            />
            <Box sx={{ display: 'flex', gap: 1, my: 1.5 }}>
                <TextField
                    select
                    size="small"
                    label="Show"
                    value={filters.scope === 'personal' || myGroups?.some(group => group.id === filters.scope) ? filters.scope : ''}
                    onChange={event => change({ scope: event.target.value })}
                    slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
                    sx={{ flex: 1, minWidth: 0 }}
                >
                    <MenuItem value="">All</MenuItem>
                    <MenuItem value="personal">Personal</MenuItem>
                    {myGroups?.map(group => <MenuItem key={group.id} value={group.id} sx={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{group.name}</MenuItem>)}
                </TextField>
                <TextField
                    select
                    size="small"
                    label="Tag"
                    value={filters.tag}
                    onChange={event => change({ tag: event.target.value })}
                    slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
                    sx={{ flex: 1, minWidth: 0 }}
                >
                    <MenuItem value="">All tags</MenuItem>
                    {tags.map(tag => <MenuItem key={tag} value={tag}>{tag}</MenuItem>)}
                </TextField>
                <ToggleButton value="favourite" size="small" color="primary" aria-label="Only favourites" selected={filters.favourite} onChange={() => change({ favourite: !filters.favourite })} sx={{ width: 44 }}>
                    {filters.favourite ? <StarIcon /> : <StarBorderIcon />}
                </ToggleButton>
            </Box>
            {error && <RecipeProblem error={error} onRetry={retry} />}
            {!page && !error && <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>}
            {page?.recipes.length === 0 && !error && (
                <Typography sx={{ textAlign: 'center', mt: 4 }}>
                    {isFiltered ? 'No recipe matches your search.' : 'There are no recipes yet. Add the first one.'}
                </Typography>
            )}
            {page && (
                <Box component="ul" aria-busy={busy} sx={{ display: 'grid', gap: 1, p: 0, m: 0, listStyle: 'none', opacity: busy ? 0.6 : 1 }}>
                    {page.recipes.map(recipe => <RecipeCard key={recipe.id} recipe={recipe} />)}
                </Box>
            )}
            {page?.hasMore && <Button fullWidth disabled={busy} onClick={loadMore} sx={{ mt: 1, minHeight: 44 }}>Load more</Button>}
        </Box>
    );
};

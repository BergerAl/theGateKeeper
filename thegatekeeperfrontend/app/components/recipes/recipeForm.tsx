import React, { useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Autocomplete from '@mui/material/Autocomplete';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useAppSelector } from '@/store/hooks';
import { changeRecipe, createRecipe, RecipeError, recipeLimits, toRecipeError } from '@/store/recipeCalls';
import { MyGroupDtoV1, RecipeDtoV1 } from '@/types';
import { findProblems, isSameInput, loadDraft, newIngredient, newStep, RecipeProblems, RecipeValues, removeDraft, saveDraft, toInput, toValues } from '../../common/recipeDraft';
import { useLeaveGuard } from '../../common/useLeaveGuard';
import { EditableRows } from './editableRows';
import { RecipeDetails } from './recipeDetails';
import { RecipeProblem } from './recipeProblem';

const noGroups: MyGroupDtoV1[] = [];

interface RecipeFormProps {
    /** The recipe to change, or undefined for a new one. */
    recipeId?: string;
    /** As loaded just now. Undefined for a new recipe, or when it is gone while the user still has unsaved input. */
    recipe?: RecipeDtoV1;
    accessToken: string | undefined;
    userId: string;
    knownTags: string[];
    /** The list has to load again. Runs also when the form is no longer on the screen. */
    onChanged: () => void;
    /** Shows the stored recipe. */
    onSaved: (recipe: RecipeDtoV1) => void;
    onClose: () => void;
    /** See useLeaveGuard. */
    onHold: (hold: boolean) => void;
}

export const RecipeForm: React.FC<RecipeFormProps> = ({ recipeId, recipe, accessToken, userId, knownTags, onChanged, onSaved, onClose, onHold }) => {
    const myGroups = useAppSelector(state => state.groupsSlice.myGroups) ?? noGroups;
    const [draft] = useState(() => loadDraft(recipeId, userId));
    const [initial, setInitial] = useState(() => toValues(recipe));
    const [values, setValues] = useState(() => draft?.values ?? initial);
    /** The recipe the input is based on, also when a newer one exists by now. */
    const [base, setBase] = useState(() => ({
        version: draft ? draft.version : recipe?.version ?? null,
        groupId: draft ? draft.originalGroupId : initial.groupId,
    }));
    const [current, setCurrent] = useState(recipe);
    const [conflict, setConflict] = useState(() => draft && recipe && draft.version !== recipe.version ? recipe : undefined);
    const [isGone, setIsGone] = useState(!!recipeId && !recipe);
    const [showNewer, setShowNewer] = useState(false);
    const [showDiscard, setShowDiscard] = useState(false);
    const [showRestored, setShowRestored] = useState(!!draft);
    const [problems, setProblems] = useState<RecipeProblems>();
    const [error, setError] = useState<RecipeError>();
    const [busy, setBusy] = useState(false);
    const rootRef = useRef<HTMLDivElement>(null);

    const isDirty = !isSameInput(values, initial);
    const { pending, stay, release } = useLeaveGuard(isDirty || busy, onHold);

    const isMounted = useRef(false);
    useEffect(() => {
        isMounted.current = true;
        return () => { isMounted.current = false; };
    }, []);

    // Written with every change: the login leaves the page, and a phone can close it at any time.
    useEffect(() => {
        if (isDirty) saveDraft(recipeId, { userId, version: base.version, originalGroupId: base.groupId, values });
        else removeDraft(recipeId);
    }, [isDirty, recipeId, userId, base, values]);

    useEffect(() => {
        if (problems) rootRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
    }, [problems]);

    const change = (fields: Partial<RecipeValues>) => {
        setValues(old => ({ ...old, ...fields }));
        setProblems(undefined);
    };

    const save = async (input: RecipeValues, version: number | null, asNew: boolean) => {
        const found = findProblems(input);
        setProblems(found);
        if (busy || found) return;
        setBusy(true);
        setError(undefined);
        try {
            const saved = recipeId && !asNew
                ? await changeRecipe(accessToken, recipeId, toInput(input, version))
                : await createRecipe(accessToken, toInput(input, null));
            removeDraft(recipeId);
            onChanged();
            if (!isMounted.current) return;
            release();
            onSaved(saved);
        } catch (err) {
            const failure = toRecipeError(err);
            if (failure.current) setConflict(failure.current);
            else if (failure.status === 404) {
                setIsGone(true);
                onChanged();
            }
            else {
                setError(failure);
                // Without an answer it may be stored all the same.
                if (failure.status === undefined) onChanged();
                // Not a member of the chosen group any more, or not allowed to move the recipe there.
                if (failure.status === 403) setValues(old => ({ ...old, groupId: asNew || !recipeId ? '' : base.groupId }));
            }
            setBusy(false);
        }
    };

    const saveInsteadOfNewer = (newer: RecipeDtoV1) => {
        // Somebody else may have moved the recipe. Keep that, unless the user chose a group and may move it.
        const newerGroupId = newer.groupId ?? '';
        const keepsChoice = newer.mayDeleteAndMove && values.groupId !== base.groupId;
        const input = { ...values, groupId: keepsChoice ? values.groupId : newerGroupId };
        setValues(input);
        setInitial(toValues(newer));
        setBase({ version: newer.version, groupId: newerGroupId });
        setCurrent(newer);
        setConflict(undefined);
        save(input, newer.version, false);
    };

    const saveAsNew = () => {
        const input = { ...values, groupId: myGroups.some(group => group.id === values.groupId) ? values.groupId : '' };
        setValues(input);
        save(input, null, true);
    };

    const discard = () => {
        release();
        removeDraft(recipeId);
        onClose();
    };

    const isNew = !recipeId || isGone;
    const mayMove = isNew || !!current?.mayDeleteAndMove;
    const mayMakePersonal = isNew || !!current?.isMine;
    const knowsGroup = !values.groupId || myGroups.some(group => group.id === values.groupId);
    const numberField = (field: 'servings' | 'preparationMinutes' | 'cookingMinutes', label: string) => (
        <TextField
            size="small"
            label={label}
            value={values[field]}
            error={!!problems?.[field]}
            helperText={problems?.[field]}
            onChange={event => change({ [field]: event.target.value })}
            slotProps={{ htmlInput: { inputMode: 'numeric', autoComplete: 'off' }, inputLabel: { shrink: true } }}
        />
    );
    const sectionTitle = (title: string) => <Typography variant="h6" component="h2" color="primary" sx={{ mt: 3 }}>{title}</Typography>;

    return (
        <Box ref={rootRef}>
            <Typography variant="h5" component="h1" color="primary" sx={{ mb: 2 }}>{recipeId ? 'Change recipe' : 'New recipe'}</Typography>
            {showRestored && (
                <Alert severity="info" sx={{ mb: 2 }} onClose={() => setShowRestored(false)}>Your unsaved input is back. It is not saved yet.</Alert>
            )}
            <Box component="fieldset" disabled={busy} sx={{ border: 0, p: 0, m: 0, minWidth: 0 }}>
                <Box sx={{ display: 'grid', gap: 2 }}>
                    <TextField
                        label="Title"
                        required
                        value={values.title}
                        error={!!problems?.title}
                        helperText={problems?.title}
                        onChange={event => change({ title: event.target.value })}
                    />
                    <TextField
                        select
                        label="Personal or group"
                        value={values.groupId}
                        disabled={busy || !mayMove}
                        helperText={!mayMove
                            ? 'Only the person who added this recipe or the admin can move it.'
                            : values.groupId ? 'Every member can read and change it.' : 'Only you can see it.'}
                        onChange={event => change({ groupId: event.target.value })}
                        slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
                    >
                        <MenuItem value="" disabled={!mayMakePersonal}>Personal</MenuItem>
                        {myGroups.map(group => <MenuItem key={group.id} value={group.id} sx={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{group.name}</MenuItem>)}
                        {!knowsGroup && <MenuItem value={values.groupId} disabled>{current?.groupId === values.groupId && current.groupName || 'A group you are no longer in'}</MenuItem>}
                    </TextField>
                    <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(3, minmax(0, 1fr))', gap: 1 }}>
                        {numberField('servings', 'Servings')}
                        {numberField('preparationMinutes', 'Prep (min)')}
                        {numberField('cookingMinutes', 'Cook (min)')}
                    </Box>
                </Box>

                {sectionTitle('Ingredients')}
                <EditableRows
                    label="ingredient"
                    rows={values.ingredients}
                    max={recipeLimits.ingredients}
                    onChange={ingredients => change({ ingredients })}
                    createRow={newIngredient}
                    isEmpty={row => !(row.amount + row.unit + row.name).trim()}
                    renderFields={(row, index, changeRow) => {
                        const field = (name: 'name' | 'amount' | 'unit', label: string) => (
                            <TextField
                                size="small"
                                label={label}
                                value={row[name]}
                                error={!!problems?.[`${name}-${row.key}`]}
                                helperText={problems?.[`${name}-${row.key}`]}
                                onChange={event => changeRow({ [name]: event.target.value })}
                                slotProps={{ htmlInput: { autoComplete: 'off', 'aria-label': `${label} of ingredient ${index + 1}` } }}
                                sx={name === 'name' ? { flex: { xs: '1 0 100%', sm: '1 1 0' } } : { flex: { xs: '1 1 0', sm: '0 0 6rem' }, minWidth: 0 }}
                            />
                        );
                        return <>
                            {field('name', 'Ingredient')}
                            {field('amount', 'Amount')}
                            {field('unit', 'Unit')}
                        </>;
                    }}
                />

                {sectionTitle('Steps')}
                <EditableRows
                    label="step"
                    rows={values.steps}
                    max={recipeLimits.steps}
                    onChange={steps => change({ steps })}
                    createRow={() => newStep()}
                    isEmpty={row => !row.text.trim()}
                    renderFields={(row, index, changeRow) => (
                        <TextField
                            multiline
                            minRows={2}
                            size="small"
                            label={`Step ${index + 1}`}
                            value={row.text}
                            error={!!problems?.[`step-${row.key}`]}
                            helperText={problems?.[`step-${row.key}`]}
                            onChange={event => changeRow({ text: event.target.value })}
                            sx={{ flex: '1 0 100%' }}
                        />
                    )}
                />

                {sectionTitle('More')}
                <Box sx={{ display: 'grid', gap: 2, mt: 1 }}>
                    <TextField
                        multiline
                        minRows={2}
                        label="Notes"
                        value={values.notes}
                        error={!!problems?.notes}
                        helperText={problems?.notes}
                        onChange={event => change({ notes: event.target.value })}
                    />
                    <Autocomplete
                        multiple
                        freeSolo
                        autoSelect
                        disabled={busy}
                        options={knownTags}
                        value={values.tags}
                        onChange={(_, tags) => change({
                            tags: [...new Set(tags.flatMap(tag => tag.split(',')).map(tag => tag.trim().normalize('NFC').toLowerCase()).filter(Boolean))],
                        })}
                        renderInput={params => <TextField {...params} label="Tags" error={!!problems?.tags} helperText={problems?.tags ?? 'Press Enter after each tag'} />}
                    />
                    <TextField
                        label="Source link"
                        placeholder="https://"
                        value={values.sourceLink}
                        error={!!problems?.sourceLink}
                        helperText={problems?.sourceLink}
                        onChange={event => change({ sourceLink: event.target.value })}
                        slotProps={{ htmlInput: { inputMode: 'url', autoCapitalize: 'none' } }}
                    />
                </Box>
            </Box>

            <Box sx={{ position: 'sticky', bottom: 0, zIndex: 2, mt: 3, mx: -2, px: 2, py: 1, bgcolor: 'background.paper', borderTop: 1, borderColor: 'divider' }}>
                {error && <RecipeProblem error={error} beforeLogin={release}>{error.status === 403
                    ? ` "Personal or group" is set back to ${values.groupId ? 'its group' : 'Personal'}. Please check it and save again.`
                    : error.status !== 400 && ' Your input is still here.'}</RecipeProblem>}
                {conflict && !isGone && (
                    <Alert severity="warning" sx={{ mb: 1 }}>
                        There is a newer version of this recipe, so yours was not saved. Your input is still here.
                        <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, mt: 1 }}>
                            <Button size="small" variant="contained" onClick={() => setShowNewer(true)}>Show newer version</Button>
                            <Button size="small" variant="outlined" color="inherit" disabled={busy} onClick={() => saveInsteadOfNewer(conflict)}>Replace it with mine</Button>
                        </Box>
                    </Alert>
                )}
                {isGone && (
                    <Alert severity="warning" sx={{ mb: 1 }}>
                        This recipe was deleted, or you can no longer open it. Your input is still here, and you can save it as a new recipe.
                    </Alert>
                )}
                {problems && <Alert severity="error" sx={{ mb: 1 }}>Please check the marked fields.</Alert>}
                <Box sx={{ display: 'flex', gap: 1 }}>
                    <Button fullWidth variant="outlined" disabled={busy} onClick={() => isDirty ? setShowDiscard(true) : onClose()} sx={{ minHeight: 44 }}>Cancel</Button>
                    {isGone
                        ? <Button fullWidth variant="contained" disabled={busy} onClick={saveAsNew} sx={{ minHeight: 44 }}>Save as new</Button>
                        : <Button fullWidth variant="contained" disabled={busy || !!conflict} onClick={() => save(values, base.version, false)} sx={{ minHeight: 44 }}>{busy ? 'Saving…' : 'Save'}</Button>}
                </Box>
            </Box>

            <Dialog open={!!pending || showDiscard} onClose={() => { stay(); setShowDiscard(false); }} fullWidth maxWidth="xs">
                <DialogTitle>Discard your input?</DialogTitle>
                <DialogContent><DialogContentText>{busy ? 'Your recipe is being saved right now. Please wait a moment.' : 'What you changed here is not saved yet.'}</DialogContentText></DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => { stay(); setShowDiscard(false); }}>Keep editing</Button>
                    <Button
                        color="error"
                        variant="contained"
                        disabled={busy}
                        onClick={() => {
                            if (!pending) return discard();
                            removeDraft(recipeId);
                            pending();
                        }}
                    >
                        Discard
                    </Button>
                </DialogActions>
            </Dialog>

            {conflict && (
                <Dialog open={showNewer} onClose={() => setShowNewer(false)} fullWidth maxWidth="sm" scroll="paper" aria-label="Newer version">
                    <DialogContent><RecipeDetails recipe={conflict} /></DialogContent>
                    <DialogActions>
                        <Button color="error" disabled={busy} onClick={discard}>Discard mine</Button>
                        <Button autoFocus variant="contained" onClick={() => setShowNewer(false)}>Back to my input</Button>
                    </DialogActions>
                </Dialog>
            )}
        </Box>
    );
};

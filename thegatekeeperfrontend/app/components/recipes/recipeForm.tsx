import React from 'react';
import Box from '@mui/material/Box';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { recipeLimits } from '@/store/recipeCalls';
import { RecipeDtoV1 } from '@/types';
import { newIngredient, newStep, recipeFormType } from '../../common/recipeValues';
import { EditableRows } from '../entries/editableRows';
import { EntryForm, EntryFormProps, GroupField, NotesField, TagsField, useEntryForm } from '../entries/entryForm';
import { RecipeDetails } from './recipeDetails';

export const RecipeForm: React.FC<EntryFormProps<RecipeDtoV1>> = props => {
    const form = useEntryForm(props, recipeFormType);
    const { values, change, problems } = form;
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
        <EntryForm form={form} renderEntry={recipe => <RecipeDetails recipe={recipe} />}>
            <Box sx={{ display: 'grid', gap: 2 }}>
                <TextField
                    label="Title"
                    required
                    value={values.title}
                    error={!!problems?.title}
                    helperText={problems?.title}
                    onChange={event => change({ title: event.target.value })}
                />
                <GroupField form={form} />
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
                <NotesField form={form} />
                <TagsField form={form} knownTags={props.knownTags} />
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
        </EntryForm>
    );
};

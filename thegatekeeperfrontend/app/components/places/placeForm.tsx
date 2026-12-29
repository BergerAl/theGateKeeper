import React from 'react';
import Box from '@mui/material/Box';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { placeCategories, placeLimits } from '@/store/placeCalls';
import { PlaceDtoV1 } from '@/types';
import { changeMapsLink } from '../../common/mapsLinks';
import { newLink, placeFormType } from '../../common/placeValues';
import { EditableRows } from '../entries/editableRows';
import { EntryForm, EntryFormProps, GroupField, NotesField, TagsField, useEntryForm } from '../entries/entryForm';
import { PlaceDetails } from './placeDetails';

export const PlaceForm: React.FC<EntryFormProps<PlaceDtoV1>> = props => {
    const form = useEntryForm(props, placeFormType);
    const { values, change, problems, busy } = form;

    return (
        <EntryForm form={form} renderEntry={place => <PlaceDetails place={place} />}>
            <Box sx={{ display: 'grid', gap: 2 }}>
                <TextField
                    label="Name"
                    required
                    value={values.name}
                    error={!!problems?.name}
                    helperText={problems?.name}
                    onChange={event => change({ name: event.target.value })}
                />
                <TextField
                    label="Google Maps link"
                    placeholder="https://maps.app.goo.gl/…"
                    value={values.mapsLink}
                    error={!!problems?.mapsLink}
                    helperText={problems?.mapsLink ?? 'Paste what "Share" in Google Maps gives you. Without a link, the app searches for name and city.'}
                    // Only the link stays of a pasted text.
                    onChange={event => change({ mapsLink: changeMapsLink(values.mapsLink, event.target.value) })}
                    // The line breaks of a pasted text are still there. The field removes them.
                    onPaste={event => {
                        const pasted = event.clipboardData.getData('text');
                        const link = changeMapsLink('', pasted);
                        if (link === pasted) return;
                        event.preventDefault();
                        change({ mapsLink: link });
                    }}
                    slotProps={{ htmlInput: { inputMode: 'url', autoCapitalize: 'none', autoComplete: 'off' }, inputLabel: { shrink: true } }}
                />
                <GroupField form={form} />
                <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 1 }}>
                    <TextField
                        label="City"
                        value={values.city}
                        error={!!problems?.city}
                        helperText={problems?.city}
                        onChange={event => change({ city: event.target.value })}
                    />
                    <TextField
                        select
                        label="Category"
                        value={values.category}
                        disabled={busy}
                        onChange={event => change({ category: event.target.value })}
                        slotProps={{ select: { displayEmpty: true }, inputLabel: { shrink: true } }}
                    >
                        <MenuItem value="">None</MenuItem>
                        {Object.entries(placeCategories).map(([id, name]) => <MenuItem key={id} value={id}>{name}</MenuItem>)}
                    </TextField>
                </Box>
                <NotesField form={form} />
                <TagsField form={form} knownTags={props.knownTags} />
            </Box>

            <Typography variant="h6" component="h2" color="primary" sx={{ mt: 3 }}>Further links</Typography>
            <EditableRows
                label="link"
                rows={values.links}
                max={placeLimits.links}
                onChange={links => change({ links })}
                createRow={newLink}
                isEmpty={row => !(row.label + row.link).trim()}
                renderFields={(row, index, changeRow) => {
                    const field = (name: 'link' | 'label', label: string, more: object) => (
                        <TextField
                            size="small"
                            label={label}
                            value={row[name]}
                            error={!!problems?.[`${name}-${row.key}`]}
                            helperText={problems?.[`${name}-${row.key}`]}
                            onChange={event => changeRow({ [name]: event.target.value })}
                            slotProps={{ htmlInput: { autoComplete: 'off', 'aria-label': `${label} of link ${index + 1}`, ...more } }}
                            sx={{ flex: { xs: '1 0 100%', sm: '1 1 0' }, minWidth: 0 }}
                        />
                    );
                    return <>
                        {field('link', 'Address', { inputMode: 'url', autoCapitalize: 'none', placeholder: 'https://' })}
                        {field('label', 'Label', { placeholder: 'Menu, booking …' })}
                    </>;
                }}
            />
        </EntryForm>
    );
};

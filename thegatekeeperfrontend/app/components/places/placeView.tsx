import React, { useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import CheckIcon from '@mui/icons-material/Check';
import CheckCircleIcon from '@mui/icons-material/CheckCircle';
import { deletePlace, loadPlace, PlaceStatus, setPlaceStatus } from '@/store/placeCalls';
import { PlaceDtoV1 } from '@/types';
import { formatDay, today } from '../../common/calendarDay';
import { EntryProblem } from '../entries/entryProblem';
import { EntryView, EntryViewProps, useEntryView } from '../entries/entryView';
import { describeStatus, PlaceDetails } from './placeDetails';

const placeViewType = { kind: 'place', listTitle: 'Places', load: loadPlace, remove: deletePlace } as const;

export const PlaceView: React.FC<EntryViewProps<PlaceDtoV1>> = props => {
    const view = useEntryView(props, placeViewType);
    const { busy, actionError } = view;
    const [dialog, setDialog] = useState<'date' | 'back'>();
    const [day, setDay] = useState('');

    const open = (which: 'date' | 'back') => {
        view.setActionError(undefined);
        setDialog(which);
    };
    const setStatus = (place: PlaceDtoV1, status: PlaceStatus) => view.run(
        () => setPlaceStatus(props.accessToken, place.id, status, place),
        () => {
            view.setEntry({ ...place, ...status });
            setDialog(undefined);
        },
    );

    // After a conflict the place already has the status of the other member, which the next tap replaces.
    const dialogError = (place: PlaceDtoV1) => actionError && (
        <EntryProblem error={actionError}>{actionError.current && ` It is now: ${describeStatus(place)}.`}</EntryProblem>
    );
    const isDay = day >= '1900-01-01' && day <= today();

    const statusOf = (place: PlaceDtoV1) => (
        <Box role="group" aria-label="Status" sx={{ mt: 2, p: 1.5, border: 1, borderColor: 'divider', borderRadius: 1 }}>
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 1 }}>
                {place.visited && <CheckCircleIcon color="primary" />}
                <Typography sx={{ fontWeight: 'bold' }}>{describeStatus(place)}</Typography>
            </Box>
            <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, mt: 1 }}>
                {place.visited ? <>
                    <Button
                        variant="outlined"
                        disabled={busy}
                        onClick={() => {
                            setDay(place.visitedOn ?? today());
                            open('date');
                        }}
                        sx={{ minHeight: 44 }}
                    >
                        {place.visitedOn ? 'Change date' : 'Add date'}
                    </Button>
                    <Button
                        disabled={busy}
                        onClick={() => place.visitedOn ? open('back') : setStatus(place, { visited: false, visitedOn: null })}
                        sx={{ minHeight: 44 }}
                    >
                        Want to go again
                    </Button>
                </> : (
                    <Button variant="outlined" startIcon={<CheckIcon />} disabled={busy} onClick={() => setStatus(place, { visited: true, visitedOn: today() })} sx={{ minHeight: 44 }}>
                        Mark as visited
                    </Button>
                )}
            </Box>

            <Dialog open={dialog === 'date'} onClose={() => setDialog(undefined)} fullWidth maxWidth="xs">
                <DialogTitle>When were you there?</DialogTitle>
                <DialogContent>
                    <TextField
                        fullWidth
                        type="date"
                        label="Date"
                        value={day}
                        onChange={event => setDay(event.target.value)}
                        error={!!day && !isDay}
                        helperText={day && !isDay && 'Please choose a day from 1900 until today'}
                        slotProps={{ htmlInput: { min: '1900-01-01', max: today() }, inputLabel: { shrink: true } }}
                        sx={{ mt: 1 }}
                    />
                    {dialogError(place)}
                </DialogContent>
                <DialogActions sx={{ flexWrap: 'wrap' }}>
                    {place.visitedOn && <Button disabled={busy} onClick={() => setStatus(place, { visited: true, visitedOn: null })} sx={{ mr: 'auto' }}>Remove date</Button>}
                    <Button onClick={() => setDialog(undefined)}>Cancel</Button>
                    <Button
                        variant="contained"
                        disabled={busy || !isDay}
                        onClick={() => setStatus(place, { visited: true, visitedOn: day })}
                    >
                        Save
                    </Button>
                </DialogActions>
            </Dialog>

            <Dialog open={dialog === 'back'} onClose={() => setDialog(undefined)} fullWidth maxWidth="xs">
                <DialogTitle>Back to &quot;Want to go&quot;?</DialogTitle>
                <DialogContent>
                    <DialogContentText>
                        {place.visitedOn && `The date ${formatDay(place.visitedOn)} will be removed${place.groupId ? ` for everyone in ${place.groupName ?? 'the group'}` : ''}.`}
                    </DialogContentText>
                    {dialogError(place)}
                </DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => setDialog(undefined)}>Cancel</Button>
                    <Button variant="contained" disabled={busy} onClick={() => setStatus(place, { visited: false, visitedOn: null })}>Want to go</Button>
                </DialogActions>
            </Dialog>
        </Box>
    );

    return (
        <EntryView view={view} title={place => place.name}>
            {place => <PlaceDetails place={place} status={statusOf(place)} />}
        </EntryView>
    );
};

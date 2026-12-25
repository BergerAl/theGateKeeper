import React, { useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import MenuItem from '@mui/material/MenuItem';
import Typography from '@mui/material/Typography';
import CheckIcon from '@mui/icons-material/Check';
import CheckCircleIcon from '@mui/icons-material/CheckCircle';
import { EntryError, toEntryError } from '@/store/entryCalls';
import { placeCategories, PlaceFilters, PlaceStatus, setPlaceStatus } from '@/store/placeCalls';
import { PlaceDtoV1, PlaceSummaryDtoV1 } from '@/types';
import { today } from '../../common/calendarDay';
import { EntryCard, EntryList, EntryListState, FilterField, ScopeFilter, TagFilter } from '../entries/entryList';
import { EntryProblem } from '../entries/entryProblem';
import { describePlace, describeStatus } from './placeDetails';

export const noPlaceFilters: PlaceFilters = { search: '', scope: '', tag: '', visited: '', category: '' };

type PlaceListState = EntryListState<PlaceSummaryDtoV1, PlaceFilters>;

const PlaceCard: React.FC<{ place: PlaceSummaryDtoV1, list: PlaceListState, accessToken: string | undefined }> = ({ place, list, accessToken }) => {
    const [error, setError] = useState<EntryError<PlaceDtoV1>>();
    const [busy, setBusy] = useState(false);
    /** The status this card has set, which one tap takes back. */
    const [marked, setMarked] = useState<PlaceStatus>();
    const canUndo = marked?.visited && place.visited && marked.visitedOn === place.visitedOn;

    const setStatus = async (status: PlaceStatus) => {
        setBusy(true);
        setError(undefined);
        try {
            await setPlaceStatus(accessToken, place.id, status, place);
            list.patch(place.id, status);
            setMarked(status);
        } catch (err) {
            const failure = toEntryError<PlaceDtoV1>(err);
            if (failure.current) list.patch(place.id, { visited: failure.current.visited, visitedOn: failure.current.visitedOn });
            // Without an answer it may be stored all the same. After a 404 the place is gone.
            else if (failure.status === undefined || failure.status === 404) list.refresh();
            setError(failure);
        }
        setBusy(false);
    };

    return (
        <EntryCard entry={place} title={place.name} summary={describePlace(place)}>
            <Box sx={{ display: 'flex', alignItems: 'center', gap: 1, minHeight: 44, px: 1.5, pb: 0.5 }}>
                {place.visited ? <>
                    <CheckCircleIcon color="primary" fontSize="small" />
                    <Typography variant="body2" sx={{ mr: 'auto' }}>{describeStatus(place)}</Typography>
                    {canUndo && <Button disabled={busy} aria-label={`Undo visited for ${place.name}`} onClick={() => setStatus({ visited: false, visitedOn: null })} sx={{ minHeight: 44 }}>Undo</Button>}
                </> : <>
                    <Typography variant="body2" sx={{ mr: 'auto' }}>{describeStatus(place)}</Typography>
                    <Button
                        startIcon={<CheckIcon />}
                        disabled={busy}
                        aria-label={`Mark ${place.name} as visited`}
                        onClick={() => setStatus({ visited: true, visitedOn: today() })}
                        sx={{ minHeight: 44 }}
                    >
                        Visited
                    </Button>
                </>}
            </Box>
            {error && <Box sx={{ px: 1 }}><EntryProblem error={error} /></Box>}
        </EntryCard>
    );
};

export const PlaceList: React.FC<{ list: PlaceListState, isVisible: boolean, accessToken: string | undefined }> = ({ list, isVisible, accessToken }) => {
    const { filters, setFilters } = list;
    return (
        <EntryList
            kind="place"
            title="Places"
            list={list}
            isVisible={isVisible}
            searchHint="Name, city or tag"
            filterFields={(
                <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2, minmax(0, 1fr))', sm: 'repeat(4, minmax(0, 1fr))' }, columnGap: 1, rowGap: 1.5, my: 1.5 }}>
                    <ScopeFilter list={list} />
                    <FilterField label="Status" value={filters.visited} onChange={visited => setFilters(old => ({ ...old, visited }))}>
                        <MenuItem value="">All</MenuItem>
                        <MenuItem value="false">Want to go</MenuItem>
                        <MenuItem value="true">Visited</MenuItem>
                    </FilterField>
                    <FilterField label="Category" value={filters.category} onChange={category => setFilters(old => ({ ...old, category }))}>
                        <MenuItem value="">All</MenuItem>
                        {Object.entries(placeCategories).map(([id, name]) => <MenuItem key={id} value={id}>{name}</MenuItem>)}
                    </FilterField>
                    <TagFilter list={list} />
                </Box>
            )}
            renderCard={place => <PlaceCard key={place.id} place={place} list={list} accessToken={accessToken} />}
        />
    );
};

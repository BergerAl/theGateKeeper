import React from 'react';
import Button from '@mui/material/Button';
import MapIcon from '@mui/icons-material/Map';
import { placeCategories, PlaceStatus } from '@/store/placeCalls';
import { PlaceDtoV1, PlaceSummaryDtoV1 } from '@/types';
import { formatDay } from '../../common/calendarDay';
import { mapsAddress } from '../../common/mapsLinks';
import { EntryDetails, ExternalLink, Heading } from '../entries/entryDetails';

/** Category and city on one line. */
export const describePlace = ({ category, city }: Pick<PlaceSummaryDtoV1, 'category' | 'city'>): string =>
    [category && (placeCategories[category] ?? category), city].filter(Boolean).join(' · ');

export const describeStatus = ({ visited, visitedOn }: PlaceStatus): string =>
    visited ? visitedOn ? `Visited on ${formatDay(visitedOn)}` : 'Visited' : 'Want to go';

/** The content of a place. `status` stands under the button that opens Google Maps. */
export const PlaceDetails: React.FC<{ place: PlaceDtoV1, status?: React.ReactNode }> = ({ place, status }) => (
    <EntryDetails
        entry={place}
        title={place.name}
        summary={describePlace(place)}
        links={place.links.length > 0 && <>
            <Heading>Links</Heading>
            {place.links.map(({ label, link }, index) => <ExternalLink key={index} link={link} label={label} />)}
        </>}
    >
        <Button
            fullWidth
            variant="contained"
            href={mapsAddress(place)}
            target="_blank"
            rel="noopener noreferrer"
            startIcon={<MapIcon />}
            sx={{ mt: 2, minHeight: 48 }}
        >
            {place.mapsLink ? 'Open in Google Maps' : 'Search in Google Maps'}
        </Button>
        {status}
    </EntryDetails>
);

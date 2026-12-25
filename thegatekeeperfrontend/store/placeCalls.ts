import { PlaceDtoV1, PlaceInputDtoV1, PlacePageDtoV1, PlaceSummaryDtoV1 } from '../types';
import { callEntries, EntryFilters, entryPath, searchPath } from './entryCalls';

/** The limits of the backend (PlaceInput.cs), which checks them again. */
export const placeLimits = { name: 120, city: 80, links: 10, label: 60 };

/** The categories of the backend (PlaceInput.cs) with the names people see. */
export const placeCategories: Record<string, string> = {
    restaurant: 'Restaurant',
    cafe: 'Café',
    bar: 'Bar',
    trip: 'Trip',
    sight: 'Sight',
    hotel: 'Hotel',
    other: 'Other',
};

export interface PlaceFilters extends EntryFilters {
    /** "true", "false", or empty for both. */
    visited: string;
    category: string;
}

/** `visitedOn` is a calendar day such as 2026-12-25, or null when it is not known. */
export type PlaceStatus = Pick<PlaceDtoV1, 'visited' | 'visitedOn'>;

export async function searchPlaces(token: string | undefined, filters: PlaceFilters, before?: string, signal?: AbortSignal): Promise<{ entries: PlaceSummaryDtoV1[], hasMore: boolean }> {
    const { visited, category } = filters;
    const { places, hasMore } = await callEntries<PlacePageDtoV1>('place', token, 'GET', searchPath(filters, { visited, category }, before), { signal });
    return { entries: places, hasMore };
}

export const loadPlace = (token: string | undefined, id: string) => callEntries<PlaceDtoV1>('place', token, 'GET', entryPath(id));
export const createPlace = (token: string | undefined, body: PlaceInputDtoV1) => callEntries<PlaceDtoV1>('place', token, 'POST', '', { body });
export const changePlace = (token: string | undefined, id: string, body: PlaceInputDtoV1) => callEntries<PlaceDtoV1>('place', token, 'PUT', entryPath(id), { body });
export const deletePlace = (token: string | undefined, id: string) => callEntries('place', token, 'DELETE', entryPath(id));

/** Refused when the status is not the one in `old` any more. The error then holds the current place. */
export const setPlaceStatus = (token: string | undefined, id: string, status: PlaceStatus, old: PlaceStatus) =>
    callEntries('place', token, 'PUT', `${entryPath(id)}/status`, {
        body: { visited: status.visited, visitedOn: status.visitedOn, oldVisited: old.visited, oldVisitedOn: old.visitedOn },
    });

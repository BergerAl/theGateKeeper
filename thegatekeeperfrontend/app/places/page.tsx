"use client"
import { loadPlace, searchPlaces } from '@/store/placeCalls';
import { placeFormType } from '../common/placeValues';
import { EntryPage } from '../components/entries/entryPage';
import { PlaceForm } from '../components/places/placeForm';
import { noPlaceFilters, PlaceList } from '../components/places/placeList';
import { PlaceView } from '../components/places/placeView';

export default function PlacesPage() {
    return <EntryPage type={placeFormType} load={loadPlace} search={searchPlaces} noFilters={noPlaceFilters} List={PlaceList} Form={PlaceForm} View={PlaceView} />;
}

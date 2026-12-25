import { entryLimits } from '@/store/entryCalls';
import { changePlace, createPlace, placeLimits } from '@/store/placeCalls';
import { PlaceDtoV1, PlaceInputDtoV1 } from '@/types';
import { EntryFormType, EntryValues, newKey, ProblemFinder } from './entryDraft';
import { isLink } from './links';
import { readMapsLink } from './mapsLinks';

export interface LinkRow { key: number; label: string; link: string }

export interface PlaceValues extends EntryValues {
    name: string;
    city: string;
    /** Empty for none. */
    category: string;
    mapsLink: string;
    links: LinkRow[];
}

export const newLink = (): LinkRow => ({ key: newKey(), label: '', link: '' });

function toInput(values: PlaceValues, version: number | null): PlaceInputDtoV1 {
    return {
        name: values.name,
        city: values.city,
        category: values.category || null,
        mapsLink: readMapsLink(values.mapsLink) ?? null,
        links: values.links.map(({ label, link }) => ({ label, link: link.trim() })),
        notes: values.notes,
        tags: values.tags,
        groupId: values.groupId || null,
        version,
    };
}

/** The problems are named like the values, or `label-<key>` and `link-<key>` of a further link. */
export const placeFormType: EntryFormType<PlaceDtoV1, PlaceValues> = {
    kind: 'place',
    toValues: place => ({
        name: place?.name ?? '',
        city: place?.city ?? '',
        category: place?.category ?? '',
        mapsLink: place?.mapsLink ?? '',
        links: place?.links.map(({ label, link }) => ({ ...newLink(), label: label ?? '', link: link ?? '' })) ?? [],
        notes: place?.notes ?? '',
        tags: place?.tags ?? [],
        groupId: place?.groupId ?? '',
    }),
    toComparable: values => ({
        ...values,
        links: values.links.map(({ label, link }) => [label, link]).filter(row => row.some(text => text.trim())),
    }),
    withNewKeys: values => ({ ...values, links: values.links.map(row => ({ ...row, key: newKey() })) }),
    findProblems: values => {
        const finder = new ProblemFinder();
        if (!values.name.trim()) finder.add('name', 'Please enter a name');
        finder.checkLength('name', values.name, placeLimits.name);
        finder.checkLength('city', values.city, placeLimits.city);
        const mapsLink = readMapsLink(values.mapsLink);
        if (values.mapsLink.trim() && !mapsLink) {
            finder.add('mapsLink', /https:\/\/.*(\s|https?:\/\/)/i.test(values.mapsLink.trim())
                ? 'There is more than a link here. Please leave only the Google Maps link.'
                : 'There is no Google Maps link that starts with https://. Other links belong to "Further links".');
        }
        finder.checkLength('mapsLink', mapsLink ?? '', entryLimits.link);
        for (const { key, label, link } of values.links) {
            if ((label.trim() || link.trim()) && !isLink(link.trim())) finder.add(`link-${key}`, 'Please enter a complete address that starts with https://');
            finder.checkLength(`link-${key}`, link, entryLimits.link);
            finder.checkLength(`label-${key}`, label, placeLimits.label);
        }
        finder.checkNotesAndTags(values);
        return finder.result;
    },
    create: (token, values) => createPlace(token, toInput(values, null)),
    change: (token, id, values, version) => changePlace(token, id, toInput(values, version)),
};

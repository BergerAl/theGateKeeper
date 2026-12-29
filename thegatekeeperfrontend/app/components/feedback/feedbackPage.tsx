import React, { useCallback, useState } from 'react';
import { useAuth } from 'react-oidc-context';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import MenuItem from '@mui/material/MenuItem';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import Typography from '@mui/material/Typography';
import { openFeedbackForm } from '@/store/features/feedbackSlice';
import { FeedbackFilters, feedbackStatuses, feedbackTypes, loadAllFeedback, loadMyFeedback } from '@/store/feedbackCalls';
import { useAppDispatch } from '@/store/hooks';
import { AdminFeedbackDtoV1, FeedbackDtoV1 } from '@/types';
import { useAbilities } from '../../common/abilities';
import { loadUnsavedItems } from '../../common/feedbackDraft';
import { feedbackPath } from '../../common/routes';
import { FilterField } from '../entries/entryList';
import { EntryProblem } from '../entries/entryProblem';
import { AdminReport } from './adminReport';
import { longText, ReportCard } from './reportCard';
import { ReportsState, useReports } from './useReports';

const idOfOwn = (report: FeedbackDtoV1) => report.id;
const same = <R,>(reports: R[]) => reports;
const idOfAny = ({ report }: AdminFeedbackDtoV1) => report.id;

function ReportList<R>({ list: { page, error, busy, reload, loadMore }, empty, arrange = same, renderReport }: {
    list: ReportsState<R>,
    empty: string,
    /** Adds reports that must stay on the screen. */
    arrange?: (reports: R[]) => R[],
    renderReport: (report: R) => React.ReactNode,
}) {
    return (
        <>
            {error && <EntryProblem error={error} onRetry={reload} />}
            {!page && !error && <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}><CircularProgress aria-label="Loading" /></Box>}
            {page?.reports.length === 0 && !error && <Typography sx={{ textAlign: 'center', mt: 4 }}>{empty}</Typography>}
            {page && (
                <Box component="ul" aria-busy={busy} sx={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr)', gap: 1, p: 0, m: 0, listStyle: 'none' }}>
                    {arrange(page.reports).map(renderReport)}
                </Box>
            )}
            {page?.hasMore && <Button fullWidth disabled={busy} onClick={loadMore} sx={{ mt: 1, minHeight: 44 }}>Load more</Button>}
        </>
    );
}

const MyReports: React.FC<{ accessToken: string | undefined }> = ({ accessToken }) => {
    const list = useReports(loadMyFeedback, idOfOwn, accessToken);
    return (
        <ReportList
            list={list}
            empty="You have not sent a report yet."
            renderReport={report => (
                <ReportCard key={report.id} report={report}>
                    {report.answer && (
                        <Box sx={{ mt: 2, pl: 1.5, borderLeft: 3, borderColor: 'primary.main' }}>
                            <Typography variant="subtitle2" component="h3" color="primary">Answer</Typography>
                            <Typography sx={longText}>{report.answer}</Typography>
                        </Box>
                    )}
                </ReportCard>
            )}
        />
    );
};

const AllReports: React.FC<{ accessToken: string | undefined, userId: string }> = ({ accessToken, userId }) => {
    const [filters, setFilters] = useState<FeedbackFilters>({ type: '', status: '' });
    const load = useCallback((token: string | undefined, before?: string, signal?: AbortSignal) => loadAllFeedback(token, filters, before, signal), [filters]);
    const list = useReports(load, idOfAny, accessToken);

    // Reports with unsaved input stay, also when they were deleted elsewhere or do not match the filters.
    const [unsaved, setUnsaved] = useState(() => loadUnsavedItems(userId));
    const onUnsaved = useCallback((id: string, item: AdminFeedbackDtoV1 | undefined) => setUnsaved(old => {
        const others = old.filter(other => idOfAny(other) !== id);
        return item ? [...others, item] : others.length < old.length ? others : old;
    }), []);
    const isListed = (item: AdminFeedbackDtoV1) => !!list.page?.reports.some(other => idOfAny(other) === idOfAny(item));
    // The newest first, as in the list. The ids grow with the time.
    const arrange = (items: AdminFeedbackDtoV1[]) => [...items, ...unsaved.filter(item => !isListed(item))].sort((a, b) => idOfAny(a) < idOfAny(b) ? 1 : -1);
    const onStored = (id: string, stored: AdminFeedbackDtoV1 | undefined) => {
        list.patch(id, stored);
        setUnsaved(old => old.flatMap(item => idOfAny(item) !== id ? [item] : stored ? [stored] : []));
    };
    return (
        <>
            <Box sx={{ display: 'flex', gap: 1, mb: 1.5 }}>
                <FilterField label="Type" value={filters.type} onChange={type => setFilters(old => ({ ...old, type }))}>
                    <MenuItem value="">All</MenuItem>
                    {Object.entries(feedbackTypes).map(([type, label]) => <MenuItem key={type} value={type}>{label}</MenuItem>)}
                </FilterField>
                <FilterField label="Status" value={filters.status} onChange={status => setFilters(old => ({ ...old, status }))}>
                    <MenuItem value="">All</MenuItem>
                    {Object.entries(feedbackStatuses).map(([status, label]) => <MenuItem key={status} value={status}>{label}</MenuItem>)}
                </FilterField>
            </Box>
            <ReportList
                list={list}
                empty={filters.type || filters.status ? 'No report matches the filters.' : 'There are no reports yet.'}
                arrange={arrange}
                renderReport={item => (
                    <AdminReport key={item.report.id} item={item} isListed={isListed(item)} userId={userId} accessToken={accessToken} onStored={onStored} onUnsaved={onUnsaved} />
                )}
            />
        </>
    );
};

/** The own reports. The admin also sees the reports of everyone. */
export const FeedbackPage: React.FC = () => {
    const dispatch = useAppDispatch();
    const { isAdmin, accessToken } = useAbilities();
    const userId = useAuth().user?.profile.sub;
    const [tab, setTab] = useState<'all' | 'mine'>('all');
    if (!userId) return null;

    return (
        <Box component="main" key={userId} sx={{ maxWidth: 720, mx: 'auto', p: 2, color: 'text.primary' }}>
            <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', mb: 1.5 }}>
                <Typography variant="h5" component="h1" color="primary">Feedback</Typography>
                <Button variant="contained" onClick={() => dispatch(openFeedbackForm(feedbackPath))} sx={{ minHeight: 44 }}>Send feedback</Button>
            </Box>
            {isAdmin && (
                <Tabs value={tab} onChange={(_, value: 'all' | 'mine') => setTab(value)} variant="fullWidth" aria-label="Reports" sx={{ mb: 2 }}>
                    <Tab value="all" label="All reports" />
                    <Tab value="mine" label="My reports" />
                </Tabs>
            )}
            {isAdmin && tab === 'all' ? <AllReports accessToken={accessToken} userId={userId} /> : <MyReports accessToken={accessToken} />}
        </Box>
    );
};

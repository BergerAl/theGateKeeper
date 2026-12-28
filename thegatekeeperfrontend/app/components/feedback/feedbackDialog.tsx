import React, { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useAuth } from 'react-oidc-context';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import TextField from '@mui/material/TextField';
import ToggleButton from '@mui/material/ToggleButton';
import ToggleButtonGroup from '@mui/material/ToggleButtonGroup';
import Typography from '@mui/material/Typography';
import useMediaQuery from '@mui/material/useMediaQuery';
import { useTheme } from '@mui/material/styles';
import { setSnackBarState, SnackBarStatus } from '@/store/features/baseComponentsSlice';
import { closeFeedbackForm, feedbackSent, openFeedbackForm } from '@/store/features/feedbackSlice';
import { feedbackLimits, feedbackTypes, sendFeedback } from '@/store/feedbackCalls';
import { EntryError, toEntryError } from '@/store/entryCalls';
import { useAppDispatch, useAppSelector } from '@/store/hooks';
import { EntryProblems, ProblemFinder } from '../../common/entryDraft';
import { emptyFeedback, FeedbackValues, loadFeedbackDraft, pageName, reportedBrowser, reportedPage, saveFeedbackDraft } from '../../common/feedbackDraft';
import { addDialogStep, isDialogStep, leaveDialogStep } from '../../common/pageHistory';
import { feedbackPath } from '../../common/routes';
import { EntryProblem } from '../entries/entryProblem';

function findProblems({ title, description }: FeedbackValues): EntryProblems | undefined {
    const finder = new ProblemFinder();
    finder.checkLength('title', title, feedbackLimits.title);
    finder.checkLength('description', description, feedbackLimits.description);
    if (!title.trim()) finder.add('title', 'Please enter a title');
    if (!description.trim()) finder.add('description', 'Please describe it in a few words');
    return finder.result;
}

/** The form for a report. It is part of every page and keeps what was typed when it closes. */
const Form: React.FC<{ userId: string, accessToken: string | undefined }> = ({ userId, accessToken }) => {
    const dispatch = useAppDispatch();
    const openedFrom = useAppSelector(state => state.feedbackSlice.openedFrom);
    const isOpen = openedFrom !== undefined;
    const isOpenNow = useRef(isOpen);
    isOpenNow.current = isOpen;
    const theme = useTheme();
    const isPhone = useMediaQuery(theme.breakpoints.down('sm'));
    const [draft] = useState(() => loadFeedbackDraft(userId));
    const [values, setValues] = useState(draft?.values ?? emptyFeedback);
    const [showRestored, setShowRestored] = useState(!!draft);
    const [problems, setProblems] = useState<EntryProblems>();
    const [error, setError] = useState<EntryError>();
    const [busy, setBusy] = useState(false);
    const [isSent, setIsSent] = useState(false);
    const formRef = useRef<HTMLFormElement>(null);
    const pathname = usePathname();
    const reopenOn = useRef(draft?.reopenOn);

    // The page keeps its name while the dialog fades out.
    const lastPage = useRef('');
    if (openedFrom !== undefined) lastPage.current = reportedPage(openedFrom);
    const page = lastPage.current;

    const isEmpty = !values.title && !values.description;
    useEffect(() => saveFeedbackDraft(isEmpty ? undefined : { userId, values }), [isEmpty, userId, values]);

    useEffect(() => {
        // After a login the app first shows the start page and then returns.
        if (reopenOn.current !== pathname) return;
        reopenOn.current = undefined;
        dispatch(openFeedbackForm(pathname));
    }, [dispatch, pathname]);

    // The open form has its own step in the history, with the address of the page below. So the back button of a phone
    // closes the form and nothing else, also over an unsaved recipe, whose guard only looks at the address.
    useEffect(() => {
        const follow = () => dispatch(isDialogStep() ? openFeedbackForm(window.location.pathname) : closeFeedbackForm());
        // A reload with the open form.
        if (isDialogStep()) follow();
        window.addEventListener('popstate', follow);
        return () => window.removeEventListener('popstate', follow);
    }, [dispatch]);

    useEffect(() => {
        if (isOpen && !isDialogStep()) addDialogStep();
    }, [isOpen]);

    useEffect(() => {
        if (problems) formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
    }, [problems]);

    const change = (fields: Partial<FeedbackValues>) => {
        setValues(old => ({ ...old, ...fields }));
        setProblems(undefined);
    };

    const close = () => {
        // The buttons still work while the dialog fades out.
        if (!isOpenNow.current) return;
        if (isDialogStep()) leaveDialogStep();
        else dispatch(closeFeedbackForm());
    };

    /** The page of the reports takes the place of the form in the history, unless unsaved input below asks first. */
    const followLink = (event: React.MouseEvent) => {
        if (event.defaultPrevented) close();
        else if (!(event.ctrlKey || event.metaKey || event.shiftKey)) dispatch(closeFeedbackForm());
    };

    const send = async (event: React.FormEvent) => {
        event.preventDefault();
        const found = findProblems(values);
        setProblems(found);
        if (busy || found) return;
        setBusy(true);
        setError(undefined);
        try {
            await sendFeedback(accessToken, { ...values, page, browser: reportedBrowser() });
            saveFeedbackDraft(undefined);
            setValues(emptyFeedback);
            setShowRestored(false);
            dispatch(feedbackSent());
            if (isOpenNow.current) setIsSent(true);
            else dispatch(setSnackBarState({ text: 'Your report was sent', status: SnackBarStatus.Ok }));
        } catch (err) {
            const failure = toEntryError(err);
            setError(failure);
            // Without an answer it may be stored all the same.
            if (failure.status === undefined) dispatch(feedbackSent());
            if (!isOpenNow.current) dispatch(setSnackBarState({ text: 'Your report could not be sent. Open Feedback to try again', status: SnackBarStatus.Warning }));
        }
        setBusy(false);
    };

    return (
        <Dialog
            open={isOpen}
            onClose={close}
            fullWidth
            maxWidth="sm"
            fullScreen={isPhone}
            aria-labelledby="feedback-title"
            slotProps={{ transition: { onExited: () => setIsSent(false) } }}
        >
            <DialogTitle id="feedback-title">{isSent ? 'Thank you' : 'Send feedback'}</DialogTitle>
            {isSent ? <>
                <DialogContent>
                    <Alert severity="success">Your report was sent. You find it and the answer on the feedback page.</Alert>
                </DialogContent>
                <DialogActions>
                    <Button component={Link} href={feedbackPath} replace onClick={followLink} sx={{ minHeight: 44 }}>Reports</Button>
                    <Button variant="contained" autoFocus onClick={close} sx={{ minHeight: 44 }}>Close</Button>
                </DialogActions>
            </> : (
                <Box component="form" ref={formRef} noValidate onSubmit={send} sx={{ display: 'flex', flexDirection: 'column', flex: 1, minHeight: 0 }}>
                    <DialogContent>
                        {showRestored && !isEmpty && (
                            <Alert
                                severity="info"
                                sx={{ mb: 2, alignItems: 'center' }}
                                action={<Button color="inherit" disabled={busy} onClick={() => { setValues(emptyFeedback); setProblems(undefined); setError(undefined); }}>Clear</Button>}
                            >
                                Your unsent input is back.
                            </Alert>
                        )}
                        <Box component="fieldset" disabled={busy} sx={{ border: 0, p: 0, m: 0, minWidth: 0, display: 'grid', gap: 2 }}>
                            <ToggleButtonGroup
                                exclusive
                                fullWidth
                                color="primary"
                                aria-label="Kind of report"
                                value={values.type}
                                disabled={busy}
                                onChange={(_, type: string | null) => { if (type) change({ type }); }}
                            >
                                {Object.entries(feedbackTypes).map(([type, label]) => <ToggleButton key={type} value={type} sx={{ minHeight: 44 }}>{label}</ToggleButton>)}
                            </ToggleButtonGroup>
                            <TextField
                                label="Title"
                                value={values.title}
                                error={!!problems?.title}
                                helperText={problems?.title}
                                onChange={event => change({ title: event.target.value })}
                            />
                            <TextField
                                multiline
                                minRows={4}
                                label="Description"
                                placeholder={values.type === 'wish' ? 'What would you like to do?' : 'What did you do, and what happened?'}
                                value={values.description}
                                error={!!problems?.description}
                                helperText={problems?.description}
                                onChange={event => change({ description: event.target.value })}
                            />
                        </Box>
                        <Typography variant="body2" color="text.secondary" component="div" sx={{ mt: 2, overflowWrap: 'anywhere' }}>
                            This is sent along:
                            <Box component="ul" sx={{ m: 0, pl: 2.5 }}>
                                <li>Your username</li>
                                <li>The page you are on: {pageName(page)}, without search words and entries</li>
                                <li>Your browser: {isOpen && reportedBrowser()}</li>
                            </Box>
                            Only you and the admin can see your report.
                        </Typography>
                        {error && (
                            <EntryProblem error={error} beforeLogin={() => saveFeedbackDraft({ userId, values, reopenOn: pathname })}> Your input is still here.</EntryProblem>
                        )}
                    </DialogContent>
                    <DialogActions sx={{ px: 3, pb: 2, flexWrap: 'wrap' }}>
                        <Button component={Link} href={feedbackPath} replace onClick={followLink} sx={{ mr: 'auto', minHeight: 44 }}>Reports</Button>
                        <Button onClick={close} sx={{ minHeight: 44 }}>Close</Button>
                        <Button type="submit" variant="contained" disabled={busy} sx={{ minHeight: 44 }}>{busy ? 'Sending…' : 'Send'}</Button>
                    </DialogActions>
                </Box>
            )}
        </Dialog>
    );
};

export const FeedbackDialog: React.FC = () => {
    const { isAuthenticated, user } = useAuth();
    return isAuthenticated && user ? <Form key={user.profile.sub} userId={user.profile.sub} accessToken={user.access_token} /> : null;
};

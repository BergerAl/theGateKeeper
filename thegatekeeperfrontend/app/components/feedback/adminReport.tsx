import React, { useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import DeleteIcon from '@mui/icons-material/Delete';
import { EntryError, toEntryError } from '@/store/entryCalls';
import { decideFeedback, deleteFeedback, feedbackLimits, feedbackStatuses } from '@/store/feedbackCalls';
import { AdminFeedbackDtoV1 } from '@/types';
import { loadAnswerDraft, saveAnswerDraft } from '../../common/feedbackDraft';
import { EntryProblem } from '../entries/entryProblem';
import { longText, ReportCard } from './reportCard';

interface AdminReportProps {
    item: AdminFeedbackDtoV1;
    /** False when it is shown only because of unsaved input. */
    isListed: boolean;
    userId: string;
    accessToken: string | undefined;
    /** Shows what is stored now, or that the report is gone. */
    onStored: (id: string, item: AdminFeedbackDtoV1 | undefined) => void;
    /** Tells the list which reports it must keep. Undefined when nothing is unsaved. The same function on every call. */
    onUnsaved: (id: string, item: AdminFeedbackDtoV1 | undefined) => void;
}

/** One report with the status and the answer, which only the admin can change. */
export const AdminReport: React.FC<AdminReportProps> = ({ item, isListed, userId, accessToken, onStored, onUnsaved }) => {
    const { report, version } = item;
    const [draft, setDraft] = useState(() => loadAnswerDraft(report.id, userId));
    const [error, setError] = useState<EntryError>();
    const [busy, setBusy] = useState(false);
    const [deleting, setDeleting] = useState(false);
    const [isGone, setIsGone] = useState(false);
    const [isOpenAtFirst] = useState(!!draft);

    // Input that equals what is stored is no change, also when it was stored from here without an answer.
    const unsaved = draft && (draft.status !== report.status || draft.answer !== report.answer) ? draft : undefined;
    const values = unsaved ?? { userId, item, version, status: report.status, answer: report.answer };
    const isOutdated = !!unsaved && !isGone && unsaved.version !== version && !busy;
    const answerLength = values.answer.trim().normalize('NFC').length;
    const isTooLong = answerLength > feedbackLimits.answer;

    // Once the report is saved or deleted, nothing may bring the input back.
    const isFinished = useRef(false);
    useEffect(() => {
        if (!isFinished.current) saveAnswerDraft(report.id, unsaved && { ...unsaved, item });
        onUnsaved(report.id, unsaved && item);
    }, [report.id, unsaved, item, onUnsaved]);

    const change = (fields: { status?: string, answer?: string }) => {
        isFinished.current = false;
        setDraft({ ...values, ...fields });
    };

    const run = async (action: () => Promise<AdminFeedbackDtoV1 | undefined>) => {
        if (busy) return;
        setBusy(true);
        setError(undefined);
        try {
            const stored = await action();
            isFinished.current = true;
            saveAnswerDraft(report.id, undefined);
            setDraft(undefined);
            onStored(report.id, stored);
        } catch (err) {
            const failure = toEntryError<AdminFeedbackDtoV1>(err);
            // The newer version replaces the older one in the list. The input stays and is now outdated.
            if (failure.current) onStored(report.id, failure.current);
            else if (failure.status === 404) setIsGone(true);
            else setError(failure);
        }
        setBusy(false);
    };

    const save = (basedOn: number) => run(() => decideFeedback(accessToken, report.id, { status: values.status, answer: values.answer, version: basedOn }));

    const discard = () => {
        setDraft(undefined);
        if (!isGone) return;
        isFinished.current = true;
        saveAnswerDraft(report.id, undefined);
        onStored(report.id, undefined);
    };

    const remove = () => run(() => deleteFeedback(accessToken, report.id).then(() => undefined, err => {
        // Somebody else was faster.
        if (toEntryError(err).status !== 404) throw err;
        return undefined;
    }));

    return (
        <ReportCard
            report={report}
            sender={item.senderName ?? (item.senderDeleted ? 'Deleted account' : 'Name unknown right now')}
            chips={unsaved && <Chip component="span" size="small" color="error" variant="outlined" label="Unsaved" />}
            isOpenAtFirst={isOpenAtFirst}
        >
            <Box component="fieldset" disabled={busy} sx={{ border: 0, p: 0, m: 0, mt: 2, minWidth: 0, display: 'grid', gap: 2 }}>
                <TextField select size="small" label="Status" value={values.status} disabled={busy} onChange={event => change({ status: event.target.value })}>
                    {Object.entries(feedbackStatuses).map(([status, label]) => <MenuItem key={status} value={status}>{label}</MenuItem>)}
                </TextField>
                <TextField
                    multiline
                    minRows={2}
                    label="Answer"
                    value={values.answer}
                    error={isTooLong}
                    helperText={isTooLong ? `${answerLength} of at most ${feedbackLimits.answer} characters` : 'The sender sees it and gets a push message.'}
                    onChange={event => change({ answer: event.target.value })}
                />
            </Box>
            {isOutdated && (
                <Alert severity="warning" sx={{ mt: 1 }}>
                    This report was changed in the meantime, for example in another tab. Your input is not saved. Stored now:
                    <Typography variant="body2" sx={{ ...longText, my: 1 }}>
                        {feedbackStatuses[report.status as keyof typeof feedbackStatuses] ?? report.status}{report.answer ? `: ${report.answer}` : ', without an answer'}
                    </Typography>
                    <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1 }}>
                        <Button size="small" variant="contained" disabled={isTooLong} onClick={() => save(version)}>Replace it with mine</Button>
                        <Button size="small" variant="outlined" color="inherit" onClick={() => setDraft(undefined)}>Discard mine</Button>
                    </Box>
                </Alert>
            )}
            {unsaved && (isGone || !isListed) && (
                <Alert severity="warning" sx={{ mt: 1 }}>
                    {isGone
                        ? 'This report was deleted. Your input is not saved, but you can still copy it.'
                        : 'This report is only shown because of your unsaved input. It was deleted, does not match the filters or stands further down.'}
                    <Box sx={{ mt: 1 }}><Button size="small" variant="outlined" color="inherit" disabled={busy} onClick={discard}>Discard my input</Button></Box>
                </Alert>
            )}
            {error && (
                <EntryProblem error={error} beforeLogin={() => saveAnswerDraft(report.id, unsaved && { ...unsaved, item })}>{unsaved && ' Your input is still here.'}</EntryProblem>
            )}
            <Box sx={{ display: 'flex', gap: 1, mt: 1.5 }}>
                <Button color="error" startIcon={<DeleteIcon />} disabled={busy || isGone} onClick={() => setDeleting(true)} sx={{ mr: 'auto', minHeight: 44 }}>Delete</Button>
                <Button variant="contained" disabled={busy || !unsaved || isOutdated || isGone || isTooLong} onClick={() => save(values.version)} sx={{ minHeight: 44 }}>{busy ? 'Saving…' : 'Save'}</Button>
            </Box>

            <Dialog open={deleting} onClose={() => setDeleting(false)} fullWidth maxWidth="xs">
                <DialogTitle sx={{ overflowWrap: 'anywhere' }}>Delete &quot;{report.title}&quot;?</DialogTitle>
                <DialogContent>
                    <DialogContentText>The report and its answer also disappear for the sender. You cannot undo this.</DialogContentText>
                </DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => setDeleting(false)}>Cancel</Button>
                    <Button
                        color="error"
                        variant="contained"
                        onClick={() => {
                            setDeleting(false);
                            remove();
                        }}
                    >
                        Delete
                    </Button>
                </DialogActions>
            </Dialog>
        </ReportCard>
    );
};

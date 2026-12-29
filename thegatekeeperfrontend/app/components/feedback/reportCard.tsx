import React from 'react';
import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Typography from '@mui/material/Typography';
import ExpandMoreIcon from '@mui/icons-material/ExpandMore';
import { feedbackStatuses, feedbackTypes } from '@/store/feedbackCalls';
import { FeedbackDtoV1 } from '@/types';
import { pageName } from '../../common/feedbackDraft';

const labelOf = (labels: Record<string, string>, value: string) => labels[value] ?? value;
export const longText = { whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' } as const;
const statusColors = { new: 'info', planned: 'warning', done: 'success', declined: 'default' } as const;

interface ReportCardProps {
    report: FeedbackDtoV1;
    /** Stands before the date. */
    sender?: string;
    /** More chips next to the status. */
    chips?: React.ReactNode;
    isOpenAtFirst?: boolean;
    /** What stands below the report. */
    children?: React.ReactNode;
}

/** One report. A tap shows all of it. */
export const ReportCard: React.FC<ReportCardProps> = ({ report, sender, chips, isOpenAtFirst, children }) => (
    <Accordion component="li" variant="outlined" disableGutters defaultExpanded={isOpenAtFirst} slotProps={{ heading: { component: 'h2' } }} sx={{ bgcolor: 'transparent', backgroundImage: 'none', '&&': { borderRadius: 1 } }}>
        <AccordionSummary expandIcon={<ExpandMoreIcon />} sx={{ px: 1.5, '& .MuiAccordionSummary-content': { display: 'block', minWidth: 0 } }}>
            <Typography component="span" sx={{ display: 'block', fontWeight: 'bold', overflowWrap: 'anywhere' }}>{report.title}</Typography>
            <Typography component="span" variant="body2" color="text.secondary" sx={{ display: 'block', overflowWrap: 'anywhere' }}>
                {sender && `${sender} · `}{new Date(report.createdAt).toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' })}
            </Typography>
            <Box component="span" sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, mt: 0.75 }}>
                <Chip component="span" size="small" variant="outlined" label={labelOf(feedbackTypes, report.type)} />
                <Chip component="span" size="small" color={statusColors[report.status as keyof typeof statusColors] ?? 'default'} label={labelOf(feedbackStatuses, report.status)} />
                {report.answer && <Chip component="span" size="small" color="primary" label="Answered" />}
                {chips}
            </Box>
        </AccordionSummary>
        <AccordionDetails sx={{ px: 1.5 }}>
            <Typography sx={longText}>{report.description}</Typography>
            <Typography variant="body2" color="text.secondary" sx={{ mt: 1.5, overflowWrap: 'anywhere' }}>
                Page: {pageName(report.page)}<br />
                Browser: {report.browser || 'unknown'}
            </Typography>
            {children}
        </AccordionDetails>
    </Accordion>
);

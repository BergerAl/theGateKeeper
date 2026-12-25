import React from 'react';
import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Link from '@mui/material/Link';
import Typography from '@mui/material/Typography';
import { Entry } from '@/store/entryCalls';
import { siteOf } from '../../common/links';

/** Large enough to read from the kitchen counter. */
export const large = { fontSize: '1.15rem', lineHeight: 1.5 };

export const Heading: React.FC<{ children: React.ReactNode }> = ({ children }) =>
    <Typography variant="h6" component="h2" color="primary" sx={{ mt: 3, mb: 0.5 }}>{children}</Typography>;

/** A link to another site. An address the browser does not understand is shown as text. */
export const ExternalLink: React.FC<{ link: string, label?: string }> = ({ link, label }) => {
    const site = siteOf(link);
    if (!site) return <Typography>{label && `${label}: `}{link}</Typography>;
    return (
        <Box>
            <Link href={link} target="_blank" rel="noopener noreferrer" sx={{ display: 'inline-block', py: 0.5 }}>{label || site}</Link>
            {label && <Typography component="span" variant="body2" color="text.secondary"> ({site})</Typography>}
        </Box>
    );
};

interface EntryDetailsProps {
    entry: Entry;
    title: string;
    /** One line under the title. */
    summary: string;
    /** What stands between the tags and the notes. */
    children?: React.ReactNode;
    /** What stands after the notes. */
    links?: React.ReactNode;
}

/** The content of an entry. Every text is plain text. */
export const EntryDetails: React.FC<EntryDetailsProps> = ({ entry, title, summary, children, links }) => (
    <Box sx={{ typography: 'body1', overflowWrap: 'anywhere' }}>
        <Typography variant="h5" component="h1" sx={{ fontWeight: 'bold' }}>{title}</Typography>
        {summary && <Typography color="text.secondary" sx={{ mt: 0.5 }}>{summary}</Typography>}
        <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, mt: 1 }}>
            <Chip size="small" color={entry.groupId ? 'primary' : 'default'} label={entry.groupId ? entry.groupName ?? 'Group' : 'Personal'} />
            {entry.tags.map(tag => <Chip key={tag} size="small" variant="outlined" label={tag} />)}
        </Box>
        {children}
        {entry.notes && <>
            <Heading>Notes</Heading>
            <Typography sx={{ ...large, whiteSpace: 'pre-wrap' }}>{entry.notes}</Typography>
        </>}
        {links}
        <Typography variant="body2" color="text.secondary" sx={{ mt: 3 }}>
            Last changed {new Date(entry.updatedAt).toLocaleDateString('en-GB', { dateStyle: 'medium' })}
        </Typography>
    </Box>
);

'use client';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import FormControl from '@mui/material/FormControl';
import IconButton from '@mui/material/IconButton';
import InputLabel from '@mui/material/InputLabel';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Select from '@mui/material/Select';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import DeleteIcon from '@mui/icons-material/Delete';
import EditIcon from '@mui/icons-material/Edit';
import PersonRemoveIcon from '@mui/icons-material/PersonRemove';
import { domainUrlPrefix } from '@/store/backEndCalls';
import { addGroupMember, createGroup, deleteGroup, loadGroups, removeGroupMember, renameGroup } from '@/store/groupCalls';
import { GroupDtoV1 } from '@/types';
import { useAbilities } from '../common/abilities';

/** The backend checks the same limit. */
const MAX_NAME_LENGTH = 50;
const breakLongWords = { overflowWrap: 'anywhere' } as const;

interface GroupCardProps {
    group: GroupDtoV1;
    usernames: string[];
    busy: boolean;
    onRename: () => void;
    onDelete: () => void;
    onAdd: (username: string) => Promise<boolean>;
    onRemove: (userId: string) => void;
}

const GroupCard: React.FC<GroupCardProps> = ({ group, usernames, busy, onRename, onDelete, onAdd, onRemove }) => {
    const [selected, setSelected] = useState('');
    const candidates = usernames.filter(name => !group.members.some(member => member.username === name));
    // The selected user can disappear from the list when it loads again.
    const username = candidates.includes(selected) ? selected : '';
    const labelId = `add-member-${group.id}`;

    return (
        <Paper variant="outlined" component="section" aria-label={group.name} sx={{ p: 1.5, mt: 1.5 }}>
            <Box sx={{ display: 'flex', alignItems: 'center' }}>
                <Typography component="h3" sx={{ flex: 1, minWidth: 0, fontWeight: 'bold', ...breakLongWords }}>{group.name}</Typography>
                <IconButton aria-label={`Rename group ${group.name}`} disabled={busy} onClick={onRename}><EditIcon fontSize="small" /></IconButton>
                <IconButton aria-label={`Delete group ${group.name}`} disabled={busy} onClick={onDelete} edge="end"><DeleteIcon fontSize="small" /></IconButton>
            </Box>
            {group.members.length === 0 && <Typography variant="body2" color="text.secondary">No members yet</Typography>}
            <List dense disablePadding>
                {group.members.map(member => {
                    const name = member.username ?? 'Deleted account';
                    return (
                        <ListItem
                            key={member.userId}
                            disableGutters
                            secondaryAction={
                                <IconButton edge="end" aria-label={`Remove ${name} from ${group.name}`} disabled={busy} onClick={() => onRemove(member.userId)}>
                                    <PersonRemoveIcon fontSize="small" />
                                </IconButton>
                            }
                        >
                            <ListItemText primary={name} secondary={member.username ? undefined : member.userId} sx={breakLongWords} />
                        </ListItem>
                    );
                })}
            </List>
            <Box sx={{ display: 'flex', gap: 1, mt: 1 }}>
                <FormControl size="small" sx={{ flex: 1, minWidth: 0 }} disabled={busy || candidates.length === 0}>
                    <InputLabel id={labelId}>{candidates.length > 0 ? 'Add member' : 'No more users to add'}</InputLabel>
                    <Select
                        labelId={labelId}
                        label={candidates.length > 0 ? 'Add member' : 'No more users to add'}
                        value={username}
                        onChange={event => setSelected(event.target.value)}
                    >
                        {candidates.map(name => <MenuItem key={name} value={name} sx={{ whiteSpace: 'normal', ...breakLongWords }}>{name}</MenuItem>)}
                    </Select>
                </FormControl>
                <Button
                    variant="outlined"
                    disabled={busy || !username}
                    onClick={async () => { if (await onAdd(username)) setSelected(''); }}
                >
                    Add
                </Button>
            </Box>
        </Paper>
    );
};

/** Groups and their members, for the admin. The backend requires the Admin role for every call. */
export const GroupManagement: React.FC = () => {
    const { accessToken } = useAbilities();
    const [groups, setGroups] = useState<GroupDtoV1[]>();
    const [usernames, setUsernames] = useState<string[]>([]);
    const [error, setError] = useState('');
    const [busy, setBusy] = useState(false);
    const [newName, setNewName] = useState('');
    const [renaming, setRenaming] = useState<{ group: GroupDtoV1, name: string }>();
    const [deleting, setDeleting] = useState<GroupDtoV1>();

    /** Runs a change and loads the groups again, also after an error: another tab may have changed them. */
    const run = useCallback(async (change?: () => Promise<unknown>): Promise<boolean> => {
        setBusy(true);
        setError('');
        let message = '';
        const failed = (err: unknown) => { message ||= err instanceof Error ? err.message : 'The request failed.'; };
        await change?.().catch(failed);
        await loadGroups(accessToken).then(setGroups).catch(failed);
        setError(message);
        setBusy(false);
        return !message;
    }, [accessToken]);

    const loadAll = useCallback(() => {
        run(async () => {
            const response = await fetch(`${domainUrlPrefix()}/api/keycloak/users`, { headers: { Authorization: `Bearer ${accessToken}` } }).catch(() => undefined);
            if (!response?.ok) throw new Error('The user list could not be loaded.');
            setUsernames((await response.json() as { username: string }[]).map(user => user.username));
        });
    }, [accessToken, run]);

    // Once per visit, not after every renewal of the token.
    const loadedRef = useRef(false);
    useEffect(() => {
        if (!accessToken || loadedRef.current) return;
        loadedRef.current = true;
        loadAll();
    }, [accessToken, loadAll]);

    const create = async (event: React.FormEvent) => {
        event.preventDefault();
        if (busy || !newName.trim()) return;
        if (await run(() => createGroup(accessToken, newName))) setNewName('');
    };

    const rename = (event: React.FormEvent) => {
        event.preventDefault();
        if (!renaming?.name.trim()) return;
        setRenaming(undefined);
        run(() => renameGroup(accessToken, renaming.group.id, renaming.name));
    };

    return (
        <Paper component="section" aria-label="Groups" sx={{ maxWidth: 480, mx: 'auto', my: 2, p: 2 }}>
            <Typography variant="h6" component="h2" color="primary">Groups</Typography>
            <Typography variant="body2" color="text.secondary">Members of a group see recipes and places and share entries with each other.</Typography>
            {error && (
                <Alert severity="error" sx={{ mt: 1 }} action={<Button color="inherit" size="small" disabled={busy} onClick={loadAll}>Reload</Button>}>
                    {error}
                </Alert>
            )}
            {!groups && busy && <Box sx={{ display: 'flex', justifyContent: 'center', mt: 2 }}><CircularProgress /></Box>}
            {groups?.length === 0 && <Typography sx={{ mt: 2 }}>There are no groups yet.</Typography>}
            {groups?.map(group => (
                <GroupCard
                    key={group.id}
                    group={group}
                    usernames={usernames}
                    busy={busy}
                    onRename={() => setRenaming({ group, name: group.name })}
                    onDelete={() => setDeleting(group)}
                    onAdd={username => run(() => addGroupMember(accessToken, group.id, username))}
                    onRemove={userId => run(() => removeGroupMember(accessToken, group.id, userId))}
                />
            ))}
            {groups && (
                <Box component="form" onSubmit={create} sx={{ display: 'flex', gap: 1, mt: 2 }}>
                    <TextField
                        label="New group"
                        size="small"
                        value={newName}
                        onChange={event => setNewName(event.target.value)}
                        slotProps={{ htmlInput: { maxLength: MAX_NAME_LENGTH } }}
                        sx={{ flex: 1 }}
                    />
                    <Button type="submit" variant="contained" disabled={busy || !newName.trim()}>Create</Button>
                </Box>
            )}

            {renaming && <Dialog open onClose={() => setRenaming(undefined)} fullWidth maxWidth="xs">
                <Box component="form" onSubmit={rename}>
                    <DialogTitle>Rename group</DialogTitle>
                    <DialogContent>
                        <TextField
                            autoFocus
                            fullWidth
                            margin="dense"
                            label="Name"
                            value={renaming.name}
                            onChange={event => setRenaming(current => current && { ...current, name: event.target.value })}
                            slotProps={{ htmlInput: { maxLength: MAX_NAME_LENGTH } }}
                        />
                    </DialogContent>
                    <DialogActions>
                        <Button onClick={() => setRenaming(undefined)}>Cancel</Button>
                        <Button type="submit" variant="contained" disabled={!renaming.name.trim()}>Rename</Button>
                    </DialogActions>
                </Box>
            </Dialog>}

            {deleting && <Dialog open onClose={() => setDeleting(undefined)} fullWidth maxWidth="xs">
                <DialogTitle sx={breakLongWords}>Delete group &quot;{deleting.name}&quot;?</DialogTitle>
                <DialogContent>
                    <DialogContentText>
                        Its members can no longer see each other&apos;s entries in this group. No entry is lost: each one becomes a personal entry of the person who created it. You cannot undo this.
                    </DialogContentText>
                </DialogContent>
                <DialogActions>
                    <Button autoFocus onClick={() => setDeleting(undefined)}>Cancel</Button>
                    <Button
                        color="error"
                        variant="contained"
                        onClick={() => {
                            setDeleting(undefined);
                            run(() => deleteGroup(accessToken, deleting.id));
                        }}
                    >
                        Delete
                    </Button>
                </DialogActions>
            </Dialog>}
        </Paper>
    );
};

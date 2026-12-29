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

const messageOf = (err: unknown) => err instanceof Error ? err.message : 'The request failed.';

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
    const label = candidates.length > 0 ? 'Add member' : usernames.length > 0 ? 'No more users to add' : 'No user list';
    const labelId = `add-member-${group.id}`;

    return (
        <Paper variant="outlined" component="section" aria-label={group.name} tabIndex={-1} sx={{ p: 1.5, mt: 1.5 }}>
            <Box sx={{ display: 'flex', alignItems: 'center' }}>
                <Typography component="h3" sx={{ flex: 1, minWidth: 0, fontWeight: 'bold', ...breakLongWords }}>{group.name}</Typography>
                <IconButton aria-label={`Rename group ${group.name}`} disabled={busy || group.isBeingDeleted} onClick={onRename}><EditIcon fontSize="small" /></IconButton>
                <IconButton aria-label={`Delete group ${group.name}`} disabled={busy} onClick={onDelete} edge="end"><DeleteIcon fontSize="small" /></IconButton>
            </Box>
            {group.isBeingDeleted && (
                <Alert severity="warning" sx={{ my: 1 }}>The deletion was interrupted. Until it is finished, some entries of this group are not visible to anyone. Please delete the group again.</Alert>
            )}
            {!group.isBeingDeleted && group.members.length === 0 && <Typography variant="body2" color="text.secondary">No members yet</Typography>}
            <List dense disablePadding>
                {group.members.map(member => {
                    const name = member.username ?? (member.accountDeleted ? 'Deleted account' : 'Name unknown right now');
                    return (
                        <ListItem
                            key={member.userId}
                            disableGutters
                            secondaryAction={
                                <IconButton edge="end" aria-label={`Remove ${member.username ?? member.userId} from ${group.name}`} disabled={busy} onClick={() => onRemove(member.userId)}>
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
                <FormControl size="small" sx={{ flex: 1, minWidth: 0 }} disabled={busy || group.isBeingDeleted || candidates.length === 0}>
                    <InputLabel id={labelId}>{label}</InputLabel>
                    <Select
                        labelId={labelId}
                        label={label}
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
    const rootRef = useRef<HTMLDivElement>(null);
    const alertRef = useRef<HTMLDivElement>(null);
    const focusTargets = useRef<(HTMLElement | null)[]>([]);

    /**
     * Runs a change and loads the groups again, also after an error: another tab may have changed them.
     * Returns whether the change succeeded, whatever happens to the reload.
     */
    const run = async (change: () => Promise<unknown>): Promise<boolean> => {
        const focused = document.activeElement as HTMLElement | null;
        focusTargets.current = [focused, focused?.closest('section') ?? null, rootRef.current];
        setBusy(true);
        setError('');
        const changeError = await change().then(() => '', messageOf);
        const reloadError = await loadGroups(accessToken).then(setGroups).then(() => '', messageOf);
        setError(changeError || (reloadError && `Your change was saved, but the list could not be loaded again. ${reloadError}`));
        setBusy(false);
        return !changeError;
    };

    const loadAll = useCallback(async () => {
        setBusy(true);
        setError('');
        const loadUsernames = async () => {
            const response = await fetch(`${domainUrlPrefix()}/api/keycloak/users`, { headers: { Authorization: `Bearer ${accessToken}` } }).catch(() => undefined);
            if (!response?.ok) throw new Error('The user list could not be loaded. You can add members again later.');
            setUsernames((await response.json() as { username: string }[]).map(user => user.username));
        };
        const [groupsError, usersError] = await Promise.all([
            loadGroups(accessToken).then(setGroups).then(() => '', messageOf),
            loadUsernames().then(() => '', messageOf),
        ]);
        setError(groupsError || usersError);
        setBusy(false);
    }, [accessToken]);

    // The controls are disabled during a change, which drops the keyboard focus. The changed row may be gone afterwards.
    useEffect(() => {
        if (busy || document.activeElement !== document.body) return;
        focusTargets.current.find(target => target?.isConnected && !target.matches(':disabled'))?.focus({ preventScroll: true });
        focusTargets.current = [];
    }, [busy]);

    useEffect(() => {
        if (error) alertRef.current?.scrollIntoView({ block: 'nearest' });
    }, [error]);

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

    const rename = async (event: React.FormEvent) => {
        event.preventDefault();
        if (busy || !renaming?.name.trim()) return;
        if (await run(() => renameGroup(accessToken, renaming.group.id, renaming.name))) setRenaming(undefined);
    };

    const cancelRename = () => {
        setRenaming(undefined);
        setError('');
    };

    return (
        <Paper component="section" aria-label="Groups" ref={rootRef} tabIndex={-1} sx={{ maxWidth: 480, mx: 'auto', my: 2, p: 2 }}>
            <Typography variant="h6" component="h2" color="primary">Groups</Typography>
            <Typography variant="body2" color="text.secondary">Members of a group see recipes and places and share entries with each other.</Typography>
            {error && !renaming && (
                <Alert ref={alertRef} severity="error" sx={{ mt: 1 }} action={<Button color="inherit" size="small" disabled={busy} onClick={loadAll}>Reload</Button>}>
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
                    onRename={() => { setError(''); setRenaming({ group, name: group.name }); }}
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

            {renaming && <Dialog open onClose={cancelRename} fullWidth maxWidth="xs">
                <Box component="form" onSubmit={rename}>
                    <DialogTitle>Rename group</DialogTitle>
                    <DialogContent>
                        {error && <Alert severity="error" sx={{ mb: 1 }}>{error}</Alert>}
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
                        <Button onClick={cancelRename}>Cancel</Button>
                        <Button type="submit" variant="contained" disabled={busy || !renaming.name.trim()}>Rename</Button>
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

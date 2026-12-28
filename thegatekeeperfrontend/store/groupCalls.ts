import { createAsyncThunk } from '@reduxjs/toolkit';
import { AddGroupMemberDtoV1, GroupDtoV1, GroupNameDtoV1, MyGroupDtoV1 } from '../types';
import { domainUrlPrefix } from './backEndCalls';

/** Calls the group endpoints. A failed call throws an error with the message of the backend. */
async function callGroups(token: string | undefined, method: string, path: string, body?: GroupNameDtoV1 | AddGroupMemberDtoV1): Promise<Response> {
    const response = await fetch(`${domainUrlPrefix()}/api/groups${path}`, {
        method,
        headers: {
            Authorization: `Bearer ${token}`,
            ...(body && { 'Content-Type': 'application/json' }),
        },
        body: body && JSON.stringify(body),
    }).catch(() => { throw new Error('The server is not reachable. Please try again later.'); });
    if (!response.ok) {
        if (response.status === 401) throw new Error('Your login was not accepted or has expired. Please log in again.');
        const problem = await response.json().catch(() => undefined) as { message?: string, detail?: string } | undefined;
        throw new Error(problem?.message ?? problem?.detail ?? 'The request failed. Please try again later.');
    }
    return response;
}

const memberPath = (groupId: string) => `/${encodeURIComponent(groupId)}/members`;

export const loadGroups = async (token: string | undefined): Promise<GroupDtoV1[]> => (await callGroups(token, 'GET', '')).json();
export const createGroup = (token: string | undefined, name: string) => callGroups(token, 'POST', '', { name });
export const renameGroup = (token: string | undefined, groupId: string, name: string) => callGroups(token, 'PUT', `/${encodeURIComponent(groupId)}`, { name });
export const deleteGroup = (token: string | undefined, groupId: string) => callGroups(token, 'DELETE', `/${encodeURIComponent(groupId)}`);
export const addGroupMember = (token: string | undefined, groupId: string, username: string) => callGroups(token, 'POST', memberPath(groupId), { username });
export const removeGroupMember = (token: string | undefined, groupId: string, userId: string) =>
    callGroups(token, 'DELETE', `${memberPath(groupId)}/${encodeURIComponent(userId)}`);

/** The groups of the logged-in user. `userId` only marks whose groups they are; the backend reads the user from the token. */
export const fetchMyGroups = createAsyncThunk(
    'groups/fetchMyGroups',
    async ({ token }: { token: string, userId: string }): Promise<MyGroupDtoV1[]> => (await callGroups(token, 'GET', '/mine')).json()
);

import { createSlice } from '@reduxjs/toolkit';
import { MyGroupDtoV1 } from '../../types';
import { fetchMyGroups } from '../groupCalls';

export interface GroupsState {
    /** The user the rest of this state belongs to. */
    userId?: string
    /** Undefined until the groups were loaded once. A failed refresh keeps the last known ones. */
    myGroups?: MyGroupDtoV1[]
    /** The token of the latest request, if that request failed. */
    failedToken?: string
    /** The latest request. Answers of older ones are ignored. */
    requestId?: string
}

const initialState: GroupsState = {};

export const groupsSlice = createSlice({
    name: 'groups',
    initialState,
    reducers: {},
    extraReducers(builder) {
        builder.addCase(fetchMyGroups.pending, (state, { meta }) => {
            if (state.userId !== meta.arg.userId) state.myGroups = undefined;
            state.userId = meta.arg.userId;
            state.failedToken = undefined;
            state.requestId = meta.requestId;
        });
        builder.addCase(fetchMyGroups.fulfilled, (state, { meta, payload }) => {
            if (state.requestId === meta.requestId) state.myGroups = payload;
        });
        builder.addCase(fetchMyGroups.rejected, (state, { meta }) => {
            if (state.requestId === meta.requestId) state.failedToken = meta.arg.token;
        });
    },
});

export default groupsSlice.reducer;

import { createSlice, PayloadAction } from '@reduxjs/toolkit';

export interface FeedbackState {
    /** The path of the page the form was opened from. Undefined while the form is closed. */
    openedFrom?: string
    /** Why the form cannot open right now. */
    blockedBy?: string
    /** Counts what was sent, so that an open list loads again. */
    sentCount: number
}

const initialState: FeedbackState = { sentCount: 0 };

export const feedbackSlice = createSlice({
    name: 'feedback',
    initialState,
    reducers: {
        openFeedbackForm: (state, action: PayloadAction<string>) => {
            state.openedFrom = action.payload;
        },
        blockFeedbackForm: (state, action: PayloadAction<string | undefined>) => {
            state.blockedBy = action.payload;
        },
        closeFeedbackForm: (state) => {
            state.openedFrom = undefined;
        },
        feedbackSent: (state) => {
            state.sentCount++;
        },
    },
});

export const { openFeedbackForm, blockFeedbackForm, closeFeedbackForm, feedbackSent } = feedbackSlice.actions;

export default feedbackSlice.reducer;

import { useEffect } from 'react';
import { blockFeedbackForm } from '@/store/features/feedbackSlice';
import { useAppDispatch } from '@/store/hooks';

/** Keeps the feedback form from opening while `active`, because the page changes by itself when it is done. */
export function useFeedbackBlock(active: boolean, reason: string) {
    const dispatch = useAppDispatch();
    useEffect(() => {
        if (!active) return;
        dispatch(blockFeedbackForm(reason));
        return () => { dispatch(blockFeedbackForm(undefined)); };
    }, [active, reason, dispatch]);
}

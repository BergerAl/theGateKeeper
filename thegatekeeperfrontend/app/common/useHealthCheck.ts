import { useEffect } from 'react';
import { useAuth } from 'react-oidc-context';
import { useAppDispatch } from '@/store/hooks';
import { healthCheck } from '@/store/backEndCalls';
import { dismissHealthMessage } from '@/store/features/baseComponentsSlice';

/** Reports problems with Riot or the backend while the calling page is open. */
export function useHealthCheck() {
    const dispatch = useAppDispatch();
    // Every login passes through the start page, also one that returns to another page.
    const { isLoading: loginPending } = useAuth();

    useEffect(() => {
        if (loginPending) return;
        const check = dispatch(healthCheck());
        return () => {
            check.abort();
            dispatch(dismissHealthMessage());
        };
    }, [dispatch, loginPending]);
}

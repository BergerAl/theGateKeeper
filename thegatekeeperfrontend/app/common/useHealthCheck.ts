import { useEffect, useRef } from 'react';
import { useAppDispatch } from '@/store/hooks';
import { healthCheck } from '@/store/backEndCalls';
import { dismissHealthMessage } from '@/store/features/baseComponentsSlice';

/** Reports problems with Riot or the backend once per app load. The check and its message end when `active` does. */
export function useHealthCheck(active: boolean) {
    const dispatch = useAppDispatch();
    const isDone = useRef(false);

    useEffect(() => {
        if (!active || isDone.current) return;
        const check = dispatch(healthCheck());
        check.then(({ meta }) => {
            if (!('aborted' in meta && meta.aborted)) isDone.current = true;
        });
        return () => {
            check.abort();
            dispatch(dismissHealthMessage());
        };
    }, [dispatch, active]);
}

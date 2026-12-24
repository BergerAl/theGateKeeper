import { useCallback, useEffect, useRef } from 'react';
import { usePathname } from 'next/navigation';
import { useAuth } from 'react-oidc-context';
import { useAppDispatch } from '@/store/hooks';
import { fetchMyGroups } from '@/store/groupCalls';
import { isCollectionsPage } from './routes';

/** Returns a function that loads the groups of the logged-in user. Without a login it does nothing. */
export function useLoadMyGroups(): () => void {
    const dispatch = useAppDispatch();
    const { user, isAuthenticated } = useAuth();
    const userId = isAuthenticated ? user?.profile.sub : undefined;
    // The token renews every few minutes, which is no reason to load the groups again.
    const token = useRef(user?.access_token);
    token.current = user?.access_token;

    return useCallback(() => {
        if (userId && token.current) dispatch(fetchMyGroups({ userId, token: token.current }));
    }, [dispatch, userId]);
}

/** Loads the groups after the login, when recipes or places open, and when the user comes back to the app. */
export function useMyGroups() {
    const load = useLoadMyGroups();
    const pathname = usePathname();
    const collectionsPage = isCollectionsPage(pathname) ? pathname : undefined;

    useEffect(load, [load, collectionsPage]);

    useEffect(() => {
        const onVisibilityChange = () => {
            if (document.visibilityState === 'visible') load();
        };
        document.addEventListener('visibilitychange', onVisibilityChange);
        return () => document.removeEventListener('visibilitychange', onVisibilityChange);
    }, [load]);
}

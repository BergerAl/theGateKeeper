'use client';

import { useEffect, useRef } from 'react';
import { UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { useAuth } from 'react-oidc-context';

const AUTHORITY = process.env.NEXT_PUBLIC_OIDC_AUTHORITY!;
const CLIENT_ID = 'gateKeeperAppfrontEndClient';

/** Where oidc-client-ts keeps the user in localStorage. */
const USER_KEY = `oidc.user:${AUTHORITY}:${CLIENT_ID}`;

/** Keeps the login in localStorage, which all tabs share. Undefined while Next.js renders the pages at build time. */
export const userManager = typeof window === 'undefined' ? undefined : new UserManager({
    authority: AUTHORITY,
    client_id: CLIENT_ID,
    redirect_uri: process.env.NEXT_PUBLIC_OIDC_REDIRECT_URI!,
    response_type: 'code',
    automaticSilentRenew: true,
    loadUserInfo: true,
    userStore: new WebStorageStateStore({ store: window.localStorage }),
});

/** Takes over what another tab did: a logout, a login or a renewed token. */
async function followStoredUser() {
    // Reads the storage instead of the event: a sleeping tab gets its events late, when they may be outdated.
    const user = await userManager?.getUser();
    if (!user) {
        await userManager?.removeUser();
        return;
    }
    if (user.expired && user.refresh_token) {
        // Reading an expired user stops the renewal timer of the library, so a tab that wakes up renews here.
        try {
            await userManager?.signinSilent();
            return;
        } catch (error) {
            console.warn('Failed to renew the login:', error);
        }
    }
    await userManager?.getUser(true);
}

/** Keeps the login of this tab the same as in all other tabs. */
export function useSharedLogin() {
    const { isLoading, user, signinSilent } = useAuth();

    useEffect(() => {
        // The browser sends this event only to the other tabs. The key is null when the whole storage was cleared.
        const onStorage = ({ key, storageArea }: StorageEvent) => {
            if (storageArea === window.localStorage && (key === USER_KEY || key === null)) {
                followStoredUser().catch(error => console.warn('Failed to follow the login of another tab:', error));
            }
        };
        window.addEventListener('storage', onStorage);
        return () => window.removeEventListener('storage', onStorage);
    }, []);

    // The stored token may have expired while no tab was awake. The library renews only tokens that are still valid.
    const isStarted = useRef(false);
    useEffect(() => {
        if (isLoading || isStarted.current) return;
        isStarted.current = true;
        if (user?.expired && user.refresh_token) void signinSilent();
    }, [isLoading, user, signinSilent]);
}

'use client';

import React, { useMemo } from 'react';
import { useRouter } from 'next/navigation';
import { AuthProvider, AuthProviderProps } from 'react-oidc-context';
import StoreProvider from './StoreProvider';
import { AppShell } from './components/appShell';
import { isSafeReturnPath } from './common/routes';

/**
 * Client-side providers for every page. The OIDC redirect URI stays the site root;
 * after login the user returns to the page that started the login (passed as OIDC state).
 */
export default function Providers({ children }: { children: React.ReactNode }) {
    const router = useRouter();

    const oidcConfig = useMemo<AuthProviderProps>(() => ({
        authority: process.env.NEXT_PUBLIC_OIDC_AUTHORITY!,
        client_id: "gateKeeperAppfrontEndClient",
        redirect_uri: process.env.NEXT_PUBLIC_OIDC_REDIRECT_URI!,
        response_type: "code",
        automaticSilentRenew: true,
        loadUserInfo: true,
        onSigninCallback: (user: { state?: unknown } | void) => {
            window.history.replaceState({}, document.title, window.location.pathname);
            const returnTo = (user?.state as { returnTo?: unknown } | undefined)?.returnTo;
            if (isSafeReturnPath(returnTo) && returnTo !== window.location.pathname) {
                router.replace(returnTo);
            }
        },
    }), [router]);

    return (
        <StoreProvider>
            <AuthProvider {...oidcConfig}>
                <AppShell>{children}</AppShell>
            </AuthProvider>
        </StoreProvider>
    );
}

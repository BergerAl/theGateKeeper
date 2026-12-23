'use client';

import React, { useMemo, useTransition } from 'react';
import { useRouter } from 'next/navigation';
import { AuthProvider, AuthProviderProps } from 'react-oidc-context';
import StoreProvider from './StoreProvider';
import { AppShell } from './components/appShell';
import { cleanAddressBar, safeReturnAddress } from './common/loginReturn';

/**
 * Client-side providers for every page. The OIDC redirect URI stays the site root;
 * after login the user returns to the address that started the login (passed as OIDC state).
 */
export default function Providers({ children }: { children: React.ReactNode }) {
    const router = useRouter();
    const [isReturning, startReturning] = useTransition();

    const oidcConfig = useMemo<AuthProviderProps>(() => ({
        authority: process.env.NEXT_PUBLIC_OIDC_AUTHORITY!,
        client_id: "gateKeeperAppfrontEndClient",
        redirect_uri: process.env.NEXT_PUBLIC_OIDC_REDIRECT_URI!,
        response_type: "code",
        automaticSilentRenew: true,
        loadUserInfo: true,
        onSigninCallback: (user: { state?: unknown } | void) => {
            const current = cleanAddressBar();
            const returnTo = safeReturnAddress((user?.state as { returnTo?: unknown } | undefined)?.returnTo);
            if (returnTo && returnTo !== current) {
                startReturning(() => router.replace(returnTo));
            }
        },
    }), [router]);

    return (
        <StoreProvider>
            <AuthProvider {...oidcConfig}>
                {/* The start page, where every login arrives, must not run its checks on the way to another page. */}
                <AppShell>{isReturning ? null : children}</AppShell>
            </AuthProvider>
        </StoreProvider>
    );
}

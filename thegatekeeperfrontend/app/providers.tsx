'use client';

import React, { useCallback, useMemo, useTransition } from 'react';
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
    const returnTo = useCallback((address: string) => startReturning(() => router.replace(address)), [router]);

    const oidcConfig = useMemo<AuthProviderProps>(() => ({
        authority: process.env.NEXT_PUBLIC_OIDC_AUTHORITY!,
        client_id: "gateKeeperAppfrontEndClient",
        redirect_uri: process.env.NEXT_PUBLIC_OIDC_REDIRECT_URI!,
        response_type: "code",
        automaticSilentRenew: true,
        loadUserInfo: true,
        onSigninCallback: (user: { state?: unknown } | void) => {
            const current = cleanAddressBar();
            const address = safeReturnAddress(user?.state);
            if (address && address !== current) {
                returnTo(address);
            }
        },
    }), [returnTo]);

    return (
        <StoreProvider>
            <AuthProvider {...oidcConfig}>
                <AppShell isReturning={isReturning} returnTo={returnTo}>{children}</AppShell>
            </AuthProvider>
        </StoreProvider>
    );
}

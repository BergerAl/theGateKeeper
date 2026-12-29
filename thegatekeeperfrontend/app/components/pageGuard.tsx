'use client';

import React, { useEffect } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { useAuth } from 'react-oidc-context';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Typography from '@mui/material/Typography';
import { useAppSelector } from '@/store/hooks';
import { Ability, hasAbility, useAbilities } from '../common/abilities';
import { loginReturnState } from '../common/loginReturn';
import { fallbackRoute, isTabEnabled, normalizePath } from '../common/routes';
import { useLoadMyGroups } from '../common/useMyGroups';
import { NavigationTab } from '@/store/features/userSlice';

interface PageGuardProps {
    /** The ability needed to see the page. Without it the page is public. */
    requires?: Ability;
    /** The tab the admin can switch off; a switched-off page redirects to the first enabled one. */
    tab?: NavigationTab;
    /** Shown above the login button. */
    loginPrompt?: string;
    children: React.ReactNode;
}

/**
 * Shows a page only to users who may see it. This only hides UI: the backend enforces the same rules.
 */
export const PageGuard: React.FC<PageGuardProps> = ({ requires, tab, loginPrompt = 'Please login to join the game', children }) => {
    const abilities = useAbilities();
    const auth = useAuth();
    const loadMyGroups = useLoadMyGroups();
    const router = useRouter();
    const pathname = usePathname();
    const enabledTabs = useAppSelector(state => state.viewStateSlice.appConfiguration.enabledTabs);
    const configLoaded = useAppSelector(state => state.viewStateSlice.appConfigurationLoaded);
    const tabEnabled = isTabEnabled(tab, enabledTabs);
    const fallback = tab && configLoaded && !tabEnabled
        ? fallbackRoute(enabledTabs, route => !route.requires || hasAbility(abilities, route.requires))
        : undefined;

    useEffect(() => {
        if (fallback && normalizePath(fallback.path) !== normalizePath(pathname)) {
            router.replace(fallback.path);
        }
    }, [fallback, pathname, router]);

    // Until the configuration arrives it is unknown whether this tab is switched on.
    if (tab && !configLoaded) {
        return (
            <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}>
                <CircularProgress />
            </Box>
        );
    }

    if (!tabEnabled) {
        return fallback ? null : (
            <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}>
                <Typography color="primary">Nothing to see here right now. Check back later.</Typography>
            </Box>
        );
    }

    if (requires && abilities.isLoading) {
        return (
            <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}>
                <CircularProgress />
            </Box>
        );
    }

    if (requires && !abilities.isAuthenticated) {
        return (
            <Box sx={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 2, mt: 4 }}>
                <Typography color="primary">{loginPrompt}</Typography>
                <Button variant="contained" onClick={() => auth.signinRedirect({ state: loginReturnState() })}>
                    Login
                </Button>
            </Box>
        );
    }

    if (requires === 'collections' && abilities.collectionsState === 'loading') {
        return (
            <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}>
                <CircularProgress />
            </Box>
        );
    }

    if (requires === 'collections' && abilities.collectionsState === 'failed') {
        return (
            <Box sx={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 2, mt: 4, px: 2 }}>
                <Typography color="error">Your groups could not be loaded. Please try again.</Typography>
                <Button variant="contained" onClick={loadMyGroups}>Try again</Button>
            </Box>
        );
    }

    if (requires && !hasAbility(abilities, requires)) {
        return (
            <Box sx={{ display: 'flex', justifyContent: 'center', mt: 4 }}>
                <Typography color="error">You do not have access to this page.</Typography>
            </Box>
        );
    }

    return <>{children}</>;
};

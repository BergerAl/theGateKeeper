'use client';

import React, { useEffect } from 'react';
import * as signalR from '@microsoft/signalr';
import { usePathname } from 'next/navigation';
import { ThemeProvider } from '@mui/material';
import { useAuth } from 'react-oidc-context';
import { useAppDispatch, useAppSelector } from '@/store/hooks';
import { setIsMobileDevice, setUsersOnline, updateAppConfig, updateUsersIfBlocked, setWheelTarget, clearWheelTarget, setSnackBarState, SnackBarStatus } from '@/store/features/baseComponentsSlice';
import { setThemeMode } from '@/store/features/userSlice';
import { loadThemeFromStorage, showPage } from '@/store/themeStorage';
import { fetchAllUsers, domainUrlPrefix, fetchConfiguration, fetchCurrentVoteStandings, fetchGateKeeperInfo } from '@/store/backEndCalls';
import { lightTheme, darkTheme, vibrantTheme } from '@/context/themes';
import { FrontEndInfoDtoV1, GateKeeperAppInfoDtoV1, AppConfigurationDtoV1, DisplayedView } from '@/types';
import { useAbilities } from '../common/abilities';
import { endlessRetryPolicy, keepConnected } from '../common/liveConnection';
import { cleanAddressBar, safeReturnAddress } from '../common/loginReturn';
import { isCollectionsPage, isFeedbackPage, isIndependentPage } from '../common/routes';
import { useSharedLogin } from '../common/sharedLogin';
import { useHealthCheck } from '../common/useHealthCheck';
import { useMyGroups } from '../common/useMyGroups';
import ResponsiveAppBar from './appBar';
import { ChartComponent } from './chartComponent';
import { ControlPanel } from './controlPanel';
import { FeedbackDialog } from './feedback/feedbackDialog';
import { PWAInstallPrompt } from './installPrompt';
import { ResultPage } from './resultPage';
import { SimpleSnackbar } from './snackBar';
import { SpinWheelModal } from './spinWheelModal';
import './App.css';

interface AppShellProps {
    /** True while the app goes back to the address that started the login. */
    isReturning: boolean;
    returnTo: (address: string) => void;
    children: React.ReactNode;
}

/**
 * Everything every page shares: the live connection, the initial data, the theme, the app bar and dialogs.
 * It stays mounted while the user switches pages, so the SignalR connection is not rebuilt on navigation.
 */
export const AppShell: React.FC<AppShellProps> = ({ isReturning, returnTo, children }) => {
    const dispatch = useAppDispatch();
    const pathname = usePathname();
    const { error: authError } = useAuth();
    const theme = useAppSelector(state => state.userSlice.selectedTheme);
    const displayedView = useAppSelector(state => state.viewStateSlice.appConfiguration.displayedView);
    const wheelTarget = useAppSelector(state => state.viewStateSlice.wheelTarget);
    const { isLoading: loginPending, username, accessToken } = useAbilities();
    const muiTheme = theme === 'light' ? lightTheme : theme === 'dark' ? darkTheme : vibrantTheme;

    useEffect(() => {
        // Only set in development (next.config.ts); in production the hub is on the same origin as the page.
        const hubOrigin = process.env.NEXT_PUBLIC_HUB_ORIGIN ?? domainUrlPrefix();
        const connection = new signalR.HubConnectionBuilder()
            .withUrl(`${hubOrigin}/backendUpdate`)
            .withAutomaticReconnect(endlessRetryPolicy)
            .build();

        connection.on("ReceiveFrontEndInfo", (frontEndInfo: FrontEndInfoDtoV1[]) => dispatch(updateUsersIfBlocked(frontEndInfo)));
        connection.on("UpdateConfigurationView", (appConfiguration: AppConfigurationDtoV1) => dispatch(updateAppConfig(appConfiguration)));
        connection.on("UsersOnline", (usersOnline: GateKeeperAppInfoDtoV1) => dispatch(setUsersOnline(usersOnline)));
        connection.on("OpenWheelFor", (target: string) => dispatch(setWheelTarget(target)));

        return keepConnected(connection, () => {
            dispatch(fetchConfiguration());
            dispatch(fetchAllUsers());
            dispatch(fetchGateKeeperInfo());
            dispatch(fetchCurrentVoteStandings());
        });
    }, [dispatch]);

    useEffect(() => {
        if (window.innerWidth <= 768) {
            dispatch(setIsMobileDevice(true));
        }
        dispatch(fetchConfiguration());
        dispatch(fetchAllUsers());
        dispatch(fetchGateKeeperInfo());
    }, [dispatch]);

    // Every login arrives at the start page, also one that returns to recipes, places or feedback.
    useHealthCheck(!loginPending && !isReturning && !isCollectionsPage(pathname) && !isFeedbackPage(pathname));

    useSharedLogin();
    useMyGroups();

    // A failed login skips onSigninCallback: clean the address and go back here instead.
    useEffect(() => {
        if (loginPending) return;
        const current = cleanAddressBar();
        if (authError?.source !== 'signinCallback') return;
        dispatch(setSnackBarState({ text: 'The login did not finish. Please try again', status: SnackBarStatus.Warning }));
        const address = safeReturnAddress((authError.innerError as { state?: unknown } | null)?.state);
        if (address && address !== current) returnTo(address);
    }, [authError, dispatch, loginPending, returnTo]);

    // Not earlier: the first render must match the exported page. React applies the change before the next paint.
    useEffect(() => {
        const savedTheme = loadThemeFromStorage();
        if (savedTheme) dispatch(setThemeMode(savedTheme));
        showPage();
    }, [dispatch]);

    useEffect(() => {
        document.body.style.background = muiTheme.palette.background.paper;
        document.body.style.minHeight = '98vh';
    }, [muiTheme]);

    // The admin can switch all GateKeeper pages to the result page.
    const showResultPage = displayedView == DisplayedView.ResultsPage && !isIndependentPage(pathname);

    return (
        <ThemeProvider theme={muiTheme}>
            <PWAInstallPrompt />
            <SimpleSnackbar />
            <ChartComponent />
            <SpinWheelModal
                open={!!wheelTarget && wheelTarget === username}
                onClose={() => dispatch(clearWheelTarget())}
                username={wheelTarget ?? ''}
                accessToken={accessToken}
            />
            <ResponsiveAppBar />
            <FeedbackDialog />
            {showResultPage ? <ResultPage /> : children}
            <ControlPanel />
        </ThemeProvider>
    );
};

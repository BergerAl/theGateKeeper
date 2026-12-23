'use client';

import React, { useEffect } from 'react';
import * as signalR from '@microsoft/signalr';
import { usePathname } from 'next/navigation';
import { ThemeProvider } from '@mui/material';
import { useAppDispatch, useAppSelector } from '@/store/hooks';
import { setIsMobileDevice, setUsersOnline, updateAppConfig, updateUsersIfBlocked, setWheelTarget, clearWheelTarget } from '@/store/features/baseComponentsSlice';
import { fetchAllUsers, domainUrlPrefix, healthCheck, fetchConfiguration, fetchCurrentVoteStandings, fetchGateKeeperInfo } from '@/store/backEndCalls';
import { lightTheme, darkTheme, vibrantTheme } from '@/context/themes';
import { FrontEndInfoDtoV1, GateKeeperAppInfoDtoV1, AppConfigurationDtoV1, DisplayedView } from '@/types';
import { useAbilities } from '../common/abilities';
import { endlessRetryPolicy, keepConnected } from '../common/liveConnection';
import { cleanAddressBar } from '../common/loginReturn';
import ResponsiveAppBar from './appBar';
import { ChartComponent } from './chartComponent';
import { ControlPanel } from './controlPanel';
import { PWAInstallPrompt } from './installPrompt';
import { ResultPage } from './resultPage';
import { SimpleSnackbar } from './snackBar';
import { SpinWheelModal } from './spinWheelModal';
import './App.css';

/**
 * Everything every page shares: the live connection, the initial data, the theme, the app bar and dialogs.
 * It stays mounted while the user switches pages, so the SignalR connection is not rebuilt on navigation.
 */
export const AppShell: React.FC<{ children: React.ReactNode }> = ({ children }) => {
    const dispatch = useAppDispatch();
    const pathname = usePathname();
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
        dispatch(healthCheck());
        dispatch(fetchConfiguration());
        dispatch(fetchAllUsers());
        dispatch(fetchGateKeeperInfo());
    }, [dispatch]);

    // A failed login skips onSigninCallback and would leave its parameters in the address.
    useEffect(() => {
        if (!loginPending) cleanAddressBar();
    }, [loginPending]);

    useEffect(() => {
        document.body.style.background = muiTheme.palette.background.paper;
        document.body.style.minHeight = '98vh';
    }, [muiTheme]);

    // The admin can switch the whole app to the result page; the admin page itself stays reachable.
    const showResultPage = displayedView == DisplayedView.ResultsPage && !pathname.startsWith('/admin');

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
            {showResultPage ? <ResultPage /> : children}
            <ControlPanel />
        </ThemeProvider>
    );
};

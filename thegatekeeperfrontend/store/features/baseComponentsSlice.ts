import { createSlice, PayloadAction } from '@reduxjs/toolkit';
import { fetchAllUsers, fetchConfiguration, fetchCurrentVoteStandings, fetchGateKeeperInfo, healthCheck, updateConfiguration, voteForUser } from '../backEndCalls';
import { 
    FrontEndInfoDtoV1, 
    VoteStandingsDtoV1, 
    GateKeeperAppInfoDtoV1,
    AppConfigurationDtoV1,
    DisplayedView,
    GateKeeperInformationDtoV1
} from '../../types';
import { allNavigationTabs, normalizeEnabledTabs } from './navigationTab';

export enum SnackBarStatus {
    Ok,
    Warning,
    Error
}

export interface SnackBarState {
    text: string,
    status?: SnackBarStatus
    /** Set for the message of the health check, which belongs to the GateKeeper page only. */
    fromHealthCheck?: boolean
}

export interface ViewState {
    actualSelectedPage: number
    snackBarState: SnackBarState
    chartView: {
        userName: string
        visible: boolean
    },
    frontEndInfo: FrontEndInfoDtoV1[]
    voteStandings: VoteStandingsDtoV1[]
    appConfiguration: AppConfigurationDtoV1
    /** False until the configuration was read (or failed to load), so "no tabs enabled" is not confused with "not loaded yet". */
    appConfigurationLoaded: boolean
    gateKeeperInfo: GateKeeperInformationDtoV1
    isDeviceMobile: boolean
    appInfo: GateKeeperAppInfoDtoV1
    wheelTarget: string | null
}

/** A configuration from the backend, with legacy tab names renamed. */
function withNormalizedTabs(config: AppConfigurationDtoV1): AppConfigurationDtoV1 {
    return { ...config, enabledTabs: normalizeEnabledTabs(config.enabledTabs) };
}

/** Compares by content. The end time is compared as a time, because browser and backend write the same moment differently. */
function isSameConfiguration(a: AppConfigurationDtoV1, b: AppConfigurationDtoV1): boolean {
    const comparable = (config: AppConfigurationDtoV1) => JSON.stringify(Object.entries({
        ...config,
        votingEndsAt: config.votingEndsAt ? Date.parse(config.votingEndsAt) : null,
    }).sort(([x], [y]) => x.localeCompare(y)));
    return comparable(a) === comparable(b);
}

export const initialState: ViewState = {
    actualSelectedPage: 0,
    snackBarState: { text: "", status: SnackBarStatus.Ok },
    chartView: {
        userName: "",
        visible: false
    },
    frontEndInfo: [],
    voteStandings: [],
    appConfiguration: { displayedView: DisplayedView.DefaultPage, votingDisabled: false, votingEndsAt: '', enabledTabs: [], voteBlockCooldownSeconds: 0.5 },
    appConfigurationLoaded: false,
    gateKeeperInfo: { name: '' },
    isDeviceMobile: false,
    appInfo: { usersOnline: 0 },
    wheelTarget: null
};


export const viewStateSlice = createSlice({
    name: 'viewState',
    initialState,
    reducers: {
        setSnackBarState: (state, action: PayloadAction<SnackBarState>) => {
            state.snackBarState = action.payload;
        },
        dismissHealthMessage: (state) => {
            if (state.snackBarState.fromHealthCheck) state.snackBarState = { text: '' };
        },
        updateUsersIfBlocked: (state, action: PayloadAction<FrontEndInfoDtoV1[]>) => {
            action.payload.forEach(element => {
                var playerIndex = state.frontEndInfo.findIndex(x => x.name == element.name)
                if (playerIndex !== -1) {
                    state.frontEndInfo[playerIndex].voting = element.voting
                }
            });
        },
        updateAppConfig: (state, action: PayloadAction<AppConfigurationDtoV1>) => {
            state.appConfiguration = withNormalizedTabs(action.payload)
            state.appConfigurationLoaded = true
        },
        setIsMobileDevice: (state, action: PayloadAction<boolean>) => {
            state.isDeviceMobile = action.payload
        },
        setUsersOnline: (state, action: PayloadAction<GateKeeperAppInfoDtoV1>) => {
            state.appInfo = action.payload
        },
        closeChartView: (state) => {
            state.chartView.visible = false;
            state.chartView.userName = "";
        },
        setUserNameSelection: (state, action: PayloadAction<string>) => {
            state.chartView.userName = action.payload;
            state.chartView.visible = true;
        },
        setWheelTarget: (state, action: PayloadAction<string>) => {
            state.wheelTarget = action.payload;
        },
        clearWheelTarget: (state) => {
            state.wheelTarget = null;
        }
    },
    extraReducers(builder) {
        builder.addCase(fetchAllUsers.fulfilled, (state, action) => {
            state.frontEndInfo = action.payload;
        });
        builder.addCase(fetchAllUsers.rejected, (state, action) => {
            // The health check already explains why.
            if (state.snackBarState.fromHealthCheck) return;
            state.snackBarState = { text: action.error.message!, status: SnackBarStatus.Error };
        });
        builder.addCase(healthCheck.rejected, (state, action) => {
            if (action.meta.aborted) return;
            state.snackBarState = { text: action.error.message!, status: SnackBarStatus.Error, fromHealthCheck: true };
        });
        builder.addCase(voteForUser.fulfilled, (state, action) => {
            var playerIndex = state.frontEndInfo.findIndex(x => x.name == action.meta.arg)
            if (playerIndex !== -1) {
                state.frontEndInfo[playerIndex].voting.isBlocked = true
            }
            state.snackBarState = { text: `Voting was successful for ${action.meta.arg}`, status: SnackBarStatus.Ok };
        });
        builder.addCase(voteForUser.rejected, (state, action) => {
            state.snackBarState = { text: `Voting failed for ${action.meta.arg}`, status: SnackBarStatus.Error };
        });
        builder.addCase(fetchConfiguration.fulfilled, (state, action) => {
            // Runs again after every reconnect. A new object makes the admin page drop unsaved edits.
            const config = withNormalizedTabs(action.payload);
            if (!isSameConfiguration(state.appConfiguration, config)) {
                state.appConfiguration = config;
            }
            state.appConfigurationLoaded = true;
        });
        builder.addCase(fetchConfiguration.rejected, (state, action) => {
            // A failed reload keeps the configuration that is already there.
            if (state.appConfigurationLoaded) return;
            // Keep every page reachable when the configuration cannot be read: an empty list would hide all of them,
            // the public standings included. Each page still checks its own abilities.
            state.appConfiguration = { displayedView: DisplayedView.DefaultPage, votingDisabled: true, votingEndsAt: '', enabledTabs: [...allNavigationTabs], voteBlockCooldownSeconds: 0.5 };
            state.appConfigurationLoaded = true;
        });
        builder.addCase(updateConfiguration.fulfilled, (state, action) => {
            state.appConfiguration = withNormalizedTabs(action.meta.arg.appConfig);
            state.appConfigurationLoaded = true;
        });
        builder.addCase(updateConfiguration.rejected, (state, action) => {
            state.snackBarState = { text: `Setting state with value ${action.meta.arg} didn't work`, status: SnackBarStatus.Error };
        });
        builder.addCase(fetchCurrentVoteStandings.fulfilled, (state, action) => {
            state.voteStandings = action.payload
        });
        builder.addCase(fetchGateKeeperInfo.fulfilled, (state, action) => {
            state.gateKeeperInfo = action.payload
        });
    },
});

export const {
    setSnackBarState,
    updateUsersIfBlocked,
    updateAppConfig,
    setIsMobileDevice,
    setUsersOnline,
    closeChartView,
    setUserNameSelection,
    setWheelTarget,
    clearWheelTarget,
    dismissHealthMessage
} = viewStateSlice.actions;

export default viewStateSlice.reducer;

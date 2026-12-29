import { createAsyncThunk } from "@reduxjs/toolkit";
import { AppConfigurationDtoV1 } from "./../types";
export const domainUrlPrefix = () => {
    if (process.env.urlPrefix == undefined) {
        return ''
    } else {
        return process.env.urlPrefix
    }
}

export const voteForUser = createAsyncThunk(
    'theGateKeeper/voteForUser',
    async (userName: string) => {
        const response = await fetch(`${domainUrlPrefix()}/api/TheGateKeeper/voteForUser`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(userName)
        })
        if (!response.ok) {
            throw new Error(`Failed voting for user: ${response.statusText}`);
        }
    }
);

export const fetchAllUsers = createAsyncThunk(
    'theGateKeeper/fetchAllUsers',
    async () => {
        const response = await fetch(`${domainUrlPrefix()}/api/TheGateKeeper/getCurrentRanks`);
        if (!response.ok) {
            throw new Error(`Failed to fetch all users: ${response.statusText}`);
        }

        const data = await response.json();
        return data;
    }
);

export const healthCheck = createAsyncThunk(
    'theGateKeeper/healthChecker',
    async (_: void, { signal }) => {
        const response = await fetch(`${domainUrlPrefix()}/api/health`, { signal }).catch(() => undefined);
        const status = await response?.text().catch(() => undefined);
        if (response?.ok) {
            return status;
        }
        // The backend answers "Unhealthy" for Riot and MongoDB alike. Any other failure comes from the proxy or the network.
        throw new Error(status === 'Unhealthy'
            ? 'There was an error connecting to Riot or the database. Please check that the Riot API key is valid and that both are reachable'
            : 'The GateKeeper server is not reachable. Please try again later');
    }
);

export const fetchConfiguration = createAsyncThunk(
    'theGateKeeper/appConfig',
    async () => {
        const response = await fetch(`${domainUrlPrefix()}/api/AppConfiguration/getConfiguration`);
        if (!response.ok) {
            throw new Error(`Failed to fetch app configuration: ${response.statusText}`);
        }

        const data = await response.json();
        return data;
    }
);

export const updateConfiguration = createAsyncThunk(
    'theGateKeeper/setAppConfig',
    async ({ appConfig, token }: { appConfig: AppConfigurationDtoV1, token: string | undefined }) => {
        const response = await fetch(`${domainUrlPrefix()}/api/AppConfiguration`, {
            method: 'PUT',
            headers: {
                'Content-Type': 'application/json',
                'Authorization': `Bearer ${token}`
            },
            body: JSON.stringify(appConfig)
        })
        if (!response.ok) {
            throw new Error(`Failed to set configuration: ${response.statusText}`);
        }
    }
);

export const fetchCurrentVoteStandings = createAsyncThunk(
    'theGateKeeper/fetchCurrentStandings',
    async () => {
        const response = await fetch(`${domainUrlPrefix()}/api/TheGateKeeper/getCurrentVoteStandings`);
        if (!response.ok) {
            throw new Error(`Failed to fetch all users: ${response.statusText}`);
        }

        const data = await response.json();
        return data;
    }
);

export const fetchGateKeeperInfo = createAsyncThunk(
    'theGateKeeper/fetchGateKeeperInfo',
    async () => {
        const response = await fetch(`${domainUrlPrefix()}/api/AppConfiguration/getGateKeeperInfo`);
        if (!response.ok) {
            throw new Error(`Failed to fetch the gateKeeper infos: ${response.statusText}`);
        }

        const data = await response.json();
        return data;
    }
);
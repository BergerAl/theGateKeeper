import { NavigationTab } from '@/store/features/userSlice';
import type { Ability } from './abilities';

/**
 * One entry per page. `tab` ties a page to the tabs the admin can switch on and off;
 * `requires` is the ability a user needs to open it.
 */
export interface AppRoute {
    path: string;
    label: string;
    tab?: NavigationTab;
    requires?: Ability;
}

export const appRoutes: AppRoute[] = [
    { path: '/', label: 'Standings', tab: NavigationTab.LeagueStandings },
    { path: '/results/', label: 'Results', tab: NavigationTab.Results },
    { path: '/users/', label: 'Users', tab: NavigationTab.KeycloakUsers, requires: 'member' },
    { path: '/votes/', label: 'Voting results', tab: NavigationTab.UserVotings, requires: 'member' },
    { path: '/admin/', label: 'Admin', requires: 'admin' },
];

// The backend default writes "UserVotings" while the frontend tab value is "ResultsVoting"; accept both.
const tabAliases: Partial<Record<NavigationTab, string[]>> = {
    [NavigationTab.UserVotings]: ['UserVotings'],
};

export function isTabEnabled(tab: NavigationTab | undefined, enabledTabs: string[] | undefined): boolean {
    if (!tab) return true;
    const enabled = enabledTabs ?? [];
    // No configuration yet: show everything rather than nothing.
    if (enabled.length === 0) return true;
    return enabled.includes(tab) || (tabAliases[tab] ?? []).some(alias => enabled.includes(alias));
}

export function normalizePath(path: string): string {
    return path.endsWith('/') ? path : `${path}/`;
}

/** Only same-site paths, so a login return address can never send the user to another site. */
export function isSafeReturnPath(path: unknown): path is string {
    return typeof path === 'string' && path.startsWith('/') && !path.startsWith('//') && !path.startsWith('/\\');
}

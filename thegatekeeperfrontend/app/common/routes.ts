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

/**
 * Pages without a tab are always enabled. An empty list switches every tab off, as the admin saved it.
 * The store normalizes legacy tab names when the configuration loads (see normalizeEnabledTabs).
 */
export function isTabEnabled(tab: NavigationTab | undefined, enabledTabs: string[] | undefined): boolean {
    if (!tab) return true;
    return (enabledTabs ?? []).includes(tab);
}

/**
 * Where to send a user whose page is switched off: the first enabled page they can open, otherwise the first
 * enabled page at all (it asks them to log in). Undefined when every tab is switched off.
 */
export function fallbackRoute(enabledTabs: string[] | undefined, canOpen: (route: AppRoute) => boolean): AppRoute | undefined {
    const enabled = appRoutes.filter(r => r.tab && isTabEnabled(r.tab, enabledTabs));
    return enabled.find(canOpen) ?? enabled[0];
}

export function normalizePath(path: string): string {
    return path.endsWith('/') ? path : `${path}/`;
}

/** Only same-site paths, so a login return address can never send the user to another site. */
export function isSafeReturnPath(path: unknown): path is string {
    return typeof path === 'string' && path.startsWith('/') && !path.startsWith('//') && !path.startsWith('/\\');
}

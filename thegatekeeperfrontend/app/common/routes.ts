import { NavigationTab } from '@/store/features/userSlice';
import { type Abilities, type Ability, hasAbility } from './abilities';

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
    { path: '/recipes/', label: 'Recipes', requires: 'collections' },
    { path: '/places/', label: 'Places', requires: 'collections' },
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

/** Member pages stay in the menu when logged out (they ask for a login); other restricted pages need the ability. */
export function isInMenu(route: AppRoute, enabledTabs: string[] | undefined, abilities: Abilities): boolean {
    return isTabEnabled(route.tab, enabledTabs)
        && (!route.requires || route.requires === 'member' || hasAbility(abilities, route.requires));
}

/** The admin, recipes and places pages: the tabs and the result view, which the admin sets for everyone, skip them. */
export function isIndependentPage(pathname: string): boolean {
    return appRoutes.some(route => !route.tab && normalizePath(pathname).startsWith(route.path));
}

/** Recipes and places, which show nothing of the GateKeeper itself. */
export function isCollectionsPage(pathname: string): boolean {
    return appRoutes.some(route => route.requires === 'collections' && normalizePath(pathname).startsWith(route.path));
}

export function normalizePath(path: string): string {
    return path.endsWith('/') ? path : `${path}/`;
}

/**
 * The tabs the admin can switch on and off (stored in AppConfiguration.enabledTabs).
 * Each tab is a page; see app/common/routes.ts.
 */
export enum NavigationTab {
  LeagueStandings = "LeagueStandings",
  Results = "Results",
  KeycloakUsers = "Users",
  UserVotings = "ResultsVoting"
}

/** Tab names older backends stored, mapped to the current name. */
const legacyTabNames: Record<string, NavigationTab> = {
  UserVotings: NavigationTab.UserVotings,
};

/** Every tab: what is shown when the configuration cannot be read. */
export const allNavigationTabs: NavigationTab[] = Object.values(NavigationTab);

/**
 * Renames legacy tab names and drops duplicates, so the admin checkboxes and the pages see the same list.
 * Saving the configuration then stores only current names.
 */
export function normalizeEnabledTabs(tabs: string[] | undefined | null): string[] {
  const normalized = (tabs ?? []).map(tab => legacyTabNames[tab] ?? tab);
  return Array.from(new Set(normalized));
}

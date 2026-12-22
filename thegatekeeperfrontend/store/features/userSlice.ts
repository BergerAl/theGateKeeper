import { createSlice, PayloadAction } from '@reduxjs/toolkit';
import { RootState } from '../store';
import { themeStyle } from '../../context/themes';
import { loadThemeFromStorage, saveThemeToStorage } from '../themeStorage';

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

export interface UserSlice {
  selectedTheme: themeStyle
}

const initialState: UserSlice = {
  selectedTheme: (loadThemeFromStorage() || 'dark') as themeStyle,
};

export const userSlice = createSlice({
  name: 'controlPanelState',
  initialState,
  reducers: {
    setThemeMode: (state, action: PayloadAction<themeStyle>) => {
      state.selectedTheme = action.payload;
      saveThemeToStorage(action.payload);
    },
  },
});

export const {
  setThemeMode,
} = userSlice.actions;

export const selectCurrentThemeMode = (state: RootState) => state.userSlice.selectedTheme

export default userSlice.reducer;

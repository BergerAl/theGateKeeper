import { createSlice, PayloadAction } from '@reduxjs/toolkit';
import { RootState } from '../store';
import { themeStyle } from '../../context/themes';
import { saveThemeToStorage } from '../themeStorage';

export { NavigationTab } from './navigationTab';

export interface UserSlice {
  selectedTheme: themeStyle
}

const initialState: UserSlice = {
  // The exported pages are dark. React must start with the same theme; AppShell then applies the saved one.
  selectedTheme: 'dark',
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

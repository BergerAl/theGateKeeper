import { themeStyle } from '../context/themes';

const THEME_STORAGE_KEY = 'gatekeeper-theme';

/**
 * Runs in the browser before the first paint (app/layout.tsx). The exported pages are dark, so with another saved theme
 * the page stays hidden until AppShell has applied that theme, but not longer than 3 seconds.
 */
export const hidePageInWrongTheme = `try {
  var theme = localStorage.getItem('${THEME_STORAGE_KEY}');
  if (theme && theme !== 'dark') {
    document.documentElement.style.visibility = 'hidden';
    setTimeout(function () { document.documentElement.style.visibility = ''; }, 3000);
  }
} catch (error) {}`;

export const showPage = (): void => {
  document.documentElement.style.visibility = '';
};

export const loadThemeFromStorage = (): themeStyle | null => {
  if (typeof window === 'undefined') return null;
  
  try {
    const savedTheme = localStorage.getItem(THEME_STORAGE_KEY);
    return (savedTheme as themeStyle) || null;
  } catch (error) {
    console.warn('Failed to load theme from localStorage:', error);
    return null;
  }
};

export const saveThemeToStorage = (theme: themeStyle): void => {
  if (typeof window === 'undefined') return;
  
  try {
    localStorage.setItem(THEME_STORAGE_KEY, theme);
  } catch (error) {
    console.warn('Failed to save theme to localStorage:', error);
  }
};

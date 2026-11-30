import { withBase } from './basePath';
// The colour theme. It belongs to the ACCOUNT (users.theme on the server, sent
// with the session); localStorage remembers the last one so the first paint
// already looks right (see index.html) — and it is all a visitor without an
// account has.
export type Theme = 'light' | 'dark' | 'contrast-light' | 'contrast-dark';

export const THEMES: { key: Theme; label: string }[] = [
  { key: 'light', label: 'Светла' },
  { key: 'dark', label: 'Тъмна' },
  { key: 'contrast-light', label: 'Контрастна светла' },
  { key: 'contrast-dark', label: 'Контрастна тъмна' },
];

const STORE_KEY = 'scheti.theme';

export function isTheme(t: unknown): t is Theme {
  return THEMES.some((x) => x.key === t);
}

export function currentTheme(): Theme {
  const t = document.documentElement.dataset.theme;
  return isTheme(t) ? t : 'light';
}

export function applyTheme(t: Theme | null | undefined) {
  const theme: Theme = isTheme(t) ? t : 'light';
  document.documentElement.dataset.theme = theme;
  try {
    localStorage.setItem(STORE_KEY, theme);
  } catch {
    /* private window — the account still has it */
  }
}

/** Saves the choice on the account. Throws when the server refuses. A visitor
 *  without an account keeps it in this browser only (applyTheme). */
export async function saveTheme(t: Theme): Promise<void> {
  const res = await fetch(withBase('/api/auth/theme'), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ theme: t }),
  });
  if (!res.ok) throw new Error('theme not saved (' + res.status + ')');
}

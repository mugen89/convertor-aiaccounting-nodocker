// The signed-in account — or none. Nobody has to sign in to see the site or to
// use the AI Accounting lanes; an account unlocks the four converters,
// „Моите файлове“ and „Моят акаунт“. `status` is "out" for a visitor without
// an account. api.ts calls expired() when the server answers 401 (session
// ended, account blocked): the pages that need an account then send the user
// to the sign-in page, which says why.
import { withBase } from './basePath';
import { useSyncExternalStore } from 'react';
import { applyTheme, type Theme } from './theme';

export type Role = 'admin' | 'normal' | 'ai' | 'free';

export interface Access {
  state: 'admin' | 'active' | 'trial' | 'ai' | 'scheduled' | 'browse' | 'disabled';
  summary: string;
  isAdmin: boolean;
  /** may use the AI Accounting modules (every account that is not blocked) */
  ai: boolean;
  /** may use the four converters */
  converters: boolean;
  trialEndsAt: string | null;
  activeFrom: string;
  activeTo: string;
}

/** The optional profile — sign-up form, „Моят акаунт“, the admin's user card. */
export interface Profile {
  firstName: string;
  lastName: string;
  phone: string;
  company: string;
  eik: string;
}

/**
 * The one line under the top bar when access is about to end (server: Auth/Reminders.cs):
 * expiry — the activation ends within the admin's N days; expired — it ended up to 30 days ago;
 * trial — the trial ends within a day.
 */
export interface Reminder {
  kind: 'expiry' | 'expired' | 'trial';
  endsOn: string;
  daysLeft: number;
  text: string;
}

export interface Me {
  user: { id: number; username: string; email: string; role: Role; roleLabel: string; hasPassword: boolean; theme: Theme; createdAt: string } & Profile;
  access: Access;
  reminder: Reminder | null;
  /** „Новини“ not read yet (published after the account was created) */
  unreadNews: number;
}

export interface AuthState {
  /** loading: the first answer is not in yet; in: signed in; out: a visitor without an account */
  status: 'loading' | 'out' | 'in';
  me: Me | null;
  /** why the account was signed out (session ended, …) — shown once */
  reason?: string;
}

export class AuthError extends Error {
  title: string;
  status: number;
  constructor(title: string, message: string, status: number) {
    super(message);
    this.title = title;
    this.status = status;
  }
}

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  let res: Response;
  try {
    res = await fetch(withBase('/api/auth' + path), {
      method,
      headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new AuthError('Няма връзка', 'Сървърът не отговаря.', 0);
  }
  let json: any = null;
  try {
    json = await res.json();
  } catch {
    json = null;
  }
  if (!res.ok || json?.error) {
    throw new AuthError(json?.error?.title ?? 'Грешка', json?.error?.message ?? `Заявката не беше изпълнена (${res.status}).`, res.status);
  }
  return json?.data as T;
}

class AuthStore {
  state: AuthState = { status: 'loading', me: null };
  private listeners = new Set<() => void>();

  subscribe = (l: () => void) => {
    this.listeners.add(l);
    return () => {
      this.listeners.delete(l);
    };
  };

  get = () => this.state;

  private set(s: AuthState) {
    this.state = s;
    // the account's theme wins over whatever this browser showed last
    if (s.me) applyTheme(s.me.user.theme);
    for (const l of this.listeners) l();
  }

  /** Asks the server who this browser is. A visitor is an ordinary answer. */
  async refresh() {
    try {
      const r = await call<{ me: Me | null }>('GET', '/session');
      this.set(r?.me ? { status: 'in', me: r.me } : { status: 'out', me: null });
    } catch (e) {
      // no answer at all: show the site as for a visitor; module calls report the outage themselves
      this.set({ status: 'out', me: null, reason: e instanceof AuthError && e.status === 0 ? e.message : undefined });
    }
  }

  async login(login: string, password: string) {
    const me = await call<Me>('POST', '/login', { login, password });
    this.set({ status: 'in', me });
  }

  async register(username: string, email: string, password: string, acceptTerms: boolean, profile?: Partial<Profile>) {
    const me = await call<Me>('POST', '/register', { username, email, password, acceptTerms, ...(profile ?? {}) });
    this.set({ status: 'in', me });
  }

  /** „Забравена парола?“ — the same answer whether the account exists or not. */
  forgot(login: string) {
    return call<{ byEmail: boolean }>('POST', '/forgot', { login });
  }

  /** Does a password link still work? (the page asks before showing the form) */
  resetCheck(token: string) {
    return call<{ valid: boolean; username?: string; purpose?: 'reset' | 'invite' }>('GET', '/reset?token=' + encodeURIComponent(token));
  }

  /** Sets the password with the link — and signs this browser in as that account. */
  async reset(token: string, password: string) {
    const me = await call<Me>('POST', '/reset', { token, password });
    this.set({ status: 'in', me });
  }

  /** „Моят акаунт“ → Профил. */
  async saveProfile(p: Profile) {
    const me = await call<Me>('PUT', '/profile', p);
    this.set({ status: 'in', me });
  }

  /** The bell read some news: keep the count without asking for the whole account. */
  setUnread(n: number) {
    if (!this.state.me || this.state.me.unreadNews === n) return;
    this.set({ ...this.state, me: { ...this.state.me, unreadNews: n } });
  }

  async logout() {
    try {
      await call('POST', '/logout', {});
    } finally {
      this.set({ status: 'out', me: null });
    }
  }

  /** The server no longer knows this browser's account (401 from any API call). */
  expired() {
    if (this.state.status !== 'in') return;
    this.set({ status: 'out', me: null, reason: 'Сесията е изтекла или акаунтът е променен. Влезте отново.' });
  }

  /** The reason has been shown. */
  clearReason() {
    if (!this.state.reason) return;
    this.set({ ...this.state, reason: undefined });
  }

  config() {
    return call<{ registrationEnabled: boolean; trialDays: number; newAccountMonths: number }>('GET', '/config');
  }
}

export const auth = new AuthStore();

export function useAuth(): AuthState {
  return useSyncExternalStore(auth.subscribe, auth.get);
}

// ===== modules =====

const AI_MODULES = new Set(['ai-sales', 'ai-purchases', 'ai-protocols', 'microinvest']);
/**
 * The tools outside the converters („Сравнение на дневници“, server: ModuleGroups.Tools): signed in
 * only since 2026-11-17, and part of the PAID access since 2026-11-18 — like the converters
 * (activation or the trial; otherwise browse only).
 */
const TOOL_MODULES = new Set(['diary-compare']);

export function isToolModule(apiModule: string | null): boolean {
  return apiModule != null && TOOL_MODULES.has(apiModule);
}

/** The API module key of a page path (/ai/foreign-purchases → ai-purchases). */
export function apiModuleOfPath(path: string): string | null {
  if (path.startsWith('/sales')) return 'sales';
  if (path.startsWith('/purchases')) return 'purchases';
  if (path.startsWith('/protocols')) return 'protocols';
  if (path.startsWith('/foreign')) return 'foreign';
  if (path.startsWith('/ai/sales')) return 'ai-sales';
  if (path.startsWith('/ai/purchases') || path.startsWith('/ai/foreign-purchases')) return 'ai-purchases';
  if (path.startsWith('/ai/protocols')) return 'ai-protocols';
  if (path.startsWith('/ai/microinvest')) return 'microinvest';
  if (path.startsWith('/diary-compare')) return 'diary-compare';
  return null;
}

export function isAiModule(apiModule: string | null): boolean {
  return apiModule != null && AI_MODULES.has(apiModule);
}

/** Free for every account (no activation needed): AI Accounting only (the tools are paid since 2026-11-18). */
export function isFreeModule(apiModule: string | null): boolean {
  return apiModule != null && AI_MODULES.has(apiModule);
}

/** Open to a visitor without an account: AI Accounting only. */
export function isOpenToVisitors(apiModule: string | null): boolean {
  return apiModule != null && AI_MODULES.has(apiModule);
}

/** Everything but AI Accounting needs an account — the converters, the tools, the account pages. */
export function needsAccount(apiModule: string | null): boolean {
  return apiModule != null && !isOpenToVisitors(apiModule);
}

/** May this visitor / account work in the module (not just look)? */
export function canUseModule(me: Me | null, apiModule: string | null): boolean {
  if (!apiModule) return true;
  if (isOpenToVisitors(apiModule)) return !me || me.access.ai;
  if (isFreeModule(apiModule)) return !!me && me.access.ai;
  return !!me && me.access.converters;
}

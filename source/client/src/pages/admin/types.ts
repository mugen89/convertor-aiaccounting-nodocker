import { moduleApi } from '@/lib/api';
import type { GridRow } from '@/components/grid/types';

export const adminApi = moduleApi('admin');

export interface AdminUser {
  id: number;
  username: string;
  email: string;
  role: 'admin' | 'normal' | 'ai' | 'free';
  roleLabel: string;
  state: string;
  summary: string;
  ai: boolean;
  converters: boolean;
  disabled: boolean;
  source: string;
  externalId: string | null;
  note: string;
  hasPassword: boolean;
  activeFrom: string;
  activeTo: string;
  trialEndsAt: string | null;
  createdAt: string | null;
  lastLoginAt: string | null;
  lastSeenAt: string | null;
  lastActivityAt: string | null;
  logins30: number;
  imports30: number;
  outputs30: number;
  denied30: number;
  sessions: number;
  openTabs: number;
  // 2026-11-18
  firstName: string;
  lastName: string;
  phone: string;
  company: string;
  eik: string;
  activationActive: boolean;
  /** days to the end of the activation window (negative: ended); null = no end */
  daysLeft: number | null;
  reminder: { kind: string; endsOn: string; daysLeft: number; text: string } | null;
  /** „Забравена парола?" waiting for the admin */
  resetRequestedAt: string | null;
  /** this account's own limits (null = the general ones) */
  filesMaxCount: number | null;
  filesMaxMb: number | null;
  /** the limits in force (0 = none) */
  filesLimitCount: number;
  filesLimitMb: number;
  filesCount: number;
  filesBytes: number;
}

/** What the server answers with a password link (Връзка за нова парола / покана). */
export interface PasswordLink {
  url: string;
  purpose: 'reset' | 'invite';
  expiresAt: string;
  emailed: boolean;
  subject: string;
  body: string;
}

/** A mailto: link carrying the link's e-mail text — opens the admin's mail program. */
export function mailtoLink(to: string, subject: string, body: string): string {
  return 'mailto:' + encodeURIComponent(to) + '?subject=' + encodeURIComponent(subject) + '&body=' + encodeURIComponent(body);
}

export async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}

export function fullName(u: { firstName?: string; lastName?: string }): string {
  return [u.firstName ?? '', u.lastName ?? ''].join(' ').trim();
}

export function mb(bytes: number): string {
  if (!bytes) return '0';
  const v = bytes / 1024 / 1024;
  return (v < 10 ? v.toFixed(1) : v.toFixed(0)).replace('.', ',');
}

export interface ActivityItem {
  id: number;
  at: string;
  userId: number | null;
  username: string;
  kind: string;
  kindLabel: string;
  module: string;
  moduleLabel: string;
  action: string;
  detail: string;
  status: number;
  durationMs: number;
  ip: string;
}

export const ROLES: { key: AdminUser['role']; label: string; hint: string }[] = [
  // Users see AI Accounting as „Счетоводство Плюс" (2026-11-16); the label of the
  // ai role is the server's Roles.Label, shown to the user too.
  { key: 'normal', label: 'Потребител', hint: 'Конверторите и сравнението на дневници, докато активацията (от – до) обхваща днешния ден. Счетоводство Плюс (AI Accounting) — винаги.' },
  { key: 'free', label: 'Безплатен потребител', hint: 'Конверторите и сравнението на дневници през пробния период или активацията; след това само преглед. Счетоводство Плюс (AI Accounting) — винаги.' },
  { key: 'ai', label: 'Счетоводство Плюс потребител', hint: 'Акаунт от AI Accounting платформата. Модулите на Счетоводство Плюс — винаги; конверторите и сравнението на дневници — само при активация.' },
  { key: 'admin', label: 'Администратор', hint: 'Всичко, плюс администрацията.' },
];

export const SOURCE_LABEL: Record<string, string> = {
  web: 'регистрация',
  admin: 'администратор',
  'ai-accounting': 'AI Accounting API',
  bootstrap: 'първоначален',
  desktop: 'desktop ключ',
};

const pad = (n: number) => String(n).padStart(2, '0');

/** "2026-10-28T14:05:00" → "28.10.2026 14:05" */
export function fmtDateTime(iso: string | null | undefined, seconds = false): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '';
  const base = `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
  return seconds ? base + ':' + pad(d.getSeconds()) : base;
}

/** "2026-10-28" → "28.10.2026" */
export function fmtDate(iso: string | null | undefined): string {
  if (!iso) return '';
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m ? `${m[3]}.${m[2]}.${m[1]}` : '';
}

export function timeKey(iso: string | null | undefined): number | null {
  if (!iso) return null;
  const t = new Date(iso).getTime();
  return isNaN(t) ? null : t;
}

export function todayIso(offsetDays = 0): string {
  const d = new Date();
  d.setDate(d.getDate() + offsetDays);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** A grid row from plain display values; `keys` are the typed sort keys. */
export function gridRow(id: number, v: Record<string, string | number | boolean>, keys: Record<string, number | null> = {}): GridRow {
  return {
    id,
    v,
    k: keys,
    s: Object.values(v)
      .filter((x) => typeof x === 'string' || typeof x === 'number')
      .join(' ')
      .toLowerCase(),
  };
}

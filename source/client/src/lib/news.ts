// „Новини“ — the admin's messages to the accounts (server: Web/Newsfeed).
// Signed-in only. The unread count arrives with the account (Me.unreadNews)
// and is kept up to date by the bell and the page through auth.setUnread.
import { moduleApi } from './api';
import { auth } from './auth';

export const newsApi = moduleApi('news');

export interface NewsItem {
  id: number;
  title: string;
  body: string;
  kind: 'feature' | 'conversion' | 'maintenance' | 'important';
  kindLabel: string;
  publishedAt: string;
  updatedAt: string | null;
  read: boolean;
  /** not read and published after the account was created */
  isNew: boolean;
}

export async function loadNews(): Promise<{ items: NewsItem[]; unread: number }> {
  const r = await newsApi.get<{ items: NewsItem[]; unread: number }>('', { silent: true });
  auth.setUnread(r.unread);
  return r;
}

export async function loadUnread(): Promise<{ unread: number; latest: NewsItem[] }> {
  const r = await newsApi.get<{ unread: number; latest: NewsItem[] }>('/unread', { silent: true });
  auth.setUnread(r.unread);
  return r;
}

export async function markRead(ids: number[]): Promise<number> {
  if (ids.length === 0) return auth.state.me?.unreadNews ?? 0;
  const r = await newsApi.post<{ unread: number }>('/read', { ids }, { silent: true });
  auth.setUnread(r.unread);
  return r.unread;
}

export async function markAllRead(): Promise<void> {
  await newsApi.post('/read-all', {}, { silent: true });
  auth.setUnread(0);
}

const pad = (n: number) => String(n).padStart(2, '0');

/** "2026-11-18T14:05:00" → "18.11.2026" */
export function newsDate(iso: string): string {
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '';
  return `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()}`;
}

/** The first line(s) of the text, for the bell. */
export function newsSnippet(body: string, max = 140): string {
  const t = body.replace(/\s+/g, ' ').trim();
  return t.length > max ? t.slice(0, max - 1).trimEnd() + '…' : t;
}

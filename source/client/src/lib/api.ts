// Thin fetch wrapper for the /api endpoints.
//
// Every module tab owns a workspace on the server (its working set — imported
// rows, undo journal, holding areas). The id lives in sessionStorage per tab and
// module, so two tabs never share a grid, while a reload keeps the work.
//
// Every JSON answer is { data, notices }. Notices are the dialogs the desktop
// engine would have shown mid-operation; they are queued for the UiHost to show
// in order. A refusal ({ error }) is shown the same way and rejects the promise
// so the caller can stop.

import { withBase } from './basePath';
import { ui, type Notice } from './ui';
import { auth } from './auth';

const WS_PREFIX = 'scheti.ws.';

function newId(): string {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) return crypto.randomUUID();
  return 'ws-' + Math.random().toString(36).slice(2) + Date.now().toString(36);
}

export function workspaceId(module: string): string {
  const key = WS_PREFIX + module;
  let id = sessionStorage.getItem(key);
  if (!id) {
    id = newId();
    sessionStorage.setItem(key, id);
  }
  return id;
}

export class ApiError extends Error {
  title: string;
  status: number;
  constructor(title: string, message: string, status: number) {
    super(message);
    this.title = title;
    this.status = status;
  }
}

export interface ApiOptions {
  /** Do not show the error dialog — the caller handles it. */
  silent?: boolean;
  /** Show the busy overlay with this caption while the request runs. */
  busy?: string;
  /** Do not queue the notices (caller shows them itself). */
  keepNotices?: boolean;
}

export interface ApiReply<T> {
  data: T;
  notices: Notice[];
}

async function request<T>(module: string, method: string, path: string, body?: unknown, opts: ApiOptions = {}): Promise<ApiReply<T>> {
  const headers: Record<string, string> = { 'X-Workspace': workspaceId(module) };
  // While an account is shown, an ended session must come back as 401 — not
  // be served as a visitor (the AI Accounting lanes take visitors), which
  // would silently swap the tab's work for an empty visitor workspace.
  if (auth.state.me) headers['X-Expect-Session'] = '1';
  let payload: BodyInit | undefined;
  if (body instanceof FormData) {
    payload = body;
  } else if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
    payload = JSON.stringify(body);
  }

  const done = opts.busy ? ui.busy(opts.busy) : null;
  let res: Response;
  try {
    res = await fetch(withBase(`/api/${module}${path}`), { method, headers, body: payload });
  } catch (e) {
    done?.();
    const err = new ApiError('Няма връзка', 'Сървърът не отговаря. Проверете дали приложението работи.', 0);
    if (!opts.silent) await ui.notice({ level: 'error', title: err.title, text: err.message });
    throw err;
  }

  let json: any = null;
  try {
    json = await res.json();
  } catch {
    json = null;
  }
  done?.();

  const notices: Notice[] = (json?.notices ?? []) as Notice[];

  // The session ended (signed out elsewhere, blocked, password reset): the
  // pages that need an account go to the sign-in page, which says why — no
  // error dialog on top of it.
  if (res.status === 401) {
    auth.expired();
    throw new ApiError(json?.error?.title ?? 'Вход', json?.error?.message ?? 'Влезте отново.', 401);
  }

  if (!res.ok || json?.error) {
    const title = json?.error?.title ?? 'Грешка';
    const message = json?.error?.message ?? `Заявката не беше изпълнена (${res.status}).`;
    if (!opts.keepNotices) for (const n of notices) await ui.notice(n);
    const err = new ApiError(title, message, res.status);
    if (!opts.silent) await ui.notice({ level: res.status >= 500 ? 'error' : 'warning', title, text: message });
    throw err;
  }

  if (!opts.keepNotices) {
    // Shown in order, each awaited, exactly like the desktop's modal boxes.
    for (const n of notices) await ui.notice(n);
  }
  return { data: json?.data as T, notices };
}

export function moduleApi(module: string) {
  return {
    get: <T>(path: string, opts?: ApiOptions) => request<T>(module, 'GET', path, undefined, opts).then((r) => r.data),
    post: <T>(path: string, body?: unknown, opts?: ApiOptions) => request<T>(module, 'POST', path, body ?? {}, opts).then((r) => r.data),
    put: <T>(path: string, body?: unknown, opts?: ApiOptions) => request<T>(module, 'PUT', path, body ?? {}, opts).then((r) => r.data),
    del: <T>(path: string, opts?: ApiOptions) => request<T>(module, 'DELETE', path, undefined, opts).then((r) => r.data),
    raw: <T>(method: string, path: string, body?: unknown, opts?: ApiOptions) => request<T>(module, method, path, body, opts),
  };
}

export type ModuleApi = ReturnType<typeof moduleApi>;

export interface FilePayload {
  fileName: string;
  mime: string;
  base64: string;
}

export function downloadFile(f: FilePayload) {
  const bin = atob(f.base64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  const blob = new Blob([bytes], { type: f.mime || 'application/octet-stream' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = f.fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}

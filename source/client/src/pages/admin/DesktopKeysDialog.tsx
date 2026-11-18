import { useMemo, useState } from 'react';
import { Copy, Database, Mail } from 'lucide-react';
import { Callout, Modal, pickFiles } from '@/components/ui';
import { ui } from '@/lib/ui';
import { adminApi, copyText, fmtDate, fmtDateTime, mailtoLink, type AdminUser } from './types';

type Action = 'new' | 'existing' | 'skip';

interface KeyItem {
  key: string;
  keyShort: string;
  id: number;
  label: string;
  activeFrom: string;
  activeTo: string;
  issuedAt: string;
  state: 'active' | 'expired' | 'future';
  /** an older key of the same label (the newest reaches further) */
  older: boolean;
  imported: { at: string; userId: number | null; username: string | null } | null;
  suggestedUsername: string;
  matchUserId: number | null;
  action: Action;
}

interface Preview {
  fileName: string;
  total: number;
  items: KeyItem[];
  users: { id: number; username: string; email: string; roleLabel: string; activeFrom: string | null; activeTo: string | null }[];
}

interface Choice {
  action: Action;
  username: string;
  email: string;
  userId: number | null;
}

interface Result {
  created: { userId: number; username: string; email: string; label: string; activeFrom: string; activeTo: string; url: string; expiresAt: string; mailBody: string }[];
  updated: { userId: number; username: string; activeFrom: string; activeTo: string; before: string }[];
  skipped: number;
  users: AdminUser[];
}

const STATE: Record<KeyItem['state'], string> = { active: 'активен', expired: 'изтекъл', future: 'бъдещ' };

// Администрация → Потребители → „Импорт от keys.db“: the desktop program's
// customers from the key generator's database. keys.db has a label, the
// from – to dates and the key — no e-mails, no usernames — so the admin decides
// per key: a new account (an invitation link to set the password follows), the
// window onto an existing account, or nothing. Nothing is written before
// „Импортирай“.
export function DesktopKeysDialog({ onClose, onUsers }: { mailConfigured: boolean; onClose: () => void; onUsers: (users: AdminUser[]) => void }) {
  const [preview, setPreview] = useState<Preview | null>(null);
  const [choices, setChoices] = useState<Record<string, Choice>>({});
  const [result, setResult] = useState<Result | null>(null);

  const choose = async () => {
    const files = await pickFiles('.db,.sqlite,.sqlite3', false, 'Изберете keys.db (до PaswordGenerator.exe)');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0], files[0].name);
    const r = await adminApi.post<Preview>('/desktop-keys/inspect', fd, { busy: 'Четене на keys.db…' });
    setPreview(r);
    setResult(null);
    setChoices(
      Object.fromEntries(
        r.items.map((i) => [i.key, { action: i.action, username: i.suggestedUsername, email: '', userId: i.matchUserId ?? null } as Choice]),
      ),
    );
  };

  const set = (key: string, patch: Partial<Choice>) => setChoices((c) => ({ ...c, [key]: { ...c[key], ...patch } }));

  const counts = useMemo(() => {
    const v = Object.values(choices);
    return { new: v.filter((c) => c.action === 'new').length, existing: v.filter((c) => c.action === 'existing').length };
  }, [choices]);

  const run = async () => {
    if (!preview) return;
    const missing = preview.items.filter((i) => choices[i.key]?.action === 'existing' && !choices[i.key]?.userId);
    if (missing.length) {
      await ui.warn('Импорт от keys.db', 'Изберете акаунт за всеки ключ с действие „Към съществуващ“ (' + missing.map((m) => m.label || m.keyShort).join(', ') + ').');
      return;
    }
    const ok = await ui.confirm({
      title: 'Импорт от keys.db',
      text:
        `Нови акаунти: ${counts.new} (роля „Потребител“, активация според ключа, без парола — получавате връзка-покана за всеки).\n` +
        `Към съществуващи акаунти: ${counts.existing} („Активен от – до“ става тази на ключа).\n\nПродължаване?`,
      yes: 'Импортирай',
      defaultNo: true,
    });
    if (!ok) return;
    const r = await adminApi.post<Result>(
      '/desktop-keys/import',
      { items: preview.items.map((i) => ({ key: i.key, ...choices[i.key] })) },
      { busy: 'Импорт…' },
    );
    setResult(r);
    onUsers(r.users);
    setPreview(null);
  };

  return (
    <Modal
      title="Импорт от генератора на ключове (keys.db)"
      sub="Клиентите на desktop програмата — по един ред за всеки издаден ключ"
      icon={<Database />}
      onClose={onClose}
      width={1180}
      footer={
        <>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
          {preview && (
            <button className="btn primary" onClick={() => void run()} disabled={counts.new + counts.existing === 0}>
              Импортирай ({counts.new + counts.existing})
            </button>
          )}
        </>
      }
    >
      <div className="col" style={{ gap: 12 }}>
        {!preview && !result && (
          <>
            <p className="small muted" style={{ margin: 0 }}>
              Файлът <b>keys.db</b> стои до <code>PaswordGenerator.exe</code> (папката на генератора). В него са етикетът, който сте
              въвели, периодът (от – до) и ключът на всеки издаден ключ — без имейли. Първо ще видите всички ключове и за всеки ще
              изберете: нов акаунт, към съществуващ акаунт или пропусни. Нищо не се записва преди „Импортирай“.
            </p>
            <div className="row">
              <button className="btn primary" onClick={() => void choose()}>
                <Database /> Избери keys.db…
              </button>
            </div>
          </>
        )}

        {preview && (
          <>
            <Callout kind="info">
              „{preview.fileName}“: {preview.total} ключа. Предложено: нов акаунт за активните ключове с етикет, „пропусни“ за изтеклите,
              по-старите ключове на същия етикет и вече импортираните. Потребителското име и имейлът могат да се сменят; паролата
              потребителят задава сам от връзката-покана.
            </Callout>
            <div className="table-wrap" style={{ maxHeight: 460 }}>
              <table className="simple keys-table">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>Етикет</th>
                    <th>Период</th>
                    <th>Ключ</th>
                    <th>Действие</th>
                    <th>Акаунт</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.items.map((i) => {
                    const c = choices[i.key];
                    return (
                      <tr key={i.key} className={c?.action === 'skip' ? 'muted-row' : ''}>
                        <td className="num">{i.id}</td>
                        <td>
                          {i.label || <span className="muted">(без етикет)</span>}
                          {i.older && <div className="small muted">по-стар ключ на същия етикет</div>}
                          {i.imported && (
                            <div className="small muted">
                              импортиран {fmtDateTime(i.imported.at)}
                              {i.imported.username ? ' → ' + i.imported.username : ''}
                            </div>
                          )}
                        </td>
                        <td>
                          {fmtDate(i.activeFrom)} – {fmtDate(i.activeTo)}
                          <div className={`small ${i.state === 'expired' ? 'warn-text' : 'muted'}`}>{STATE[i.state]}</div>
                        </td>
                        <td className="mono small" title={i.key}>
                          {i.key}
                        </td>
                        <td>
                          <select className="select" value={c?.action ?? 'skip'} onChange={(e) => set(i.key, { action: e.target.value as Action })}>
                            <option value="new">Нов акаунт</option>
                            <option value="existing">Към съществуващ</option>
                            <option value="skip">Пропусни</option>
                          </select>
                        </td>
                        <td>
                          {c?.action === 'new' && (
                            <div className="row" style={{ gap: 6 }}>
                              <input className="input" value={c.username} onChange={(e) => set(i.key, { username: e.target.value })} placeholder="потребителско име" style={{ width: 170 }} />
                              <input className="input" type="email" value={c.email} onChange={(e) => set(i.key, { email: e.target.value })} placeholder="имейл (по избор)" style={{ width: 210 }} />
                            </div>
                          )}
                          {c?.action === 'existing' && (
                            <select className="select" value={c.userId ?? ''} onChange={(e) => set(i.key, { userId: e.target.value ? Number(e.target.value) : null })} style={{ width: 390 }}>
                              <option value="">— изберете акаунт —</option>
                              {preview.users.map((u) => (
                                <option key={u.id} value={u.id}>
                                  {u.username}
                                  {u.email ? ' · ' + u.email : ''} · {u.activeFrom ? `${fmtDate(u.activeFrom)} – ${u.activeTo ? fmtDate(u.activeTo) : 'безсрочно'}` : 'без активация'}
                                </option>
                              ))}
                            </select>
                          )}
                          {c?.action === 'skip' && <span className="small muted">—</span>}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </>
        )}

        {result && (
          <>
            <Callout kind="ok">
              Нови акаунти: {result.created.length} · активация към съществуващи: {result.updated.length} · пропуснати: {result.skipped}.
              {result.created.length > 0 && ' Изпратете на всеки нов акаунт поканата — от нея той задава паролата си (валидна 7 дни, еднократна).'}
            </Callout>
            {result.created.length > 0 && (
              <div className="table-wrap" style={{ maxHeight: 360 }}>
                <table className="simple">
                  <thead>
                    <tr>
                      <th>Нов акаунт</th>
                      <th>Период</th>
                      <th>Покана</th>
                    </tr>
                  </thead>
                  <tbody>
                    {result.created.map((c) => (
                      <tr key={c.userId}>
                        <td>
                          <b>{c.username}</b>
                          {c.label && c.label !== c.username ? <div className="small muted">{c.label}</div> : null}
                        </td>
                        <td>
                          {fmtDate(c.activeFrom)} – {fmtDate(c.activeTo)}
                        </td>
                        <td>
                          <div className="row wrap" style={{ gap: 6 }}>
                            <button
                              className="btn sm"
                              onClick={async () => {
                                if (await copyText(c.url)) ui.toast('Поканата е копирана.');
                                else await ui.info('Покана', c.url);
                              }}
                            >
                              <Copy /> Копирай връзката
                            </button>
                            {c.email && (
                              <a className="btn sm" href={mailtoLink(c.email, 'Scheti — Вашият акаунт', c.mailBody)}>
                                <Mail /> Имейл до {c.email}
                              </a>
                            )}
                          </div>
                          <div className="small muted">валидна до {fmtDateTime(c.expiresAt)} · по-късно: картата на потребителя → „Покана“</div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {result.updated.length > 0 && (
              <ul className="small" style={{ margin: 0 }}>
                {result.updated.map((u) => (
                  <li key={u.userId}>
                    <b>{u.username}</b>: {u.before} → {fmtDate(u.activeFrom)} – {fmtDate(u.activeTo)}
                  </li>
                ))}
              </ul>
            )}
            <div className="row">
              <button className="btn" onClick={() => void choose()}>
                <Database /> Друг keys.db…
              </button>
            </div>
          </>
        )}
      </div>
    </Modal>
  );
}

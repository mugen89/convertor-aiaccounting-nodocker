import { useState } from 'react';
import { Activity as ActivityIcon, Copy, KeyRound, Link2, LogOut, Mail, RotateCcw, Send, Trash2 } from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { Callout, Field, Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { adminApi, copyText, fmtDateTime, mailtoLink, mb, ROLES, SOURCE_LABEL, todayIso, type AdminUser, type PasswordLink } from './types';

interface Props {
  user: AdminUser | null; // null = new
  /** the admin setting „Нов акаунт: пълен достъп (месеци)" — the default window of a new account */
  newAccountMonths?: number;
  /** the general „Моите файлове" limits: the switch, and the numbers (0 = none) */
  general?: { enabled: boolean; maxCount: number; maxMb: number };
  /** a mail server is configured — the server can send the password link itself */
  mailConfigured?: boolean;
  onClose: () => void;
  onSaved: (users: AdminUser[]) => void;
  onRefresh: (users: AdminUser[]) => void;
  onOpenActivity: (userId: number) => void;
}

// The account's own limit: the general one (both null on the server), its own
// numbers, or none (both 0).
type FilesMode = 'general' | 'own' | 'none';

function filesModeOf(u: AdminUser | null): FilesMode {
  if (!u || (u.filesMaxCount == null && u.filesMaxMb == null)) return 'general';
  if ((u.filesMaxCount ?? 0) === 0 && (u.filesMaxMb ?? 0) === 0) return 'none';
  return 'own';
}

const num = (s: string): number => (s.trim() === '' ? 0 : Number(s));

function plus(fromIso: string, months: number): string {
  const base = fromIso ? new Date(fromIso + 'T00:00:00') : new Date();
  const d = new Date(base);
  d.setMonth(d.getMonth() + months);
  d.setDate(d.getDate() - 1);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

// Create / edit one account: role, activation window (from – to), block, note;
// and the account actions — new password, new trial, end sessions, delete.
export function UserDialog({
  user,
  newAccountMonths = 0,
  general = { enabled: false, maxCount: 0, maxMb: 0 },
  mailConfigured = false,
  onClose,
  onSaved,
  onRefresh,
  onOpenActivity,
}: Props) {
  const isNew = user == null;
  const [username, setUsername] = useState(user?.username ?? '');
  const [email, setEmail] = useState(user?.email ?? '');
  const [role, setRole] = useState<AdminUser['role']>(user?.role ?? 'normal');
  const [activeFrom, setActiveFrom] = useState(user ? user.activeFrom ?? '' : todayIso());
  const [activeTo, setActiveTo] = useState(user ? user.activeTo ?? '' : newAccountMonths > 0 ? plus(todayIso(), newAccountMonths) : '');
  const [disabled, setDisabled] = useState(user?.disabled ?? false);
  const [note, setNote] = useState(user?.note ?? '');
  const [password, setPassword] = useState('');
  const [firstName, setFirstName] = useState(user?.firstName ?? '');
  const [lastName, setLastName] = useState(user?.lastName ?? '');
  const [phone, setPhone] = useState(user?.phone ?? '');
  const [company, setCompany] = useState(user?.company ?? '');
  const [eik, setEik] = useState(user?.eik ?? '');
  const [filesMode, setFilesMode] = useState<FilesMode>(filesModeOf(user));
  const [filesMaxCount, setFilesMaxCount] = useState(user?.filesMaxCount ? String(user.filesMaxCount) : '');
  const [filesMaxMb, setFilesMaxMb] = useState(user?.filesMaxMb ? String(user.filesMaxMb) : '');
  const [link, setLink] = useState<PasswordLink | null>(null);

  const body = {
    username,
    email,
    role,
    activeFrom: activeFrom || '',
    activeTo: activeTo || '',
    disabled,
    note,
    password,
    firstName,
    lastName,
    phone,
    company,
    eik,
    filesMaxCount: filesMode === 'general' ? null : filesMode === 'none' ? 0 : num(filesMaxCount),
    filesMaxMb: filesMode === 'general' ? null : filesMode === 'none' ? 0 : num(filesMaxMb),
  };
  const roleHint = ROLES.find((r) => r.key === role)?.hint;
  const generalText = !general.enabled
    ? 'изключени'
    : [general.maxCount > 0 ? `${general.maxCount} файла` : '', general.maxMb > 0 ? `${general.maxMb} MB` : ''].filter(Boolean).join(' / ') || 'без лимит';

  const passwordLink = async (send: boolean) => {
    if (!user) return;
    const r = await adminApi.post<PasswordLink & { users: AdminUser[] }>(`/users/${user.id}/password-link`, { send });
    setLink(r);
    onRefresh(r.users);
    if (r.emailed) ui.toast('Връзката е изпратена на ' + user.email + '.');
  };

  const save = async () => {
    if (filesMode === 'own')
      for (const [v, label] of [
        [filesMaxCount, 'Най-много файлове'],
        [filesMaxMb, 'Най-много MB'],
      ] as const) {
        if (v.trim() !== '' && (!Number.isInteger(Number(v)) || Number(v) < 0)) {
          await ui.warn('Моите файлове', `${label}: цяло число; 0 или празно = без лимит.`);
          return;
        }
      }
    if (isNew) {
      const r = await adminApi.post<{ users: AdminUser[] }>('/users', body);
      ui.toast('Потребителят е създаден.');
      onSaved(r.users);
    } else {
      const r = await adminApi.put<{ users: AdminUser[] }>('/users/' + user.id, body);
      ui.toast('Промените са записани.');
      onSaved(r.users);
    }
  };

  const newPassword = async () => {
    if (!user) return;
    const p = await ui.prompt({ title: 'Нова парола', label: 'Нова парола за „' + user.username + '“ (поне 8 знака)', password: true, ok: 'Запиши' });
    if (!p) return;
    const r = await adminApi.post<{ users: AdminUser[] }>(`/users/${user.id}/password`, { password: p });
    ui.toast('Паролата е сменена; сесиите на потребителя са прекратени.');
    onRefresh(r.users);
  };

  const newTrial = async () => {
    if (!user) return;
    const r = await adminApi.post<{ users: AdminUser[] }>(`/users/${user.id}/trial`, {});
    ui.toast('Пробният период започва отначало от днес.');
    onRefresh(r.users);
  };

  const revoke = async () => {
    if (!user) return;
    const r = await adminApi.post<{ revoked: number; users: AdminUser[] }>(`/users/${user.id}/revoke`, {});
    ui.toast(`Прекратени сесии: ${r.revoked}.`);
    onRefresh(r.users);
  };

  const remove = async () => {
    if (!user) return;
    const ok = await ui.confirm({
      title: 'Изтриване на потребител',
      text: `Изтриване на „${user.username}“?\n\nИзтриват се акаунтът И всичките му данни — клиенти, настройки, речници, шаблони. Това не може да се върне.\nДневникът на активността запазва името.`,
      yes: 'Изтрий',
      no: 'Отказ',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await adminApi.del<{ users: AdminUser[] }>('/users/' + user.id);
    ui.toast('Потребителят е изтрит.');
    onSaved(r.users);
  };

  return (
    <Modal
      title={isNew ? 'Нов потребител' : user.username}
      sub={isNew ? 'Акаунтът получава собствени, празни данни' : `${user.roleLabel} · ${SOURCE_LABEL[user.source] ?? user.source}${user.externalId ? ' · AI Accounting id: ' + user.externalId : ''}`}
      onClose={onClose}
      width={720}
      footer={
        <>
          {!isNew && (
            <button className="btn danger" onClick={() => void remove()}>
              <Trash2 /> Изтрий…
            </button>
          )}
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
          <button className="btn primary" onClick={() => void save()} disabled={!username.trim()}>
            {isNew ? 'Създай' : 'Запиши'}
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 14 }}>
        {!isNew && <Callout kind={user.state === 'browse' || user.state === 'scheduled' ? 'warn' : 'info'}>{user.summary}</Callout>}
        {!isNew && user.resetRequestedAt && (
          <Callout kind="warn">
            Поиска нова парола на {fmtDateTime(user.resetRequestedAt)} („Забравена парола?“). Изпратете му връзка — бутонът „Връзка за нова
            парола“ долу{user.email ? ` (имейл на акаунта: ${user.email})` : '; акаунтът няма имейл'}.
          </Callout>
        )}
        <div className="form-grid">
          <Field label="Потребителско име">
            <input className="input" value={username} onChange={(e) => setUsername(e.target.value)} autoFocus={isNew} />
          </Field>
          <Field label="Имейл">
            <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <Field label="Роля" hint={roleHint}>
            <select
              className="select"
              value={role}
              onChange={(e) => {
                const next = e.target.value as AdminUser['role'];
                setRole(next);
                // a new free / AI account starts without activation (trial /
                // free AI Accounting); a new user starts activated from today
                if (isNew && (next === 'free' || next === 'ai') && newAccountMonths <= 0) {
                  setActiveFrom('');
                  setActiveTo('');
                } else if (isNew && !activeFrom) {
                  setActiveFrom(todayIso());
                  if (newAccountMonths > 0) setActiveTo(plus(todayIso(), newAccountMonths));
                }
              }}
            >
              {ROLES.map((r) => (
                <option key={r.key} value={r.key}>
                  {r.label}
                </option>
              ))}
            </select>
          </Field>
          {isNew && (
            <Field
              label="Парола"
              hint={
                role === 'ai'
                  ? 'По избор — AI Accounting потребителите могат да влизат само с връзка от платформата.'
                  : 'Поне 8 знака. Или я оставете празна и след създаването изпратете „Връзка за нова парола“ — потребителят сам избира паролата.'
              }
            >
              <input className="input" type="text" autoComplete="off" value={password} onChange={(e) => setPassword(e.target.value)} />
            </Field>
          )}
        </div>

        <fieldset className="window-box">
          <legend>Профил (по избор)</legend>
          <div className="form-grid">
            <Field label="Име">
              <input className="input" maxLength={60} value={firstName} onChange={(e) => setFirstName(e.target.value)} />
            </Field>
            <Field label="Фамилия">
              <input className="input" maxLength={60} value={lastName} onChange={(e) => setLastName(e.target.value)} />
            </Field>
            <Field label="Телефон">
              <input className="input" type="tel" maxLength={30} value={phone} onChange={(e) => setPhone(e.target.value)} />
            </Field>
            <Field label="Фирма">
              <input className="input" maxLength={120} value={company} onChange={(e) => setCompany(e.target.value)} />
            </Field>
            <Field label="ЕИК" hint="9, 10 или 13 цифри">
              <input className="input" inputMode="numeric" maxLength={15} value={eik} onChange={(e) => setEik(e.target.value)} />
            </Field>
          </div>
        </fieldset>

        <fieldset className="window-box">
          <legend>Активация на акаунта</legend>
          <div className="row wrap" style={{ gap: 10, alignItems: 'flex-end' }}>
            <Field label="Активен от">
              <DateInput value={activeFrom} onChange={setActiveFrom} ariaLabel="Активен от" />
            </Field>
            <Field label="Активен до (вкл.)">
              <DateInput value={activeTo} onChange={setActiveTo} disabled={!activeFrom} ariaLabel="Активен до" />
            </Field>
            <div className="row wrap" style={{ gap: 6, paddingBottom: 2 }}>
              {[
                [1, '+1 месец'],
                [3, '+3 месеца'],
                [12, '+1 година'],
              ].map(([m, label]) => (
                <button
                  key={label}
                  className="btn sm"
                  onClick={() => {
                    const from = activeFrom || todayIso();
                    setActiveFrom(from);
                    setActiveTo(plus(from, m as number));
                  }}
                >
                  {label}
                </button>
              ))}
              <button className="btn sm" onClick={() => setActiveTo('')} disabled={!activeFrom}>
                Безсрочно
              </button>
              <button
                className="btn sm ghost"
                onClick={() => {
                  setActiveFrom('');
                  setActiveTo('');
                }}
              >
                Без активация
              </button>
            </div>
          </div>
          <div className="small muted" style={{ marginTop: 6 }}>
            {activeFrom
              ? 'Пълен достъп от ' + activeFrom.split('-').reverse().join('.') + (activeTo ? ' до ' + activeTo.split('-').reverse().join('.') + ' включително.' : ', без крайна дата.')
              : role === 'free'
                ? 'Без активация безплатният потребител има достъп само през пробния период.'
                : role === 'ai'
                  ? 'Без активация: файловете от AI Accounting — свободно; конверторите и сравнението на дневници — само преглед.'
                  : role === 'admin'
                    ? 'Администраторът има достъп винаги.'
                    : 'Без активация потребителят вижда модулите само за преглед.'}
          </div>
        </fieldset>

        <fieldset className="window-box">
          <legend>„Моите файлове“ — лимит на този акаунт</legend>
          <div className="row wrap" style={{ gap: 10, alignItems: 'flex-end' }}>
            <Field label="Лимит">
              <select className="select" value={filesMode} onChange={(e) => setFilesMode(e.target.value as FilesMode)} style={{ width: 260 }}>
                <option value="general">Общият ({generalText})</option>
                <option value="own">Свой лимит</option>
                <option value="none">Без лимит</option>
              </select>
            </Field>
            {filesMode === 'own' && (
              <>
                <Field label="Най-много файлове" hint="0 или празно = без лимит на броя">
                  <input className="input" type="number" min={0} value={filesMaxCount} onChange={(e) => setFilesMaxCount(e.target.value)} style={{ width: 150 }} />
                </Field>
                <Field label="Най-много MB" hint="0 или празно = без лимит на MB">
                  <input className="input" type="number" min={0} value={filesMaxMb} onChange={(e) => setFilesMaxMb(e.target.value)} style={{ width: 150 }} />
                </Field>
              </>
            )}
            {!isNew && (
              <div className="small muted" style={{ paddingBottom: filesMode === 'own' ? 22 : 8 }}>
                Сега: {user.filesCount} файла · {mb(user.filesBytes)} MB
              </div>
            )}
          </div>
          {!general.enabled && (
            <div className="small muted" style={{ marginTop: 6 }}>
              Лимитите са изключени (Настройки и API → „Моите файлове“) — никой акаунт няма лимит; изборът тук важи, когато ги включите.
            </div>
          )}
        </fieldset>

        <Field label="Бележка (вижда се само тук)">
          <input className="input" value={note} onChange={(e) => setNote(e.target.value)} />
        </Field>
        {!isNew && (
          <label className="row" style={{ gap: 8 }}>
            <input type="checkbox" checked={disabled} onChange={(e) => setDisabled(e.target.checked)} />
            <span>Блокиран — не може да влиза; отворените му сесии се прекратяват при запис</span>
          </label>
        )}

        {!isNew && (
          <div className="user-facts">
            <span>Създаден: {fmtDateTime(user.createdAt)}</span>
            <span>Последен вход: {fmtDateTime(user.lastLoginAt) || '—'}</span>
            <span>Последна активност: {fmtDateTime(user.lastActivityAt ?? user.lastSeenAt) || '—'}</span>
            <span>Активни сесии: {user.sessions}</span>
            <span>30 дни: {user.imports30} импорта · {user.outputs30} файла · {user.denied30} отказани</span>
          </div>
        )}

        {!isNew && link && (
          <Callout kind="ok">
            {link.emailed
              ? `Връзката е изпратена на ${user.email}. Валидна до ${fmtDateTime(link.expiresAt)}, еднократна.`
              : `${link.purpose === 'invite' ? 'Покана — връзка за задаване на парола' : 'Връзка за нова парола'}, валидна до ${fmtDateTime(link.expiresAt)}, еднократна. Изпратете я на потребителя:`}
            {!link.emailed && (
              <>
                <div className="row" style={{ gap: 8, marginTop: 8 }}>
                  <code className="key-box link-box">{link.url}</code>
                </div>
                <div className="row wrap" style={{ gap: 8, marginTop: 8 }}>
                  <button
                    className="btn sm"
                    onClick={async () => {
                      if (await copyText(link.url)) ui.toast('Връзката е копирана.');
                      else await ui.info('Връзка', link.url);
                    }}
                  >
                    <Copy /> Копирай връзката
                  </button>
                  {user.email && (
                    <a className="btn sm" href={mailtoLink(user.email, link.subject, link.body)}>
                      <Mail /> Отвори имейл до {user.email}
                    </a>
                  )}
                </div>
              </>
            )}
          </Callout>
        )}

        {!isNew && (
          <div className="row wrap" style={{ gap: 8 }}>
            <button
              className="btn"
              onClick={() => void passwordLink(false)}
              disabled={user.disabled}
              title="Еднократна връзка (72 ч), от която потребителят сам задава нова парола. Старата парола работи, докато не я смени."
            >
              <Link2 /> {user.hasPassword ? 'Връзка за нова парола' : 'Покана (връзка за парола)'}
            </button>
            {mailConfigured && user.email && (
              <button className="btn" onClick={() => void passwordLink(true)} disabled={user.disabled} title={'Сървърът изпраща връзката на ' + user.email}>
                <Send /> Изпрати връзката по имейл
              </button>
            )}
            <button className="btn" onClick={() => void newPassword()}>
              <KeyRound /> Нова парола…
            </button>
            {user.role === 'free' && (
              <button className="btn" onClick={() => void newTrial()}>
                <RotateCcw /> Нов пробен период
              </button>
            )}
            <button className="btn" onClick={() => void revoke()} disabled={user.sessions === 0}>
              <LogOut /> Прекрати сесиите
            </button>
            <button className="btn" onClick={() => onOpenActivity(user.id)}>
              <ActivityIcon /> Активност
            </button>
          </div>
        )}
      </div>
    </Modal>
  );
}

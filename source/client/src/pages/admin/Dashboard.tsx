import { useEffect, useState } from 'react';
import { AlertTriangle, Info, RefreshCw } from 'lucide-react';
import { ActivityChart, type DayPoint } from './ActivityChart';
import { adminApi, fmtDateTime, type ActivityItem } from './types';

interface Overview {
  users: {
    total: number;
    admin: number;
    normal: number;
    ai: number;
    free: number;
    disabled: number;
    withAccess: number;
    browseOnly: number;
    newThisWeek: number;
    activated?: number;
    expiring30?: number;
    expired30?: number;
    resetRequests?: number;
  };
  mode?: { internalAccess: boolean; months: number; registration: boolean; trialDays: number; mailConfigured: boolean; price: string };
  sessions: { active: number; online: number; guestTabs: number };
  today: { logins: number; imports: number; outputs: number; denied: number; users: number; guests: number } | null;
  daily: DayPoint[];
  modules: { module: string; label: string; group: string; opens: number; imports: number; outputs: number; users: number; guests: number; lastAt: string | null }[];
  topUsers: { userId: number; username: string; role: string; logins: number; imports: number; outputs: number; denied: number; lastAt: string | null }[];
  attention: { userId: number; username: string; level: 'warn' | 'info'; text: string }[];
  recent: ActivityItem[];
}

export function Dashboard({
  onOpenUser,
  onOpenActivity,
  onOpenTab,
}: {
  onOpenUser: (id: number) => void;
  onOpenActivity: (userId?: number) => void;
  onOpenTab?: (tab: 'settings' | 'misc' | 'users') => void;
}) {
  const [o, setO] = useState<Overview | null>(null);

  const load = () => void adminApi.get<Overview>('/overview').then(setO);
  useEffect(load, []);

  if (!o) return <div className="admin-pad muted">Зареждане…</div>;
  const t = o.today ?? { logins: 0, imports: 0, outputs: 0, denied: 0, users: 0, guests: 0 };
  const guests30 = o.daily.reduce((a, d) => a + (d.guests ?? 0), 0);
  const last30 = o.daily.reduce((a, d) => ({ imports: a.imports + d.imports, outputs: a.outputs + d.outputs }), { imports: 0, outputs: 0 });

  const mode = o.mode;

  return (
    <div className="admin-pad col" style={{ gap: 16 }}>
      {mode && (
        <div className={`mode-line ${mode.internalAccess ? 'internal' : 'commercial'}`}>
          <b>{mode.internalAccess ? 'Вътрешен режим' : 'Търговски режим'}</b>
          <span>—</span>
          <span>
            {mode.internalAccess
              ? `новите акаунти получават ${mode.months} мес. пълен достъп автоматично`
              : `новите акаунти са безплатни с ${mode.trialDays} ${mode.trialDays === 1 ? 'ден' : 'дни'} пробен период`}
          </span>
          <span>· регистрация {mode.registration ? 'вкл.' : 'изкл.'}</span>
          <span>· имейли {mode.mailConfigured ? 'настроени' : 'не са настроени'}</span>
          <span>· цена {mode.price ? `„${mode.price}“` : 'не е въведена'}</span>
          {onOpenTab && (
            <button className="linklike" onClick={() => onOpenTab('settings')}>
              Настройки
            </button>
          )}
        </div>
      )}
      <div className="kpis">
        <Kpi label="Потребители" value={o.users.total} sub={`${o.users.withAccess} с достъп · ${o.users.browseOnly} само преглед${o.users.disabled ? ' · ' + o.users.disabled + ' блокирани' : ''}`} />
        <Kpi label="Онлайн сега" value={o.sessions.online} sub={`${o.sessions.active} активни сесии · ${o.sessions.guestTabs} отворени страници на посетители`} />
        <Kpi label="Импорти днес" value={t.imports} sub={`${t.outputs} генерирани файла · ${t.logins} входа`} />
        <Kpi label="Последните 30 дни" value={last30.imports} sub={`импорта · ${last30.outputs} генерирани файла`} />
        <Kpi label="Посетители днес" value={t.guests ?? 0} sub={`без акаунт, в AI Accounting · ${guests30} за 30 дни (по дни)`} />
        <Kpi label="Отказани опити днес" value={t.denied} sub="работа без активен достъп" warn={t.denied > 0} />
        <Kpi label="Нови за 7 дни" value={o.users.newThisWeek} sub={`${o.users.free} безплатни · ${o.users.ai} AI Accounting · ${o.users.normal} потребители`} />
        {o.users.activated != null && (
          <Kpi
            label="Абонаменти"
            value={o.users.activated}
            sub={`активни · ${o.users.expiring30 ?? 0} изтичат до 30 дни · ${o.users.expired30 ?? 0} изтекли през последните 30 дни`}
            warn={(o.users.expiring30 ?? 0) > 0}
          />
        )}
      </div>

      <div className="admin-row">
        <section className="admin-card grow">
          <header>
            <h3>Активност — последните 30 дни</h3>
            <button className="btn ghost sm" onClick={load} title="Обнови">
              <RefreshCw />
            </button>
          </header>
          <ActivityChart days={o.daily} />
        </section>
        <section className="admin-card attention">
          <header>
            <h3>Изисква внимание</h3>
          </header>
          {o.attention.length === 0 ? (
            <div className="muted small">Няма изтичащи пробни периоди или активации и няма заявки за нова парола.</div>
          ) : (
            <ul>
              {o.attention.map((a, i) => (
                <li key={i} className={a.level}>
                  {a.level === 'warn' ? <AlertTriangle /> : <Info />}
                  <div>
                    <button className="linklike" onClick={() => onOpenUser(a.userId)}>
                      {a.username}
                    </button>
                    <div className="small">{a.text}</div>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <div className="admin-row">
        <section className="admin-card grow">
          <header>
            <h3>Модули — последните 30 дни</h3>
          </header>
          <table className="simple">
            <thead>
              <tr>
                <th>Модул</th>
                <th className="num">Отваряния</th>
                <th className="num">Импорти</th>
                <th className="num">Файлове</th>
                <th className="num">Потребители</th>
                <th className="num" title="Посетители без акаунт (AI Accounting)">Гости</th>
                <th>Последно</th>
              </tr>
            </thead>
            <tbody>
              {o.modules.length === 0 && (
                <tr>
                  <td colSpan={7} className="muted">
                    Още няма работа в модулите.
                  </td>
                </tr>
              )}
              {o.modules.map((m) => (
                <tr key={m.module}>
                  <td>
                    <span className={`grp-dot ${m.group}`} /> {m.label}
                  </td>
                  <td className="num">{m.opens}</td>
                  <td className="num">{m.imports}</td>
                  <td className="num">{m.outputs}</td>
                  <td className="num">{m.users}</td>
                  <td className="num">{m.guests ?? 0}</td>
                  <td>{fmtDateTime(m.lastAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="admin-card grow">
          <header>
            <h3>Най-активни потребители — 30 дни</h3>
          </header>
          <table className="simple">
            <thead>
              <tr>
                <th>Потребител</th>
                <th className="num">Импорти</th>
                <th className="num">Файлове</th>
                <th className="num">Входове</th>
                <th>Последно</th>
              </tr>
            </thead>
            <tbody>
              {o.topUsers.length === 0 && (
                <tr>
                  <td colSpan={5} className="muted">
                    Няма активност.
                  </td>
                </tr>
              )}
              {o.topUsers.map((u) => (
                <tr key={u.userId}>
                  <td>
                    <button className="linklike" onClick={() => onOpenActivity(u.userId)}>
                      {u.username}
                    </button>
                  </td>
                  <td className="num">{u.imports}</td>
                  <td className="num">{u.outputs}</td>
                  <td className="num">{u.logins}</td>
                  <td>{fmtDateTime(u.lastAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      </div>

      <section className="admin-card">
        <header>
          <h3>Последни събития</h3>
          <button className="btn sm" onClick={() => onOpenActivity()}>
            Целият дневник
          </button>
        </header>
        <table className="simple">
          <thead>
            <tr>
              <th style={{ width: 140 }}>Час</th>
              <th style={{ width: 140 }}>Потребител</th>
              <th style={{ width: 170 }}>Събитие</th>
              <th style={{ width: 150 }}>Модул</th>
              <th>Действие / подробности</th>
            </tr>
          </thead>
          <tbody>
            {o.recent.map((r) => (
              <tr key={r.id} className={r.kind === 'denied' || r.kind === 'login_failed' || r.kind === 'error' ? 'warn-row' : ''}>
                <td>{fmtDateTime(r.at, true)}</td>
                <td>{r.username}</td>
                <td>{r.kindLabel}</td>
                <td>{r.moduleLabel}</td>
                <td className="ellipsis" title={r.detail}>
                  {r.action}
                  {r.detail ? <span className="muted"> · {r.detail}</span> : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}

function Kpi({ label, value, sub, warn }: { label: string; value: number; sub: string; warn?: boolean }) {
  return (
    <div className={`kpi ${warn ? 'warn' : ''}`}>
      <span className="kpi-label">{label}</span>
      <span className="kpi-value">{value.toLocaleString('bg-BG')}</span>
      <span className="kpi-sub">{sub}</span>
    </div>
  );
}

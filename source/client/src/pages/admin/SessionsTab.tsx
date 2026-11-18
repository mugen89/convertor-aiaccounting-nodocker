import { useEffect, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { adminApi, fmtDateTime } from './types';

interface SessionRow {
  id: number;
  userId: number;
  username: string;
  roleLabel: string;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  ip: string;
  userAgent: string;
  via: string;
  online: boolean;
}

const VIA: Record<string, string> = { password: 'парола', register: 'регистрация', link: 'връзка от AI Accounting' };

function browserOf(ua: string): string {
  const m = /(Edg|OPR|Chrome|Firefox|Safari)\/(\d+)/.exec(ua);
  const os = /Windows/.test(ua) ? 'Windows' : /Mac OS/.test(ua) ? 'macOS' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Linux/.test(ua) ? 'Linux' : '';
  if (!m) return ua.slice(0, 60);
  const name = m[1] === 'Edg' ? 'Edge' : m[1] === 'OPR' ? 'Opera' : m[1];
  return `${name} ${m[2]}${os ? ' · ' + os : ''}`;
}

export function SessionsTab() {
  const [rows, setRows] = useState<SessionRow[]>([]);
  const load = () => void adminApi.get<{ sessions: SessionRow[] }>('/sessions').then((r) => setRows(r.sessions));
  useEffect(load, []);

  return (
    <div className="admin-pad col" style={{ gap: 12 }}>
      <div className="row" style={{ gap: 10 }}>
        <span className="small muted">
          {rows.length} активни сесии · {rows.filter((r) => r.online).length} онлайн (последните 15 минути)
        </span>
        <div className="spacer" />
        <button className="btn sm" onClick={load}>
          <RefreshCw /> Обнови
        </button>
      </div>
      <div className="table-wrap">
        <table className="simple">
          <thead>
            <tr>
              <th style={{ width: 24 }} />
              <th>Потребител</th>
              <th>Роля</th>
              <th>Последно</th>
              <th>Влязъл</th>
              <th>Чрез</th>
              <th>Браузър</th>
              <th>IP</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {rows.map((s) => (
              <tr key={s.id}>
                <td>
                  <span className={`online-dot ${s.online ? 'on' : ''}`} title={s.online ? 'онлайн' : ''} />
                </td>
                <td>{s.username}</td>
                <td>{s.roleLabel}</td>
                <td>{fmtDateTime(s.lastSeenAt)}</td>
                <td>{fmtDateTime(s.createdAt)}</td>
                <td>{VIA[s.via] ?? s.via}</td>
                <td title={s.userAgent}>{browserOf(s.userAgent)}</td>
                <td className="mono">{s.ip}</td>
                <td style={{ textAlign: 'right' }}>
                  <button
                    className="btn sm"
                    onClick={() => void adminApi.del<{ sessions: SessionRow[] }>('/sessions/' + s.id).then((r) => setRows(r.sessions))}
                  >
                    Прекрати
                  </button>
                </td>
              </tr>
            ))}
            {rows.length === 0 && (
              <tr>
                <td colSpan={9} className="muted">
                  Няма активни сесии.
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}

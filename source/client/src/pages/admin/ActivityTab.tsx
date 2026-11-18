import { useCallback, useEffect, useMemo, useState } from 'react';
import { FileDown, Search } from 'lucide-react';
import { DataGrid } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { useGridView } from '@/modules/shared/useGrid';
import { downloadFile, type FilePayload } from '@/lib/api';
import { adminApi, fmtDateTime, gridRow, timeKey, todayIso, type ActivityItem, type AdminUser } from './types';

const COLUMNS: GridColumn[] = [
  { key: 'at', header: 'Час', kind: 'text', align: 'center', width: 150, readOnly: true },
  { key: 'username', header: 'Потребител', kind: 'text', width: 140, readOnly: true },
  { key: 'kind', header: 'Събитие', kind: 'text', width: 170, readOnly: true },
  { key: 'module', header: 'Модул', kind: 'text', width: 160, readOnly: true },
  { key: 'action', header: 'Действие', kind: 'text', width: 210, readOnly: true },
  { key: 'detail', header: 'Подробности', kind: 'text', width: 360, readOnly: true },
  { key: 'status', header: 'Код', kind: 'text', align: 'right', width: 60, readOnly: true },
  { key: 'ms', header: 'мс', kind: 'text', align: 'right', width: 64, readOnly: true },
  { key: 'ip', header: 'IP', kind: 'text', width: 120, readOnly: true },
];

interface Reply {
  from: string;
  to: string;
  rows: ActivityItem[];
  kinds: { key: string; label: string }[];
  modules: { key: string; label: string }[];
  limited: boolean;
}

export interface ActivityFilter {
  userId?: number;
}

// The full activity log: a date range and the server-side filters, then the
// usual grid — column filters, sorting and search over what was loaded.
export function ActivityTab({ preset }: { preset: ActivityFilter | null }) {
  const [from, setFrom] = useState(todayIso(-6));
  const [to, setTo] = useState(todayIso());
  const [userId, setUserId] = useState<number | ''>(preset?.userId ?? '');
  const [kind, setKind] = useState('');
  const [module, setModule] = useState('');
  const [q, setQ] = useState('');
  const [data, setData] = useState<Reply | null>(null);
  const [users, setUsers] = useState<AdminUser[]>([]);

  const query = useMemo(() => {
    const p = new URLSearchParams({ from, to });
    if (userId !== '') p.set('userId', String(userId));
    if (kind) p.set('kind', kind);
    if (module) p.set('module', module);
    if (q.trim()) p.set('q', q.trim());
    return p.toString();
  }, [from, to, userId, kind, module, q]);

  const load = useCallback(() => adminApi.get<Reply>('/activity?' + query).then(setData), [query]);

  useEffect(() => {
    void adminApi.get<{ users: AdminUser[] }>('/users').then((r) => setUsers(r.users));
  }, []);

  useEffect(() => {
    if (preset?.userId != null) setUserId(preset.userId);
  }, [preset]);

  // reload when a filter other than the free-text search changes
  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [from, to, userId, kind, module]);

  const rows: GridRow[] = useMemo(
    () =>
      (data?.rows ?? []).map((r) =>
        gridRow(
          r.id,
          {
            at: fmtDateTime(r.at, true),
            username: r.username,
            kind: r.kindLabel,
            module: r.moduleLabel,
            action: r.action,
            detail: r.detail,
            status: r.status || '',
            ms: r.durationMs || '',
            ip: r.ip,
          },
          { at: timeKey(r.at), status: r.status, ms: r.durationMs },
        ),
      ),
    [data],
  );
  const kindsById = useMemo(() => new Map((data?.rows ?? []).map((r) => [r.id, r.kind])), [data]);

  const gv = useGridView(rows, COLUMNS);

  const cellBackground = useCallback(
    (row: GridRow) => {
      const k = kindsById.get(row.id);
      if (k === 'denied') return 'var(--warn-soft)';
      if (k === 'login_failed' || k === 'error') return 'var(--danger-soft)';
      return undefined;
    },
    [kindsById],
  );

  const exportXlsx = async () => {
    const f = await adminApi.get<FilePayload>('/activity/export?' + query, { busy: 'Експорт…' });
    downloadFile(f);
  };

  return (
    <div className="admin-grid-page">
      <div className="admin-toolbar wrap">
        <label className="mini-field">
          От
          <input className="input" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
        </label>
        <label className="mini-field">
          До
          <input className="input" type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        </label>
        <div className="seg">
          {[
            ['Днес', 0],
            ['7 дни', 6],
            ['30 дни', 29],
          ].map(([label, d]) => (
            <button
              key={label}
              onClick={() => {
                setFrom(todayIso(-(d as number)));
                setTo(todayIso());
              }}
            >
              {label}
            </button>
          ))}
        </div>
        <select className="select" value={userId} onChange={(e) => setUserId(e.target.value ? Number(e.target.value) : '')} style={{ width: 170 }}>
          <option value="">Всички потребители</option>
          {users.map((u) => (
            <option key={u.id} value={u.id}>
              {u.username}
            </option>
          ))}
        </select>
        <select className="select" value={kind} onChange={(e) => setKind(e.target.value)} style={{ width: 190 }}>
          <option value="">Всички събития</option>
          {(data?.kinds ?? []).map((k) => (
            <option key={k.key} value={k.key}>
              {k.label}
            </option>
          ))}
        </select>
        <select className="select" value={module} onChange={(e) => setModule(e.target.value)} style={{ width: 180 }}>
          <option value="">Всички модули</option>
          {(data?.modules ?? []).map((m) => (
            <option key={m.key} value={m.key}>
              {m.label}
            </option>
          ))}
        </select>
        <div className="search">
          <Search />
          <input
            className="input"
            placeholder="Търсене (Enter — в сървъра)"
            value={q}
            onChange={(e) => {
              setQ(e.target.value);
              gv.setSearchText(e.target.value);
            }}
            onKeyDown={(e) => e.key === 'Enter' && void load()}
          />
        </div>
        <button className="btn" onClick={() => void exportXlsx()}>
          <FileDown /> Експорт .xlsx
        </button>
        <span className="small muted">
          {gv.viewRows.length} от {data?.rows.length ?? 0} събития{data?.limited ? ' (ограничено — стеснете периода)' : ''}
        </span>
      </div>
      <div className="ws-grid" style={{ padding: '0 0 10px' }}>
        <DataGrid
          columns={COLUMNS}
          rows={gv.viewRows}
          allRows={rows}
          view={gv.view}
          onViewChange={gv.setView}
          readOnly
          storageKey="admin-activity"
          cellBackground={cellBackground}
          emptyText="Няма събития за избрания период."
        />
      </div>
    </div>
  );
}

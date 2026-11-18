import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CalendarPlus, Database, FileSpreadsheet, Lock, Plus, Search, Unlock } from 'lucide-react';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { useGridView } from '@/modules/shared/useGrid';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { DesktopKeysDialog } from './DesktopKeysDialog';
import { UserDialog } from './UserDialog';
import { adminApi, fmtDate, fmtDateTime, fullName, gridRow, mb, SOURCE_LABEL, timeKey, todayIso, type AdminUser } from './types';

const COLUMNS: GridColumn[] = [
  { key: 'username', header: 'Потребител', kind: 'text', width: 150, readOnly: true },
  { key: 'name', header: 'Име', kind: 'text', width: 160, readOnly: true },
  { key: 'email', header: 'Имейл', kind: 'text', width: 200, readOnly: true },
  { key: 'phone', header: 'Телефон', kind: 'text', width: 120, readOnly: true },
  { key: 'company', header: 'Фирма', kind: 'text', width: 170, readOnly: true },
  { key: 'eik', header: 'ЕИК', kind: 'text', width: 100, readOnly: true },
  { key: 'roleLabel', header: 'Роля', kind: 'text', width: 175, readOnly: true },
  { key: 'summary', header: 'Достъп днес', kind: 'text', width: 290, readOnly: true },
  { key: 'activeFrom', header: 'Активен от', kind: 'text', align: 'center', width: 100, readOnly: true },
  { key: 'activeTo', header: 'Активен до', kind: 'text', align: 'center', width: 100, readOnly: true },
  { key: 'daysLeft', header: 'Изтича след', kind: 'text', align: 'right', width: 96, readOnly: true, toolTip: 'Дни до края на активацията' },
  { key: 'lastActivity', header: 'Последна активност', kind: 'text', align: 'center', width: 140, readOnly: true },
  { key: 'imports30', header: 'Импорти 30 д.', kind: 'text', align: 'right', width: 96, readOnly: true },
  { key: 'outputs30', header: 'Файлове 30 д.', kind: 'text', align: 'right', width: 96, readOnly: true },
  { key: 'files', header: 'Моите файлове', kind: 'text', align: 'right', width: 130, readOnly: true, toolTip: 'Брой · MB (лимит)' },
  { key: 'denied30', header: 'Отказани 30 д.', kind: 'text', align: 'right', width: 100, readOnly: true },
  { key: 'sessions', header: 'Сесии', kind: 'text', align: 'right', width: 64, readOnly: true },
  { key: 'source', header: 'Създаден чрез', kind: 'text', width: 140, readOnly: true },
  { key: 'createdAt', header: 'Създаден', kind: 'text', align: 'center', width: 100, readOnly: true },
  { key: 'note', header: 'Бележка', kind: 'text', width: 220, readOnly: true },
];

type Filter = 'all' | 'active' | 'expiring' | 'expired' | 'none' | 'blocked' | 'reset' | 'admins';

const FILTERS: { key: Filter; label: string; test: (u: AdminUser) => boolean; hideEmpty?: boolean }[] = [
  { key: 'all', label: 'Всички', test: () => true },
  { key: 'active', label: 'Активни', test: (u) => !u.disabled && u.role !== 'admin' && u.activationActive },
  { key: 'expiring', label: 'Изтичат до 30 дни', test: (u) => !u.disabled && u.role !== 'admin' && u.activationActive && u.daysLeft != null && u.daysLeft <= 30 },
  { key: 'expired', label: 'Изтекли', test: (u) => !u.disabled && u.role !== 'admin' && !u.activationActive && u.daysLeft != null && u.daysLeft < 0 },
  { key: 'none', label: 'Без активация', test: (u) => !u.disabled && u.role !== 'admin' && !u.activeFrom },
  { key: 'blocked', label: 'Блокирани', test: (u) => u.disabled, hideEmpty: true },
  { key: 'reset', label: 'Поискали нова парола', test: (u) => !!u.resetRequestedAt, hideEmpty: true },
  { key: 'admins', label: 'Администратори', test: (u) => u.role === 'admin' },
];

function filesCell(u: AdminUser): string {
  const lim = [u.filesLimitCount > 0 ? u.filesLimitCount + ' бр.' : '', u.filesLimitMb > 0 ? u.filesLimitMb + ' MB' : ''].filter(Boolean).join(' / ');
  return `${u.filesCount} · ${mb(u.filesBytes)} MB${lim ? ' (' + lim + ')' : ''}`;
}

function daysCell(u: AdminUser): string {
  if (u.role === 'admin' || u.daysLeft == null) return u.activeFrom && !u.activeTo && u.role !== 'admin' ? 'безсрочно' : '';
  if (u.daysLeft < 0) return 'изтекла';
  return u.daysLeft === 0 ? 'днес' : u.daysLeft + ' дни';
}

export function UsersTab({ openId, onOpened, onOpenActivity }: { openId: number | null; onOpened: () => void; onOpenActivity: (userId: number) => void }) {
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [editing, setEditing] = useState<AdminUser | 'new' | null>(null);
  const [newMonths, setNewMonths] = useState(12);
  const [general, setGeneral] = useState<{ enabled: boolean; maxCount: number; maxMb: number }>({ enabled: false, maxCount: 0, maxMb: 0 });
  const [mailConfigured, setMailConfigured] = useState(false);
  const [filter, setFilter] = useState<Filter>('all');
  const [sel, setSel] = useState<SelectionInfo | null>(null);
  const [importing, setImporting] = useState(false);
  const gridRef = useRef<GridHandle>(null);

  const load = useCallback(
    () =>
      adminApi
        .get<{ users: AdminUser[]; newAccountMonths: number; files: { enabled: boolean; maxCount: number; maxMb: number }; mailConfigured: boolean }>('/users')
        .then((r) => {
          setUsers(r.users);
          setNewMonths(r.newAccountMonths);
          setGeneral(r.files);
          setMailConfigured(r.mailConfigured);
        }),
    [],
  );
  useEffect(() => {
    void load();
  }, [load]);

  // opened from the dashboard ("Изисква внимание")
  useEffect(() => {
    if (openId == null || users.length === 0) return;
    const u = users.find((x) => x.id === openId);
    if (u) setEditing(u);
    onOpened();
  }, [openId, users, onOpened]);

  const counts = useMemo(() => new Map(FILTERS.map((f) => [f.key, users.filter(f.test).length])), [users]);
  const shown = useMemo(() => users.filter(FILTERS.find((f) => f.key === filter)!.test), [users, filter]);

  const rows: GridRow[] = useMemo(
    () =>
      shown.map((u) =>
        gridRow(
          u.id,
          {
            username: u.username,
            name: fullName(u),
            email: u.email,
            phone: u.phone,
            company: u.company,
            eik: u.eik,
            roleLabel: u.roleLabel,
            summary: u.summary,
            activeFrom: fmtDate(u.activeFrom),
            activeTo: fmtDate(u.activeTo) || (u.activeFrom ? 'безсрочно' : ''),
            daysLeft: daysCell(u),
            lastActivity: fmtDateTime(u.lastActivityAt ?? u.lastSeenAt),
            imports30: u.imports30,
            outputs30: u.outputs30,
            files: filesCell(u),
            denied30: u.denied30,
            sessions: u.sessions,
            source: SOURCE_LABEL[u.source] ?? u.source,
            createdAt: fmtDate(u.createdAt),
            note: u.note,
          },
          {
            activeFrom: timeKey(u.activeFrom),
            activeTo: timeKey(u.activeTo),
            daysLeft: u.daysLeft,
            lastActivity: timeKey(u.lastActivityAt ?? u.lastSeenAt),
            imports30: u.imports30,
            outputs30: u.outputs30,
            files: u.filesBytes,
            denied30: u.denied30,
            sessions: u.sessions,
            createdAt: timeKey(u.createdAt),
          },
        ),
      ),
    [shown],
  );

  const gv = useGridView(rows, COLUMNS);
  const byId = useMemo(() => new Map(users.map((u) => [u.id, u])), [users]);

  const cellBackground = useCallback(
    (row: GridRow, col: GridColumn) => {
      const u = byId.get(row.id);
      if (!u) return undefined;
      if (col.key === 'daysLeft') {
        if (u.role === 'admin' || u.daysLeft == null) return undefined;
        if (u.daysLeft < 0) return 'var(--warn-soft)';
        if (u.reminder?.kind === 'expiry') return 'var(--paid-bg)';
        return undefined;
      }
      if (col.key === 'username' && u.resetRequestedAt) return 'var(--warn-soft)';
      if (col.key !== 'summary') return undefined;
      if (u.disabled) return 'var(--surface-3)';
      if (u.state === 'browse' || u.state === 'scheduled') return 'var(--warn-soft)';
      if (u.state === 'trial' || u.state === 'ai') return 'var(--info-soft)';
      return 'var(--ok-soft)';
    },
    [byId],
  );

  const selectedIds = (): number[] => gridRef.current?.selectedRowIds() ?? sel?.rowIds ?? [];
  const nSel = sel?.rowIds.length ?? 0;

  const bulk = async (action: 'extend' | 'until' | 'block' | 'unblock', extra: { months?: number; to?: string } = {}) => {
    const ids = selectedIds();
    if (ids.length === 0) {
      await ui.info('Потребители', 'Изберете редове в таблицата (клик, Ctrl/Shift + клик).');
      return;
    }
    const names = ids.map((id) => byId.get(id)?.username).filter(Boolean);
    const what =
      action === 'extend'
        ? `Удължаване с ${extra.months === 12 ? '1 година' : extra.months + (extra.months === 1 ? ' месец' : ' месеца')}`
        : action === 'until'
          ? `„Активен до“ ${fmtDate(extra.to)}`
          : action === 'block'
            ? 'Блокиране'
            : 'Отблокиране';
    const ok = await ui.confirm({
      title: what,
      text:
        `${what} за ${ids.length} ${ids.length === 1 ? 'акаунт' : 'акаунта'}: ${names.slice(0, 8).join(', ')}${names.length > 8 ? ' …' : ''}.` +
        (action === 'extend'
          ? '\n\nТекущата активация продължава от края си; изтекла или липсваща започва от днес.'
          : action === 'until'
            ? '\n\nТекущата активация запазва началото си; изтекла или липсваща започва от днес.'
            : action === 'block'
              ? '\n\nБлокираните не могат да влизат; отворените им сесии се прекратяват.'
              : ''),
      yes: 'Продължи',
      danger: action === 'block',
      defaultNo: action === 'block',
    });
    if (!ok) return;
    const r = await adminApi.post<{ changed: number; skipped: { username: string; reason: string }[]; users: AdminUser[] }>('/users/bulk', {
      ids,
      action,
      ...extra,
    });
    setUsers(r.users);
    if (r.skipped.length > 0)
      await ui.info(
        'Потребители',
        `Променени: ${r.changed}.\n\nПропуснати:\n` + r.skipped.map((s) => `• ${s.username} — ${s.reason}`).join('\n'),
      );
    else ui.toast(`Променени: ${r.changed}.`);
  };

  const until = async () => {
    const v = await ui.prompt({ title: 'Активен до', label: 'Дата „Активен до“ (включително) за избраните — ДД.ММ.ГГГГ', value: fmtDate(todayIso(365)), ok: 'Напред' });
    if (!v) return;
    const m = /^(\d{1,2})\.(\d{1,2})\.(\d{4})$/.exec(v.trim());
    if (!m) {
      await ui.warn('Активен до', 'Въведете датата като ДД.ММ.ГГГГ, напр. 31.12.2026.');
      return;
    }
    await bulk('until', { to: `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}` });
  };

  const exportXlsx = async () => {
    const f = await adminApi.get<FilePayload>('/users/export', { busy: 'Подготовка на файла…' });
    downloadFile(f);
  };

  return (
    <div className="admin-grid-page">
      <div className="admin-toolbar wrap">
        <button className="btn primary" onClick={() => setEditing('new')}>
          <Plus /> Нов потребител
        </button>
        <div className="search">
          <Search />
          <input className="input" placeholder="Търсене…" value={gv.searchText} onChange={(e) => gv.setSearchText(e.target.value)} />
        </div>
        <div className="chip-row" role="tablist" aria-label="Филтър">
          {FILTERS.filter((f) => !f.hideEmpty || (counts.get(f.key) ?? 0) > 0 || filter === f.key).map((f) => (
            <button key={f.key} role="tab" aria-selected={filter === f.key} className={`chip ${filter === f.key ? 'on' : ''} ${f.key === 'reset' ? 'warn' : ''}`} onClick={() => setFilter(f.key)}>
              {f.label} <span className="chip-n">{counts.get(f.key) ?? 0}</span>
            </button>
          ))}
        </div>
        <div className="spacer" />
        <button className="btn" onClick={() => void exportXlsx()} title="Всички потребители в Excel">
          <FileSpreadsheet /> Excel
        </button>
        <button className="btn" onClick={() => setImporting(true)} title="Клиентите на desktop програмата от генератора на ключове (keys.db)">
          <Database /> Импорт от keys.db…
        </button>
      </div>
      <div className={`admin-bulkbar ${nSel > 0 ? 'on' : ''}`}>
        <span className="small">
          {nSel > 0 ? <b>Избрани: {nSel}</b> : 'Изберете редове (клик, Ctrl/Shift + клик), за да ги промените заедно'}
        </span>
        <span className="bulk-label">
          <CalendarPlus /> Удължи
        </span>
        {[
          [1, '+1 месец'],
          [3, '+3 месеца'],
          [6, '+6 месеца'],
          [12, '+1 година'],
        ].map(([m, label]) => (
          <button key={label} className="btn sm" disabled={nSel === 0} onClick={() => void bulk('extend', { months: m as number })}>
            {label}
          </button>
        ))}
        <button className="btn sm" disabled={nSel === 0} onClick={() => void until()}>
          До дата…
        </button>
        <span className="bulk-sep" />
        <button className="btn sm" disabled={nSel === 0} onClick={() => void bulk('block')}>
          <Lock /> Блокирай
        </button>
        <button className="btn sm" disabled={nSel === 0} onClick={() => void bulk('unblock')}>
          <Unlock /> Отблокирай
        </button>
        <span className="small muted bulk-hint">{gv.viewRows.length} от {users.length} · двоен клик — отваря потребителя</span>
      </div>
      <div className="ws-grid" style={{ padding: '0 0 10px' }}>
        <DataGrid
          ref={gridRef}
          columns={COLUMNS}
          rows={gv.viewRows}
          allRows={rows}
          view={gv.view}
          onViewChange={gv.setView}
          onSelectionChange={setSel}
          readOnly
          rowSelect
          storageKey="admin-users-2"
          cellBackground={cellBackground}
          onRowDoubleClick={(r) => {
            const u = byId.get(r.id);
            if (u) setEditing(u);
          }}
          emptyText={filter === 'all' ? 'Няма потребители.' : 'Няма потребители в този филтър.'}
        />
      </div>
      {editing && (
        <UserDialog
          user={editing === 'new' ? null : editing}
          newAccountMonths={newMonths}
          general={general}
          mailConfigured={mailConfigured}
          onClose={() => setEditing(null)}
          onSaved={(list) => {
            setUsers(list);
            setEditing(null);
          }}
          onRefresh={(list) => {
            setUsers(list);
            if (editing !== 'new') setEditing(list.find((x) => x.id === editing.id) ?? null);
          }}
          onOpenActivity={(id) => {
            setEditing(null);
            onOpenActivity(id);
          }}
        />
      )}
      {importing && (
        <DesktopKeysDialog
          mailConfigured={mailConfigured}
          onClose={() => setImporting(false)}
          onUsers={(list) => setUsers(list)}
        />
      )}
    </div>
  );
}

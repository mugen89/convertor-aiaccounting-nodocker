import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Download, FolderArchive, Info, Search, Star, StarOff, Trash2 } from 'lucide-react';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, GridColumn, GridRow } from '@/components/grid/types';
import { useGridView } from '@/modules/shared/useGrid';
import { downloadFile, moduleApi, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';

const accountApi = moduleApi('account');

interface Item {
  id: number;
  createdAt: string;
  module: string;
  moduleLabel: string;
  action: string;
  clientName: string;
  sourceFiles: string;
  fileName: string;
  size: number;
  kept: boolean;
  note: string;
}

interface Reply {
  autoCleanDays: number;
  totals: { count: number; kept: number; bytes: number };
  /** the admin's limits for this account (0 = none) */
  limits?: { maxCount: number; maxMb: number; source: 'user' | 'general' | 'none' | 'off' };
  /** files the limit removed to make room (cumulative) */
  limitRemoved?: { count: number; lastAt: string | null } | null;
  /** the last generated file did not fit (the kept files fill the limit) */
  notStored?: { at: string; fileName: string } | null;
  items: Item[];
}

const COLUMNS: GridColumn[] = [
  { key: 'kept', header: 'Запазен', kind: 'check', width: 92, toolTip: 'Запазените файлове не се трият от автоматичното почистване' },
  { key: 'createdAt', header: 'Създаден', kind: 'text', align: 'center', width: 140, readOnly: true },
  { key: 'module', header: 'Модул', kind: 'text', width: 170, readOnly: true },
  { key: 'action', header: 'Действие', kind: 'text', width: 140, readOnly: true },
  { key: 'clientName', header: 'Клиент', kind: 'text', width: 200, readOnly: true },
  { key: 'fileName', header: 'Файл', kind: 'text', width: 300, readOnly: true },
  { key: 'size', header: 'Размер', kind: 'text', align: 'right', width: 86, readOnly: true },
  { key: 'sourceFiles', header: 'Импортиран файл', kind: 'text', width: 240, readOnly: true },
  { key: 'note', header: 'Бележка', kind: 'text', width: 260, maxLength: 300 },
];

const CLEAN_OPTIONS = [
  { days: 0, label: 'никога (пазят се всички)' },
  { days: 7, label: 'след 7 дни' },
  { days: 30, label: 'след 30 дни' },
  { days: 90, label: 'след 90 дни' },
  { days: 365, label: 'след 1 година' },
];

const pad = (n: number) => String(n).padStart(2, '0');
function fmt(iso: string) {
  const d = new Date(iso);
  return `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}
function size(n: number) {
  if (n < 1024) return n + ' B';
  if (n < 1024 * 1024) return (n / 1024).toFixed(n < 10240 ? 1 : 0).replace('.', ',') + ' KB';
  return (n / 1024 / 1024).toFixed(1).replace('.', ',') + ' MB';
}

// „Моите конвертирания": every file the user generated, kept until the user
// says otherwise. Excel feel as everywhere: sort, filter, select rows; the
// „Запазен" box and the note are edited in the grid.
export default function ConversionsPage() {
  const [data, setData] = useState<Reply | null>(null);
  const [sel, setSel] = useState<SelectionInfo | null>(null);
  const gridRef = useRef<GridHandle>(null);

  const load = useCallback(() => accountApi.get<Reply>('/conversions').then(setData), []);
  useEffect(() => {
    void load();
  }, [load]);

  const rows: GridRow[] = useMemo(
    () =>
      (data?.items ?? []).map((i) => ({
        id: i.id,
        v: {
          kept: i.kept,
          createdAt: fmt(i.createdAt),
          module: i.moduleLabel,
          action: i.action,
          clientName: i.clientName,
          fileName: i.fileName,
          size: size(i.size),
          sourceFiles: i.sourceFiles,
          note: i.note,
        },
        k: { createdAt: new Date(i.createdAt).getTime(), size: i.size },
        s: [i.moduleLabel, i.action, i.clientName, i.fileName, i.sourceFiles, i.note, fmt(i.createdAt)].join(' ').toLowerCase(),
      })),
    [data],
  );
  const gv = useGridView(rows, COLUMNS);
  const byId = useMemo(() => new Map((data?.items ?? []).map((i) => [i.id, i])), [data]);

  const selected = (): number[] => gridRef.current?.selectedRowIds() ?? sel?.rowIds ?? [];

  const download = async (ids: number[]) => {
    if (ids.length === 0) {
      await ui.info('Моите конвертирания', 'Изберете файлове (редове) за изтегляне.');
      return;
    }
    if (ids.length === 1) {
      const f = await accountApi.get<FilePayload>(`/conversions/${ids[0]}/download`);
      downloadFile(f);
    } else {
      const f = await accountApi.post<FilePayload>('/conversions/zip', { ids }, { busy: 'Подготовка на архива…' });
      downloadFile(f);
    }
  };

  const keep = async (kept: boolean) => {
    const ids = selected();
    if (ids.length === 0) return;
    setData(await accountApi.post<Reply>('/conversions/keep', { ids, kept }));
    ui.toast(kept ? `Запазени: ${ids.length}` : `Махнато запазването: ${ids.length}`);
  };

  const remove = async () => {
    const ids = selected();
    if (ids.length === 0) return;
    const ok = await ui.confirm({
      title: 'Изтриване',
      text: `Изтриване на ${ids.length} ${ids.length === 1 ? 'файл' : 'файла'} от архива?\n\nТова не може да се върне.`,
      yes: 'Изтрий',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    setData(await accountApi.post<Reply>('/conversions/delete', { ids }));
  };

  const removeNotKept = async () => {
    const n = (data?.totals.count ?? 0) - (data?.totals.kept ?? 0);
    if (n === 0) {
      await ui.info('Моите конвертирания', 'Всички файлове са запазени — няма какво да се изтрие.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Изтриване на незапазените',
      text: `Изтриване на ${n} незапазени файла? Запазените (★) остават.\n\nТова не може да се върне.`,
      yes: 'Изтрий',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    setData(await accountApi.post<Reply>('/conversions/delete-not-kept', {}));
  };

  const setClean = async (days: number) => {
    if (days > 0) {
      const ok = await ui.confirm({
        title: 'Автоматично почистване',
        text: `Незапазените файлове по-стари от ${days} дни ще се изтриват автоматично (включително сега). Запазените остават. Продължаване?`,
        yes: 'Да',
        defaultNo: true,
      });
      if (!ok) return;
    }
    setData(await accountApi.put<Reply>('/conversions/settings', { days }));
  };

  // the two editable columns: the „Запазен" box and the note
  const onEdit = async (writes: CellWrite[]) => {
    let reply: Reply | null = null;
    const keepOn = writes.filter((w) => w.key === 'kept' && /^(true|1|да)$/i.test(w.value)).map((w) => w.id);
    const keepOff = writes.filter((w) => w.key === 'kept' && !/^(true|1|да)$/i.test(w.value)).map((w) => w.id);
    if (keepOn.length) reply = await accountApi.post<Reply>('/conversions/keep', { ids: keepOn, kept: true });
    if (keepOff.length) reply = await accountApi.post<Reply>('/conversions/keep', { ids: keepOff, kept: false });
    for (const w of writes.filter((x) => x.key === 'note')) reply = await accountApi.put<Reply>(`/conversions/${w.id}/note`, { note: w.value });
    if (reply) setData(reply);
  };

  const t = data?.totals;
  const lim = data?.limits;
  const n = sel?.rowIds.length ?? 0;

  return (
    <div className="ws conversions">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <FolderArchive style={{ width: 17, height: 17, color: 'var(--accent)' }} />
            Моите конвертирания
          </h1>
          <div className="sub">
            Всеки генериран файл се пази тук — Вие решавате кое да остане. Отметнете „Запазен“ за файловете, които не бива да се
            изтриват.
          </div>
        </div>
        {t && (
          <div className="conv-totals">
            <b>{t.count}</b>
            {lim && lim.maxCount > 0 ? ` от ${lim.maxCount}` : ''} файла · <b>{size(t.bytes)}</b>
            {lim && lim.maxMb > 0 ? ` от ${lim.maxMb} MB` : ''} · <b>{t.kept}</b> запазени
          </div>
        )}
      </div>
      {lim && (lim.maxCount > 0 || lim.maxMb > 0) && (
        <div className={`conv-limit ${data?.notStored ? 'full' : ''}`}>
          {data?.notStored ? (
            <>
              <AlertTriangle /> Последният файл („{data.notStored.fileName}“, {fmt(data.notStored.at)}) не е запазен тук — мястото е заето от
              файлове, отбелязани „Запазен“. Изтеглянето му не е засегнато. Освободете място: махнете „Запазен“ или изтрийте файлове.
            </>
          ) : (
            <>
              <Info /> Лимит на акаунта: {[lim.maxCount > 0 ? `${lim.maxCount} файла` : '', lim.maxMb > 0 ? `${lim.maxMb} MB` : ''].filter(Boolean).join(' и ')}.
              При запълване най-старите файлове без „Запазен“ се изтриват автоматично, за да има място за новите; запазените остават.
              {data?.limitRemoved && data.limitRemoved.count > 0 && data.limitRemoved.lastAt
                ? ` Изтрити заради лимита досега: ${data.limitRemoved.count} (последно ${fmt(data.limitRemoved.lastAt)}).`
                : ''}
            </>
          )}
        </div>
      )}

      <div className="ribbon">
        <div className="rgroup">
          <div className="ritems">
            <div className="search">
              <Search />
              <input className="input" placeholder="Търсене (клиент, файл, бележка…)" value={gv.searchText} onChange={(e) => gv.setSearchText(e.target.value)} />
            </div>
          </div>
        </div>
        <div className="rgroup">
          <div className="ritems">
            <button className="btn primary" onClick={() => void download(selected())} disabled={n === 0}>
              <Download /> Изтегли{n > 1 ? ` (${n}, .zip)` : ''}
            </button>
            <button className="btn" onClick={() => void keep(true)} disabled={n === 0} title="Маркирай избраните като запазени">
              <Star /> Запази
            </button>
            <button className="btn" onClick={() => void keep(false)} disabled={n === 0} title="Махни отметката „Запазен“">
              <StarOff /> Не пази
            </button>
            <button className="btn danger" onClick={() => void remove()} disabled={n === 0}>
              <Trash2 /> Изтрий избраните
            </button>
          </div>
        </div>
        <div className="rgroup">
          <div className="ritems">
            <button className="btn" onClick={() => void removeNotKept()}>
              Изтрий всички незапазени
            </button>
            <label className="mini-field" title="Какво става с файловете без отметка „Запазен“">
              Незапазените се трият
              <select className="select" value={data?.autoCleanDays ?? 0} onChange={(e) => void setClean(Number(e.target.value))} style={{ width: 200 }}>
                {CLEAN_OPTIONS.map((o) => (
                  <option key={o.days} value={o.days}>
                    {o.label}
                  </option>
                ))}
              </select>
            </label>
          </div>
        </div>
      </div>

      <div className="ws-grid">
        <DataGrid
          ref={gridRef}
          columns={COLUMNS}
          rows={gv.viewRows}
          allRows={rows}
          view={gv.view}
          onViewChange={gv.setView}
          onEdit={(w) => onEdit(w)}
          onSelectionChange={setSel}
          onRowDoubleClick={(r) => void download([r.id])}
          rowSelect
          storageKey="conversions"
          cellBackground={(row, col) => (col.key === 'kept' && byId.get(row.id)?.kept ? 'var(--warn-soft)' : undefined)}
          emptyText={
            data && data.totals.count === 0
              ? 'Още няма генерирани файлове. Всеки файл, който генерирате в някой модул, ще се появи тук.'
              : 'Няма файлове, които да отговарят на търсенето / филтрите.'
          }
        />
      </div>
      <div className="statusbar">
        <span>{n > 0 ? `Избрани: ${n}` : 'Двоен клик — изтегля файла · Ctrl/Shift + клик — избор на няколко'}</span>
      </div>
    </div>
  );
}

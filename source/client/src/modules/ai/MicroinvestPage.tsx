import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertTriangle, ClipboardCheck, Download, FileSpreadsheet, FolderOpen, PenLine, ScrollText, Search, TableProperties } from 'lucide-react';
import { pickFiles } from '@/components/ui';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { downloadFile, moduleApi, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import './protocolsMicro.css';

// AI Accounting към Microinvest (desktop MicroinvestHubForm):
//   Преглед…      — the AI Accounting export (.xlsx / .xlsm / .xls);
//   Работен лист  — which sheet to read (the first by default);
//   Резултат      — the name of the BIFF8 .xls download (Делта Pro reads .xls only);
//   Провери       — parse + group + validate, fill the preview and the log;
//   Конвертирай   — write the workbook (the engine's own writer) and download it.
// The preview rows ARE the file's lines: „Задай" changes „Основание" (col K)
// on the very OperationRow objects the writer emits.

export const microApi = moduleApi('microinvest');

// One stable empty list: a fresh `[]` per render would re-fire every grid
// effect that depends on the columns.
const NO_COLUMNS: GridColumn[] = [];

interface MicroState {
  fileName: string | null;
  sheets: string[];
  sheetIndex: number;
  target: string;
  status: string;
  convertEnabled: boolean;
  columns: GridColumn[];
  rows: GridRow[] | null;
}

export default function MicroinvestPage() {
  const [state, setState] = useState<MicroState | null>(null);
  const [target, setTarget] = useState('');
  const [reason, setReason] = useState('');
  const [sel, setSel] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });
  const store = useRowStore();
  const { replace, merge } = store;
  const columns = state?.columns ?? NO_COLUMNS;
  const gv = useGridView(store.rows, columns);
  const { setView, setSearchText } = gv;
  const gridRef = useRef<GridHandle>(null);

  const applyState = useCallback(
    (s: MicroState) => {
      setState(s);
      setTarget(s.target ?? '');
      if (s.rows) {
        replace(s.rows);
        setView((v) => ({ ...v, filters: {}, sort: { key: null, asc: true } }));
        setSearchText('');
        // a re-filled (or emptied) preview starts without a selection
        setSel({ rowIds: [], cells: 0, active: null, activeColumn: null });
      }
    },
    [replace, setView, setSearchText],
  );

  useEffect(() => {
    let alive = true;
    void microApi.get<MicroState>('/state').then((s) => {
      if (alive) applyState(s);
    });
    return () => {
      alive = false;
    };
  }, [applyState]);

  // ===== btnBrowse_Click =====
  const browse = async () => {
    const files = await pickFiles('.xlsx,.xlsm,.xls');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0]);
    applyState(await microApi.post<MicroState>('/file', fd, { busy: 'Качване на файла…' }));
  };

  // ===== cboSheet_SelectedIndexChanged =====
  const selectSheet = async (index: number) => {
    applyState(await microApi.post<MicroState>('/sheet', { index }));
  };

  // ===== btnTest_Click =====
  const test = async () => {
    applyState(await microApi.post<MicroState>('/test', {}, { busy: 'Проверка…' }));
    gridRef.current?.scrollToTop();
  };

  // ===== btnSetReason_Click =====
  const setReasonForSelected = async () => {
    const ids = gridRef.current?.selectedRowIds() ?? sel.rowIds;
    if (!ids.length) {
      await ui.info('Основание', 'Изберете поне един ред в прегледа.');
      return;
    }
    const value = reason.trim();
    if (value.length === 0) {
      const ok = await ui.confirm({
        title: 'Основание',
        text: `Полето е празно. Да изчистя ли «Основание» за избраните ${ids.length} реда?`,
        danger: true,
        defaultNo: true,
      });
      if (!ok) return;
    }
    const r = await microApi.post<{ rows: GridRow[] | null; status: string }>('/reason', { rowIds: ids, value });
    if (r.rows) merge(r.rows);
    setState((s) => (s ? { ...s, status: r.status } : s));
  };

  // ===== btnConvert_Click =====
  const convert = async () => {
    // The file is handed over first, then the notices („Готово" / a refusal)
    // — the desktop showed „Готово" once the file was on disk.
    const { data: r, notices } = await microApi.raw<{ state: MicroState; file?: FilePayload }>(
      'POST',
      '/convert',
      { target },
      { busy: 'Запис на файла…', keepNotices: true },
    );
    // The answer carries no rows: the preview is unchanged by a write.
    setState((s) => ({ ...r.state, columns: s?.columns ?? r.state.columns, rows: null }));
    setTarget(r.state.target ?? '');
    if (r.file) downloadFile(r.file);
    for (const n of notices) await ui.notice(n);
  };

  const saveTarget = () => {
    if (state && target !== state.target) void microApi.post('/target', { target }, { silent: true }).catch(() => undefined);
  };

  const count = sel.rowIds.length;

  return (
    <div className="ws">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
            Microinvest Разходи
          </h1>
          <div className="sub">
            OCR експорт на разходи → Excel 97-2003 (.xls) файл за Microinvest Делта Pro
            {state?.fileName ? ' · ' + state.fileName : ''}
          </div>
        </div>
      </div>

      <div className="ws-banner warn">
        <AlertTriangle /> В процес на тестване — изходът за Microinvest Делта Pro още се отработва. Проверявайте резултата преди импорт.
      </div>

      <div className="ribbon">
        <div className="rgroup">
          <div className="ritems">
            <div className={`apm-file ${state?.fileName ? '' : 'empty'}`} title={state?.fileName ?? ''}>
              <FileSpreadsheet />
              <span>{state?.fileName ?? 'Няма избран файл'}</span>
            </div>
            <button className="btn" onClick={() => void browse()} title="Изберете експортен файл от AI Accounting">
              <FolderOpen /> Преглед…
            </button>
          </div>
          <div className="rlabel">Файл</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <select
              className="select"
              style={{ width: 230 }}
              value={state && state.sheetIndex >= 0 ? state.sheetIndex : ''}
              disabled={!state?.sheets.length}
              onChange={(e) => void selectSheet(Number(e.target.value))}
            >
              {(state?.sheets ?? []).map((s, i) => (
                <option key={i} value={i}>
                  {s}
                </option>
              ))}
            </select>
          </div>
          <div className="rlabel">Работен лист</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <input
              className="input"
              style={{ width: 270 }}
              value={target}
              placeholder="Microinvest.xls"
              onChange={(e) => setTarget(e.target.value)}
              onBlur={saveTarget}
            />
            <span className="apm-hint">(Делта Pro чете само .xls — разширението се налага автоматично)</span>
          </div>
          <div className="rlabel">Резултат (.xls)</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button className="btn info apm-main" onClick={() => void test()}>
              <ClipboardCheck /> Провери
            </button>
            <button className="btn primary apm-main" disabled={!state?.convertEnabled} onClick={() => void convert()}>
              <Download /> Конвертирай
            </button>
          </div>
          <div className="rlabel">Действия</div>
        </div>
      </div>

      <div className="mi-reason">
        <span className="slabel">«Основание» за избраните редове</span>
        <input
          className="input"
          style={{ width: 360 }}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && count > 0) void setReasonForSelected();
          }}
        />
        <button className="btn primary" disabled={count === 0} onClick={() => void setReasonForSelected()}>
          <PenLine /> Задай
        </button>
        <span className="apm-hint">избрани: {count}</span>
        <div className="spacer" />
        <div className="search">
          <Search />
          <input className="input" placeholder="Търсене в прегледа" value={gv.searchText} onChange={(e) => gv.setSearchText(e.target.value)} />
        </div>
      </div>

      <div className="mi-split">
        <div className="apm-panel grid">
          <div className="ph">
            <TableProperties /> Преглед на изхода
            {store.rows.length > 0 && (
              <span className="muted" style={{ fontWeight: 500 }}>
                — {gv.narrowed ? `${gv.viewRows.length} от ${store.rows.length}` : store.rows.length} реда; щракнете ред (Shift / Ctrl за още), за да зададете „Основание“
              </span>
            )}
          </div>
          <div className="mi-gridwrap">
            {columns.length === 0 ? (
              <div className="apm-empty">
                <TableProperties />
                {state?.fileName ? 'Натиснете „Провери“, за да видите редовете за експорт.' : 'Изберете файл с „Преглед…“ и натиснете „Провери“.'}
              </div>
            ) : (
              <DataGrid
                ref={gridRef}
                columns={columns}
                rows={gv.viewRows}
                allRows={store.rows}
                view={gv.view}
                onViewChange={gv.setView}
                readOnly
                rowSelect
                onSelectionChange={setSel}
                storageKey="microinvest-preview"
                emptyText={store.rows.length ? 'Няма редове, които да отговарят на търсенето / филтрите.' : 'Няма валидни документи за експорт.'}
              />
            )}
          </div>
        </div>
        <div className="apm-panel log">
          <div className="ph">
            <ScrollText /> Дневник
          </div>
          <pre className="apm-log">{state?.status ?? ''}</pre>
        </div>
      </div>
    </div>
  );
}

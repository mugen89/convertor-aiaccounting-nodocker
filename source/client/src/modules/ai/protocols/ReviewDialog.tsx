import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Ban, CheckCircle2, ListChecks, Search, UserCheck, Wand2 } from 'lucide-react';
import { Modal } from '@/components/ui';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { ui } from '@/lib/ui';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import { GREEK_TINT, greekClass, greekTitle } from '../greek';
import { OperationsDialog } from './OperationsDialog';
import { aiProtocolsApi, useUiPending, type AiProtocolSettings, type AiProtocolWork, type OperationRule, type ReviewInfo, type ReviewView } from './types';

// Review / fix editor (desktop AiProtocolReviewForm). One протокол is one row;
// every field that reaches the file is editable in place and each edit
// re-validates the whole batch on the server:
//   red   — the cell behind an ISSUE (blocks Конвертирай)
//   amber — the cell behind a warning
//   grey  — an excluded row („Вкл." unticked — neither validated nor written)
// The „→" columns on the right are read-only: exactly what the file carries.

// 'greek' = a № whose Greek letters became Latin (../greek.ts)
const TINT: Record<string, string> = { warn: 'var(--grid-folder0)', ok: 'var(--ok-soft)', greek: GREEK_TINT };

interface Refreshed {
  rows: GridRow[];
  info: ReviewInfo;
}

export function ReviewDialog(props: {
  settings: AiProtocolSettings;
  onSettings: (s: AiProtocolSettings) => void;
  onWork: (w: AiProtocolWork) => void;
  onClose: () => void;
}) {
  const { settings } = props;
  const [columns, setColumns] = useState<GridColumn[]>([]);
  const [info, setInfo] = useState<ReviewInfo | null>(null);
  const [onlyProblems, setOnlyProblems] = useState(false);
  const [eik, setEik] = useState('');
  const [ops, setOps] = useState(false);
  const [sel, setSel] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });
  const store = useRowStore();
  const { replace } = store;
  const gridRef = useRef<GridHandle>(null);
  const eikRef = useRef<HTMLInputElement>(null);
  const settingsRef = useRef(settings);
  settingsRef.current = settings;

  const load = useCallback(async (s: AiProtocolSettings) => {
    const v = await aiProtocolsApi.post<ReviewView>('/review', { settings: s }, { busy: 'Зареждане…' });
    setColumns(v.columns);
    replace(v.rows);
    setInfo(v.info);
  }, [replace]);

  useEffect(() => {
    void load(settingsRef.current);
  }, [load]);

  const apply = useCallback((r: Refreshed) => {
    replace(r.rows);
    setInfo(r.info);
  }, [replace]);

  // FillRows' filter: an included row with no issue and no warning hides;
  // excluded rows stay visible.
  const baseRows = useMemo(() => (onlyProblems ? store.rows.filter((r) => !r.x?.clean) : store.rows), [onlyProblems, store.rows]);
  const gv = useGridView(baseRows, columns);

  const onEdit = useCallback(
    async (writes: CellWrite[], op: EditOp) => {
      const r = await aiProtocolsApi.post<Refreshed>('/review/cells', { settings: settingsRef.current, op, writes });
      apply(r);
    },
    [apply],
  );

  const selectedIds = () => gridRef.current?.selectedRowIds() ?? sel.rowIds;

  // btnSetEik_Click
  const setEikForSelected = async () => {
    const ids = selectedIds();
    if (!ids.length) {
      await ui.info('ЕИК', 'Изберете поне един ред.');
      return;
    }
    const v = eik.replace(/\|/g, '').trim();
    if (!v.length) {
      await ui.info('ЕИК', 'Въведете ЕИК / ДДС №.');
      eikRef.current?.focus();
      return;
    }
    apply(await aiProtocolsApi.post<Refreshed>('/review/eik', { settings, rowIds: ids, value: v }));
  };

  const fillEik = async () => {
    apply(await aiProtocolsApi.post<Refreshed>('/review/fill-eik', { settings }, { busy: 'Попълване…' }));
  };

  const setIncluded = async (included: boolean) => {
    const ids = selectedIds();
    if (!ids.length) return;
    apply(await aiProtocolsApi.post<Refreshed>('/review/include', { settings, rowIds: ids, included }));
  };

  // grid_CellFormatting (the red ones arrive as `inv`).
  const cellBackground = useCallback((row: GridRow, col: GridColumn) => {
    const t = row.cellTint?.[col.key];
    return t ? TINT[t] : undefined;
  }, []);
  const cellExtraClass = useCallback(
    (row: GridRow, col: GridColumn) => [row.x?.excluded ? 'aip-excluded' : '', greekClass(row, col) ?? ''].join(' ').trim() || undefined,
    [],
  );

  // ShowIssues — for the current row.
  const details = (sel.active?.x?.details as string[] | undefined) ?? [];

  const close = () => props.onClose();
  // Esc belongs to the dialog on top (the operations editor, a notice).
  const uiPending = useUiPending();
  const topmost = !ops && !uiPending;

  return (
    <Modal
      title="Счетоводство Плюс — Протоколи: преглед и поправка"
      onClose={topmost ? close : undefined}
      width="min(1760px, 97vw)"
      height="92vh"
      flush
      footer={
        <>
          <span className="small muted">✎ редакция в клетка · Ctrl+V в избраните · Del изчиства · щракване върху „Вкл.“ включва / изключва</span>
          <div className="spacer" />
          <button className="btn primary lg" onClick={close}>
            <CheckCircle2 /> Готово
          </button>
        </>
      }
    >
      <div className="aip-rv-top">
        <div className="row wrap" style={{ gap: 12 }}>
          <div className={`aip-rv-info ${info?.bad ? 'bad' : 'good'}`}>{info?.text ?? ''}</div>
          <div className="spacer" />
          <label className="check">
            <input type="checkbox" checked={onlyProblems} onChange={(e) => setOnlyProblems(e.target.checked)} />
            Само редове с проблеми / предупреждения
          </label>
          <div className="search">
            <Search />
            <input className="input" style={{ height: 28 }} placeholder="Търсене" value={gv.searchText} onChange={(e) => gv.setSearchText(e.target.value)} />
          </div>
        </div>
        <div className="row wrap" style={{ gap: 8 }}>
          <div className="apm-inline">
            <label htmlFor="aip-eik">ЕИК / ДДС № за избраните редове:</label>
            <input
              id="aip-eik"
              ref={eikRef}
              className="input sm"
              style={{ width: 160 }}
              value={eik}
              onChange={(e) => setEik(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') void setEikForSelected();
              }}
            />
            <button className="btn sm" onClick={() => void setEikForSelected()}>
              <UserCheck /> Запиши ЕИК
            </button>
          </div>
          <button className="btn sm" onClick={() => void fillEik()}>
            <Wand2 /> Попълни ЕИК по контрагент
          </button>
          <span className="sep-v" />
          <button className="btn sm" onClick={() => void setIncluded(false)}>
            <Ban /> Изключи избраните
          </button>
          <button className="btn sm" onClick={() => void setIncluded(true)}>
            <CheckCircle2 /> Включи избраните
          </button>
          <span className="sep-v" />
          <button className="btn sm" onClick={() => setOps(true)}>
            <ListChecks /> Операции по дневници…
          </button>
        </div>
      </div>
      <div className="aip-rv-grid">
        <DataGrid
          ref={gridRef}
          columns={columns}
          rows={gv.viewRows}
          allRows={baseRows}
          view={gv.view}
          onViewChange={gv.setView}
          cellBackground={cellBackground}
          cellExtraClass={cellExtraClass}
          cellTitle={greekTitle}
          onEdit={onEdit}
          onSelectionChange={setSel}
          storageKey="ai-protocols-review"
          emptyText={onlyProblems ? 'Няма редове с проблеми или предупреждения.' : 'Няма редове.'}
        />
      </div>
      <div className="aip-rv-issues">
        {details.map((line, i) => (
          <div
            key={i}
            className={`ln ${i === 0 ? 'head' : line.startsWith('⛔') ? 'issue' : line.startsWith('⚠') ? 'warn' : line.startsWith('✔') ? 'ok' : ''}`}
          >
            {line}
          </div>
        ))}
        {details.length === 0 && <span className="muted">Изберете ред, за да видите проблемите му.</span>}
      </div>

      {ops && (
        <OperationsDialog
          settings={settings}
          onClose={() => setOps(false)}
          onSaved={(rules: OperationRule[], work: AiProtocolWork) => {
            // btnOperations_Click: saved; re-validated; the review repaints.
            const next = { ...settings, operationRules: rules };
            props.onSettings(next);
            props.onWork(work);
            setOps(false);
            void load(next);
          }}
        />
      )}
    </Modal>
  );
}

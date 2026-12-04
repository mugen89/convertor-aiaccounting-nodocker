import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ArrowLeft, Check, Eraser, Search } from 'lucide-react';
import { DataGrid, type SelectionInfo } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { useGridView } from '@/modules/shared/useGrid';
import { GREEK_TINT, greekClass, greekTitle, isGreekCell } from '../greek';
import { PositionsDialog } from './PositionsDialog';
import { autoWidths, type LaneApi, type LaneConfig, type LaneState, type OpsData, type PositionsData } from './laneApi';

const NO_ROWS: GridRow[] = [];
const NO_COLS: GridColumn[] = [];

// The operation-NAME editor — AiAccountingOperationsForm / AiPurchaseOperationsForm.
// One row per document; the name typed here overrides ONLY the Row 3 VidStock
// string (never the operation code), output-only, and survives every recompute.
// Search, sort and multi-select as on the desktop; double-click → positions.
export function OpsEditor({ cfg, api, onClose }: { cfg: LaneConfig; api: LaneApi; onClose: (s: LaneState | null) => void }) {
  const [data, setData] = useState<OpsData | null>(null);
  const [rows, setRows] = useState<GridRow[]>(NO_ROWS);
  const [selIds, setSelIds] = useState<number[]>([]);
  const [name, setName] = useState('');
  const [positions, setPositions] = useState<PositionsData | null>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  const columns = data?.columns ?? NO_COLS;
  const gv = useGridView(rows, columns);
  const widths = useMemo(() => autoWidths(columns, rows, 360), [columns, rows]);
  const widthFor = useCallback((c: GridColumn) => widths[c.key], [widths]);
  const changedTint = useCallback(
    (row: GridRow, col: GridColumn) => (isGreekCell(row, col) ? GREEK_TINT : row.x?.changed ? 'var(--warn-soft)' : undefined),
    [],
  );

  useEffect(() => {
    let alive = true;
    api
      .ops()
      .then((d) => {
        if (!alive) return;
        setData(d);
        setRows(d.rows);
      })
      .catch(() => onClose(null));
    return () => {
      alive = false;
    };
  }, [api, onClose]);

  const busy = useRef(false);
  const run = useCallback(async (fn: () => Promise<void>) => {
    if (busy.current) return;
    busy.current = true;
    try {
      await fn();
    } catch {
      /* shown */
    } finally {
      busy.current = false;
    }
  }, []);

  const take = (d: OpsData) => {
    setData(d);
    setRows(d.rows);
    if (d.name !== null && d.name !== undefined) setName(d.name);
  };

  // btnApply_Click / btnRevert_Click
  const apply = () =>
    run(async () => {
      if (data) take(await api.applyName(data.seq, selIds, name));
    });
  const revert = () =>
    run(async () => {
      if (data) take(await api.revertName(data.seq, selIds));
    });
  const close = () => run(async () => onClose(await api.opsClose()));

  const openPositions = (row: GridRow) =>
    run(async () => {
      if (data) setPositions(await api.positions(data.seq, row.id));
    });

  const onSelection = useCallback((info: SelectionInfo) => setSelIds(info.rowIds), []);

  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'f' && !positions) {
        e.preventDefault();
        searchRef.current?.focus();
        searchRef.current?.select();
      }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [positions]);

  const changes = data?.changes;

  return (
    <div className="ws ail">
      <div className="ws-head ail-fixhead">
        <button className="btn primary" onClick={() => void close()}>
          <ArrowLeft /> Затвори
        </button>
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
            {data?.title ?? 'Имена на операции'}
          </h1>
          <div className="sub">{data?.client ?? '—'}</div>
        </div>
        <div className="search">
          <Search />
          <input
            ref={searchRef}
            className="input"
            placeholder="Търсене (Ctrl+F)"
            value={gv.searchText}
            onChange={(e) => gv.setSearchText(e.target.value)}
          />
        </div>
      </div>

      <div className="ail-namebar">
        <span className="ail-ops-l">{data?.nameLabel ?? 'Ново име на операция:'}</span>
        <input
          className="input"
          style={{ width: 340 }}
          value={name}
          maxLength={data?.maxLength ?? 30}
          onChange={(e) => setName(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') void apply();
          }}
          placeholder={`до ${data?.maxLength ?? 30} знака`}
        />
        <span className="ail-count muted">{name.length}/{data?.maxLength ?? 30}</span>
        <button className="btn primary" disabled={selIds.length === 0} onClick={() => void apply()}>
          <Check /> Приложи към избраните{selIds.length > 1 ? ` (${selIds.length})` : ''}
        </button>
        <button className="btn" disabled={selIds.length === 0} onClick={() => void revert()}>
          <Eraser /> Изчисти промяната
        </button>
        <span className="ail-hint">{data?.hint}</span>
      </div>

      <div className="ws-grid">
        <DataGrid
          columns={columns}
          rows={gv.viewRows}
          allRows={rows}
          view={gv.view}
          onViewChange={gv.setView}
          readOnly
          rowSelect
          cellBackground={changedTint}
          cellExtraClass={greekClass}
          cellTitle={greekTitle}
          onSelectionChange={onSelection}
          onRowDoubleClick={(r) => void openPositions(r)}
          storageKey={cfg.storage + '.ops'}
          widthFor={widthFor}
          emptyText={gv.narrowed ? 'Няма документи, които да отговарят на търсенето.' : 'Няма документи.'}
        />
      </div>

      <div className="ail-changes">
        <b>{changes?.title ?? 'Промени (0):'}</b>
        <div className={`ail-changes-text ${changes?.count ? '' : 'muted'}`}>{changes?.text ?? ''}</div>
      </div>

      <div className="statusbar">
        <span>
          Документи: {gv.narrowed ? `${gv.viewRows.length} от ${rows.length}` : rows.length}
        </span>
        <span className="sep" />
        <span>Избрани: {selIds.length}</span>
        <div className="spacer" />
        <span className="muted">Променя се само името (ред 3 — дневник), кодът на операцията остава</span>
      </div>

      {positions && <PositionsDialog data={positions} storageKey={cfg.storage + '.pos'} onClose={() => setPositions(null)} />}
    </div>
  );
}

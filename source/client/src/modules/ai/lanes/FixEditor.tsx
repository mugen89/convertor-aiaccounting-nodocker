import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, ArrowLeft, CheckCircle2, CheckSquare, Filter, PaintBucket, Save, Sigma } from 'lucide-react';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { ui } from '@/lib/ui';
import { useGridView } from '@/modules/shared/useGrid';
import { GREEK_CLASS, GREEK_TINT, greekClass, greekTitle, isGreekCell } from '../greek';
import {
  autoWidths,
  isConfirm,
  type ClientLabel,
  type DetailData,
  type EditorReply,
  type FixData,
  type LaneApi,
  type LaneConfig,
  type LaneState,
  type OpsFields,
  type SubtotalButton,
} from './laneApi';

const NO_ROWS: GridRow[] = [];
const NO_COLS: GridColumn[] = [];
const EMPTY_FIELDS: OpsFields = { code: '', name: '', cashCode: '', cashName: '', folder: '' };
const SPLIT_KEY = 'scheti.ai.fix.split';

// The fix-issues editor — AiAccountingSalesForm / AiPurchaseReviewForm.
//
// Upper pane: the operation setter for the SELECTED documents and the documents
// grid (issue rows tinted). Lower pane: every line of the current document with
// every output-feeding column, editable; missing critical cells red, duplicate
// keys orange, the accounting-date / к.22+ cells amber. Every edit goes to the
// server, which writes the line (SetRawCell), recomputes the document and
// re-validates the whole batch — exactly the desktop's RecomputeRevalidateRefresh.
export function FixEditor({ cfg, api, onClose }: { cfg: LaneConfig; api: LaneApi; onClose: (s: LaneState | null) => void }) {
  const [data, setData] = useState<FixData | null>(null);
  const [rows, setRows] = useState<GridRow[]>(NO_ROWS);
  const [columns, setColumns] = useState<GridColumn[]>(NO_COLS);
  const [masterWidths, setMasterWidths] = useState<Record<string, number>>({});
  const [client, setClient] = useState<ClientLabel | null>(null);
  const [subtotal, setSubtotal] = useState<SubtotalButton | null>(null);
  const [detail, setDetail] = useState<DetailData | null>(null);
  const [detailWidths, setDetailWidths] = useState<Record<string, number>>({});
  const [currentId, setCurrentId] = useState<number | null>(null);
  const [selIds, setSelIds] = useState<number[]>([]);
  const [fields, setFields] = useState<OpsFields>(EMPTY_FIELDS);
  const [message, setMessage] = useState<string | null>(null);
  const [onlyIssues, setOnlyIssues] = useState<Set<number> | null>(null);
  const [lineActive, setLineActive] = useState<{ row: GridRow | null; col: GridColumn | null }>({ row: null, col: null });
  const [topH, setTopH] = useState<number>(() => {
    try {
      return Number(localStorage.getItem(SPLIT_KEY)) || 0;
    } catch {
      return 0;
    }
  });

  const masterRef = useRef<GridHandle>(null);
  const splitRef = useRef<HTMLDivElement>(null);
  const currentRef = useRef<number | null>(null);
  currentRef.current = currentId;
  const followSelection = useRef(true);
  const seq = data?.seq ?? 0;

  // The documents grid's columns, sized when they come: with the editor, and
  // when an edit brings others (purchases: the rate's, 2026-12-15).
  const columnsRef = useRef<GridColumn[]>(NO_COLS);
  const takeColumns = useCallback((next: GridColumn[], forRows: GridRow[]) => {
    const keys = (list: GridColumn[]) => list.map((c) => c.key).join();
    if (keys(next) === keys(columnsRef.current)) return;
    columnsRef.current = next;
    setColumns(next);
    setMasterWidths(autoWidths(next, forRows));
  }, []);

  // ===== load (the constructor's Bind: first document selected) =====
  useEffect(() => {
    let alive = true;
    api
      .fix()
      .then((d) => {
        if (!alive) return;
        setData(d);
        takeColumns(d.columns, d.rows);
        setRows(d.rows);
        setClient(d.client);
        setSubtotal(d.subtotal);
        setCurrentId(d.rows[0]?.id ?? null);
      })
      .catch(() => onClose(null));
    return () => {
      alive = false;
    };
  }, [api, onClose, takeColumns]);

  // ===== detail of the current document (ShowDetail) =====
  const reqSeq = useRef(0);
  useEffect(() => {
    if (currentId == null || !data) return;
    const my = ++reqSeq.current;
    const t = window.setTimeout(() => {
      api
        .detail(data.seq, currentId)
        .then((d) => {
          if (my !== reqSeq.current) return;
          setDetail(d);
          setFields(d.ops); // SyncOperationFields
          setDetailWidths(autoWidths(data.detailColumns, d.rows, 260)); // sized once per document
        })
        .catch(() => {
          /* shown */
        });
    }, 50);
    return () => window.clearTimeout(t);
  }, [currentId, data, api]);

  const applyReply = useCallback((r: EditorReply & { applied?: boolean }) => {
    if (r.columns) takeColumns(r.columns, r.rows);
    setRows(r.rows);
    setClient(r.client);
    setSubtotal(r.subtotal);
    if (r.detail && r.detail.id === currentRef.current) setDetail(r.detail);
    setMessage(r.message ?? null);
    if (r.fields) setFields(r.fields);
    else if (r.applied && r.detail) setFields(r.detail.ops);
  }, [takeColumns]);

  const busy = useRef(false);
  const run = useCallback(async (fn: () => Promise<void>) => {
    if (busy.current) return;
    busy.current = true;
    try {
      await fn();
    } catch {
      /* the api layer showed it */
    } finally {
      busy.current = false;
    }
  }, []);

  // ===== master grid =====
  const masterRows = useMemo(() => (onlyIssues ? rows.filter((r) => onlyIssues.has(r.id)) : rows), [rows, onlyIssues]);
  const gv = useGridView(masterRows, columns);
  const masterWidthFor = useCallback((c: GridColumn) => masterWidths[c.key], [masterWidths]);
  const masterTint = useCallback(
    (row: GridRow, col: GridColumn) => (isGreekCell(row, col) ? GREEK_TINT : row.x?.issues ? 'var(--danger-soft)' : undefined),
    [],
  );

  const onMasterSelection = useCallback((info: SelectionInfo) => {
    setSelIds(info.rowIds);
    if (!followSelection.current) return;
    const id = info.active?.id;
    if (id != null) setCurrentId((prev) => (prev === id ? prev : id));
  }, []);

  // Any click or key in the documents grid makes it drive the detail again
  // („Избери всички" pauses that, so the current document stays put).
  const resumeFollow = () => {
    followSelection.current = true;
  };

  const selectAll = () => {
    followSelection.current = false;
    masterRef.current?.selectAll();
  };

  const toggleOnlyIssues = () => {
    resumeFollow();
    setOnlyIssues((cur) => (cur ? null : new Set(rows.filter((r) => r.x?.issues).map((r) => r.id))));
  };

  // ===== detail grid =====
  const detailColumns = data?.detailColumns ?? NO_COLS;
  const detailRows = detail?.rows ?? NO_ROWS;
  const detailWidthFor = useCallback((c: GridColumn) => detailWidths[c.key], [detailWidths]);
  const detailTint = useCallback((row: GridRow, col: GridColumn) => {
    const t = row.cellTint?.[col.key];
    if (t === 'dup') return 'var(--grid-folder0)';
    if (t === 'viol') return 'var(--warn-soft)';
    if (t === 'greek') return GREEK_TINT;
    return undefined;
  }, []);
  const detailClass = useCallback((row: GridRow, col: GridColumn) => {
    const t = row.cellTint?.[col.key];
    return t === 'viol' ? 'ail-viol' : t === 'greek' ? GREEK_CLASS : undefined;
  }, []);

  const onDetailEdit = useCallback(
    async (writes: CellWrite[], op: EditOp) => {
      const doc = currentRef.current;
      if (doc == null || writes.length === 0) return;
      try {
        applyReply(await api.cells({ seq, doc, op, writes }));
      } catch {
        /* shown */
      }
    },
    [api, seq, applyReply],
  );

  const onLineSelection = useCallback((info: SelectionInfo) => {
    setLineActive({ row: info.active, col: info.activeColumn });
  }, []);

  // FlashFillColumn — the clicked cell's value down the whole column, only on a
  // column that has coloured cells (the server checks).
  const flash = (rowId: number, key: string) =>
    run(async () => {
      const doc = currentRef.current;
      if (doc == null) return;
      applyReply(await api.flash({ seq, doc, row: rowId, key }));
    });

  // Double RIGHT-click on a line cell (dgvLines_CellMouseDown).
  const rc = useRef<{ row: number; key: string; t: number } | null>(null);
  const onLinesMouseDown = (e: React.MouseEvent) => {
    if (e.button !== 2) return;
    const cell = (e.target as HTMLElement).closest('.dg-cell') as HTMLElement | null;
    const rowEl = cell?.closest('.dg-row') as HTMLElement | null;
    if (!cell || !rowEl) return;
    const cells = Array.from(rowEl.children).filter((c) => c.classList.contains('dg-cell'));
    const ci = cells.indexOf(cell);
    const ri = Number(rowEl.querySelector('.dg-gut')?.textContent ?? '0') - 1;
    const row = detailRows[ri];
    const col = detailColumns[ci];
    if (!row || !col) return;
    const now = Date.now();
    const prev = rc.current;
    if (prev && prev.row === row.id && prev.key === col.key && now - prev.t <= 500) {
      rc.current = null;
      void flash(row.id, col.key);
    } else {
      rc.current = { row: row.id, key: col.key, t: now };
    }
  };

  // ===== operation setter (btnApplyOps_Click) =====
  const applyOps = () =>
    run(async () => {
      if (!data) return;
      const r = await api.applyOps({
        seq,
        current: currentRef.current ?? 0,
        docIds: selIds,
        code: fields.code,
        name: fields.name,
        cashCode: fields.cashCode,
        cashName: fields.cashName,
        folder: fields.folder,
      });
      applyReply(r);
    });

  // ===== к.9 / к.10 без к.22–24 =====
  const doSubtotal = () =>
    run(async () => {
      const first = await api.fixSubtotal(seq, currentRef.current, false);
      if (isConfirm(first)) {
        const yes = await ui.confirm({ title: first.title, text: first.message, yes: 'Да', no: 'Не' });
        if (!yes) return;
        const r = await api.fixSubtotal(seq, currentRef.current, true);
        if (!isConfirm(r)) applyReply(r);
      } else {
        applyReply(first);
      }
    });

  const done = () =>
    run(async () => {
      onClose(await api.fixClose());
    });

  // ===== resizable split (the desktop's SplitContainer) =====
  const startDrag = (e: React.MouseEvent) => {
    e.preventDefault();
    const box = splitRef.current?.getBoundingClientRect();
    if (!box) return;
    const startY = e.clientY;
    const startH = topH || Math.round(box.height * 0.42);
    const move = (ev: MouseEvent) => {
      const h = Math.max(150, Math.min(box.height - 220, startH + ev.clientY - startY));
      setTopH(h);
    };
    const up = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      setTopH((h) => {
        try {
          localStorage.setItem(SPLIT_KEY, String(h));
        } catch {
          /* not persisted */
        }
        return h;
      });
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  };

  const n = selIds.length;
  const applyCaption = n > 1 ? `Запиши в избраните (${n})` : 'Запиши в избрания документ';
  const maxName = data?.opNameMax ?? 30;
  const setField = (k: keyof OpsFields) => (e: React.ChangeEvent<HTMLInputElement>) => setFields((f) => ({ ...f, [k]: e.target.value }));
  const canFill = !!lineActive.row && !!lineActive.col;

  return (
    <div className="ws ail">
      <div className="ws-head ail-fixhead">
        <button className="btn primary" onClick={() => void done()} title="Затваря редактора и обновява проверката">
          <ArrowLeft /> Готово
        </button>
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
            {data?.title ?? 'Счетоводство Плюс'}
          </h1>
          <div className="sub">
            {client ? (
              <>
                <b>{client.name}</b> · ЕИК: {client.eik} · {client.docs} документа
                {client.issues > 0 ? (
                  <span className="ail-sub-bad"> · {client.issues} с проблеми</span>
                ) : (
                  <span className="ail-sub-ok"> · всички са без проблеми</span>
                )}
              </>
            ) : (
              '—'
            )}
            {data ? <span className="muted"> · {data.fileLabel}</span> : null}
          </div>
        </div>
        {data?.subtotalVisible && (
          <button
            className={`btn ${subtotal?.enabled ? 'warn' : ''}`}
            disabled={!subtotal?.enabled}
            onClick={() => void doSubtotal()}
            title="к.9 = к.11…к.21 и к.10 = к.12+15+18 — основите в к.22 / к.23 / к.24 не влизат в тях"
          >
            <Sigma /> {subtotal?.caption ?? 'к.9 / к.10 без к.22–24'}
          </button>
        )}
      </div>

      <div className="ail-ops">
        <span className="ail-ops-l">Основна операция — код:</span>
        <input className="input sm" style={{ width: 90 }} value={fields.code} onChange={setField('code')} />
        <span className="ail-ops-l2">име:</span>
        <input className="input sm" style={{ width: 250 }} value={fields.name} maxLength={maxName} onChange={setField('name')} title={`До ${maxName} знака`} />
        <button className="btn sm primary" disabled={n === 0} onClick={() => void applyOps()} title="Записва всяко попълнено поле във всички редове на избраните документи">
          <Save /> {applyCaption}
        </button>
        <button className="btn sm" onClick={selectAll} title="Избира всички документи (или Ctrl+A в таблицата)">
          <CheckSquare /> Избери всички
        </button>

        <span className="ail-ops-l ail-row2">Операция в брой — код:</span>
        <input className="input sm" style={{ width: 90 }} value={fields.cashCode} onChange={setField('cashCode')} />
        <span className="ail-ops-l2">име:</span>
        <input className="input sm" style={{ width: 250 }} value={fields.cashName} onChange={setField('cashName')} />
        <span className="ail-ops-folder">
          Папка:
          <input className="input sm" style={{ width: 80 }} value={fields.folder} onChange={setField('folder')} />
        </span>
        <span className="ail-hint">{data?.cashHint}</span>
      </div>

      <div className="ail-split" ref={splitRef}>
        <div className="ail-pane" style={topH ? { flex: `0 0 ${topH}px` } : { flex: '0 0 42%' }}>
          <div className="ail-panehead">
            <b>Документи</b>
            <span className="muted">{gv.narrowed || onlyIssues ? `${gv.viewRows.length} от ${rows.length}` : rows.length}</span>
            <button className={`toggle sm ${onlyIssues ? 'on' : ''}`} onClick={toggleOnlyIssues} title="Показва само документите, които имаха проблеми при натискането">
              <AlertTriangle /> Само проблемните
            </button>
            {gv.filterActive && (
              <button className="btn ghost sm" onClick={gv.clearFilters}>
                <Filter /> Изчисти филтрите
              </button>
            )}
            <div className="spacer" />
            <span className="muted small">Ctrl / Shift + щракване — няколко документа</span>
          </div>
          <div className="ail-gridwrap" onMouseDownCapture={resumeFollow} onKeyDownCapture={resumeFollow}>
            <DataGrid
              ref={masterRef}
              columns={columns}
              rows={gv.viewRows}
              allRows={masterRows}
              view={gv.view}
              onViewChange={gv.setView}
              readOnly
              rowSelect
              cellBackground={masterTint}
              cellExtraClass={greekClass}
              cellTitle={greekTitle}
              onSelectionChange={onMasterSelection}
              storageKey={cfg.storage + '.fixdocs'}
              widthFor={masterWidthFor}
              emptyText="Няма документи."
            />
          </div>
        </div>

        <div className="ail-handle" onMouseDown={startDrag} title="Плъзнете, за да промените размера" />

        <div className="ail-pane grow">
          <div className="ail-panehead">
            {detail ? (
              <b className={detail.hasIssues ? 'ail-bad' : 'ail-good'}>
                {detail.hasIssues ? <AlertTriangle /> : <CheckCircle2 />} {detail.header}
              </b>
            ) : (
              <b className="muted">Изберете документ за детайли</b>
            )}
            <span className="ail-hint">{detail?.hint}</span>
            <div className="spacer" />
            <span className="ail-legend">
              <i className="lg-miss" /> липсва
              <i className="lg-dup" /> дубликат
              <i className="lg-viol" /> дан. период / к.22–24 / валута
              <i className="lg-greek" /> гръцки букви → латински
            </span>
            <button
              className="btn sm"
              disabled={!canFill}
              onClick={() => lineActive.row && lineActive.col && void flash(lineActive.row.id, lineActive.col.key)}
              title="Попълва стойността на активната клетка в цялата колона (двоен десен бутон върху клетката). Само за колони с оцветени клетки."
            >
              <PaintBucket /> Попълни колоната
            </button>
          </div>
          <div className="ail-gridwrap" onMouseDown={onLinesMouseDown} onContextMenu={(e) => e.preventDefault()}>
            <DataGrid
              columns={detailColumns}
              rows={detailRows}
              cellBackground={detailTint}
              cellExtraClass={detailClass}
              cellTitle={greekTitle}
              onEdit={onDetailEdit}
              onSelectionChange={onLineSelection}
              storageKey={cfg.storage + '.lines'}
              widthFor={detailWidthFor}
              emptyText="Няма редове."
            />
          </div>
          <div className={`ail-issues ${detail?.hasIssues ? 'bad' : ''}`}>{detail?.issues ?? ''}</div>
        </div>
      </div>

      <div className="statusbar">
        {message ? (
          <span className="st warn">
            <AlertTriangle /> {message}
          </span>
        ) : client && client.issues > 0 ? (
          <span className="st bad">
            <AlertTriangle /> Документи с проблеми: {client.issues} от {client.docs}
          </span>
        ) : (
          <span className="st ok">
            <CheckCircle2 /> Всички документи са без проблеми — „Готово“ и после „Конвертирай“.
          </span>
        )}
        <span className="sep" />
        <span>Избрани документи: {n}</span>
        <div className="spacer" />
        <span className="muted">Промените влизат веднага в изходния файл · Ctrl+V поставя в маркираните клетки</span>
      </div>
    </div>
  );
}

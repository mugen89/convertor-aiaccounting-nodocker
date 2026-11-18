import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ListPlus, Plus, Trash2 } from 'lucide-react';
import { Modal } from '@/components/ui';
import { DataGrid, type GridHandle } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { ui } from '@/lib/ui';
import { aiProtocolsApi, useUiPending, type AiProtocolSettings, type AiProtocolWork, type OperationRule, type OperationsUsage } from './types';

// „Операции по дневници" (desktop AiProtocolOperationsForm). Works on a COPY;
// ОК sends it to the server, which runs the same checks, replaces the rule
// table, saves the settings and re-validates a tested batch. Отказ leaves the
// launcher's table untouched.

const CAPTION = 'Операции по дневници — Счетоводство Плюс Протоколи';

interface EditRow {
  uid: number;
  pok: string; // display value — the „—" choice or a cell key
  prod: string;
  code: string;
  nameSales: string;
  namePurch: string;
}

let uidSeq = 1;

export function OperationsDialog(props: {
  settings: AiProtocolSettings;
  onClose: () => void;
  onSaved: (rules: OperationRule[], work: AiProtocolWork) => void;
}) {
  const [usage, setUsage] = useState<OperationsUsage | null>(null);
  const [rows, setRows] = useState<EditRow[]>([]);
  const [selCount, setSelCount] = useState(0);
  const gridRef = useRef<GridHandle>(null);

  // AddRow for every rule of the caller's list (a copy).
  useEffect(() => {
    let alive = true;
    void aiProtocolsApi.get<OperationsUsage>('/operations').then((u) => {
      if (!alive) return;
      setUsage(u);
      setRows(
        props.settings.operationRules.map((r) => ({
          uid: uidSeq++,
          pok: r.pokCells ? r.pokCells : u.noPok,
          prod: r.prodCells ?? '',
          code: r.operationCode ?? '',
          nameSales: r.nameSales ?? '',
          namePurch: r.namePurchases ?? '',
        })),
      );
    });
    return () => {
      alive = false;
    };
    // the dialog edits a snapshot taken when it opened
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const noPok = usage?.noPok ?? '— (без дн. покупки)';

  // Cell(row, col) — the „—" choice is no POK row; pipes are dropped.
  const cell = useCallback((v: string, pok = false) => {
    if (pok && v === noPok) return '';
    return (v ?? '').replace(/\|/g, '').trim();
  }, [noPok]);
  const keyOf = useCallback((r: EditRow) => cell(r.pok, true) + '|' + cell(r.prod), [cell]);

  const used = usage?.used ?? null;

  const columns = useMemo<GridColumn[]>(() => {
    if (!usage) return [];
    const cols: GridColumn[] = [
      { key: 'pok', header: 'Дневник покупки (L)', kind: 'combo', width: 172, options: [usage.noPok, ...usage.pokCells] },
      { key: 'prod', header: 'Дневник продажби (S)', kind: 'combo', width: 154, options: usage.prodCells },
      { key: 'code', header: 'Код операция', kind: 'text', width: 112, maxLength: usage.codeMaxLength },
      { key: 'nameSales', header: 'Име дн. продажби', kind: 'text', width: 232, maxLength: usage.nameMaxLength },
      { key: 'namePurch', header: 'Име дн. покупки', kind: 'text', width: 232, maxLength: usage.nameMaxLength },
    ];
    if (used) cols.push({ key: 'used', header: 'Протоколи във файла', kind: 'text', width: 104, readOnly: true, align: 'right' });
    return cols;
  }, [usage, used]);

  // grid_CellFormatting — duplicate pairs and a missing продажби cell red,
  // blank required fields amber.
  const gridRows = useMemo<GridRow[]>(() => {
    const counts = new Map<string, number>();
    for (const r of rows) counts.set(keyOf(r), (counts.get(keyOf(r)) ?? 0) + 1);
    return rows.map((r) => {
      const inv: string[] = [];
      const tint: Record<string, string> = {};
      const k = keyOf(r);
      if ((counts.get(k) ?? 0) > 1) inv.push('pok', 'prod');
      else if (cell(r.prod).length === 0) inv.push('prod');
      if (cell(r.code).length === 0) tint.code = 'warn';
      if (cell(r.nameSales).length === 0) tint.nameSales = 'warn';
      if (cell(r.pok, true).length > 0 && cell(r.namePurch).length === 0) tint.namePurch = 'warn';
      const n = used ? used[k] ?? 0 : 0;
      return {
        id: r.uid,
        v: { pok: r.pok, prod: r.prod, code: r.code, nameSales: r.nameSales, namePurch: r.namePurch, used: n > 0 ? String(n) : '' },
        inv: inv.length ? inv : null,
        cellTint: tint,
      };
    });
  }, [rows, keyOf, cell, used]);

  // MissingPairs — the file's pairs no row covers yet.
  const missing = useMemo(() => {
    if (!used) return [] as string[];
    const have = new Set(rows.map(keyOf));
    return Object.keys(used).filter((k) => !have.has(k));
  }, [used, rows, keyOf]);

  const onEdit = useCallback(
    (writes: CellWrite[], op: EditOp) => {
      if (!usage) return;
      const max: Record<string, number> = { code: usage.codeMaxLength, nameSales: usage.nameMaxLength, namePurch: usage.nameMaxLength };
      const pokItems = new Set([usage.noPok, ...usage.pokCells]);
      const prodItems = new Set(usage.prodCells);
      const byId = new Map<number, Partial<EditRow>>();
      for (const w of writes) {
        const patch = byId.get(w.id) ?? {};
        if (w.key === 'pok' || w.key === 'prod') {
          // a combo takes only a value it offers; Delete leaves it as is
          if (op === 'clear' || op === 'cut') continue;
          if (!(w.key === 'pok' ? pokItems : prodItems).has(w.value)) continue;
          patch[w.key] = w.value;
        } else if (w.key in max) {
          const v = op === 'clear' || op === 'cut' ? '' : w.value.slice(0, max[w.key]);
          (patch as Record<string, string>)[w.key] = v;
        } else continue;
        byId.set(w.id, patch);
      }
      if (byId.size === 0) return;
      setRows((prev) => prev.map((r) => (byId.has(r.uid) ? { ...r, ...byId.get(r.uid) } : r)));
    },
    [usage],
  );

  const addRow = () => setRows((prev) => [...prev, { uid: uidSeq++, pok: '10,11', prod: '14,15', code: '', nameSales: '', namePurch: '' }]);

  const deleteSelected = async () => {
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!ids.length) return;
    const ok = await ui.confirm({ title: 'Операции по дневници', text: `Да изтрия ли ${ids.length} ред(а)?`, danger: true, defaultNo: true });
    if (!ok) return;
    const set = new Set(ids);
    setRows((prev) => prev.filter((r) => !set.has(r.uid)));
  };

  const addMissing = () => {
    if (!missing.length) return;
    setRows((prev) => [
      ...prev,
      ...missing.map((key) => {
        const [pok, prod] = key.split('|');
        return { uid: uidSeq++, pok: pok ? pok : noPok, prod, code: '', nameSales: '', namePurch: '' };
      }),
    ]);
  };

  // btnOk_Click — the checks run here first (so the row can be named before
  // anything is sent) and again on the server.
  const ok = async () => {
    const keys = new Set<string>();
    const result: OperationRule[] = [];
    for (let i = 0; i < rows.length; i++) {
      const r = rows[i];
      const pok = cell(r.pok, true);
      const prod = cell(r.prod);
      if (prod.length === 0) {
        await ui.info(CAPTION, `Ред ${i + 1}: изберете клетки в дневник продажби.`);
        return;
      }
      const key = pok + '|' + prod;
      if (keys.has(key)) {
        await ui.info(CAPTION, `Ред ${i + 1}: комбинацията покупки „${pok.length === 0 ? '—' : pok}“ / продажби „${prod}“ вече е в таблицата.`);
        return;
      }
      keys.add(key);
      result.push({ pokCells: pok, prodCells: prod, operationCode: cell(r.code), nameSales: cell(r.nameSales), namePurchases: cell(r.namePurch) });
    }
    const saved = await aiProtocolsApi.put<{ rules: OperationRule[]; work: AiProtocolWork }>(
      '/operations',
      { settings: props.settings, rules: result },
      { busy: 'Запис на операциите…' },
    );
    props.onSaved(saved.rules, saved.work);
  };

  const cellBackground = useCallback((row: GridRow, col: GridColumn) => {
    return row.cellTint?.[col.key] === 'warn' ? 'var(--grid-folder0)' : undefined;
  }, []);

  const uiPending = useUiPending();

  return (
    <Modal
      title={CAPTION}
      onClose={uiPending ? undefined : props.onClose}
      width="min(1120px, 96vw)"
      height="min(640px, 88vh)"
      flush
      footer={
        <>
          <button className="btn" onClick={addRow} disabled={!usage}>
            <Plus /> Добави ред
          </button>
          <button className="btn danger" onClick={() => void deleteSelected()} disabled={!selCount}>
            <Trash2 /> Изтрий избраните
          </button>
          {used && (
            <button className="btn" onClick={addMissing} disabled={!missing.length}>
              <ListPlus />
              {missing.length ? `Добави липсващите комбинации от файла (${missing.length})` : 'Всички комбинации от файла имат операция'}
            </button>
          )}
          <div className="spacer" />
          <button className="btn primary" onClick={() => void ok()} disabled={!usage}>
            ОК
          </button>
          <button className="btn" onClick={props.onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="aip-op-intro">
        Всяка комбинация от клетки в дневник покупки (L) и дневник продажби (S) получава свой код на операция (статия 2) и имена за двата
        дневника. Протокол, чиято комбинация липсва тук, не може да бъде записан.
      </div>
      <div className="aip-op-grid">
        <DataGrid
          ref={gridRef}
          columns={columns}
          rows={gridRows}
          onEdit={onEdit}
          cellBackground={cellBackground}
          onSelectionChange={(s) => setSelCount(s.rowIds.length)}
          storageKey="ai-protocols-operations"
          emptyText="Няма операции — добавете ред."
        />
      </div>
    </Modal>
  );
}

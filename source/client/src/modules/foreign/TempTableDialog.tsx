import { useCallback, useEffect, useRef, useState } from 'react';
import { CheckSquare, ClipboardPaste, Square, Trash2, Wand2 } from 'lucide-react';
import { DataGrid, type GridHandle } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { planPaste } from '@/components/grid/clipboard';
import { Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { useGridView } from '@/modules/shared/useGrid';
import { foreignApi, type ForeignState } from './types';

interface Table {
  columns: GridColumn[];
  rows: GridRow[];
  count: string;
  canAdd: boolean;
  canDelete: boolean;
  closed: boolean;
  state?: ForeignState;
}

// ForeignMissingEikForm — the временна таблица for documents that arrived with
// neither ЕИК nor ДДС №. It behaves like a spreadsheet, because the work
// arrives as one: Ctrl+C / Ctrl+V (a block, from the current cell), Ctrl+D,
// Delete, Ctrl+A, header-click sorting. Typing or pasting an identifier ticks
// the row; „Ще стане" shows БГ / чужд before the row is added.
//
// Nothing is lost on close: a typed-but-unadded identifier is kept as a draft
// and the „Редове без ЕИК (N)" button reopens the same set.
export function TempTableDialog({ onClose }: { onClose: (s?: ForeignState) => void }) {
  const [callout, setCallout] = useState('');
  const [table, setTable] = useState<Table | null>(null);
  const gridRef = useRef<GridHandle>(null);
  const gv = useGridView(table?.rows ?? [], table?.columns ?? []);

  useEffect(() => {
    void foreignApi.get<{ empty: boolean; callout?: string; table?: Table }>('/missing-eik').then((r) => {
      if (r.empty || !r.table) {
        onClose();
        return;
      }
      setCallout(r.callout ?? '');
      setTable(r.table);
    });
  }, []);

  const finish = useCallback(
    (t: Table) => {
      if (t.closed) onClose(t.state);
      else setTable(t);
    },
    [onClose],
  );

  const onEdit = async (writes: CellWrite[], op: EditOp) => {
    const t = await foreignApi.post<Table>('/missing-eik/cells', { op, writes });
    setTable(t);
  };

  const check = async (value: boolean) => setTable(await foreignApi.post<Table>('/missing-eik/check', { value }));
  const fill = async () => setTable(await foreignApi.post<Table>('/missing-eik/fill', {}));

  // „Постави (Ctrl+V)" as a button — nobody finds a shortcut that is not also a button.
  const pasteButton = async () => {
    let text = '';
    try {
      text = await navigator.clipboard.readText();
    } catch {
      await ui.info('Поставяне', 'Браузърът не позволи четене от клипборда. Щракнете в таблицата и натиснете Ctrl+V.');
      return;
    }
    const sel = gridRef.current?.selection();
    if (!text || !sel || !table) return;
    const writes = planPaste(gv.viewRows, table.columns, sel, text);
    if (!writes.length) {
      await ui.info(
        'Поставяне',
        'Нищо не беше поставено.\n\nПоставянето започва от текущата клетка — щракнете в колоната „ЕИК“ или „ДДС №“ на първия ред и опитайте отново.',
      );
      return;
    }
    await onEdit(writes, 'paste');
    gridRef.current?.focus();
  };

  const discard = async () => {
    if (!table) return;
    const ticked = table.rows.filter((r) => r.v.Include).length;
    if (!ticked) return;
    const ok = await ui.confirm({
      title: 'Изтриване',
      text:
        `Да се изтрият ли ${ticked} реда безвъзвратно?\n\n` +
        'Те НЯМА да влязат нито в разходите, нито в протоколите и няма да се появят повече в тази таблица.\n' +
        'Файлът-източник не се променя — при нов импорт ще се появят отново.',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    finish(await foreignApi.post<Table>('/missing-eik/discard', {}));
  };

  const add = async () => finish(await foreignApi.post<Table>('/missing-eik/add', {}));

  const close = async () => {
    const r = await foreignApi.post<Table>('/missing-eik/close', {});
    onClose(r.state);
  };

  if (!table) return null;

  return (
    <Modal
      title="Редове без идентификатор (временна таблица)"
      onClose={() => void close()}
      width="min(1320px, 97vw)"
      height="84vh"
      flush
      footer={
        <>
          <button className="btn" onClick={() => void close()}>
            Затвори (редовете остават тук)
          </button>
          <div className="spacer" />
          <button className="btn primary" disabled={!table.canAdd} onClick={() => void add()}>
            Добави отметнатите в таблицата
          </button>
        </>
      }
    >
      <div className="tt-callout">{callout}</div>
      <div className="tt-bar">
        <button className="btn" onClick={() => void fill()} title="Попълва ЕИК / ДДС № от редовете на същия доставчик в импорта">
          <Wand2 /> Попълни от импорта
        </button>
        <button className="btn" onClick={() => void pasteButton()}>
          <ClipboardPaste /> Постави (Ctrl+V)
        </button>
        <button className="btn" onClick={() => void check(true)}>
          <CheckSquare /> Отметни всички
        </button>
        <button className="btn" onClick={() => void check(false)}>
          <Square /> Изчисти отметките
        </button>
        <button className="btn danger" disabled={!table.canDelete} onClick={() => void discard()}>
          <Trash2 /> Изтрий отметнатите
        </button>
        <span className="small tt-count">{table.count}</span>
      </div>
      <div className="tt-grid">
        <DataGrid
          ref={gridRef}
          columns={table.columns}
          rows={gv.viewRows}
          allRows={table.rows}
          view={gv.view}
          onViewChange={gv.setView}
          onEdit={(w, op) => onEdit(w, op)}
          cellBackground={(row, col) => (col.key === 'OriginPreview' && row.v.OriginPreview ? (String(row.v.OriginPreview).startsWith('БГ') ? 'var(--surface-3)' : 'var(--info-soft)') : undefined)}
          storageKey="foreign.temp"
          emptyText="Няма редове без идентификатор."
        />
      </div>
    </Modal>
  );
}

import { useCallback, useMemo } from 'react';
import { ListOrdered } from 'lucide-react';
import { DataGrid } from '@/components/grid/DataGrid';
import type { GridColumn } from '@/components/grid/types';
import { Modal } from '@/components/ui';
import { useGridView } from '@/modules/shared/useGrid';
import { autoWidths, type PositionsData } from './laneApi';

// AiAccountingPositionsForm / AiPurchasePositionsForm — read-only lines of one
// document (inspection only; the operation name is set on the master grid).
export function PositionsDialog({ data, storageKey, onClose }: { data: PositionsData; storageKey: string; onClose: () => void }) {
  const gv = useGridView(data.rows, data.columns);
  const widths = useMemo(() => autoWidths(data.columns, data.rows, 340), [data]);
  const widthFor = useCallback((c: GridColumn) => widths[c.key], [widths]);
  return (
    <Modal
      title={data.title}
      sub={data.header}
      icon={<ListOrdered className="notice-icon info" />}
      onClose={onClose}
      width={1180}
      height="72vh"
      flush
      footer={
        <>
          <span className="muted small">{data.rows.length} ред(а) · само за преглед</span>
          <div className="spacer" />
          <button className="btn primary" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div className="ail-modalgrid">
        <DataGrid
          columns={data.columns}
          rows={gv.viewRows}
          allRows={data.rows}
          view={gv.view}
          onViewChange={gv.setView}
          readOnly
          storageKey={storageKey}
          widthFor={widthFor}
          emptyText="Няма редове."
        />
      </div>
    </Modal>
  );
}

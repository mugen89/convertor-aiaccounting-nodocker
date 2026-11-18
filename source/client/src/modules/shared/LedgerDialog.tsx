import { useMemo, useState } from 'react';
import { CheckCircle2, XCircle } from 'lucide-react';
import { Modal } from '@/components/ui';

// The read-only ДДС-дневник preview (Приложение № 10 / № 11). Every amount
// arrives from the server exactly as the emitter writes it into the file; this
// view only lays it out, sorts it and shows the controls.

export interface LedgerColumn {
  number: string;
  header: string;
  note: string;
  isAmount: boolean;
  startsGroup: boolean;
  width: number;
}

export interface LedgerRow {
  cells: Record<string, string>;
  amounts: Record<string, number | null>;
  seq: number;
  failed?: string[] | null;
  struck?: boolean;
  muted?: boolean;
  note?: string | null;
}

export interface LedgerView {
  title: string;
  headerStrip: string;
  hint: string;
  columns: LedgerColumn[];
  rows: LedgerRow[];
  totals: Record<string, string>;
  controls: { text: string; ok: boolean }[];
  warnings: string[];
  extra?: Record<string, unknown>;
}

function compareText(a: string, b: string) {
  return a.localeCompare(b, 'bg');
}

function parseDate(s: string): number | null {
  const m = /^(\d{2})\.(\d{2})\.(\d{4})$/.exec(s || '');
  return m ? Number(m[3]) * 10000 + Number(m[2]) * 100 + Number(m[1]) : null;
}

export function LedgerDialog({ view, onClose, footerExtra }: { view: LedgerView; onClose: () => void; footerExtra?: React.ReactNode }) {
  const [sort, setSort] = useState<{ col: string | null; asc: boolean }>({ col: null, asc: true });

  const rows = useMemo(() => {
    if (!sort.col) return view.rows;
    const spec = view.columns.find((c) => c.number === sort.col);
    if (!spec) return view.rows;
    const dir = sort.asc ? 1 : -1;
    const cmp = (a: LedgerRow, b: LedgerRow): number => {
      if (spec.isAmount) {
        const x = a.amounts[spec.number];
        const y = b.amounts[spec.number];
        if (x == null && y == null) return 0;
        if (x == null) return 1; // blanks last, both directions
        if (y == null) return -1;
        return (x - y) * dir;
      }
      if (spec.number === '1') return (a.seq - b.seq) * dir;
      if (spec.number === '3') {
        const x = parseInt(a.cells['3'], 10);
        const y = parseInt(b.cells['3'], 10);
        if (!isNaN(x) && !isNaN(y)) return (x - y) * dir;
      }
      if (spec.number === '5') {
        const x = parseDate(a.cells['5']);
        const y = parseDate(b.cells['5']);
        if (x != null && y != null) return (x - y) * dir;
        if (x != null) return -1 * dir;
        if (y != null) return 1 * dir;
        return 0;
      }
      return compareText(a.cells[spec.number] ?? '', b.cells[spec.number] ?? '') * dir;
    };
    return view.rows.slice().sort(cmp);
  }, [view, sort]);

  const width = view.columns.reduce((s, c) => s + c.width, 0);

  return (
    <Modal
      title={view.title}
      onClose={onClose}
      className="fullscreen"
      flush
      footer={
        <>
          <span className="small muted">{view.hint}</span>
          <div className="spacer" />
          {footerExtra}
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div style={{ padding: '10px 16px', borderBottom: '1px solid var(--border-soft)', whiteSpace: 'pre-wrap', fontSize: 12.5, fontWeight: 600, color: 'var(--text-2)' }}>
        {view.headerStrip}
      </div>
      <div style={{ flex: 1, minHeight: 0, overflow: 'auto' }}>
        <table className="simple ledger" style={{ width, tableLayout: 'fixed' }}>
          <colgroup>
            {view.columns.map((c) => (
              <col key={c.number} style={{ width: c.width }} />
            ))}
          </colgroup>
          <thead>
            <tr>
              {view.columns.map((c) => (
                <th
                  key={c.number}
                  title={c.note}
                  className={c.isAmount ? 'num' : ''}
                  style={{
                    whiteSpace: 'normal',
                    lineHeight: 1.2,
                    cursor: 'pointer',
                    borderLeft: c.startsGroup ? '2px solid var(--border-strong)' : undefined,
                    verticalAlign: 'bottom',
                  }}
                  onClick={() => setSort((s) => ({ col: c.number, asc: s.col === c.number ? !s.asc : true }))}
                >
                  {c.header}
                  {sort.col === c.number ? (sort.asc ? ' ▲' : ' ▼') : ''}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i} title={r.note ?? undefined} style={r.struck ? { textDecoration: 'line-through', color: 'var(--text-3)' } : r.muted ? { color: 'var(--text-3)' } : undefined}>
                {view.columns.map((c) => {
                  const failed = r.failed?.includes(c.number);
                  return (
                    <td
                      key={c.number}
                      className={c.isAmount ? 'num' : ''}
                      style={{
                        borderLeft: c.startsGroup ? '2px solid var(--border)' : undefined,
                        background: failed ? 'var(--grid-invalid)' : undefined,
                        overflow: 'hidden',
                        textOverflow: 'ellipsis',
                        whiteSpace: 'nowrap',
                      }}
                    >
                      {r.cells[c.number]}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              {view.columns.map((c) => (
                <td
                  key={c.number}
                  className={c.isAmount ? 'num' : ''}
                  style={{
                    position: 'sticky',
                    bottom: 0,
                    background: 'var(--grid-header)',
                    fontWeight: 700,
                    borderTop: '2px solid var(--border-strong)',
                    borderLeft: c.startsGroup ? '2px solid var(--border-strong)' : undefined,
                    whiteSpace: 'nowrap',
                  }}
                >
                  {view.totals[c.number]}
                </td>
              ))}
            </tr>
          </tfoot>
        </table>
      </div>
      <div style={{ padding: '8px 16px', borderTop: '1px solid var(--border-soft)', background: 'var(--surface-2)' }}>
        {view.controls.map((c, i) => (
          <div
            key={i}
            className="row"
            style={{ gap: 6, fontFamily: 'var(--font-mono)', fontSize: 12, whiteSpace: 'pre', color: c.ok ? 'var(--ok)' : 'var(--danger)', overflowX: 'auto' }}
          >
            {c.ok ? <CheckCircle2 size={14} /> : <XCircle size={14} />} {c.text}
          </div>
        ))}
        {view.warnings.length > 0 && (
          <div style={{ marginTop: 6, padding: '6px 10px', background: 'var(--warn-soft)', border: '1px solid var(--warn-border)', borderRadius: 6, color: 'var(--warn-text)', fontSize: 12.5, whiteSpace: 'pre-wrap' }}>
            {view.warnings.join('\n')}
          </div>
        )}
      </div>
    </Modal>
  );
}

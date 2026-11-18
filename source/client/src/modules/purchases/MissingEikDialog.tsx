import { useEffect, useMemo, useState } from 'react';
import { Users, Wand2 } from 'lucide-react';
import { Callout, Modal } from '@/components/ui';
import { purchasesApi } from './api';
import type { PurchasesState } from './types';

interface Row {
  id: number;
  include: boolean;
  eik: string;
  vat: string;
  docTypeStr: string;
  docId: string;
  docDate: string;
  counterpartyName: string;
  rawPaymentType: string;
  expenseAccount: string;
  amountNet: string;
  amountTax: string;
  amountTotal: string;
}

type Line = Pick<Row, 'id' | 'include' | 'eik' | 'vat'>;

interface Entry {
  supplierName: string;
  rowCount: number;
  eik: string | null;
  vatNumber: string | null;
  sourceNote: string | null;
}

const hasId = (r: { eik: string; vat: string }) => r.eik.trim().length > 0 || r.vat.trim().length > 0;
const lines = (rows: Row[]): Line[] => rows.map((r) => ({ id: r.id, include: r.include, eik: r.eik, vat: r.vat }));

// PurchaseMissingEikForm — the holding area for rows imported without an ЕИК.
// Nothing here is destructive: rows not added stay parked, a typed-but-not-added
// value is kept as a draft on close, and EITHER identifier is enough (whichever
// is missing takes the other on „Добави").
export function MissingEikDialog({ onClose }: { onClose: (s?: PurchasesState) => void }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [callout, setCallout] = useState('');
  const [loaded, setLoaded] = useState(false);
  const [suppliers, setSuppliers] = useState<Entry[] | null>(null);

  useEffect(() => {
    void purchasesApi.get<{ callout: string; rows: Row[] }>('/missing-eik').then((r) => {
      setRows(r.rows);
      setCallout(r.callout);
      setLoaded(true);
    });
  }, []);

  const merge = (updated: Line[]) => {
    const byId = new Map(updated.map((l) => [l.id, l]));
    setRows((rs) => rs.map((r) => ({ ...r, ...(byId.get(r.id) ?? {}) })));
  };

  const setRow = (i: number, patch: Partial<Row>) =>
    setRows((rs) =>
      rs.map((r, j) => {
        if (j !== i) return r;
        const next = { ...r, ...patch };
        // Typing an identifier is the whole point — tick the row in.
        if ((patch.eik !== undefined || patch.vat !== undefined) && hasId(next)) next.include = true;
        return next;
      }),
    );

  const total = rows.length;
  const ready = useMemo(() => rows.filter((r) => r.include && hasId(r)).length, [rows]);

  const autoFill = async () => {
    const r = await purchasesApi.post<{ rows: Line[] }>('/missing-eik/autofill', { rows: lines(rows) });
    merge(r.rows);
  };

  const openSuppliers = async () => {
    const r = await purchasesApi.post<{ entries: Entry[] }>('/missing-eik/suppliers', { rows: lines(rows) });
    setSuppliers(r.entries.map((e) => ({ ...e, eik: e.eik ?? '', vatNumber: e.vatNumber ?? '', sourceNote: e.sourceNote ?? '' })));
  };

  const applySuppliers = async (entries: Entry[]) => {
    const r = await purchasesApi.post<{ rows: Line[] }>('/missing-eik/suppliers/apply', { rows: lines(rows), entries });
    merge(r.rows);
    setSuppliers(null);
  };

  const close = async (accept: boolean) => {
    try {
      const r = await purchasesApi.post<{ added: number; closed: boolean; state?: PurchasesState }>('/missing-eik', { rows: lines(rows), accept });
      if (r.closed) onClose(r.state);
    } catch {
      /* shown — stay open */
    }
  };

  if (!loaded) return null;

  return (
    <Modal
      title="Редове без ЕИК (Разходи)"
      // While the supplier dialog is open on top, Esc belongs to it alone.
      onClose={suppliers ? undefined : () => void close(false)}
      width="min(1280px, 97vw)"
      height="84vh"
      footer={
        <>
          <span className="pur-counter">
            Редове без ЕИК: {total} &nbsp;•&nbsp; готови за добавяне: {ready}
          </span>
          <div className="spacer" />
          <button className="btn primary" disabled={ready === 0} onClick={() => void close(true)}>
            Добави отметнатите
          </button>
          <button className="btn" onClick={() => void close(false)}>
            Затвори
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <Callout kind="warn">{callout}</Callout>
        <div className="row wrap" style={{ gap: 8 }}>
          <button className="btn" onClick={() => void autoFill()} title="Попълва празните от речника „Доставчици“, от другите редове на файла и от ДДС № речника">
            <Wand2 /> Автоматично попълване
          </button>
          <button className="btn info" onClick={() => void openSuppliers()} title="Един ред на доставчик вместо един на документ">
            <Users /> Попълни по доставчик…
          </button>
          <span style={{ width: 10 }} />
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: hasId(r) })))}>
            Отметни с ЕИК/ДДС №
          </button>
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: false })))}>
            Изчисти отметките
          </button>
          <span className="small muted">ЕИК или ДДС № е достатъчен — липсващото се попълва от другото.</span>
        </div>
        <div className="table-wrap" style={{ flex: 1 }}>
          <table className="simple pur-table">
            <thead>
              <tr>
                <th className="center" style={{ width: 62 }}>Добави</th>
                <th style={{ width: 150 }}>ЕИК</th>
                <th style={{ width: 170 }}>ДДС №</th>
                <th>Тип документ</th>
                <th>№ Документ</th>
                <th>Дата</th>
                <th>Доставчик</th>
                <th>Плащане</th>
                <th>Дт сметка</th>
                <th className="num">Без ДДС</th>
                <th className="num">ДДС</th>
                <th className="num">Общо</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={r.id}>
                  <td className="center">
                    <input type="checkbox" checked={r.include} onChange={(e) => setRow(i, { include: e.target.checked })} />
                  </td>
                  <td style={{ background: r.include && !hasId(r) ? 'var(--grid-invalid)' : undefined }}>
                    <input className="cell-input mono" value={r.eik} onChange={(e) => setRow(i, { eik: e.target.value })} />
                  </td>
                  <td style={{ background: r.include && !hasId(r) ? 'var(--grid-invalid)' : undefined }}>
                    <input className="cell-input mono" value={r.vat} onChange={(e) => setRow(i, { vat: e.target.value })} />
                  </td>
                  <td className="ro">{r.docTypeStr}</td>
                  <td className="ro">{r.docId}</td>
                  <td className="ro">{r.docDate}</td>
                  <td className="ro">{r.counterpartyName}</td>
                  <td className="ro">{r.rawPaymentType}</td>
                  <td className="ro">{r.expenseAccount}</td>
                  <td className="ro num">{r.amountNet}</td>
                  <td className="ro num">{r.amountTax}</td>
                  <td className="ro num">{r.amountTotal}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
      {suppliers && <SupplierFillDialog entries={suppliers} onCancel={() => setSuppliers(null)} onApply={(e) => void applySuppliers(e)} />}
    </Modal>
  );
}

// PurchaseSupplierFillForm — one line per SUPPLIER, most-repeated first,
// prefilled from what the client already knows. A value typed here DOES
// overwrite the rows of that supplier.
function SupplierFillDialog({ entries: initial, onCancel, onApply }: { entries: Entry[]; onCancel: () => void; onApply: (e: Entry[]) => void }) {
  const [entries, setEntries] = useState<Entry[]>(initial);
  const filled = entries.filter((e) => (e.eik ?? '').trim() || (e.vatNumber ?? '').trim());
  const rowsTouched = filled.reduce((a, e) => a + e.rowCount, 0);

  const set = (i: number, patch: Partial<Entry>) =>
    setEntries((es) => es.map((e, j) => (j === i ? { ...e, ...patch, sourceNote: 'ръчно' } : e)));

  return (
    <Modal
      title="Попълни по доставчик (Разходи)"
      onClose={onCancel}
      width="min(1020px, 95vw)"
      height="76vh"
      footer={
        <>
          <span className="pur-counter">
            Доставчици: {entries.length} &nbsp;•&nbsp; попълнени: {filled.length} &nbsp;•&nbsp; ще се обновят {rowsTouched} реда
          </span>
          <div className="spacer" />
          <button className="btn primary" disabled={filled.length === 0} onClick={() => onApply(entries)}>
            Приложи
          </button>
          <button className="btn" onClick={onCancel}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <div className="small muted">Въведете ЕИК или ДДС № веднъж на доставчик — стойността се прилага на всички негови редове.</div>
        <div className="table-wrap" style={{ flex: 1 }}>
          <table className="simple pur-table">
            <thead>
              <tr>
                <th>Доставчик</th>
                <th className="num" style={{ width: 80 }}>Редове</th>
                <th style={{ width: 170 }}>ЕИК</th>
                <th style={{ width: 190 }}>ДДС №</th>
                <th style={{ width: 210 }}>Попълнено</th>
              </tr>
            </thead>
            <tbody>
              {entries.map((e, i) => (
                <tr key={i}>
                  <td className="ro">{e.supplierName || '(без име)'}</td>
                  <td className="ro num">{e.rowCount}</td>
                  <td>
                    <input className="cell-input mono" value={e.eik ?? ''} onChange={(ev) => set(i, { eik: ev.target.value })} />
                  </td>
                  <td>
                    <input className="cell-input mono" value={e.vatNumber ?? ''} onChange={(ev) => set(i, { vatNumber: ev.target.value })} />
                  </td>
                  <td className="ro muted">{e.sourceNote}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </Modal>
  );
}

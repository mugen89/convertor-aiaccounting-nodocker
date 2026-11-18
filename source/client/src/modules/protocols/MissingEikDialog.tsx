import { useEffect, useMemo, useState } from 'react';
import { Callout, Modal } from '@/components/ui';
import { protocolsApi, type ProtocolsState } from './types';

interface Row {
  id: number;
  eik: string;
  vat: string;
  include: boolean;
  docTypeStr: string;
  documentNo: string;
  docDate: string;
  supplierName: string;
  marker: string;
  vatRate: string;
  amountGross: string;
  amountNet: string;
  amountTax: string;
}

const hasId = (r: Row) => r.eik.trim().length > 0 || r.vat.trim().length > 0;

// ProtocolMissingEikForm — the временна таблица: rows that arrived with
// neither ЕИК nor ДДС №. Either identifier is enough to leave it (the other is
// filled from it on Add, as the importer does). Nothing is destructive: closing
// keeps the rows parked and any typed identifier as a draft.
export function ProtocolMissingEikDialog({ onClose }: { onClose: (s?: ProtocolsState) => void }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [callout, setCallout] = useState('');
  const [loaded, setLoaded] = useState(false);

  useEffect(() => {
    void protocolsApi.get<{ callout: string; rows: Row[] }>('/missing-eik').then((r) => {
      setRows(r.rows);
      setCallout(r.callout);
      setLoaded(true);
    });
  }, []);

  const ready = useMemo(() => rows.filter((r) => r.include && hasId(r)).length, [rows]);

  // Typing an identifier ticks the row — the whole point of the dialog.
  const setId = (i: number, patch: Partial<Row>) =>
    setRows((rs) =>
      rs.map((r, j) => {
        if (j !== i) return r;
        const next = { ...r, ...patch };
        if (hasId(next)) next.include = true;
        return next;
      }),
    );

  const payload = () => rows.map((r) => ({ id: r.id, eik: r.eik, vat: r.vat, include: r.include }));

  const fillFromImport = async () => {
    const r = await protocolsApi.post<{ filled: number; rows: { id: number; eik: string; vat: string; include: boolean }[] }>('/missing-eik/fill', {
      rows: payload(),
    });
    const byId = new Map(r.rows.map((x) => [x.id, x]));
    setRows((rs) => rs.map((x) => {
      const f = byId.get(x.id);
      return f ? { ...x, eik: f.eik ?? '', vat: f.vat ?? '', include: f.include } : x;
    }));
  };

  const close = async (accept: boolean) => {
    try {
      const r = await protocolsApi.post<{ added: number; state: ProtocolsState }>('/missing-eik', { accept, rows: payload() }, accept ? { busy: 'Добавяне…' } : undefined);
      onClose(r.state);
    } catch {
      /* the refusal was shown — stay */
    }
  };

  if (!loaded) return null;

  return (
    <Modal
      title="Редове без идентификатор (временна таблица)"
      onClose={() => void close(false)}
      width="min(1240px, 96vw)"
      height="80vh"
      footer={
        <>
          <span className="small" style={{ fontWeight: 600, color: ready > 0 ? 'var(--ok)' : 'var(--text-3)' }}>
            Редове без идентификатор: {rows.length} &nbsp;•&nbsp; готови за добавяне: {ready}
          </span>
          <div className="spacer" />
          <button className="btn primary" disabled={ready === 0} onClick={() => void close(true)}>
            Добави отметнатите в таблицата
          </button>
          <button className="btn" onClick={() => void close(false)}>
            Затвори (редовете остават тук)
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <Callout kind="warn">{callout}</Callout>
        <div className="row wrap" style={{ gap: 8 }}>
          <button className="btn" onClick={() => void fillFromImport()} title="Попълва ЕИК / ДДС № от другите редове на импорта със същия доставчик. Не презаписва въведеното.">
            Попълни от импорта
          </button>
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: hasId(r) })))}>
            Отметни всички
          </button>
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: false })))}>
            Изчисти отметките
          </button>
          <span className="small muted">Номерата не се преизчисляват автоматично — след добавяне натиснете „Преномерирай“.</span>
        </div>
        <div className="table-wrap" style={{ flex: 1 }}>
          <table className="simple">
            <thead>
              <tr>
                <th className="center" style={{ width: 64 }}>Добави</th>
                <th style={{ width: 150 }}>ЕИК</th>
                <th style={{ width: 170 }}>ДДС №</th>
                <th>Тип документ</th>
                <th>№ документ</th>
                <th>Дата документ</th>
                <th>Доставчик</th>
                <th>Маркер</th>
                <th>Ставка</th>
                <th className="num">Сума по документа</th>
                <th className="num">Данъчна основа</th>
                <th className="num">Начислен ДДС</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => {
                const bad = r.include && !hasId(r);
                return (
                  <tr key={r.id}>
                    <td className="center">
                      <input type="checkbox" checked={r.include} onChange={(e) => setRows((rs) => rs.map((x, j) => (j === i ? { ...x, include: e.target.checked } : x)))} />
                    </td>
                    <td style={{ background: bad ? 'var(--grid-invalid)' : undefined }}>
                      <input className="cell-input mono" value={r.eik} onChange={(e) => setId(i, { eik: e.target.value })} />
                    </td>
                    <td style={{ background: bad ? 'var(--grid-invalid)' : undefined }}>
                      <input className="cell-input mono" value={r.vat} onChange={(e) => setId(i, { vat: e.target.value })} />
                    </td>
                    <td>{r.docTypeStr}</td>
                    <td>{r.documentNo}</td>
                    <td>{r.docDate}</td>
                    <td>{r.supplierName}</td>
                    <td>{r.marker}</td>
                    <td>{r.vatRate}</td>
                    <td className="num">{r.amountGross}</td>
                    <td className="num">{r.amountNet}</td>
                    <td className="num">{r.amountTax}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>
    </Modal>
  );
}

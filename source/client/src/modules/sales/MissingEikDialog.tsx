import { useEffect, useMemo, useRef, useState } from 'react';
import { Callout, Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { salesApi } from './SalesPage';
import type { SalesState } from './types';

interface Row {
  id: number;
  eik: string;
  include: boolean;
  docTypeStr: string;
  docId: string;
  docDate: string;
  counterpartyName: string;
  counterpartyVat: string;
  rawPaymentType: string;
  amountNet: string;
  amountTax: string;
  amountTotal: string;
}

// MissingEikForm — the holding area for dynamic-import rows without an ЕИК.
// Typing an ЕИК ticks the row in, clearing it ticks it out; Ctrl+D fills from
// the row above; nothing is lost on close (a typed ЕИК is kept as a draft).
export function MissingEikDialog({ onClose }: { onClose: (s?: SalesState) => void }) {
  const [rows, setRows] = useState<Row[]>([]);
  const [info, setInfo] = useState('');
  const [bulk, setBulk] = useState('');
  const [sel, setSel] = useState<Set<number>>(new Set());
  const [loaded, setLoaded] = useState(false);
  const inputs = useRef<Record<number, HTMLInputElement | null>>({});

  useEffect(() => {
    void salesApi.get<{ info: string; rows: Row[] }>('/missing-eik').then((r) => {
      setRows(r.rows);
      setInfo(r.info);
      setLoaded(true);
    });
  }, []);

  const included = rows.filter((r) => r.include && r.eik.trim()).length;
  const staying = rows.length - included;

  const setRow = (i: number, patch: Partial<Row>) => setRows((rs) => rs.map((r, j) => (j === i ? { ...r, ...patch } : r)));

  const fillDown = () => {
    const idx = Array.from(sel).sort((a, b) => a - b);
    setRows((rs) => {
      const next = rs.slice();
      for (const i of idx) {
        if (i <= 0) continue;
        const above = next[i - 1];
        if (!above.eik.trim()) continue;
        next[i] = { ...next[i], eik: above.eik, include: true };
      }
      return next;
    });
  };

  const fill = async (onlySelected: boolean) => {
    const v = bulk.trim();
    if (!v) {
      await ui.info('Празно поле', 'Въведете ЕИК в полето „Попълни с:“.');
      return;
    }
    if (onlySelected && sel.size === 0) {
      await ui.info('Няма избрани редове', 'Изберете редове в таблицата, преди да попълните.');
      return;
    }
    setRows((rs) => rs.map((r, i) => (!onlySelected || sel.has(i) ? { ...r, eik: v, include: true } : r)));
  };

  const close = async (accept: boolean) => {
    try {
      const r = await salesApi.post<{ added: number; state: SalesState }>('/missing-eik', {
        accept,
        rows: rows.map((r) => ({ id: r.id, eik: r.eik, include: r.include })),
      });
      onClose(r.state);
    } catch {
      /* validation message shown — stay */
      if (accept) {
        const bad = rows.findIndex((r) => r.include && !r.eik.trim());
        if (bad >= 0) inputs.current[bad]?.focus();
      }
    }
  };

  const counter = useMemo(
    () => `Ще бъдат добавени: ${included} от ${rows.length}   •   Остават тук: ${staying}`,
    [included, staying, rows.length],
  );

  if (!loaded) return null;

  return (
    <Modal
      title="Редове без ЕИК"
      onClose={() => void close(false)}
      width="min(1180px, 96vw)"
      height="84vh"
      footer={
        <>
          <span className="small" style={{ fontWeight: 600, color: staying === 0 ? 'var(--ok)' : 'var(--warn)' }}>
            {counter}
          </span>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void close(true)}>
            Добави избраните
          </button>
          <button className="btn" onClick={() => void close(false)}>
            Затвори
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <Callout kind="warn">
          {info} Те чакат отстрани и НЕ са в таблицата.{'\n'}Въведете ЕИК, отметнете „Включи“ и натиснете „Добави избраните“ — само тогава редът влиза в
          таблицата. Въведе ли се ЕИК, редът се отмята автоматично.{'\n'}Нищо не се губи при затваряне: неприбраните редове остават тук, достъпни от
          бутона „Редове без ЕИК“. Където ДДС № е празен или повтаря стария ЕИК, той също се обновява — Счетоводство+ разпознава партида по ДДС номер.
        </Callout>
        <div className="row wrap" style={{ gap: 8 }}>
          <span className="field-label">Попълни с:</span>
          <input className="input mono" style={{ width: 160 }} value={bulk} onChange={(e) => setBulk(e.target.value)} />
          <button className="btn" onClick={() => void fill(true)}>
            В избраните
          </button>
          <button className="btn" onClick={() => void fill(false)}>
            Във всички
          </button>
          <span className="sep" style={{ width: 12 }} />
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: true })))}>
            Включи всички
          </button>
          <button className="btn" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, include: false })))}>
            Изключи всички
          </button>
          <span className="small muted">Ctrl+D — ЕИК от горния ред (за избраните редове)</span>
        </div>
        <div
          className="table-wrap"
          style={{ flex: 1 }}
          onKeyDown={(e) => {
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'd') {
              e.preventDefault();
              fillDown();
            }
          }}
        >
          <table className="simple">
            <thead>
              <tr>
                <th className="center" style={{ width: 64 }}>Включи</th>
                <th style={{ width: 150 }}>ЕИК</th>
                <th>Тип документ</th>
                <th>№ Документ</th>
                <th>Дата</th>
                <th>Контрагент</th>
                <th>ДДС №</th>
                <th>Плащане</th>
                <th className="num">Без ДДС</th>
                <th className="num">ДДС</th>
                <th className="num">Общо</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => {
                const bad = r.include && !r.eik.trim();
                return (
                  <tr
                    key={r.id}
                    className={sel.has(i) ? 'selected' : ''}
                    onMouseDown={(e) => {
                      if ((e.target as HTMLElement).tagName === 'INPUT') {
                        if (!e.ctrlKey && !e.shiftKey) setSel(new Set([i]));
                        return;
                      }
                      const n = new Set(e.ctrlKey ? sel : []);
                      if (e.shiftKey && sel.size) {
                        const from = Math.min(...Array.from(sel));
                        for (let k = Math.min(from, i); k <= Math.max(from, i); k++) n.add(k);
                      } else if (n.has(i)) n.delete(i);
                      else n.add(i);
                      setSel(n);
                    }}
                  >
                    <td className="center">
                      <input type="checkbox" checked={r.include} onChange={(e) => setRow(i, { include: e.target.checked })} />
                    </td>
                    <td style={{ background: bad ? 'var(--grid-invalid)' : undefined }}>
                      <input
                        ref={(el) => (inputs.current[i] = el)}
                        className="cell-input mono"
                        value={r.eik}
                        onChange={(e) => {
                          const v = e.target.value;
                          setRow(i, { eik: v, include: v.trim().length > 0 });
                        }}
                      />
                    </td>
                    <td>{r.docTypeStr}</td>
                    <td>{r.docId}</td>
                    <td>{r.docDate}</td>
                    <td>{r.counterpartyName}</td>
                    <td>{r.counterpartyVat}</td>
                    <td>{r.rawPaymentType}</td>
                    <td className="num">{r.amountNet}</td>
                    <td className="num">{r.amountTax}</td>
                    <td className="num">{r.amountTotal}</td>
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

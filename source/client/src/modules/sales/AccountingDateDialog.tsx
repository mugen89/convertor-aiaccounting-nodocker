import { useEffect, useMemo, useState } from 'react';
import { DateInput } from '@/components/DateInput';
import { Modal } from '@/components/ui';
import { salesApi } from './SalesPage';
import type { RowsReply } from './types';

// AccountingDateForm — one accounting date for the scoped rows, with a live
// breakdown of how many keep their own (later) document date. The clamp itself
// lives in the row's getter, so it also holds if a document date is edited
// afterwards.
export function AccountingDateDialog({
  target,
  onClose,
  onApplied,
}: {
  target: () => { scope: string; rowIds: number[] } | null;
  onClose: () => void;
  onApplied: (r: RowsReply) => void;
}) {
  const [scope] = useState(() => target());
  const [dates, setDates] = useState<(string | null)[] | null>(null);
  const [date, setDate] = useState('');

  useEffect(() => {
    if (!scope) {
      onClose();
      return;
    }
    void salesApi.post<{ dates: (string | null)[] }>('/accdate/info', { target: scope }).then((r) => {
      setDates(r.dates);
      const latest = r.dates.filter((d): d is string => !!d).sort().pop();
      setDate(latest ?? new Date().toISOString().slice(0, 10));
    });
  }, []);

  const effect = useMemo(() => {
    if (!dates || !date) return null;
    let clamped = 0;
    let undated = 0;
    for (const d of dates) {
      if (!d) {
        undated++;
        continue;
      }
      if (date < d) clamped++;
    }
    const applied = dates.length - clamped;
    const picked = date.split('-').reverse().join('.');
    if (clamped === 0) return { ok: true, text: `✔ Всички редове получават ${picked}.\nНяма ред с по-късна дата на документа.` };
    let breakdown = `с ${picked}: ${applied}   ·   с датата на документа: ${clamped}`;
    if (undated > 0) breakdown += `   ·   без дата: ${undated}`;
    return { ok: false, text: `⚠ Счетоводната дата не може да предхожда документа.\n${breakdown}` };
  }, [dates, date]);

  if (!scope || !dates) return null;
  const n = dates.length;

  const apply = async () => {
    const r = await salesApi.post<RowsReply>('/set/accdate', { target: { ...scope, date } });
    onApplied(r);
  };

  return (
    <Modal
      title="Дата на осчетоводяване"
      onClose={onClose}
      width={470}
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" disabled={n === 0 || !date} onClick={() => void apply()}>
            Приложи
          </button>
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 12 }}>
        <div>Изберете дата на осчетоводяване за {n === 1 ? '1 ред' : `${n} реда`}:</div>
        <DateInput style={{ width: 180 }} value={date} onChange={setDate} ariaLabel="Дата на осчетоводяване" />
        {effect && (
          <div
            style={{
              whiteSpace: 'pre-wrap',
              padding: '8px 10px',
              borderRadius: 6,
              fontSize: 13,
              background: effect.ok ? 'var(--ok-soft)' : 'var(--warn-soft)',
              color: effect.ok ? 'var(--ok-text)' : 'var(--warn-text)',
            }}
          >
            {effect.text}
          </div>
        )}
      </div>
    </Modal>
  );
}

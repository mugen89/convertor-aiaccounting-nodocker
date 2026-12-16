import { useMemo, useState } from 'react';
import { CalendarClock } from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { Modal } from '@/components/ui';
import type { GridRow } from '@/components/grid/types';

// «Курс към дата…» — „Счетоводство Плюс - Приходи" („Клиент във валута",
// 2026-12-06; „Вид Клиент" since 2026-12-07) and „Разходи" (2026-12-15). A
// document in another currency takes the rate for its date by default (the
// owner); here the user picks another day for the documents picked
// in the grid or for all of them, or puts them back on the document date. The
// server re-validates: a day without a rate is a problem in the check.
// The grid marks such documents x.cur and keeps the day's key (yyyymmdd) in k.rday.
export function RateDateDialog(props: {
  docs: GridRow[];
  selected: number[];
  onClose: () => void;
  onApply: (ids: number[], date: string | null) => Promise<void>;
}) {
  const foreign = useMemo(() => props.docs.filter((r) => r.x?.cur === true), [props.docs]);
  const picked = useMemo(() => {
    const sel = new Set(props.selected);
    return foreign.filter((r) => sel.has(r.id));
  }, [foreign, props.selected]);
  const [scope, setScope] = useState<'picked' | 'all'>(picked.length > 0 ? 'picked' : 'all');
  const [date, setDate] = useState(() => isoOf((picked[0] ?? foreign[0])?.k?.rday));
  const [busy, setBusy] = useState(false);
  const targets = scope === 'picked' ? picked : foreign;

  const apply = async (d: string | null) => {
    if (busy || targets.length === 0) return;
    setBusy(true);
    try {
      await props.onApply(scope === 'picked' ? picked.map((r) => r.id) : [], d);
    } catch {
      /* the api layer already showed the error */
    } finally {
      setBusy(false);
    }
  };

  const count = (n: number) => (n === 1 ? '1 документ' : `${n} документа`);

  return (
    <Modal
      title="Курс към дата"
      icon={<CalendarClock />}
      onClose={props.onClose}
      width={480}
      footer={
        <>
          <button className="btn" disabled={busy || targets.length === 0} onClick={() => void apply(null)} title="Всеки документ — курсът към собствената му дата">
            По датата на документа
          </button>
          <div className="spacer" />
          <button className="btn primary" disabled={busy || !date || targets.length === 0} onClick={() => void apply(date)}>
            Приложи
          </button>
          <button className="btn" onClick={props.onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 12 }}>
        <div className="col" style={{ gap: 6 }} role="radiogroup" aria-label="За кои документи">
          <label className={`check${picked.length === 0 ? ' disabled' : ''}`}>
            <input type="radio" name="ail-rate-scope" checked={scope === 'picked'} disabled={picked.length === 0} onChange={() => setScope('picked')} />
            Избраните в таблицата документи във валута — {picked.length}
          </label>
          <label className="check">
            <input type="radio" name="ail-rate-scope" checked={scope === 'all'} onChange={() => setScope('all')} />
            Всички документи във валута — {foreign.length}
          </label>
        </div>
        <label className="col" style={{ gap: 4 }}>
          <span>Курс към дата за {count(targets.length)}:</span>
          <DateInput style={{ width: 180 }} value={date} max={todayIso()} onChange={setDate} ariaLabel="Курс към дата" />
        </label>
        <div className="muted" style={{ fontSize: 12.5 }}>
          По подразбиране курсът е към датата на документа. Ако за избрания ден няма изтеглен курс, документът става проблемен при проверката.
        </div>
      </div>
    </Modal>
  );
}

function pad(n: number): string {
  return String(n).padStart(2, '0');
}

// 20261012 → "2026-10-12" (the DateInput's value)
function isoOf(key: number | null | undefined): string {
  if (!key) return '';
  return `${Math.floor(key / 10000)}-${pad(Math.floor(key / 100) % 100)}-${pad(key % 100)}`;
}

function todayIso(): string {
  const now = new Date();
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

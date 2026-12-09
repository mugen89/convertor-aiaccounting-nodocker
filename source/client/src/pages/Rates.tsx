import { useCallback, useEffect, useState } from 'react';
import { ChevronLeft, ChevronRight, Coins, FileSpreadsheet } from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { downloadFile, moduleApi, type FilePayload } from '@/lib/api';
import { SiteFooter } from '@/site/SiteFooter';

const ratesApi = moduleApi('rates');

type View = 'day' | 'currency' | '3m' | '3cm';

const VIEWS: { key: View; label: string }[] = [
  { key: 'day', label: 'Всички валути за дата' },
  { key: 'currency', label: 'Избрана валута – всички дни' },
  { key: '3m', label: 'Избрана валута – 3 месеца назад' },
  { key: '3cm', label: 'Избрана валута – 3 календарни месеца' },
];

interface RatesInfo {
  source: string;
  today: string;
  first: string | null;
  last: string | null;
  days: number;
  daysText: string;
  currencies: { code: string; name: string }[];
}

// A day's rate in its table's terms (2026-12-07): since 01.01.2026 for one
// euro; before it in leva, БНБ's numbers as published — the other pair null.
interface RateLine {
  day: string;
  code: string;
  name: string;
  base: 'EUR' | 'BGN';
  perEuro: number | null;
  euroPer: number | null;
  units: number | null;
  leva: number | null;
  perLev: number | null;
  published: string;
}

interface RatesView {
  title: string;
  note: string;
  fileName: string;
  lines: RateLine[];
}

const KEY = 'scheti.rates';

/** "2026-12-04" → "04.12.2026" */
function fmtDay(iso: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m ? `${m[3]}.${m[2]}.${m[1]}` : iso;
}

/** As many decimals as the number has, at least 4 (for 1 euro) / 6 (the reverse); БНБ's leva numbers with none added (0). */
function fmtRate(n: number | null, min: number): string {
  if (n == null) return '';
  return n.toLocaleString('bg-BG', { minimumFractionDigits: min, maximumFractionDigits: Math.max(min, 10), useGrouping: true });
}

function shiftDay(iso: string, days: number): string {
  const [y, m, d] = iso.split('-').map(Number);
  const t = new Date(Date.UTC(y, m - 1, d + days));
  return t.toISOString().slice(0, 10);
}

// /rates — „Валутни курсове" (2026-12-06): the exchange rates the admin keeps
// downloaded (Администрация → Валутни курсове), as the Microinvest spin-off's
// window shows them — every currency on a date, or one currency over a period
// — and its export to Excel, for the accountants to check against.
export default function RatesPage() {
  const [info, setInfo] = useState<RatesInfo | null>(null);
  const [view, setView] = useState<View>(() => {
    try {
      const v = JSON.parse(localStorage.getItem(KEY) || '{}').view;
      return VIEWS.some((x) => x.key === v) ? v : 'day';
    } catch {
      return 'day';
    }
  });
  const [date, setDate] = useState('');
  const [code, setCode] = useState<string>(() => {
    try {
      return JSON.parse(localStorage.getItem(KEY) || '{}').code || 'USD';
    } catch {
      return 'USD';
    }
  });
  const [data, setData] = useState<RatesView | null>(null);

  useEffect(() => {
    void ratesApi.get<RatesInfo>('/info').then((i) => {
      setInfo(i);
      setDate(i.last ?? i.today);
      if (i.currencies.length && !i.currencies.some((c) => c.code === code)) setCode(i.currencies.some((c) => c.code === 'USD') ? 'USD' : i.currencies[0].code);
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    try {
      localStorage.setItem(KEY, JSON.stringify({ view, code }));
    } catch {
      /* private mode */
    }
  }, [view, code]);

  const query = useCallback(() => {
    const q = new URLSearchParams({ view });
    if (view === 'day') q.set('date', date);
    else q.set('code', code);
    return q.toString();
  }, [view, date, code]);

  useEffect(() => {
    if (!info || (view === 'day' && !date)) return;
    let alive = true;
    void ratesApi
      .get<RatesView>('/view?' + query())
      .then((v) => alive && setData(v))
      .catch(() => alive && setData(null));
    return () => {
      alive = false;
    };
  }, [info, view, date, code, query]);

  const exportXlsx = async () => {
    const f = await ratesApi.get<FilePayload>('/export?' + query(), { busy: 'Подготовка на файла…' });
    downloadFile(f);
  };

  const day = view === 'day';
  const lines = data?.lines ?? [];
  // the columns of the eras the lines are in
  const inLeva = lines.some((l) => l.base === 'BGN');
  const inEuro = lines.some((l) => l.base !== 'BGN');

  return (
    <div className="hub">
      <div className="hub-inner rates-page">
        <header className="hub-head">
          <h1>Валутни курсове</h1>
          <p className="lead">
            Курсовете на БНБ. От 01.01.2026 — колко единици валута струва едно евро (референтните курсове на ЕЦБ); до 31.12.2025 — в лева,
            както ги е обявила БНБ: колко лева струват посочените единици валута. В почивни дни важи последният публикуван курс. Изтеглят се
            ежедневно; таблицата може да се изнесе в Excel за проверка.
          </p>
        </header>

        {!info && <p className="muted">Зареждане…</p>}
        {info && info.days === 0 && (
          <section className="hub-section">
            <p style={{ margin: 0 }}>Още няма изтеглени курсове. Изтеглят се от администратора („Администрация → Валутни курсове“).</p>
          </section>
        )}
        {info && info.days > 0 && (
          <section className="hub-section rates-box">
            <div className="rates-tools">
              <label className="rates-ctl">
                <span>Показвай</span>
                <select className="input" value={view} onChange={(e) => setView(e.target.value as View)}>
                  {VIEWS.map((v) => (
                    <option key={v.key} value={v.key}>
                      {v.label}
                    </option>
                  ))}
                </select>
              </label>
              {day ? (
                <div className="rates-ctl">
                  <span>Дата</span>
                  <div className="row" style={{ gap: 4 }}>
                    <button className="btn sm icon" title="Предишният ден" aria-label="Предишният ден" onClick={() => setDate((d) => shiftDay(d, -1))}>
                      <ChevronLeft />
                    </button>
                    <DateInput
                      min={info.first ?? undefined}
                      max={info.today}
                      value={date}
                      onChange={(v) => v && setDate(v)}
                      style={{ width: 160 }}
                      ariaLabel="Дата"
                    />
                    <button
                      className="btn sm icon"
                      title="Следващият ден"
                      aria-label="Следващият ден"
                      disabled={date >= info.today}
                      onClick={() => setDate((d) => shiftDay(d, 1))}
                    >
                      <ChevronRight />
                    </button>
                  </div>
                </div>
              ) : (
                <label className="rates-ctl">
                  <span>Валута</span>
                  <select className="input" value={code} onChange={(e) => setCode(e.target.value)}>
                    {info.currencies.map((c) => (
                      <option key={c.code} value={c.code}>
                        {c.code} — {c.name}
                      </option>
                    ))}
                  </select>
                </label>
              )}
              <div className="grow" />
              <button className="btn" disabled={lines.length === 0} onClick={() => void exportXlsx()} title="Таблицата, както е на екрана — дати и числа">
                <FileSpreadsheet /> Експорт в Excel
              </button>
            </div>

            <div className="rates-head">
              <Coins />
              <div>
                <b>{data?.title ?? ' '}</b>
                {data?.note && <div className="small muted">{data.note}</div>}
              </div>
            </div>

            {lines.length > 0 && (
              <div className="table-wrap rates-table">
                <table className="simple">
                  <thead>
                    <tr>
                      <th>Дата</th>
                      <th>Код</th>
                      <th>Валута</th>
                      {inLeva && (
                        <>
                          <th className="num" title="До 31.12.2025: за колко единици валута е курсът">
                            Единици
                          </th>
                          <th className="num" title="До 31.12.2025: колко лева са единиците валута — курсът на БНБ">
                            Лева (BGN)
                          </th>
                          <th className="num" title="До 31.12.2025: колко единици валута е един лев — обратният курс на БНБ">
                            За 1 лев
                          </th>
                        </>
                      )}
                      {inEuro && (
                        <>
                          <th className="num" title="Колко единици валута са едно евро">
                            За 1 евро
                          </th>
                          <th className="num" title="Колко евро е една единица валута">
                            Евро за единица
                          </th>
                        </>
                      )}
                      <th title="В почивни дни важи последният публикуван курс">Курс от</th>
                    </tr>
                  </thead>
                  <tbody>
                    {lines.map((l) => (
                      <tr key={l.day + l.code}>
                        <td>{fmtDay(l.day)}</td>
                        <td>
                          <b>{l.code}</b>
                        </td>
                        <td>{l.name}</td>
                        {inLeva && (
                          <>
                            <td className="num">{fmtRate(l.units, 0)}</td>
                            <td className="num">{fmtRate(l.leva, 0)}</td>
                            <td className="num">{fmtRate(l.perLev, 0)}</td>
                          </>
                        )}
                        {inEuro && (
                          <>
                            <td className="num">{fmtRate(l.perEuro, 4)}</td>
                            <td className="num">{fmtRate(l.euroPer, 6)}</td>
                          </>
                        )}
                        <td className={l.published !== l.day ? 'muted' : undefined}>{fmtDay(l.published)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            <p className="small muted" style={{ margin: 0 }}>
              Източник: {info.source} · има курсове за {info.daysText}
            </p>
          </section>
        )}
      </div>
      <SiteFooter />
    </div>
  );
}

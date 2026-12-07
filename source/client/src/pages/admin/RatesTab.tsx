import { useCallback, useEffect, useRef, useState } from 'react';
import { CalendarClock, Coins, Download, Save, Square } from 'lucide-react';
import { DateInput, TimeInput } from '@/components/DateInput';
import { Callout, Field } from '@/components/ui';
import { ui } from '@/lib/ui';
import { adminApi, fmtDate } from './types';

interface RatesAdmin {
  from: string;
  auto: boolean;
  time: string;
  defaults: { from: string; time: string };
  today: string;
  now: string;
  dailyDone: boolean;
  dailyAt: string;
  lastCheck: string | null;
  checkMinutes: number;
  running: boolean;
  runningWhat: string;
  progress: { done: number; total: number };
  last: string;
  days: number;
  daysText: string;
  first: string | null;
  lastDay: string | null;
  latest: string | null;
  missingFromStart: number;
  source: string;
}

// Администрация → Валутни курсове (2026-12-06): the exchange rates every
// account sees in „Валутни курсове" and the converters will use. A starting
// date (01.01.2026 by default), the daily update (on, 05:00 by default — the
// server checks every 30 minutes whether today's has run) and „Пълно изтегляне"
// for when the starting date is moved back. The download runs on the server;
// while it does, this tab asks how far it is.
export function RatesTab() {
  const [r, setR] = useState<RatesAdmin | null>(null);
  const [from, setFrom] = useState('');
  const [auto, setAuto] = useState(true);
  const [time, setTime] = useState('05:00');
  const wasRunning = useRef(false);

  const take = useCallback((x: RatesAdmin, form: boolean) => {
    setR(x);
    if (form) {
      setFrom(x.from);
      setAuto(x.auto);
      setTime(x.time);
    }
  }, []);

  useEffect(() => {
    void adminApi.get<RatesAdmin>('/rates').then((x) => take(x, true));
  }, [take]);

  // while a download runs: its progress every 1.5 s, and a word when it ends
  const running = !!r?.running;
  useEffect(() => {
    if (!running) return;
    wasRunning.current = true;
    const t = window.setInterval(() => {
      void adminApi.get<RatesAdmin>('/rates', { silent: true }).then((x) => take(x, false)).catch(() => undefined);
    }, 1500);
    return () => window.clearInterval(t);
  }, [running, take]);
  useEffect(() => {
    if (r && !r.running && wasRunning.current) {
      wasRunning.current = false;
      ui.toast(r.last ? 'Изтеглянето приключи: ' + r.last.replace(/^.*?\)\s*:\s*/, '') : 'Изтеглянето приключи.');
    }
  }, [r]);

  if (!r) return <div className="admin-pad muted">Зареждане…</div>;

  const dirty = from !== r.from || auto !== r.auto || time !== r.time;

  const save = async () => {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(from)) {
      await ui.warn('Валутни курсове', 'Въведете началната дата.');
      return;
    }
    if (!/^\d{2}:\d{2}$/.test(time)) {
      await ui.warn('Валутни курсове', 'Въведете часа на ежедневното обновяване, напр. 05:00.');
      return;
    }
    take(await adminApi.put<RatesAdmin>('/rates', { from, auto, time }), true);
    ui.toast('Записано.');
  };

  const pull = async () => take(await adminApi.post<RatesAdmin>('/rates/pull', {}), false);
  const stop = async () => take(await adminApi.post<RatesAdmin>('/rates/stop', {}), false);

  const pct = r.progress.total > 0 ? Math.round((100 * r.progress.done) / r.progress.total) : 0;

  return (
    <div className="admin-pad col" style={{ gap: 16, maxWidth: 980 }}>
      <section className="admin-card">
        <header>
          <Coins className="card-ic" />
          <h3>Изтегляне на курсовете</h3>
        </header>
        <p className="small muted" style={{ margin: 0 }}>
          Курсовете на БНБ (до 31.12.2025 — на лева, от 2026 г. — референтните курсове на ЕЦБ за еврото) се изтеглят от {r.source} — по една таблица за ден, като
          в почивните дни важи последната публикувана. Пазят се в базата, общи за всички акаунти: „Валутни курсове“ ги показва и изнася в
          Excel, а конверторите ще ги ползват за сумите в оригиналната валута.
        </p>
        <div className="row wrap" style={{ gap: 18, alignItems: 'flex-end' }}>
          <Field label="Начална дата" hint={`по подразбиране ${fmtDate(r.defaults.from)} — курсовете се изтеглят от тази дата досега`}>
            <DateInput min="2000-01-01" max={r.today} value={from} onChange={setFrom} style={{ width: 170 }} ariaLabel="Начална дата" />
          </Field>
        </div>
        <div className="row wrap" style={{ gap: 18, alignItems: 'flex-end' }}>
          <label className="row" style={{ gap: 8, paddingBottom: 10 }}>
            <input type="checkbox" checked={auto} onChange={(e) => setAuto(e.target.checked)} />
            <span>Ежедневно обновяване</span>
          </label>
          <Field label="Час" hint={`по подразбиране ${r.defaults.time}`}>
            <TimeInput value={time} disabled={!auto} onChange={setTime} style={{ width: 120 }} ariaLabel="Час" />
          </Field>
        </div>
        <p className="small muted" style={{ margin: 0 }}>
          Сървърът проверява на всеки {r.checkMinutes} минути: щом часът е минал и днешното обновяване още не е направено, то се пуска и
          изтегля всичко липсващо от началната дата досега. Направеното обновяване се отбелязва за деня — следващите проверки до утре не
          правят нищо. Неуспешно обновяване (сайтът не отговаря) се опитва отново при следващата проверка. Днешните курсове се публикуват
          следобед, затова сутрешното обновяване носи курсовете до вчера.
        </p>
        <div className="row">
          <button className="btn primary" onClick={() => void save()} disabled={!dirty}>
            <Save /> Запиши
          </button>
        </div>
      </section>

      <section className="admin-card">
        <header>
          <CalendarClock className="card-ic" />
          <h3>Състояние</h3>
        </header>
        <div className="rates-facts">
          <div>
            <span className="muted">Има курсове за</span>
            <b>{r.days > 0 ? `${r.daysText} (${r.days} дни)` : 'няма'}</b>
          </div>
          <div>
            <span className="muted">Последна таблица</span>
            <b>{r.latest ? fmtDate(r.latest) : '—'}</b>
          </div>
          <div>
            <span className="muted">Днешното обновяване</span>
            <b className={r.dailyDone ? 'ok-text' : undefined}>
              {!r.auto
                ? 'изключено'
                : r.dailyDone
                  ? `направено${r.dailyAt ? ' — ' + r.dailyAt : ''}`
                  : `още не — при първата проверка след ${r.time}`}
            </b>
          </div>
          <div>
            <span className="muted">Последна проверка</span>
            <b>{r.lastCheck ?? '—'}</b>
          </div>
          <div className="wide">
            <span className="muted">Последно изтегляне</span>
            <b>{r.last || 'още не е изтегляно'}</b>
          </div>
        </div>

        {r.missingFromStart > 0 && !r.running && (
          <Callout kind="warn">
            От началната дата ({fmtDate(r.from)}) до вчера без курс са {r.missingFromStart} дни. „Пълно изтегляне“ ги изтегля сега; иначе
            ще дойдат с ежедневното обновяване.
          </Callout>
        )}

        {r.running && (
          <div className="col" style={{ gap: 6 }}>
            <div className="small">
              {r.runningWhat ? r.runningWhat[0].toUpperCase() + r.runningWhat.slice(1) : 'Изтегляне'} —{' '}
              {r.progress.total > 0 ? `${r.progress.done} от ${r.progress.total} страници` : 'започва…'}
            </div>
            <div className="rates-bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct}>
              <i style={{ width: pct + '%' }} />
            </div>
          </div>
        )}

        <div className="row wrap" style={{ gap: 10, alignItems: 'center' }}>
          <button
            className="btn"
            disabled={r.running || dirty}
            title={dirty ? 'Първо запишете промените' : 'Изтегля всеки липсващ ден от началната дата досега — веднага, на заден план'}
            onClick={() => void pull()}
          >
            <Download /> Пълно изтегляне
          </button>
          {r.running && (
            <button className="btn" onClick={() => void stop()} title="Изтегленото дотук се запазва">
              <Square /> Спри
            </button>
          )}
          <span className="small muted">
            Изтегля липсващите дни от началната дата досега — например след като преместите началната дата по-назад. Изтеглените дни не
            се теглят отново.
          </span>
        </div>
      </section>
    </div>
  );
}

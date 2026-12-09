import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties } from 'react';
import { createPortal } from 'react-dom';
import { CalendarDays, ChevronLeft, ChevronRight } from 'lucide-react';

// Dates and times the way the users write them (2026-12-07, the owner: every
// date in dd.mm.yyyy — an <input type="date"> shows the BROWSER's format,
// 12/07/2026 in an English one, and <input type="time"> 05:00 AM).
//
// DateInput: a text box in dd.mm.yyyy and a calendar of our own (Monday first,
// Bulgarian months). The value is what the native box gave: ISO yyyy-mm-dd,
// '' for none — the callers and the API are unchanged. A whole valid date is
// passed on as it is typed; a box left with anything else shows the value
// again. Emptying the box passes '' (as the native one did). The calendar
// renders at page level, so a dialog or a scrolling box does not cut it off.
//
// TimeInput: HH:mm, 24 hours.

const MONTHS = ['Януари', 'Февруари', 'Март', 'Април', 'Май', 'Юни', 'Юли', 'Август', 'Септември', 'Октомври', 'Ноември', 'Декември'];
const WEEK = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Нд'];

function pad(n: number): string {
  return String(n).padStart(2, '0');
}

/** "2026-12-07" → "07.12.2026"; anything else → "". */
export function bgDate(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso ?? '');
  return m ? `${m[3]}.${m[2]}.${m[1]}` : '';
}

/** A typed date → ISO, or null: 7.12.2026, 07.12.2026, 07/12/2026, 07-12-2026, 07122026 or 2026-12-07. */
export function parseBgDate(text: string): string | null {
  const t = text.trim();
  let r = /^(\d{1,2})[./\- ](\d{1,2})[./\- ](\d{4})$/.exec(t) ?? /^(\d{2})(\d{2})(\d{4})$/.exec(t);
  let d: number, m: number, y: number;
  if (r) {
    [d, m, y] = [+r[1], +r[2], +r[3]];
  } else if ((r = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(t))) {
    [y, m, d] = [+r[1], +r[2], +r[3]];
  } else {
    return null;
  }
  if (y < 1900 || y > 2200 || m < 1 || m > 12 || d < 1 || d > new Date(Date.UTC(y, m, 0)).getUTCDate()) return null;
  return `${y}-${pad(m)}-${pad(d)}`;
}

/** A typed time → "HH:mm", or null: 5, 05, 5:30, 05:30, 0530, 5.30. */
export function parseTime(text: string): string | null {
  const r = /^(\d{1,2})(?:[:. ]?(\d{2}))?$/.exec(text.trim());
  if (!r) return null;
  const h = +r[1];
  const m = r[2] ? +r[2] : 0;
  return h < 24 && m < 60 ? `${pad(h)}:${pad(m)}` : null;
}

/** Today on this computer, ISO. */
function todayIso(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** The day `d` of month `m` (0-based) of `y`, ISO — over- and underflow roll into the next / previous month. */
function isoOf(y: number, m: number, d: number): string {
  return new Date(Date.UTC(y, m, d)).toISOString().slice(0, 10);
}

function rangeText(min?: string, max?: string): string {
  if (min && max) return `дд.мм.гггг — от ${bgDate(min)} до ${bgDate(max)}`;
  if (min) return `дд.мм.гггг — от ${bgDate(min)}`;
  if (max) return `дд.мм.гггг — до ${bgDate(max)}`;
  return 'дд.мм.гггг';
}

export function DateInput(props: {
  /** ISO yyyy-mm-dd, or '' */
  value: string;
  /** a whole valid date (ISO) as it is typed or picked; '' when the box is emptied */
  onChange: (iso: string) => void;
  min?: string;
  max?: string;
  disabled?: boolean;
  /** the text box's class: 'input' (the default) or 'input sm' */
  className?: string;
  /** the field's (its width; 140px when not given) */
  style?: CSSProperties;
  title?: string;
  ariaLabel?: string;
}) {
  const { value, onChange, min, max, disabled } = props;
  const [draft, setDraft] = useState<string | null>(null);
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLSpanElement>(null);
  const input = useRef<HTMLInputElement>(null);

  const fits = (iso: string) => (!min || iso >= min) && (!max || iso <= max);
  const typed = draft === null ? null : parseBgDate(draft);
  const bad = draft !== null && draft.trim() !== '' && !(typed && fits(typed));

  useEffect(() => {
    if (disabled) {
      setOpen(false);
      setDraft(null);
    }
  }, [disabled]);

  const type = (text: string) => {
    setDraft(text);
    if (text.trim() === '') {
      if (value) onChange('');
      return;
    }
    const iso = parseBgDate(text);
    if (iso && fits(iso) && iso !== value) onChange(iso);
  };

  const pick = (iso: string) => {
    setDraft(null);
    setOpen(false);
    if (iso !== value) onChange(iso);
    input.current?.focus();
  };

  return (
    <span ref={box} className="date-input" style={props.style}>
      <input
        ref={input}
        type="text"
        className={props.className ?? 'input'}
        value={draft ?? bgDate(value)}
        placeholder="дд.мм.гггг"
        inputMode="numeric"
        autoComplete="off"
        spellCheck={false}
        maxLength={10}
        disabled={disabled}
        title={props.title ?? rangeText(min, max)}
        aria-label={props.ariaLabel}
        aria-invalid={bad || undefined}
        onChange={(e) => type(e.target.value)}
        onBlur={() => setDraft(null)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            setDraft(null);
            setOpen(false);
          } else if (e.key === 'Escape' && draft !== null) {
            // a half-typed date first, a dialog after it (an open calendar takes Escape itself)
            e.stopPropagation();
            setDraft(null);
          } else if (e.key === 'F4' || (e.altKey && e.key === 'ArrowDown')) {
            e.preventDefault();
            setOpen(true);
          }
        }}
      />
      <button
        type="button"
        className="date-btn"
        tabIndex={-1}
        disabled={disabled}
        title="Календар"
        aria-label="Календар"
        onMouseDown={(e) => e.preventDefault()}
        onClick={() => setOpen((o) => !o)}
      >
        <CalendarDays />
      </button>
      {open && box.current && <Calendar anchor={box.current} value={value} min={min} max={max} onPick={pick} onClose={() => setOpen(false)} />}
    </span>
  );
}

function Calendar(props: { anchor: HTMLElement; value: string; min?: string; max?: string; onPick: (iso: string) => void; onClose: () => void }) {
  const { anchor, value, min, max, onPick } = props;
  const ref = useRef<HTMLDivElement>(null);
  const closeRef = useRef(props.onClose);
  closeRef.current = props.onClose;
  const today = todayIso();
  const fits = (iso: string) => (!min || iso >= min) && (!max || iso <= max);
  const [month, setMonth] = useState(() => {
    const start = value || (fits(today) ? today : max && today > max ? max : (min ?? today));
    return { y: +start.slice(0, 4), m: +start.slice(5, 7) - 1 };
  });
  const [pos, setPos] = useState<{ left: number; top: number } | null>(null);

  // a date typed while it is open: its month
  useEffect(() => {
    if (value) setMonth({ y: +value.slice(0, 4), m: +value.slice(5, 7) - 1 });
  }, [value]);

  useLayoutEffect(() => {
    const place = () => {
      const r = anchor.getBoundingClientRect();
      const w = ref.current?.offsetWidth ?? 260;
      const h = ref.current?.offsetHeight ?? 300;
      const left = Math.max(8, Math.min(r.left, window.innerWidth - w - 8));
      let top = r.bottom + 4;
      if (top + h > window.innerHeight - 8 && r.top - h - 4 >= 8) top = r.top - h - 4;
      setPos({ left, top });
    };
    place();
    const scrolled = (e: Event) => {
      if (ref.current && e.target instanceof Node && ref.current.contains(e.target)) return;
      place();
    };
    window.addEventListener('resize', place);
    window.addEventListener('scroll', scrolled, true);
    return () => {
      window.removeEventListener('resize', place);
      window.removeEventListener('scroll', scrolled, true);
    };
  }, [anchor]);

  useEffect(() => {
    const down = (e: MouseEvent) => {
      const t = e.target as Node;
      if (ref.current?.contains(t) || anchor.contains(t)) return;
      closeRef.current();
    };
    // Escape closes it wherever the focus is (the button leaves it where it
    // was) — first, on the way down, so a dialog around it stays open
    const key = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.stopPropagation();
      closeRef.current();
    };
    window.addEventListener('mousedown', down);
    window.addEventListener('keydown', key, true);
    return () => {
      window.removeEventListener('mousedown', down);
      window.removeEventListener('keydown', key, true);
    };
  }, [anchor]);

  const shift = (n: number) =>
    setMonth(({ y, m }) => {
      const t = y * 12 + m + n;
      return { y: Math.floor(t / 12), m: ((t % 12) + 12) % 12 };
    });
  const canPrev = !min || isoOf(month.y, month.m, 0) >= min;
  const canNext = !max || isoOf(month.y, month.m + 1, 1) <= max;

  const lead = (new Date(Date.UTC(month.y, month.m, 1)).getUTCDay() + 6) % 7; // Monday first
  const cells = Array.from({ length: 42 }, (_, i) => {
    const iso = isoOf(month.y, month.m, 1 - lead + i);
    return { iso, day: +iso.slice(8), other: +iso.slice(5, 7) - 1 !== month.m };
  });

  const thisYear = +today.slice(0, 4);
  const yFrom = Math.min(min ? +min.slice(0, 4) : 2000, month.y);
  const yTo = Math.max(max ? +max.slice(0, 4) : thisYear + 10, month.y);
  const years = Array.from({ length: yTo - yFrom + 1 }, (_, i) => yFrom + i);

  return createPortal(
    <div
      ref={ref}
      className="popover date-pop"
      role="dialog"
      aria-label="Календар"
      style={pos ? { left: pos.left, top: pos.top } : { left: 0, top: 0, visibility: 'hidden' }}
      // the focus stays in the box (the month and the year lists need it)
      onMouseDown={(e) => {
        if (!(e.target instanceof HTMLSelectElement)) e.preventDefault();
      }}
    >
      <div className="date-pop-head">
        <button type="button" className="btn ghost icon sm" disabled={!canPrev} onClick={() => shift(-1)} title="Предишният месец" aria-label="Предишният месец">
          <ChevronLeft />
        </button>
        <select className="select sm" value={month.m} onChange={(e) => setMonth({ y: month.y, m: +e.target.value })} aria-label="Месец">
          {MONTHS.map((name, i) => (
            <option key={name} value={i}>
              {name}
            </option>
          ))}
        </select>
        <select className="select sm year" value={month.y} onChange={(e) => setMonth({ y: +e.target.value, m: month.m })} aria-label="Година">
          {years.map((y) => (
            <option key={y} value={y}>
              {y}
            </option>
          ))}
        </select>
        <button type="button" className="btn ghost icon sm" disabled={!canNext} onClick={() => shift(1)} title="Следващият месец" aria-label="Следващият месец">
          <ChevronRight />
        </button>
      </div>
      <div className="date-pop-grid">
        {WEEK.map((w) => (
          <span key={w} className="wd">
            {w}
          </span>
        ))}
        {cells.map((c) => (
          <button
            key={c.iso}
            type="button"
            disabled={!fits(c.iso)}
            className={[c.other && 'other', c.iso === value && 'sel', c.iso === today && 'today'].filter(Boolean).join(' ') || undefined}
            aria-label={bgDate(c.iso)}
            onClick={() => onPick(c.iso)}
          >
            {c.day}
          </button>
        ))}
      </div>
      <div className="date-pop-foot">
        <button type="button" className="btn ghost sm" disabled={!fits(today)} onClick={() => onPick(today)}>
          Днес
        </button>
      </div>
    </div>,
    document.body,
  );
}

export function TimeInput(props: {
  /** "HH:mm" */
  value: string;
  onChange: (hhmm: string) => void;
  disabled?: boolean;
  /** 'input' (the default) or 'input sm' */
  className?: string;
  style?: CSSProperties;
  title?: string;
  ariaLabel?: string;
}) {
  const { value, onChange } = props;
  const [draft, setDraft] = useState<string | null>(null);
  const typed = draft === null ? null : parseTime(draft);
  const bad = draft !== null && draft.trim() !== '' && !typed;

  const commit = () => {
    if (typed && typed !== value) onChange(typed);
    setDraft(null);
  };

  return (
    <input
      type="text"
      className={(props.className ?? 'input') + ' time-input'}
      style={props.style}
      value={draft ?? value}
      placeholder="чч:мм"
      inputMode="numeric"
      autoComplete="off"
      spellCheck={false}
      maxLength={5}
      disabled={props.disabled}
      title={props.title ?? 'чч:мм — 24 часа'}
      aria-label={props.ariaLabel}
      aria-invalid={bad || undefined}
      onChange={(e) => {
        const t = e.target.value;
        setDraft(t);
        // a whole time (with its minutes) is passed on at once; "5" or "530" when the box is left
        const hhmm = parseTime(t);
        if (hhmm && /^(\d{1,2}[:. ]\d{2}|\d{4})$/.test(t.trim()) && hhmm !== value) onChange(hhmm);
      }}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === 'Enter') commit();
        else if (e.key === 'Escape' && draft !== null) {
          e.stopPropagation();
          setDraft(null);
        }
      }}
    />
  );
}

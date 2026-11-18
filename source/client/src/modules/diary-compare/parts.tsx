import { useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { X } from 'lucide-react';
import { Modal } from '@/components/ui';
import { DcTable, type DcColumn } from './DcTable';
import { HELP_TOPICS, Help, helpTopic } from './help';
import { count } from './format';
import type { CoverageMonth, DcOptions, DetailDto, DetailRow, FileRow, Kpi, MonthDto, Step } from './types';

// The standalone app's small controls (Controls/SimpleControls.cs, FileListPanel,
// CoverageStrip, GettingStartedPanel, DetailView, Help/HelpForm, SettingsForm).

// ===================================================================== pills

export function CatPill({ cat, text, style }: { cat: number; text: string; style?: CSSProperties }) {
  return (
    <span className="dc-pill" style={{ background: `var(--dc-c${cat}-bg)`, color: `var(--dc-c${cat})`, ...style }}>
      {text}
    </span>
  );
}

export function SevPill({ sev, text }: { sev: number; text: string }) {
  return (
    <span className="dc-pill" style={{ background: `var(--dc-s${sev}-bg)`, color: `var(--dc-s${sev})` }}>
      {text}
    </span>
  );
}

// ===================================================================== SectionHeader ① … ④

export function SectionHeader(props: { n: string; text: string; color: string; done?: boolean; tip: string; onHelp: () => void }) {
  return (
    <div className="dc-sec" title={props.tip + '\n\nЩракнете „?“ за повече помощ.'}>
      <span className="num" style={{ background: props.done ? 'var(--dc-acc)' : props.color }}>
        {props.done ? '✓' : props.n}
      </span>
      <span className="tx">{props.text}</span>
      <button type="button" className="q" onClick={props.onHelp} aria-label="Помощ">
        ?
      </button>
    </div>
  );
}

// ===================================================================== FileListPanel

const DIARY_EXT = ['.csv', '.txt', '.xls', '.xlsx', '.xlsm'];
const collator = new Intl.Collator('bg', { sensitivity: 'accent' });

function chooseFiles(): Promise<File[]> {
  return new Promise((resolve) => {
    const input = document.createElement('input');
    input.type = 'file';
    input.multiple = true;
    // the desktop's filter "Дневници (*.csv;*.txt;*.xls;*.xlsx;*.xlsm)"; the browser
    // dialog still lets the user switch to all files, as the desktop's did
    input.accept = DIARY_EXT.join(',');
    input.style.display = 'none';
    input.onchange = () => {
      const list = input.files ? Array.from(input.files) : [];
      input.remove();
      resolve(list);
    };
    document.body.appendChild(input);
    input.click();
  });
}

function readDir(dir: FileSystemDirectoryEntry): Promise<FileSystemEntry[]> {
  return new Promise((resolve) => {
    const reader = dir.createReader();
    const all: FileSystemEntry[] = [];
    const next = () =>
      reader.readEntries(
        (batch) => {
          if (batch.length === 0) resolve(all);
          else {
            all.push(...batch);
            next();
          }
        },
        () => resolve(all),
      );
    next();
  });
}

function fileOf(entry: FileSystemFileEntry): Promise<File | null> {
  return new Promise((resolve) => entry.file((f) => resolve(f), () => resolve(null)));
}

// FileListPanel.OnDragDrop: files as they are; a folder gives its diary files
// (not its sub-folders), sorted by name.
async function droppedFiles(dt: DataTransfer): Promise<File[]> {
  const entries: (FileSystemEntry | null)[] = [];
  const plain: File[] = [];
  if (dt.items && dt.items.length) {
    for (const item of Array.from(dt.items)) {
      if (item.kind !== 'file') continue;
      const entry = typeof item.webkitGetAsEntry === 'function' ? item.webkitGetAsEntry() : null;
      if (entry) entries.push(entry);
      else {
        const f = item.getAsFile();
        if (f) plain.push(f);
      }
    }
  } else {
    plain.push(...Array.from(dt.files));
  }
  const out: File[] = [...plain];
  for (const e of entries) {
    if (!e) continue;
    if (e.isDirectory) {
      const children = (await readDir(e as FileSystemDirectoryEntry))
        .filter((c) => c.isFile && DIARY_EXT.some((x) => c.name.toLowerCase().endsWith(x)))
        .sort((a, b) => collator.compare(a.name, b.name));
      for (const c of children) {
        const f = await fileOf(c as FileSystemFileEntry);
        if (f) out.push(f);
      }
    } else if (e.isFile) {
      const f = await fileOf(e as FileSystemFileEntry);
      if (f) out.push(f);
    }
  }
  return out;
}

export function FilePanel(props: {
  side: 'nap' | 'acc';
  files: FileRow[];
  showSort: boolean;
  busy: boolean;
  onAdd: (files: File[]) => void;
  onRemove: (ids: number[]) => void;
  onSort: () => void;
}) {
  const { files } = props;
  const [over, setOver] = useState(false);
  const [sel, setSel] = useState<Set<number>>(() => new Set());
  const anchor = useRef(-1);
  const depth = useRef(0);

  // forget selected files that are gone
  useEffect(() => {
    setSel((prev) => {
      const ids = new Set(files.map((f) => f.id));
      const next = new Set([...prev].filter((id) => ids.has(id)));
      return next.size === prev.size ? prev : next;
    });
  }, [files]);

  const browse = async () => {
    if (props.busy) return;
    const chosen = await chooseFiles();
    if (chosen.length) props.onAdd(chosen);
  };

  const click = (i: number, e: React.MouseEvent) => {
    const id = files[i].id;
    if (e.shiftKey && anchor.current >= 0) {
      const a = Math.min(anchor.current, i);
      const b = Math.max(anchor.current, i);
      setSel(new Set(files.slice(a, b + 1).map((f) => f.id)));
    } else if (e.ctrlKey || e.metaKey) {
      setSel((prev) => {
        const s = new Set(prev);
        if (s.has(id)) s.delete(id);
        else s.add(id);
        return s;
      });
      anchor.current = i;
    } else {
      setSel(new Set([id]));
      anchor.current = i;
    }
  };

  const dragProps = {
    onDragEnter: (e: React.DragEvent) => {
      if (!e.dataTransfer.types.includes('Files')) return;
      e.preventDefault();
      depth.current++;
      setOver(true);
    },
    onDragOver: (e: React.DragEvent) => {
      if (!e.dataTransfer.types.includes('Files')) return;
      e.preventDefault();
      e.dataTransfer.dropEffect = 'copy';
    },
    onDragLeave: () => {
      depth.current = Math.max(0, depth.current - 1);
      if (depth.current === 0) setOver(false);
    },
    onDrop: (e: React.DragEvent) => {
      e.preventDefault();
      depth.current = 0;
      setOver(false);
      if (props.busy) return;
      void droppedFiles(e.dataTransfer).then((list) => {
        if (list.length) props.onAdd(list);
      });
    },
  };

  return (
    <div className={`dc-files ${props.side}${over ? ' over' : ''}`} {...dragProps}>
      <div className="dc-files-box">
        {files.length === 0 ? (
          <div className="dc-drop" onClick={() => void browse()} role="button" tabIndex={0} onKeyDown={(e) => e.key === 'Enter' && void browse()}>
            {'Плъзнете файловете тук\nили щракнете, за да ги изберете'}
          </div>
        ) : (
          <div
            className="dc-flist"
            tabIndex={0}
            onKeyDown={(e) => {
              if (e.key === 'Delete') {
                e.preventDefault();
                props.onRemove([...sel]);
              } else if ((e.ctrlKey || e.metaKey) && e.code === 'KeyA') {
                e.preventDefault();
                setSel(new Set(files.map((f) => f.id)));
              }
            }}
          >
            <table>
              <colgroup>
                <col />
                <col style={{ width: 114 }} />
                <col style={{ width: 50 }} />
              </colgroup>
              <thead>
                <tr>
                  <th>Файл</th>
                  <th>Период</th>
                  <th className="r">Редове</th>
                </tr>
              </thead>
              <tbody>
                {files.map((f, i) => (
                  <tr
                    key={f.id}
                    className={`${sel.has(f.id) ? 'sel' : ''} ${f.tone}`}
                    title={f.tip}
                    onMouseDown={(e) => {
                      if (e.button === 0) click(i, e);
                    }}
                  >
                    <td>{f.fileName}</td>
                    <td>{f.period}</td>
                    <td className="r">{f.rows}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      <div className="dc-fbtns">
        <button className="dc-btn" style={{ width: 100 }} onClick={() => void browse()} disabled={props.busy}>
          + Добави…
        </button>
        <button className="dc-btn" style={{ width: 92 }} onClick={() => props.onRemove([...sel])} disabled={props.busy}>
          Премахни
        </button>
        {props.showSort && (
          <button className="dc-btn" style={{ width: 86 }} onClick={props.onSort} disabled={props.busy}>
            Подреди
          </button>
        )}
      </div>
    </div>
  );
}

// ===================================================================== DateTimePicker "MM.yyyy" with ShowUpDown

export function MonthSpinner({ value, onChange, title }: { value: MonthDto; onChange: (key: string) => void; title: string }) {
  const [seg, setSeg] = useState<'m' | 'y'>('m');
  const [typed, setTyped] = useState('');
  const ref = useRef<HTMLInputElement>(null);
  const year = value.year;
  const month = value.month;

  const emit = (y: number, m: number) => {
    if (m < 1) {
      m = 12;
      y -= 1;
    } else if (m > 12) {
      m = 1;
      y += 1;
    }
    y = Math.min(2200, Math.max(1900, y));
    onChange(`${String(y).padStart(4, '0')}-${String(m).padStart(2, '0')}`);
  };

  // the desktop picker wraps the month within the year (12 → 01 keeps the year)
  const step = (d: number) => {
    if (seg === 'm') {
      let m = month + d;
      if (m < 1) m = 12;
      if (m > 12) m = 1;
      emit(year, m);
    } else emit(year + d, month);
  };

  const select = (s: 'm' | 'y') => {
    setSeg(s);
    setTyped('');
    requestAnimationFrame(() => {
      const el = ref.current;
      if (!el) return;
      if (s === 'm') el.setSelectionRange(0, 2);
      else el.setSelectionRange(3, 7);
    });
  };

  useLayoutEffect(() => {
    const el = ref.current;
    if (el && document.activeElement === el) {
      if (seg === 'm') el.setSelectionRange(0, 2);
      else el.setSelectionRange(3, 7);
    }
  }, [value.key, seg]);

  return (
    <div className="dc-spin" title={title}>
      <input
        ref={ref}
        readOnly
        value={value.label}
        onMouseUp={() => {
          const el = ref.current;
          select(el && (el.selectionStart ?? 0) >= 3 ? 'y' : 'm');
        }}
        onFocus={() => select(seg)}
        onKeyDown={(e) => {
          if (e.key === 'ArrowUp') {
            e.preventDefault();
            step(1);
          } else if (e.key === 'ArrowDown') {
            e.preventDefault();
            step(-1);
          } else if (e.key === 'ArrowRight' || e.key === '.' || (e.key === 'Tab' && !e.shiftKey && seg === 'm')) {
            if (seg === 'm') {
              e.preventDefault();
              select('y');
            }
          } else if (e.key === 'ArrowLeft' || (e.key === 'Tab' && e.shiftKey && seg === 'y')) {
            if (seg === 'y') {
              e.preventDefault();
              select('m');
            }
          } else if (/^\d$/.test(e.key)) {
            e.preventDefault();
            const t = typed + e.key;
            if (seg === 'm') {
              const n = Number(t);
              if (t.length === 2 || n > 1) {
                if (n >= 1 && n <= 12) emit(year, n);
                setTyped('');
                select('y');
              } else setTyped(t);
            } else {
              if (t.length === 4) {
                emit(Number(t), month);
                setTyped('');
              } else setTyped(t);
            }
          }
        }}
        onBlur={() => setTyped('')}
      />
      <div className="arrows">
        <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => step(1)} aria-label="Напред">
          ▲
        </button>
        <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => step(-1)} aria-label="Назад">
          ▼
        </button>
      </div>
    </div>
  );
}

// ===================================================================== NumericUpDown

export function NumberSpinner(props: {
  value: number;
  onChange: (v: number) => void;
  min: number;
  max: number;
  step: number;
  decimals: number;
  title?: string;
  className?: string;
  disabled?: boolean;
}) {
  const fmt = (v: number) => v.toFixed(props.decimals).replace('.', ',');
  const [text, setText] = useState(fmt(props.value));
  useEffect(() => setText(fmt(props.value)), [props.value, props.decimals]); // eslint-disable-line react-hooks/exhaustive-deps
  const clamp = (v: number) => Math.min(props.max, Math.max(props.min, v));
  const round = (v: number) => Number(clamp(v).toFixed(props.decimals));
  const commit = () => {
    const n = Number(text.trim().replace(/\s/g, '').replace(',', '.'));
    if (text.trim() === '' || !Number.isFinite(n)) setText(fmt(props.value));
    else {
      const v = round(n);
      setText(fmt(v));
      if (v !== props.value) props.onChange(v);
    }
  };
  const bump = (d: number) => {
    const v = round(props.value + d * props.step);
    setText(fmt(v));
    if (v !== props.value) props.onChange(v);
  };
  return (
    <div className={`dc-spin ${props.className ?? ''}`} title={props.title} style={props.disabled ? { opacity: 0.55 } : undefined}>
      <input
        value={text}
        disabled={props.disabled}
        onChange={(e) => setText(e.target.value)}
        onBlur={commit}
        onKeyDown={(e) => {
          if (e.key === 'Enter') commit();
          else if (e.key === 'ArrowUp') {
            e.preventDefault();
            bump(1);
          } else if (e.key === 'ArrowDown') {
            e.preventDefault();
            bump(-1);
          }
        }}
      />
      <div className="arrows">
        <button type="button" tabIndex={-1} disabled={props.disabled} onMouseDown={(e) => e.preventDefault()} onClick={() => bump(1)} aria-label="Повече">
          ▲
        </button>
        <button type="button" tabIndex={-1} disabled={props.disabled} onMouseDown={(e) => e.preventDefault()} onClick={() => bump(-1)} aria-label="По-малко">
          ▼
        </button>
      </div>
    </div>
  );
}

// ===================================================================== CoverageStrip

export function CoverageStrip(props: { months: CoverageMonth[]; from: MonthDto; to: MonthDto; onSelect: (fromKey: string, toKey: string) => void }) {
  const { months } = props;
  const ref = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 0, h: 0 });
  const [hover, setHover] = useState(-1);
  const [drag, setDrag] = useState<{ a: number; b: number } | null>(null);

  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const measure = () => setSize({ w: el.clientWidth, h: el.clientHeight });
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const n = months.length;
  const labelW = 96;
  const cw = n === 0 ? 0 : (size.w - labelW - 2) / n;
  const headerH = 18;
  const gap = 4;
  const rowH = Math.max(14, Math.floor((size.h - headerH - gap - 2) / 2));
  const minIndex = n ? months[0].index : 0;

  const indexAt = (clientX: number, clamp: boolean) => {
    const el = ref.current;
    if (!el || n === 0) return -1;
    const x = clientX - el.getBoundingClientRect().left;
    if (!clamp && x < labelW) return -1;
    const i = Math.floor((x - labelW) / Math.max(1, cw));
    if (clamp) return Math.min(n - 1, Math.max(0, i));
    return i >= 0 && i < n ? i : -1;
  };

  // the selection drawn: the drag in progress, else the period window
  let selA = -1;
  let selB = -1;
  if (drag) {
    selA = Math.min(drag.a, drag.b);
    selB = Math.max(drag.a, drag.b);
  } else if (n) {
    selA = Math.max(0, props.from.index - minIndex);
    selB = Math.min(n - 1, props.to.index - minIndex);
  }

  const labelEvery = cw >= 30 ? 1 : cw >= 16 ? 3 : 6;
  const tip =
    hover >= 0 && hover < n
      ? `${months[hover].label} · НАП: ${count(months[hover].nap)} реда · Счетоводство: ${count(months[hover].acc)} реда`
      : 'Щракнете или влачете върху месеците, за да изберете период (Shift+щракване разширява избора).';

  const onDown = (e: React.MouseEvent) => {
    if (e.button !== 0 || n === 0) return;
    const i = indexAt(e.clientX, false);
    if (i < 0) return;
    e.preventDefault();
    let a = i;
    if (e.shiftKey) a = Math.max(0, Math.min(n - 1, props.from.index - minIndex));
    const start = { a, b: i };
    setDrag(start);
    let last = start;
    const move = (ev: MouseEvent) => {
      const j = indexAt(ev.clientX, true);
      if (j < 0) return;
      last = { a, b: j };
      setDrag(last);
    };
    const up = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      setDrag(null);
      const lo = Math.min(last.a, last.b);
      const hi = Math.max(last.a, last.b);
      props.onSelect(months[lo].key, months[hi].key);
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  };

  const out: ReactNode[] = [];
  if (n > 0 && size.w > 0) {
    out.push(
      <div key="ln" className="lab nap" style={{ top: headerH, height: rowH }}>
        НАП
      </div>,
      <div key="la" className="lab acc" style={{ top: headerH + rowH + gap, height: rowH }}>
        Счетоводство
      </div>,
    );
    if (selB >= selA && selA >= 0)
      out.push(<div key="sel" className="sel" style={{ left: labelW + selA * cw, top: 0.5, width: (selB - selA + 1) * cw, height: size.h - 1.5 }} />);
    const pad = Math.min(2, cw * 0.1);
    for (let i = 0; i < n; i++) {
      const m = months[i];
      const x = labelW + i * cw;
      const inSel = i >= selA && i <= selB;
      if (i % labelEvery === 0 || m.month === 1) {
        const label = cw >= 40 || m.month === 1 || i === 0 ? m.short : String(m.month).padStart(2, '0');
        out.push(
          <div key={'h' + i} className={`mh${inSel ? ' in' : ''}${i === hover ? ' hov' : ''}`} style={{ left: x - 8, width: cw + 16 }}>
            <span>{label}</span>
          </div>,
        );
      }
      const w = cw - pad * 2;
      if (w >= 1) {
        const showText = w >= 24;
        out.push(
          <div key={'n' + i} className={`cell ${m.nap > 0 ? 'nap' : 'e'}${i === hover ? ' hov' : ''}`} style={{ left: x + pad, top: headerH, width: w, height: rowH }}>
            {showText ? (m.nap > 0 ? count(m.nap) : '–') : null}
          </div>,
          <div key={'a' + i} className={`cell ${m.acc > 0 ? 'acc' : 'e'}${i === hover ? ' hov' : ''}`} style={{ left: x + pad, top: headerH + rowH + gap, width: w, height: rowH }}>
            {showText ? (m.acc > 0 ? count(m.acc) : '–') : null}
          </div>,
        );
      }
    }
  }

  return (
    <div
      ref={ref}
      className="dc-strip"
      title={tip}
      onMouseDown={onDown}
      onMouseMove={(e) => {
        const i = indexAt(e.clientX, false);
        if (i !== hover) setHover(i);
      }}
      onMouseLeave={() => setHover(-1)}
    >
      {n === 0 ? <div className="empty">Няма заредени данни – добавете справката от НАП и дневника от счетоводството вляво.</div> : out}
    </div>
  );
}

// ===================================================================== KPI tiles

export interface KpiDef {
  key: string;
  caption: string;
  color: string;
  filter: string | null;
  wide?: boolean;
  /** a little wider – its second line names „Само период“ (2026-11-17) */
  mid?: boolean;
}

export const KPI_DEFS: KpiDef[] = [
  { key: 'nap', caption: 'Записи НАП', color: 'var(--dc-nap)', filter: null },
  { key: 'acc', caption: 'Записи счет.', color: 'var(--dc-acc)', filter: null },
  { key: 'match', caption: 'Съвпадат', color: 'var(--dc-c0)', filter: 'match', mid: true },
  { key: 'diff', caption: 'С разлики', color: 'var(--dc-c1)', filter: 'different' },
  { key: 'prob', caption: 'Вероятни', color: 'var(--dc-c2)', filter: 'probable' },
  { key: 'other', caption: 'Друг период', color: 'var(--dc-c3)', filter: 'otherPeriod' },
  { key: 'onlyNap', caption: 'Само в НАП', color: 'var(--dc-c4)', filter: 'onlyNap' },
  { key: 'onlyAcc', caption: 'Само в счет.', color: 'var(--dc-c5)', filter: 'onlyAcc' },
  { key: 'notInReport', caption: 'Не се очакват', color: 'var(--dc-c6)', filter: 'notInReport' },
  { key: 'vat', caption: 'Разлика в ДДС кредита', color: 'var(--dc-accent)', filter: null, wide: true },
];

export function KpiRow({ kpis, onFilter, hide }: { kpis: Record<string, Kpi> | null; onFilter: (f: string) => void; hide?: string[] }) {
  return (
    <div className="dc-kpis">
      {KPI_DEFS.filter((d) => !hide?.includes(d.key)).map((d) => {
        const k = kpis?.[d.key];
        const clickable = d.filter !== null;
        const tip = k
          ? `${d.caption}: ${k.value}\n${k.details}` + (clickable ? '\n\nЩракнете, за да видите тези документи.' : '')
          : 'Стойностите се появяват след „Сравни“.';
        return (
          <div
            key={d.key}
            className={`dc-kpi${d.wide ? ' wide' : ''}${d.mid ? ' mid' : ''}${clickable ? ' click' : ''}`}
            style={{ '--kpi': d.color } as CSSProperties}
            title={tip}
            onClick={() => {
              if (k && d.filter) onFilter(d.filter);
            }}
          >
            <div className="c">{d.caption}</div>
            <div className="v">{k ? k.value : '—'}</div>
            <div className="s">{k ? k.sub : ''}</div>
          </div>
        );
      })}
    </div>
  );
}

// ===================================================================== GettingStartedPanel

const TIPS = [
  'Може да заредите цялата година, а да проверите само няколко месеца – документите от другите месеци помагат да се открият записаните в различен месец.',
  'След сравнението щракнете върху ред в резултатите – отдолу ще видите НАП и счетоводството един до друг, с оцветени разлики и съвет какво да направите.',
  'Щракнете върху плочка с число в горната част, за да видите само тези документи.',
  'Натиснете F1 по всяко време за помощ. Знакът „?“ до всяко поле обяснява какво се въвежда там.',
  'Може да плъзнете цяла папка с месечни файлове в поле 2 – всички файлове от нея ще бъдат добавени.',
];

export function GettingStarted({ steps, canCompare, onCompare, onHelp }: { steps: Step[]; canCompare: boolean; onCompare: () => void; onHelp: () => void }) {
  const [tip] = useState(() => TIPS[Math.floor(Math.random() * TIPS.length)]);
  const current = steps.findIndex((s) => !s.done);
  return (
    <div className="dc-start">
      <div className="dc-start-in">
        <h2>Как да започнете</h2>
        <div className="lead">Сравнете обявеното от доставчиците в НАП с дневника за покупките от счетоводството в четири стъпки.</div>
        {steps.map((s, i) => (
          <div className="dc-step" key={i}>
            <span className={`c ${s.done ? 'done' : i === current ? 'cur' : 'todo'}`}>{s.done ? '✓' : i + 1}</span>
            <div>
              <div className={`t${i === current ? ' cur' : ''}`}>
                {s.title}
                {i === current ? '   ← следваща стъпка' : ''}
              </div>
              <div className={`st${s.done ? ' done' : ''}`}>{s.status}</div>
            </div>
          </div>
        ))}
        <div className="dc-start-act">
          <button className="dc-primary" disabled={!canCompare} onClick={onCompare}>
            {'Сравни   (F5)'}
          </button>
          <button className="dc-link" style={{ fontSize: 13 }} onClick={onHelp}>
            Как се работи с програмата? (F1)
          </button>
        </div>
        <div className="dc-tipbox">Съвет: {tip}</div>
      </div>
    </div>
  );
}

// ===================================================================== DetailView

const DETAIL_COLUMNS: DcColumn<DetailRow & { i: number }>[] = [
  { key: 'field', header: 'Поле', width: 230, text: (r) => r.field, cellClass: (r) => (r.section ? 'sec' : undefined), cellTip: (r) => r.tip },
  {
    key: 'nap',
    header: 'НАП',
    width: 200,
    fill: 50,
    tint: 'nap',
    text: (r) => r.nap,
    cellClass: (r) => (r.sev !== null ? `sev${r.sev}` : r.section ? undefined : 'tnap'),
  },
  {
    key: 'acc',
    header: 'Счетоводство',
    width: 200,
    fill: 50,
    tint: 'acc',
    text: (r) => r.acc,
    cellClass: (r) => (r.sev !== null ? `sev${r.sev}` : r.section ? undefined : 'tacc'),
  },
  { key: 'delta', header: 'Разлика', width: 120, align: 'right', text: (r) => r.delta, cellClass: (r) => (r.sev !== null ? `fsev${r.sev}` : undefined) },
];

export function DetailView({ detail, categories }: { detail: DetailDto | null; categories: { key: number; longText: string }[] }) {
  const rows = useMemo(() => (detail ? detail.rows.map((r, i) => ({ ...r, i })) : []), [detail]);
  return (
    <div className="dc-detail">
      {!detail ? (
        <div className="dc-dhead empty">
          Изберете ред от таблицата – тук ще видите НАП и счетоводството един до друг, какво означава разликата и какво да направите.
        </div>
      ) : (
        <div className="dc-dhead" title={detail.tip}>
          <div className="dc-dline">
            <CatPill cat={detail.cat} text={categories.find((c) => c.key === detail.cat)?.longText ?? detail.label} />
            <b>{detail.title}</b>
          </div>
          <div className="dc-dtext">{detail.meaning}</div>
          {detail.check && (
            <div className="dc-dadv">
              <span className="cap chk">Различно ДДС третиране:</span>
              <span>{detail.check}</span>
            </div>
          )}
          {detail.match ? (
            <div className="dc-dok">Не е нужно действие.</div>
          ) : (
            <>
              <div className="dc-dadv">
                <span className="cap acc">Ако е грешно в счетоводството:</span>
                <span>{detail.fixAccounting}</span>
              </div>
              <div className="dc-dadv">
                <span className="cap nap">{detail.napDeclared ? 'Ако е грешно при доставчика:' : 'Ако е грешно в НАП:'}</span>
                <span>{detail.fixNap}</span>
              </div>
            </>
          )}
        </div>
      )}
      <DcTable columns={DETAIL_COLUMNS} rows={rows} rowKey={(r) => r.i} rowHeight={25} autoSelect={false} highlight={false} />
    </div>
  );
}

// ===================================================================== help (HelpForm — stays open while working)

export function HelpPanel({ topic, onTopic, onClose }: { topic: string; onTopic: (id: string) => void; onClose: () => void }) {
  const t = helpTopic(topic);
  const bodyRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    bodyRef.current?.scrollTo?.(0, 0);
  }, [topic]);
  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [onClose]);

  const cats = ['Съвпада', 'Разлики', 'Вероятно', 'Друг период', 'Само в НАП', 'Само в счет.', 'Не се очаква', 'Само период'];
  return createPortal(
    <div className="dc-tokens dc-help" role="dialog" aria-label="Помощ – Сравнение на дневници">
      <div className="dc-help-head">
        Помощ – Сравнение на дневници
        <span className="spacer" />
        <button className="btn ghost icon sm" onClick={onClose} title="Затвори (Esc)">
          <X />
        </button>
      </div>
      <div className="dc-help-main">
        <div className="dc-help-topics">
          <h3>Теми</h3>
          {HELP_TOPICS.map((x) => (
            <button key={x.id} className={x.id === t.id ? 'on' : ''} onClick={() => onTopic(x.id)}>
              {x.title}
            </button>
          ))}
        </div>
        <div className="dc-help-body" ref={bodyRef}>
          <h2>{t.title}</h2>
          {t.blocks.map((b, i) => {
            switch (b.kind) {
              case 'heading':
                return <h3 key={i}>{b.text}</h3>;
              case 'para':
                return <p key={i}>{b.text}</p>;
              case 'bullets':
                return (
                  <div key={i}>
                    {b.items.map((x, j) => (
                      <div className="dc-help-pair" key={j}>
                        <span className="dc-help-dot" />
                        <span>{x}</span>
                      </div>
                    ))}
                    <div className="dc-help-gap" />
                  </div>
                );
              case 'steps':
                return (
                  <div key={i}>
                    {b.items.map((x, j) => (
                      <div className="dc-help-pair" key={j}>
                        <span className="dc-help-num">{j + 1}</span>
                        <span>{x}</span>
                      </div>
                    ))}
                    <div className="dc-help-gap" />
                  </div>
                );
              case 'legend':
                return (
                  <div className="dc-help-pair" key={i}>
                    <CatPill cat={b.cat} text={cats[b.cat]} />
                    <span>{b.text}</span>
                  </div>
                );
              case 'key':
                return (
                  <div className="dc-help-pair" key={i}>
                    <span className="dc-key">{b.keys}</span>
                    <span>{b.text}</span>
                  </div>
                );
              case 'tip':
                return (
                  <div className="dc-tipbox bar" key={i} style={{ margin: '4px 0 10px' }}>
                    Съвет: {b.text}
                  </div>
                );
            }
          })}
        </div>
      </div>
      <div className="dc-help-foot">
        Помощта може да остане отворена, докато работите. Отваря се отново с F1.
        <span className="spacer" />
        <button className="dc-btn" style={{ width: 110, height: 34 }} onClick={onClose}>
          Затвори
        </button>
      </div>
    </div>,
    document.body,
  );
}

export { Help };

// ===================================================================== SettingsForm („Още настройки")

export const DEFAULT_OPTIONS: DcOptions = {
  tolerance: 0,
  compareNames: true,
  compareDescriptions: false,
  weakMatching: true,
  weakMatchMaxDays: 20,
  col8aMode: 'auto',
  periodDelayMonths: 12,
  setApartNotInReport: false,
};

export function SettingsDialog({ options, onSave, onClose, onHelp }: { options: DcOptions; onSave: (o: DcOptions) => void; onClose: () => void; onHelp: () => void }) {
  const [o, setO] = useState<DcOptions>(options);
  const set = <K extends keyof DcOptions>(k: K, v: DcOptions[K]) => setO((p) => ({ ...p, [k]: v }));
  return (
    <Modal
      title="Още настройки"
      onClose={onClose}
      width={580}
      className="dc-tokens"
      footer={
        <>
          <button
            className="dc-btn"
            style={{ width: 170, height: 36 }}
            onClick={() => setO((p) => ({ ...p, compareNames: DEFAULT_OPTIONS.compareNames, compareDescriptions: DEFAULT_OPTIONS.compareDescriptions, weakMatching: DEFAULT_OPTIONS.weakMatching, weakMatchMaxDays: DEFAULT_OPTIONS.weakMatchMaxDays, col8aMode: 'auto', setApartNotInReport: DEFAULT_OPTIONS.setApartNotInReport }))}
          >
            Стандартни настройки
          </button>
          <button className="dc-link" style={{ marginLeft: 12 }} onClick={onHelp}>
            Помощ
          </button>
          <div className="spacer" />
          <button className="dc-primary" style={{ width: 110, height: 36, fontSize: 13 }} onClick={() => onSave(o)}>
            Запази
          </button>
          <button className="dc-btn" style={{ width: 100, height: 36 }} onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="dc-settings">
        <h3>Какво да се показва</h3>
        <label className="ck">
          <input type="checkbox" checked={o.compareNames} onChange={(e) => set('compareNames', e.target.checked)} />
          Показвай разликите в имената на контрагентите
        </label>
        <div className="hint">Различното изписване на името се отбелязва само като информация и не прави документа „с разлики“.</div>
        <label className="ck">
          <input type="checkbox" checked={o.compareDescriptions} onChange={(e) => set('compareDescriptions', e.target.checked)} />
          Показвай разликите във „Вид стока / услуга“
        </label>
        <div className="hint">Изключено по подразбиране – текстовете в тази колона често се различават между програмите.</div>

        <h3>Търсене на съвпадения</h3>
        <label className="ck">
          <input type="checkbox" checked={o.weakMatching} onChange={(e) => set('weakMatching', e.target.checked)} />
          Търси и по-несигурни съвпадения (същият контрагент и сума, различен номер)
        </label>
        <div className={`days${o.weakMatching ? '' : ' off'}`}>
          при разлика в датите до
          <NumberSpinner
            className="days"
            value={o.weakMatchMaxDays}
            min={1}
            max={90}
            step={1}
            decimals={0}
            disabled={!o.weakMatching}
            onChange={(v) => set('weakMatchMaxDays', v)}
          />
          дни
        </div>
        <div className="hint">Такива документи излизат като „Вероятно“ и трябва да се проверят ръчно.</div>

        <h3>Документи, които не може да са в справката на НАП</h3>
        <label className="ck">
          <input type="checkbox" checked={o.setApartNotInReport} onChange={(e) => set('setApartNotInReport', e.target.checked)} />
          Отделяй ги като „Не се очаква“
        </label>
        <div className="hint">
          Протоколи за самоначисляване, митнически документи, документи от чуждестранни доставчици и от месеци, които справката не
          обхваща. Включено – отделят се и не влизат в сумите. Изключено (по подразбиране) – сравняват се като останалите и обикновено
          излизат като „Само в счет.“.
        </div>

        <h3>Колона 8а</h3>
        <div className="hint flush">
          Колона 8а се попълва рядко – при специални доставки, например зърно и метали (чл. 163а ЗДДС). В нея може да има код (напр. „01“) или сума.
          Програмата сама разпознава какво има във всеки файл.
        </div>
        <label className="ck">
          <input type="radio" name="dc8a" checked={o.col8aMode === 'auto'} onChange={() => set('col8aMode', 'auto')} />
          Автоматично (препоръчително)
        </label>
        <label className="ck">
          <input type="radio" name="dc8a" checked={o.col8aMode === 'code'} onChange={() => set('col8aMode', 'code')} />
          Винаги като код („01“ и „1“ са еднакви)
        </label>
        <label className="ck">
          <input type="radio" name="dc8a" checked={o.col8aMode === 'amount'} onChange={() => set('col8aMode', 'amount')} />
          Винаги като сума
        </label>
      </div>
    </Modal>
  );
}

// Col8aValues.ModeText
export function modeText(m: DcOptions['col8aMode']): string {
  return m === 'code' ? 'винаги код' : m === 'amount' ? 'винаги сума' : 'автоматично';
}

// ===================================================================== drop-down menus (ContextMenuStrip)

export interface MenuItem {
  text?: string;
  keys?: string;
  tip?: string;
  onClick?: () => void;
  separator?: boolean;
}

export function PopMenu({ anchor, items, align, onClose }: { anchor: HTMLElement; items: MenuItem[]; align: 'left' | 'right'; onClose: () => void }) {
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState<{ left: number; top: number } | null>(null);
  useLayoutEffect(() => {
    const r = anchor.getBoundingClientRect();
    const w = ref.current?.offsetWidth ?? 260;
    const h = ref.current?.offsetHeight ?? 0;
    const left = align === 'right' ? Math.max(8, r.right - w) : Math.min(window.innerWidth - w - 8, r.left);
    // below the button; above it when the window has no room below (as a WinForms menu flips)
    const below = r.bottom + 2;
    const top = below + h > window.innerHeight - 8 && r.top - h - 2 >= 8 ? r.top - h - 2 : below;
    setPos({ left, top });
  }, [anchor, align]);
  useEffect(() => {
    const down = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node) && !anchor.contains(e.target as Node)) onClose();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('mousedown', down);
    window.addEventListener('keydown', key);
    window.addEventListener('blur', onClose);
    return () => {
      window.removeEventListener('mousedown', down);
      window.removeEventListener('keydown', key);
      window.removeEventListener('blur', onClose);
    };
  }, [anchor, onClose]);
  useEffect(() => {
    ref.current?.querySelector('button')?.focus();
  }, [pos]);
  return createPortal(
    <div className="dc-pop" ref={ref} style={pos ? { left: pos.left, top: pos.top } : { visibility: 'hidden', left: 0, top: 0 }} role="menu">
      {items.map((it, i) =>
        it.separator ? (
          <hr key={i} />
        ) : (
          <button
            key={i}
            role="menuitem"
            title={it.tip}
            onClick={() => {
              onClose();
              it.onClick?.();
            }}
            onKeyDown={(e) => {
              const all = Array.from(ref.current?.querySelectorAll('button') ?? []);
              const k = all.indexOf(e.currentTarget);
              if (e.key === 'ArrowDown') {
                e.preventDefault();
                all[(k + 1) % all.length]?.focus();
              } else if (e.key === 'ArrowUp') {
                e.preventDefault();
                all[(k - 1 + all.length) % all.length]?.focus();
              }
            }}
          >
            {it.text}
            {it.keys && <span className="k">{it.keys}</span>}
          </button>
        ),
      )}
    </div>,
    document.body,
  );
}

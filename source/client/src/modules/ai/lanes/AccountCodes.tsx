// „Дефиниране на подсметка" — the codes Счетоводство Плюс knows for a партида,
// as the accountants listed them (the owner, 2026-12-03). „Счетоводство Плюс -
// Чуждестранни разходи" and (2026-12-15) „Разходи" write one of them to the
// payable (Кт) under „Вид Доставчик", „Приходи" (2026-12-06) to the receivable
// (Дт) under „Вид Клиент" (until 2026-12-07 „Клиент във валута"); the ⓘ beside
// each lists them all, and hovering the code box says what the code in it means.
//
// The first character is the side — A активна, P пасивна, * активно-пасивна.
// For A and P the second letter means the same on both sides, so the list is
// kept once per letter. For the партидни количествени codes (O–Z) the list
// names no method: shown as given. The server accepts the same set
// (AiPurchasesLane.IsKnownCode).
import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Info } from 'lucide-react';

interface CodeTail {
  letter: string;
  kind: string;
  type: string;
  method: string;
  period: string;
}

const tail = (letter: string, kind: string, type: string, method: string, period: string): CodeTail => ({ letter, kind, type, method, period });
const Q = 'количествена';
const V = 'стойностна';

const TAILS: CodeTail[] = [
  tail('A', V, 'крайна', '', ''),
  tail('B', Q, 'крайна', 'без метод', 'няма'),
  tail('C', Q, 'крайна', 'без метод', 'към дата'),
  tail('D', Q, 'крайна', 'без метод', 'годишно'),
  tail('E', Q, 'крайна', 'СПЦ', 'няма'),
  tail('F', Q, 'крайна', 'СПЦ', 'към дата'),
  tail('G', Q, 'крайна', 'СПЦ', 'годишно'),
  tail('H', Q, 'крайна', 'валута', 'няма'),
  tail('I', Q, 'крайна', 'валута', 'към дата'),
  tail('J', Q, 'крайна', 'валута', 'годишно'),
  tail('K', Q, 'крайна', 'FIFO', 'няма'),
  tail('L', Q, 'крайна', 'FIFO', 'към дата'),
  tail('M', Q, 'крайна', 'FIFO', 'годишно'),
  tail('N', V, 'партидна', '', ''),
  tail('O', Q, 'партидна', '', 'няма'),
  tail('P', Q, 'партидна', '', 'към дата'),
  tail('Q', Q, 'партидна', '', 'годишно'),
  tail('R', Q, 'партидна', '', 'няма'),
  tail('S', Q, 'партидна', '', 'към дата'),
  tail('T', Q, 'партидна', '', 'годишно'),
  tail('U', Q, 'партидна', '', 'няма'),
  tail('V', Q, 'партидна', '', 'към дата'),
  tail('W', Q, 'партидна', '', 'годишно'),
  tail('X', Q, 'партидна', '', 'няма'),
  tail('Y', Q, 'партидна', '', 'към дата'),
  tail('Z', Q, 'партидна', '', 'годишно'),
];

// Активно-пасивни: only these two.
const BOTH: { code: string; kind: string; type: string }[] = [
  { code: '*A', kind: V, type: 'крайна' },
  { code: '*B', kind: V, type: 'партидна' },
];

const SIDES: Record<string, string> = { A: 'Активна', P: 'Пасивна', '*': 'Активно-пасивна' };

/** The code as the box keeps it: no spaces or "|", upper case, two characters at most. */
export function cleanCode(raw: string): string {
  return raw.replace(/[\s|]/g, '').toUpperCase().slice(0, 2);
}

function lookup(code: string): { side: string; kind: string; type: string; method: string; period: string } | null {
  if (code.length !== 2) return null;
  const side = SIDES[code[0]];
  if (!side) return null;
  if (code[0] === '*') {
    const b = BOTH.find((x) => x.code === code);
    return b ? { side, kind: b.kind, type: b.type, method: '', period: '' } : null;
  }
  const t = TAILS.find((x) => x.letter === code[1]);
  return t ? { side, kind: t.kind, type: t.type, method: t.method, period: t.period } : null;
}

export function isKnownCode(code: string): boolean {
  return lookup(code) !== null;
}

/** One line for the box's hover: „PV — Пасивна, количествена, партидна, период за преоценка: към дата".
 *  `option`: the switch the ⓘ sits beside on this lane. */
export function describeCode(code: string, option = 'Вид Доставчик'): string {
  if (!code) return `Въведете код от две латински букви — списъкът е в ⓘ до „${option}“.`;
  const c = lookup(code);
  if (!c) return `„${code}“ — непознат код. Списъкът е в ⓘ до „${option}“.`;
  const parts = [c.side, c.kind, c.type];
  if (c.method) parts.push(c.method === 'без метод' ? c.method : 'метод: ' + c.method);
  if (c.period) parts.push('период за преоценка: ' + c.period);
  return `${code} — ${parts.join(', ')}`;
}

// ===== the ⓘ: every code, on hover or (kept open) on a click =====

/** `side`: whose code — the supplier's payable (Кт, the default) or the client's receivable (Дт). */
export function AccountCodesInfo({ current, side = 'supplier' }: { current: string[]; side?: 'supplier' | 'client' }) {
  const btn = useRef<HTMLButtonElement>(null);
  const [mode, setMode] = useState<null | 'hover' | 'pinned'>(null);
  const timer = useRef<number | undefined>(undefined);
  const stay = () => window.clearTimeout(timer.current);
  // leaving the ⓘ for the list must not close it: a short grace period
  const leave = () => {
    stay();
    timer.current = window.setTimeout(() => setMode((m) => (m === 'hover' ? null : m)), 200);
  };
  useEffect(() => () => window.clearTimeout(timer.current), []);

  return (
    <>
      <button
        type="button"
        ref={btn}
        className={`ail-info${mode ? ' on' : ''}`}
        aria-label={`Кодовете към ${side === 'client' ? 'Дт' : 'Кт'} сметката — „Дефиниране на подсметка“`}
        aria-haspopup="dialog"
        aria-expanded={mode !== null}
        onMouseEnter={() => {
          stay();
          setMode((m) => m ?? 'hover');
        }}
        onMouseLeave={leave}
        onClick={() => {
          stay();
          setMode((m) => (m === 'pinned' ? null : 'pinned'));
        }}
      >
        <Info />
      </button>
      {mode && btn.current && (
        <CodesList
          anchor={btn.current}
          current={current}
          side={side}
          onEnter={stay}
          onLeave={() => {
            if (mode === 'hover') leave();
          }}
          onClose={() => {
            stay();
            setMode(null);
          }}
        />
      )}
    </>
  );
}

function Code({ code, current }: { code: string; current: string[] }) {
  return <span className={current.includes(code) ? 'cur' : undefined}>{code}</span>;
}

// The codes the file gets now. `current` is [the code of a document not in EUR,
// the code of a EUR one] with „Вид Доставчик" on — since 2026-12-06 Счетоводство
// Плюс takes another code than PN only with a currency, so a EUR document keeps
// PN under either choice — and just ['PN'] with it off. „Вид Клиент" the same
// way with AN (2026-12-06; under „Клиент неколичествен - валута" both are AN
// unless another code is typed). An unknown code is left out: its box is tinted
// and says so.
function InEffect({ current }: { current: string[] }) {
  const [currency, eur] = current;
  if (current.length < 2 || currency === eur) {
    const code = current.find(isKnownCode);
    if (!code) return null;
    return (
      <div className="ail-codes-sides">
        <span className="cur">{code}</span> — кодът, който се записва при текущия избор
      </div>
    );
  }
  return (
    <div className="ail-codes-sides">
      {isKnownCode(currency) && (
        <>
          <span className="cur">{currency}</span> — документ във валута, различна от евро
          {' · '}
        </>
      )}
      <span className="cur">{eur}</span> — документ в евро
    </div>
  );
}

// At page level (portal), beside the ⓘ: the side panel scrolls, and a box inside
// it would be cut off.
function CodesList(props: {
  anchor: HTMLElement;
  current: string[];
  side: 'supplier' | 'client';
  onEnter: () => void;
  onLeave: () => void;
  onClose: () => void;
}) {
  const { anchor, current, onClose } = props;
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState<{ left: number; top: number; maxHeight: number } | null>(null);

  useLayoutEffect(() => {
    const place = () => {
      const r = anchor.getBoundingClientRect();
      const el = ref.current;
      const maxHeight = window.innerHeight - 16;
      const w = el?.offsetWidth ?? 480;
      const h = Math.min(el?.scrollHeight ?? 400, maxHeight);
      let left = r.right + 10;
      if (left + w > window.innerWidth - 8) left = Math.max(8, window.innerWidth - w - 8);
      let top = r.top - 12;
      if (top + h > window.innerHeight - 8) top = Math.max(8, window.innerHeight - h - 8);
      setPos({ left, top, maxHeight });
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
      if (ref.current && !ref.current.contains(t) && !anchor.contains(t)) onClose();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('mousedown', down);
    window.addEventListener('keydown', key);
    return () => {
      window.removeEventListener('mousedown', down);
      window.removeEventListener('keydown', key);
    };
  }, [anchor, onClose]);

  return createPortal(
    <div
      ref={ref}
      className="popover ail-codes"
      role="dialog"
      aria-label="Дефиниране на подсметка"
      style={pos ? { left: pos.left, top: pos.top, maxHeight: pos.maxHeight } : { left: 0, top: 0, visibility: 'hidden' }}
      onMouseEnter={props.onEnter}
      onMouseLeave={props.onLeave}
    >
      <div className="ail-codes-head">
        <b>Дефиниране на подсметка</b>
        <span>{props.side === 'client' ? 'кодът към Дт сметката (клиента) във файла' : 'кодът към Кт сметката (доставчика) във файла'}</span>
        <div className="ail-codes-sides">
          Първа буква: <b>A</b> — активна · <b>P</b> — пасивна · <b>*</b> — активно-пасивна
        </div>
        <InEffect current={current} />
      </div>
      <div className="ail-codes-body">
        <table className="ail-codes-table">
          <thead>
            <tr>
              <th>Код</th>
              <th>Сметка</th>
              <th>Вид</th>
              <th>Метод</th>
              <th>Период за преоценка</th>
            </tr>
          </thead>
          <tbody>
            {TAILS.map((t) => (
              <tr key={t.letter} className={t.letter === 'N' ? 'sep' : undefined}>
                <td className="code">
                  <Code code={'A' + t.letter} current={current} /> · <Code code={'P' + t.letter} current={current} />
                </td>
                <td>{t.kind}</td>
                <td>{t.type}</td>
                <td>{t.method}</td>
                <td>{t.period}</td>
              </tr>
            ))}
            {BOTH.map((b) => (
              <tr key={b.code} className={b.code === '*A' ? 'sep' : undefined}>
                <td className="code">
                  <Code code={b.code} current={current} />
                </td>
                <td>{b.kind}</td>
                <td>{b.type}</td>
                <td colSpan={2} className="muted">
                  активно-пасивна
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>,
    document.body,
  );
}

// ===== the code box: its hover says what the code in it means =====

/** `option`: the switch whose ⓘ lists the codes („Вид Доставчик" unless given). */
export function CodeBox(props: { value: string; label: string; option?: string; onChange: (v: string) => void; onCommit: () => void }) {
  const { value } = props;
  const ref = useRef<HTMLInputElement>(null);
  const descId = useId();
  const [tip, setTip] = useState(false);
  const timer = useRef<number | undefined>(undefined);
  const hide = () => {
    window.clearTimeout(timer.current);
    setTip(false);
  };
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const known = isKnownCode(value);
  const text = describeCode(value, props.option);

  return (
    <>
      <input
        ref={ref}
        className={`input sm mono ail-code${known ? '' : ' warn-tint'}`}
        value={value}
        maxLength={2}
        spellCheck={false}
        autoComplete="off"
        aria-label={props.label}
        aria-describedby={descId}
        onChange={(e) => props.onChange(cleanCode(e.target.value))}
        // a pasted " PV" or "P|V": cleaned before the two-character limit
        // would cut it, at the caret / over the selection like a normal paste
        onPaste={(e) => {
          const text = e.clipboardData.getData('text');
          if (!text) return;
          e.preventDefault();
          const el = e.currentTarget;
          const from = el.selectionStart ?? el.value.length;
          const to = el.selectionEnd ?? from;
          props.onChange(cleanCode(el.value.slice(0, from) + text + el.value.slice(to)));
        }}
        onBlur={props.onCommit}
        onMouseEnter={() => {
          window.clearTimeout(timer.current);
          timer.current = window.setTimeout(() => setTip(true), 250);
        }}
        onMouseLeave={hide}
        onMouseDown={hide}
        onKeyDown={(e) => {
          hide();
          if (e.key === 'Enter') e.currentTarget.blur();
        }}
      />
      <span id={descId} className="ail-sr">
        {text}
      </span>
      {tip && ref.current && <HoverTip anchor={ref.current} text={text} warn={!known} />}
    </>
  );
}

function HoverTip({ anchor, text, warn }: { anchor: HTMLElement; text: string; warn: boolean }) {
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState<{ left: number; top: number } | null>(null);
  useLayoutEffect(() => {
    const r = anchor.getBoundingClientRect();
    const w = ref.current?.offsetWidth ?? 260;
    const h = ref.current?.offsetHeight ?? 30;
    const left = Math.max(8, Math.min(r.left, window.innerWidth - w - 8));
    // above the box (below it when there is no room): the hints below stay readable
    const top = r.top - h - 6 >= 8 ? r.top - h - 6 : r.bottom + 6;
    setPos({ left, top });
  }, [anchor, text]);
  return createPortal(
    <div ref={ref} role="tooltip" className={`ail-tip${warn ? ' warn' : ''}`} style={pos ?? { left: 0, top: 0, visibility: 'hidden' }}>
      {text}
    </div>,
    document.body,
  );
}

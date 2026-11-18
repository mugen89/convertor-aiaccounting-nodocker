import { useEffect, useMemo, useRef, useState } from 'react';
import type { GridColumn, GridRow, ViewState } from './types';
import { BLANK_TOKEN, distinctTokens } from './view';

// Excel's autofilter list: the column's distinct DISPLAY values over the rows
// the other filters leave, a search box, "(Избери всички)" and a per-column
// clear. Ticking everything is stored as NO filter, so a filter cannot go
// stale when an import brings new values in.
export function FilterPopup(props: {
  x: number;
  y: number;
  column: GridColumn;
  rows: GridRow[];
  view: ViewState;
  onApply: (allowed: string[] | null) => void;
  onClose: () => void;
}) {
  const { column } = props;
  const all = useMemo(() => distinctTokens(props.rows, props.view, column.key), [props.rows, props.view, column.key]);
  const current = props.view.filters[column.key];
  const [checked, setChecked] = useState<Set<string>>(() => new Set(current ?? all));
  const [q, setQ] = useState('');
  const ref = useRef<HTMLDivElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    // the popup sits inside the grid's scroll box: a plain focus (autoFocus)
    // would scroll the grid to "reveal" it
    searchRef.current?.focus({ preventScroll: true });
    const onDown = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) props.onClose();
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') props.onClose();
    };
    window.addEventListener('mousedown', onDown);
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('mousedown', onDown);
      window.removeEventListener('keydown', onKey);
    };
  }, []);

  const shown = q.trim() ? all.filter((t) => t.toLowerCase().includes(q.trim().toLowerCase())) : all;
  const allShownChecked = shown.length > 0 && shown.every((t) => checked.has(t));

  const label = (t: string) => {
    if (t === BLANK_TOKEN) return <span className="blank">(празни)</span>;
    if (column.kind === 'check') return t === 'True' ? '☑ Да' : t === 'False' ? '☐ Не' : t;
    return t;
  };

  const apply = () => {
    // Values the user could not see (other filters) but had allowed stay
    // allowed; an all-ticked list is no filter at all.
    const allowed = Array.from(checked);
    const everything = all.every((t) => checked.has(t)) && (!current || current.every((t) => checked.has(t)));
    props.onApply(everything ? null : allowed);
  };

  const left = Math.min(props.x, window.innerWidth - 316);
  const top = Math.min(props.y + 2, window.innerHeight - 470);

  return (
    <div
      className="popover"
      ref={ref}
      style={{ left, top }}
      // a portal still bubbles through the React tree: keep the grid's
      // mouse, key and clipboard handlers out of the popup
      onMouseDown={(e) => e.stopPropagation()}
      onDoubleClick={(e) => e.stopPropagation()}
      onKeyDown={(e) => e.stopPropagation()}
      onCopy={(e) => e.stopPropagation()}
      onCut={(e) => e.stopPropagation()}
      onPaste={(e) => e.stopPropagation()}
    >
      <div className="dg-filter">
        <div className="dg-filter-head">Филтър: {column.header}</div>
        <div style={{ padding: '0 10px 8px' }}>
          <input ref={searchRef} className="input sm" style={{ width: '100%' }} placeholder="Търсене в стойностите…" value={q} onChange={(e) => setQ(e.target.value)} />
        </div>
        <div className="dg-filter-list">
          <label>
            <input
              type="checkbox"
              checked={allShownChecked}
              onChange={() => {
                const n = new Set(checked);
                if (allShownChecked) shown.forEach((t) => n.delete(t));
                else shown.forEach((t) => n.add(t));
                setChecked(n);
              }}
            />
            <b>(Избери всички)</b>
          </label>
          {shown.map((t) => (
            <label key={t}>
              <input
                type="checkbox"
                checked={checked.has(t)}
                onChange={() => {
                  const n = new Set(checked);
                  if (n.has(t)) n.delete(t);
                  else n.add(t);
                  setChecked(n);
                }}
              />
              <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{label(t)}</span>
            </label>
          ))}
          {shown.length === 0 && <div className="muted small" style={{ padding: 6 }}>Няма съвпадения</div>}
        </div>
        <div className="dg-filter-foot">
          <button className="btn sm ghost" disabled={!current} onClick={() => props.onApply(null)}>
            Изчисти
          </button>
          <div className="spacer" />
          <button className="btn sm primary" disabled={checked.size === 0} onClick={apply}>
            OK
          </button>
          <button className="btn sm" onClick={props.onClose}>
            Отказ
          </button>
        </div>
      </div>
    </div>
  );
}

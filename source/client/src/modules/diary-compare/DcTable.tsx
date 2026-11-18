import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import { createPortal } from 'react-dom';

// The standalone app's ObjectGrid: a read-only, virtual, sortable table over a
// list of objects, configured with column definitions. Click a header to sort
// (again to reverse; blanks go last), click / Shift / Ctrl to select rows,
// ↑ ↓ PgUp PgDn Home End to move, Enter or a double click to "open" a row,
// Ctrl+A / Ctrl+C (also on the right-click menu) to copy rows for Excel, drag a
// header's right edge to resize a column.

export interface DcColumn<T> {
  key: string;
  header: string;
  /** width in px at 100 % (the desktop's design width) */
  width: number;
  /** grows into the free width (DataGridView "Fill"), never narrower than `width` */
  fill?: number;
  align?: 'left' | 'right';
  tint?: 'nap' | 'acc';
  tip?: string;
  /** the cell's text — also what Ctrl+C copies */
  text: (row: T) => string;
  /** custom content (a pill, colours); defaults to the text */
  render?: (row: T) => ReactNode;
  /** sort key; null / undefined / '' sort last */
  sort?: (row: T) => number | string | null | undefined;
  cellClass?: (row: T) => string | undefined;
  cellTip?: (row: T) => string | null | undefined;
}

export interface DcTableProps<T> {
  columns: DcColumn<T>[];
  rows: T[];
  rowKey: (row: T) => number | string;
  rowHeight?: number;
  /** keep a current row at all times (the results grid); off for read-only detail tables */
  autoSelect?: boolean;
  /** draw the selection (off: rows keep their colours, as in the detail view) */
  highlight?: boolean;
  onCurrentChange?: (row: T | null) => void;
  onActivate?: (row: T) => void;
  /** the rows in the order shown (after sorting) — "Само показаните в таблицата редове" */
  onViewChange?: (rows: T[]) => void;
  rowClass?: (row: T) => string | undefined;
  emptyText?: ReactNode;
  className?: string;
  /** focus target id, so Ctrl+F style shortcuts can reach it */
  id?: string;
}

type SortState = { key: string; asc: boolean } | null;

const collator = new Intl.Collator('bg', { sensitivity: 'accent', numeric: false });

// ObjectGrid.CompareValues: null after everything, strings by the bg culture ignoring case.
function compare(a: number | string | null | undefined, b: number | string | null | undefined): number {
  const an = a === null || a === undefined || a === '';
  const bn = b === null || b === undefined || b === '';
  if (an && bn) return 0;
  if (an) return 1;
  if (bn) return -1;
  if (typeof a === 'number' && typeof b === 'number') return a < b ? -1 : a > b ? 1 : 0;
  return collator.compare(String(a), String(b));
}

export function DcTable<T>(props: DcTableProps<T>) {
  const { columns, rows, rowKey, onCurrentChange, onViewChange, onActivate } = props;
  const rowH = props.rowHeight ?? 28;
  const headH = 34;
  const autoSelect = props.autoSelect ?? true;
  const highlight = props.highlight ?? true;

  const scrollRef = useRef<HTMLDivElement>(null);
  const [sort, setSort] = useState<SortState>(null);
  const [widths, setWidths] = useState<Record<string, number>>({});
  const [viewport, setViewport] = useState({ w: 0, h: 0, top: 0 });
  const [current, setCurrent] = useState<number | string | null>(null);
  const [selected, setSelected] = useState<Set<number | string>>(() => new Set());
  const anchor = useRef<number>(-1);
  const [menu, setMenu] = useState<{ x: number; y: number } | null>(null);

  // ===== the view: rows in the shown order
  const view = useMemo(() => {
    if (!sort) return rows;
    const col = columns.find((c) => c.key === sort.key);
    if (!col) return rows;
    const key = col.sort ?? ((r: T) => col.text(r));
    const keyed = rows.map((r, i) => ({ r, k: key(r), i }));
    keyed.sort((x, y) => {
      const c = compare(x.k, y.k);
      return (sort.asc ? c : -c) || x.i - y.i;
    });
    return keyed.map((x) => x.r);
  }, [rows, sort, columns]);

  const indexOf = useMemo(() => {
    const m = new Map<number | string, number>();
    view.forEach((r, i) => m.set(rowKey(r), i));
    return m;
  }, [view, rowKey]);

  useEffect(() => {
    onViewChange?.(view);
  }, [view, onViewChange]);

  // ObjectGrid.Rebuild(keepSelection): keep the current row if it is still shown,
  // otherwise the first one (or none).
  const currentRef = useRef(current);
  currentRef.current = current;
  useEffect(() => {
    const cur = currentRef.current;
    if (cur !== null && indexOf.has(cur)) {
      onCurrentChange?.(view[indexOf.get(cur)!]);
      return;
    }
    const next = autoSelect && view.length > 0 ? rowKey(view[0]) : null;
    setCurrent(next);
    setSelected(next === null ? new Set() : new Set([next]));
    anchor.current = next === null ? -1 : 0;
    onCurrentChange?.(next === null ? null : view[0]);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view]);

  // ===== layout
  useLayoutEffect(() => {
    const el = scrollRef.current;
    if (!el) return;
    const measure = () => setViewport({ w: el.clientWidth, h: el.clientHeight, top: el.scrollTop });
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const colWidths = useMemo(() => {
    const base = columns.map((c) => widths[c.key] ?? c.width);
    const sum = base.reduce((a, b) => a + b, 0);
    const fillSum = columns.reduce((a, c) => a + (widths[c.key] === undefined ? c.fill ?? 0 : 0), 0);
    const extra = viewport.w - sum - 2;
    if (extra > 0 && fillSum > 0)
      return columns.map((c, i) => (widths[c.key] === undefined && c.fill ? base[i] + Math.floor((extra * c.fill) / fillSum) : base[i]));
    return base;
  }, [columns, widths, viewport.w]);
  const totalW = colWidths.reduce((a, b) => a + b, 0);

  const first = Math.max(0, Math.floor(viewport.top / rowH) - 6);
  const visibleCount = Math.ceil(Math.max(0, viewport.h - headH) / rowH) + 12;
  const last = Math.min(view.length, first + visibleCount);

  const scrollToIndex = useCallback(
    (i: number) => {
      const el = scrollRef.current;
      if (!el || i < 0) return;
      const top = i * rowH;
      const bodyH = el.clientHeight - headH;
      if (top < el.scrollTop) el.scrollTop = top;
      else if (top + rowH > el.scrollTop + bodyH) el.scrollTop = top + rowH - bodyH;
    },
    [rowH],
  );

  // ===== selection
  const setCurrentIndex = (i: number, mode: 'single' | 'extend' | 'toggle') => {
    if (i < 0 || i >= view.length) return;
    const key = rowKey(view[i]);
    if (mode === 'single' || anchor.current < 0) {
      setSelected(new Set([key]));
      anchor.current = i;
    } else if (mode === 'extend') {
      const a = Math.min(anchor.current, i);
      const b = Math.max(anchor.current, i);
      const s = new Set<number | string>();
      for (let k = a; k <= b; k++) s.add(rowKey(view[k]));
      setSelected(s);
    } else {
      setSelected((prev) => {
        const s = new Set(prev);
        if (s.has(key)) s.delete(key);
        else s.add(key);
        return s;
      });
      anchor.current = i;
    }
    if (key !== current) {
      setCurrent(key);
      onCurrentChange?.(view[i]);
    }
    scrollToIndex(i);
  };

  const selectAll = () => {
    setSelected(new Set(view.map(rowKey)));
  };

  const copy = () => {
    const chosen = view.filter((r) => selected.has(rowKey(r)));
    if (chosen.length === 0) return;
    const lines = [columns.map((c) => c.header).join('\t'), ...chosen.map((r) => columns.map((c) => clean(c.text(r))).join('\t'))];
    void navigator.clipboard?.writeText(lines.join('\r\n')).catch(() => undefined);
  };

  const onKeyDown = (e: React.KeyboardEvent) => {
    const i = current === null ? -1 : indexOf.get(current) ?? -1;
    const page = Math.max(1, Math.floor(((scrollRef.current?.clientHeight ?? 300) - headH) / rowH) - 1);
    const mode = e.shiftKey ? 'extend' : 'single';
    const ctrl = e.ctrlKey || e.metaKey;
    if (ctrl && (e.code === 'KeyA' || e.key === 'a' || e.key === 'A')) {
      e.preventDefault();
      selectAll();
      return;
    }
    if (ctrl && (e.code === 'KeyC' || e.key === 'c' || e.key === 'C')) {
      e.preventDefault();
      copy();
      return;
    }
    switch (e.key) {
      case 'ArrowDown':
        e.preventDefault();
        setCurrentIndex(Math.min(view.length - 1, i + 1), mode);
        break;
      case 'ArrowUp':
        e.preventDefault();
        setCurrentIndex(Math.max(0, i - 1), mode);
        break;
      case 'PageDown':
        e.preventDefault();
        setCurrentIndex(Math.min(view.length - 1, i + page), mode);
        break;
      case 'PageUp':
        e.preventDefault();
        setCurrentIndex(Math.max(0, i - page), mode);
        break;
      case 'Home':
        if (ctrl || !e.shiftKey) {
          e.preventDefault();
          setCurrentIndex(0, mode);
        }
        break;
      case 'End':
        if (ctrl || !e.shiftKey) {
          e.preventDefault();
          setCurrentIndex(view.length - 1, mode);
        }
        break;
      case 'Enter':
        if (i >= 0 && onActivate) {
          e.preventDefault();
          onActivate(view[i]);
        }
        break;
    }
  };

  // ===== header: sort + resize
  const resizing = useRef<{ key: string; x: number; w: number } | null>(null);
  const startResize = (e: React.MouseEvent, key: string, w: number) => {
    e.preventDefault();
    e.stopPropagation();
    resizing.current = { key, x: e.clientX, w };
    const move = (ev: MouseEvent) => {
      const r = resizing.current;
      if (!r) return;
      setWidths((prev) => ({ ...prev, [r.key]: Math.max(36, Math.round(r.w + ev.clientX - r.x)) }));
    };
    const up = () => {
      resizing.current = null;
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  };

  const clickHeader = (key: string) => {
    if (resizing.current) return;
    setSort((s) => (s && s.key === key ? { key, asc: !s.asc } : { key, asc: true }));
  };

  // close the context menu on any outside click / Esc
  useEffect(() => {
    if (!menu) return;
    const close = () => setMenu(null);
    const esc = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setMenu(null);
    };
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', esc);
    window.addEventListener('blur', close);
    return () => {
      window.removeEventListener('mousedown', close);
      window.removeEventListener('keydown', esc);
      window.removeEventListener('blur', close);
    };
  }, [menu]);

  const rowsOut: ReactNode[] = [];
  for (let i = first; i < last; i++) {
    const r = view[i];
    const key = rowKey(r);
    const isSel = highlight && selected.has(key);
    const isCur = highlight && key === current;
    rowsOut.push(
      <div
        key={key}
        className={`dct-tr${isSel ? ' sel' : ''}${isCur ? ' cur' : ''} ${props.rowClass?.(r) ?? ''}`}
        style={{ top: i * rowH, height: rowH, width: totalW }}
        onMouseDown={(e) => {
          if (e.button === 2) {
            if (!selected.has(key)) setCurrentIndex(i, 'single');
            return;
          }
          if (e.button !== 0) return;
          setCurrentIndex(i, e.shiftKey ? 'extend' : e.ctrlKey || e.metaKey ? 'toggle' : 'single');
        }}
        onDoubleClick={() => onActivate?.(r)}
      >
        {columns.map((c, ci) => {
          const tip = c.cellTip?.(r) ?? undefined;
          return (
            <div
              key={c.key}
              className={`dct-td${c.align === 'right' ? ' r' : ''} ${c.cellClass?.(r) ?? ''}`}
              style={{ width: colWidths[ci] }}
              title={tip ?? undefined}
            >
              {c.render ? c.render(r) : c.text(r)}
            </div>
          );
        })}
      </div>,
    );
  }

  return (
    <div
      id={props.id}
      ref={scrollRef}
      className={`dct ${props.className ?? ''}`}
      tabIndex={0}
      onKeyDown={onKeyDown}
      onScroll={(e) => {
        const t = (e.target as HTMLDivElement).scrollTop;
        setViewport((v) => (v.top === t ? v : { ...v, top: t }));
      }}
      onContextMenu={(e) => {
        e.preventDefault();
        setMenu({ x: e.clientX, y: e.clientY });
      }}
    >
      <div className="dct-inner" style={{ width: Math.max(totalW, 1), height: headH + view.length * rowH }}>
        <div className="dct-head" style={{ width: totalW, height: headH }}>
          {columns.map((c, ci) => (
            <div
              key={c.key}
              className={`dct-th${c.align === 'right' ? ' r' : ''}${c.tint ? ' ' + c.tint : ''}`}
              style={{ width: colWidths[ci] }}
              title={c.tip}
              onClick={() => clickHeader(c.key)}
            >
              <span className="dct-th-text">{c.header}</span>
              {sort?.key === c.key && <span className="dct-glyph">{sort.asc ? '▲' : '▼'}</span>}
              <span className="dct-resize" onMouseDown={(e) => startResize(e, c.key, colWidths[ci])} onClick={(e) => e.stopPropagation()} />
            </div>
          ))}
        </div>
        <div className="dct-body" style={{ top: headH }}>
          {rowsOut}
        </div>
      </div>
      {view.length === 0 && props.emptyText && <div className="dct-empty">{props.emptyText}</div>}
      {menu &&
        createPortal(
          <div className="dct-menu" style={{ left: menu.x, top: menu.y } as CSSProperties} onMouseDown={(e) => e.stopPropagation()}>
            <button
              onClick={() => {
                copy();
                setMenu(null);
              }}
            >
              Копирай избраните редове (Ctrl+C)
            </button>
            <button
              onClick={() => {
                selectAll();
                setMenu(null);
              }}
            >
              Избери всички (Ctrl+A)
            </button>
          </div>,
          document.body,
        )}
    </div>
  );
}

function clean(s: string): string {
  return (s ?? '').replace(/[\t\r\n]+/g, ' ');
}

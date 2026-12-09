import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { createPortal } from 'react-dom';
import { Check, ChevronDown, Filter, Lock, TableProperties } from 'lucide-react';
import type { CellPos, CellWrite, EditOp, GridColumn, GridRow, Range, Selection, ViewState } from './types';
import { bounds, buildClipboardText, cellCount, isSelected, norm, planClear, planFill, planPaste, selectedRowIndexes } from './clipboard';
import { FilterPopup } from './FilterPopup';
import { displayText } from './view';
import './grid.css';

const ROW_H = 27;
const HEAD_H = 40;
const GUTTER_W = 48;
const OVERSCAN = 8;

export interface SelectionInfo {
  rowIds: number[];
  cells: number;
  active: GridRow | null;
  activeColumn: GridColumn | null;
}

export interface GridHandle {
  focus(): void;
  selection(): Selection;
  selectedRowIds(): number[];
  selectAll(): void;
  fill(down: boolean): void;
  clear(): void;
  scrollToTop(): void;
}

export interface DataGridProps {
  columns: GridColumn[];
  /** The rows to show, already searched / filtered / sorted. */
  rows: GridRow[];
  /** The full row set — the filter dropdowns list the values the OTHER filters leave. */
  allRows?: GridRow[];
  view?: ViewState;
  onViewChange?: (v: ViewState) => void;
  /** padlock group → locked */
  locks?: Record<string, boolean>;
  cellBackground?: (row: GridRow, col: GridColumn, colIndex: number) => string | undefined;
  cellExtraClass?: (row: GridRow, col: GridColumn) => string | undefined;
  /** a cell's tooltip; without one, long text shows itself */
  cellTitle?: (row: GridRow, col: GridColumn) => string | undefined;
  onEdit?: (writes: CellWrite[], op: EditOp, label: string) => void | Promise<void>;
  onSelectionChange?: (info: SelectionInfo) => void;
  onRowDoubleClick?: (row: GridRow) => void;
  emptyText?: ReactNode;
  /** localStorage key for column widths */
  storageKey?: string;
  widthFor?: (col: GridColumn) => number | undefined;
  readOnly?: boolean;
  /** Row-level selection only (master grids): clicking a cell selects its row. */
  rowSelect?: boolean;
  className?: string;
  style?: React.CSSProperties;
}

function guessWidth(col: GridColumn): number {
  if (col.width && col.width > 0) return col.width;
  if (col.kind === 'check') return Math.max(64, Math.min(110, col.header.length * 6.6 + 18));
  const base = col.header.length * 6.4 + 30;
  if (col.align === 'right') return Math.max(86, Math.min(130, base));
  if (col.align === 'center') return Math.max(90, Math.min(130, base));
  return Math.max(84, Math.min(190, base));
}

function loadWidths(key?: string): Record<string, number> {
  if (!key) return {};
  try {
    return JSON.parse(localStorage.getItem('scheti.cols.' + key) || '{}') || {};
  } catch {
    return {};
  }
}

function saveWidths(key: string | undefined, w: Record<string, number>) {
  if (!key) return;
  try {
    localStorage.setItem('scheti.cols.' + key, JSON.stringify(w));
  } catch {
    /* storage unavailable — widths just don't persist */
  }
}

const single = (p: CellPos): Selection => ({ ranges: [{ r1: p.r, c1: p.c, r2: p.r, c2: p.c }], active: p, anchor: p });

export const DataGrid = forwardRef<GridHandle, DataGridProps>(function DataGrid(props, ref) {
  const { columns, rows } = props;
  const scrollRef = useRef<HTMLDivElement>(null);
  const [viewport, setViewport] = useState({ top: 0, left: 0, height: 600, width: 1000 });
  const [sel, setSel] = useState<Selection>(() => single({ r: 0, c: 0 }));
  const [editing, setEditing] = useState<null | { r: number; c: number; value: string; replace: boolean }>(null);
  const [combo, setCombo] = useState<null | { r: number; c: number; filter: string; hl: number }>(null);
  const [filterFor, setFilterFor] = useState<null | { key: string; x: number; y: number }>(null);
  const [userWidths, setUserWidths] = useState<Record<string, number>>(() => loadWidths(props.storageKey));
  const dragRef = useRef<null | { mode: 'cells' | 'rows'; anchor: CellPos; additive: boolean }>(null);
  const resizeRef = useRef<null | { key: string; startX: number; startW: number }>(null);
  const [resizing, setResizing] = useState<string | null>(null);

  const widths = useMemo(
    () => columns.map((c) => userWidths[c.key] ?? props.widthFor?.(c) ?? guessWidth(c)),
    [columns, userWidths, props.widthFor],
  );
  const offsets = useMemo(() => {
    const o: number[] = [];
    let x = GUTTER_W;
    for (const w of widths) {
      o.push(x);
      x += w;
    }
    o.push(x);
    return o;
  }, [widths]);
  const totalWidth = offsets[offsets.length - 1] ?? GUTTER_W;
  const totalHeight = rows.length * ROW_H;

  // ===== keep the selection inside the data when rows / columns change =====
  const rowsRef = useRef(rows);
  const colsRef = useRef(columns);
  useEffect(() => {
    const prevRows = rowsRef.current;
    rowsRef.current = rows;
    colsRef.current = columns;
    // A different row order or set (sort, filter, import) resets the selection
    // to a single, clamped active cell — the desktop rebind did the same.
    const sameShape = prevRows.length === rows.length && prevRows.every((r, i) => r.id === rows[i]?.id);
    setSel((s) => {
      const maxR = Math.max(0, rows.length - 1);
      const maxC = Math.max(0, columns.length - 1);
      const a = { r: Math.min(s.active.r, maxR), c: Math.min(s.active.c, maxC) };
      if (sameShape && s.ranges.every((x) => norm(x).r2 <= maxR && norm(x).c2 <= maxC)) return s;
      return single(a);
    });
  }, [rows, columns]);

  // ===== viewport tracking =====
  useLayoutEffect(() => {
    const el = scrollRef.current;
    if (!el) return;
    const update = () => setViewport({ top: el.scrollTop, left: el.scrollLeft, height: el.clientHeight, width: el.clientWidth });
    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const onScroll = () => {
    const el = scrollRef.current;
    if (!el) return;
    setViewport({ top: el.scrollTop, left: el.scrollLeft, height: el.clientHeight, width: el.clientWidth });
    if (combo) setCombo(null);
  };

  const first = Math.max(0, Math.floor(viewport.top / ROW_H) - OVERSCAN);
  const last = Math.min(rows.length - 1, Math.ceil((viewport.top + viewport.height) / ROW_H) + OVERSCAN);

  // ===== selection reporting =====
  const onSelectionChange = props.onSelectionChange;
  useEffect(() => {
    if (!onSelectionChange) return;
    const idx = selectedRowIndexes(sel, rows.length);
    onSelectionChange({
      rowIds: idx.map((i) => rows[i]?.id).filter((x): x is number => x !== undefined),
      cells: cellCount(sel),
      active: rows[sel.active.r] ?? null,
      activeColumn: columns[sel.active.c] ?? null,
    });
  }, [sel, rows, columns, onSelectionChange]);

  // ===== helpers =====
  const isLocked = useCallback((col: GridColumn) => !!(col.lock && props.locks?.[col.lock]), [props.locks]);
  const canEdit = useCallback(
    (col: GridColumn | undefined) => !!col && !props.readOnly && !col.readOnly && !isLocked(col) && !!props.onEdit,
    [props.readOnly, props.onEdit, isLocked],
  );

  const ensureVisible = useCallback(
    (p: CellPos) => {
      const el = scrollRef.current;
      if (!el) return;
      const top = p.r * ROW_H;
      const bottom = top + ROW_H;
      const viewTop = el.scrollTop;
      const viewBottom = el.scrollTop + el.clientHeight - HEAD_H;
      if (top < viewTop) el.scrollTop = top;
      else if (bottom > viewBottom) el.scrollTop = bottom - (el.clientHeight - HEAD_H);
      const left = offsets[p.c] ?? GUTTER_W;
      const right = offsets[p.c + 1] ?? left;
      if (left - GUTTER_W < el.scrollLeft) el.scrollLeft = left - GUTTER_W;
      else if (right > el.scrollLeft + el.clientWidth) el.scrollLeft = right - el.clientWidth;
    },
    [offsets],
  );

  const move = useCallback(
    (to: CellPos, extend: boolean) => {
      const r = Math.max(0, Math.min(rows.length - 1, to.r));
      const c = Math.max(0, Math.min(columns.length - 1, to.c));
      if (rows.length === 0 || columns.length === 0) return;
      setSel((s) => {
        if (extend) {
          const ranges = s.ranges.slice();
          const lastR = { r1: s.anchor.r, c1: s.anchor.c, r2: r, c2: c };
          ranges[ranges.length - 1] = lastR;
          return { ranges, anchor: s.anchor, active: s.anchor, focusEnd: { r, c } } as Selection;
        }
        return single({ r, c });
      });
      ensureVisible({ r, c });
    },
    [rows.length, columns.length, ensureVisible],
  );

  // The keyboard "end" of an extended selection (Excel moves the far corner,
  // not the active cell).
  const focusEnd = (s: Selection): CellPos => {
    const last = s.ranges[s.ranges.length - 1];
    if (!last) return s.active;
    return { r: last.r2, c: last.c2 };
  };

  const emit = useCallback(
    async (writes: CellWrite[], op: EditOp, label: string) => {
      if (!props.onEdit || writes.length === 0) return;
      await props.onEdit(writes, op, label);
    },
    [props.onEdit],
  );

  // ===== editing =====
  const beginEdit = useCallback(
    (p: CellPos, initial?: string) => {
      const col = columns[p.c];
      const row = rows[p.r];
      if (!col || !row || !canEdit(col)) return;
      if (col.kind === 'check') return;
      if (col.kind === 'combo') {
        setCombo({ r: p.r, c: p.c, filter: initial ?? '', hl: -1 });
        return;
      }
      const current = displayText(row.v[col.key]);
      setEditing({ r: p.r, c: p.c, value: initial !== undefined ? initial : current, replace: initial !== undefined });
    },
    [columns, rows, canEdit],
  );

  const commitEdit = useCallback(
    async (value: string, then?: CellPos) => {
      const e = editing;
      setEditing(null);
      scrollRef.current?.focus({ preventScroll: true });
      if (!e) return;
      const row = rows[e.r];
      const col = columns[e.c];
      if (row && col) {
        const current = displayText(row.v[col.key]);
        if (value !== current) await emit([{ id: row.id, key: col.key, value }], 'edit', 'промяна в „' + col.header + '“');
      }
      if (then) move(then, false);
    },
    [editing, rows, columns, emit, move],
  );

  const toggleCheck = useCallback(
    async (p: CellPos) => {
      const col = columns[p.c];
      const row = rows[p.r];
      if (!col || !row || col.kind !== 'check' || !canEdit(col)) return;
      const next = !row.v[col.key];
      await emit([{ id: row.id, key: col.key, value: next ? 'True' : 'False' }], 'edit', 'промяна в „' + col.header + '“');
    },
    [columns, rows, canEdit, emit],
  );

  const pickCombo = useCallback(
    async (value: string) => {
      const c = combo;
      setCombo(null);
      scrollRef.current?.focus({ preventScroll: true });
      if (!c) return;
      const row = rows[c.r];
      const col = columns[c.c];
      if (!row || !col) return;
      if (displayText(row.v[col.key]) !== value) await emit([{ id: row.id, key: col.key, value }], 'edit', 'промяна в „' + col.header + '“');
    },
    [combo, rows, columns, emit],
  );

  // ===== imperative handle =====
  useImperativeHandle(
    ref,
    () => ({
      focus: () => scrollRef.current?.focus({ preventScroll: true }),
      selection: () => sel,
      selectedRowIds: () => selectedRowIndexes(sel, rows.length).map((i) => rows[i]?.id).filter((x): x is number => x !== undefined),
      selectAll: () => {
        if (rows.length && columns.length)
          setSel({ ranges: [{ r1: 0, c1: 0, r2: rows.length - 1, c2: columns.length - 1 }], active: { r: 0, c: 0 }, anchor: { r: 0, c: 0 } });
      },
      fill: (down: boolean) => {
        void emit(planFill(rows, columns, sel, down), 'fill', down ? 'попълване надолу' : 'попълване надясно');
      },
      clear: () => {
        void emit(planClear(rows, columns, sel), 'clear', 'изчистване');
      },
      scrollToTop: () => {
        if (scrollRef.current) scrollRef.current.scrollTop = 0;
      },
    }),
    [sel, rows, columns, emit],
  );

  // ===== keyboard =====
  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    if (editing || filterFor) return;
    if (combo) {
      comboKey(e);
      return;
    }
    if (rows.length === 0 || columns.length === 0) return;
    const ctrl = e.ctrlKey || e.metaKey;
    const a = sel.active;
    const end = focusEnd(sel);
    const page = Math.max(1, Math.floor((viewport.height - HEAD_H) / ROW_H) - 1);
    const shift = e.shiftKey;
    const from = shift ? end : a;

    const nav = (to: CellPos) => {
      e.preventDefault();
      if (shift) {
        const r = Math.max(0, Math.min(rows.length - 1, to.r));
        const c = Math.max(0, Math.min(columns.length - 1, to.c));
        setSel((s) => {
          const ranges = s.ranges.slice();
          ranges[ranges.length - 1] = { r1: s.anchor.r, c1: s.anchor.c, r2: r, c2: c };
          return { ranges, anchor: s.anchor, active: s.anchor };
        });
        ensureVisible({ r, c });
      } else move(to, false);
    };

    switch (e.key) {
      case 'ArrowUp': return nav({ r: ctrl ? 0 : from.r - 1, c: from.c });
      case 'ArrowDown':
        // Alt+↓ opens a dropdown cell's list, as in Excel
        if (e.altKey && columns[a.c]?.kind === 'combo' && canEdit(columns[a.c])) {
          e.preventDefault();
          return beginEdit(a);
        }
        return nav({ r: ctrl ? rows.length - 1 : from.r + 1, c: from.c });
      case 'ArrowLeft': return nav({ r: from.r, c: ctrl ? 0 : from.c - 1 });
      case 'ArrowRight': return nav({ r: from.r, c: ctrl ? columns.length - 1 : from.c + 1 });
      case 'Home': return nav(ctrl ? { r: 0, c: 0 } : { r: from.r, c: 0 });
      case 'End': return nav(ctrl ? { r: rows.length - 1, c: columns.length - 1 } : { r: from.r, c: columns.length - 1 });
      case 'PageUp': return nav({ r: from.r - page, c: from.c });
      case 'PageDown': return nav({ r: from.r + page, c: from.c });
      case 'Tab':
        e.preventDefault();
        return move({ r: a.r, c: shift ? a.c - 1 : a.c + 1 }, false);
      case 'Enter':
        e.preventDefault();
        if (columns[a.c]?.kind === 'combo' && canEdit(columns[a.c]) && !shift) {
          beginEdit(a);
          return;
        }
        return move({ r: shift ? a.r - 1 : a.r + 1, c: a.c }, false);
      case 'F2':
        e.preventDefault();
        return beginEdit(a);
      case 'Escape':
        if (sel.ranges.length > 1 || cellCount(sel) > 1) {
          e.preventDefault();
          setSel(single(a));
        }
        return;
      case 'Delete':
        e.preventDefault();
        void emit(planClear(rows, columns, sel), 'clear', 'изчистване');
        return;
      case 'Backspace':
        e.preventDefault();
        beginEdit(a, '');
        return;
      case ' ':
        if (columns[a.c]?.kind === 'check') {
          e.preventDefault();
          void toggleCheck(a);
          return;
        }
        break;
    }

    if (ctrl) {
      const k = e.key.toLowerCase();
      if (k === 'a') {
        e.preventDefault();
        setSel({ ranges: [{ r1: 0, c1: 0, r2: rows.length - 1, c2: columns.length - 1 }], active: a, anchor: a });
        return;
      }
      if (k === 'd' || e.code === 'KeyD') {
        e.preventDefault();
        void emit(planFill(rows, columns, sel, true), 'fill', 'попълване надолу');
        return;
      }
      if (k === 'r' || e.code === 'KeyR') {
        e.preventDefault();
        void emit(planFill(rows, columns, sel, false), 'fill', 'попълване надясно');
        return;
      }
      return; // Ctrl+C / X / V go through the clipboard events below
    }

    if (e.key.length === 1 && !e.altKey) {
      const col = columns[a.c];
      if (col && canEdit(col) && col.kind !== 'check') {
        e.preventDefault();
        beginEdit(a, e.key);
      }
    }
  };

  // ===== clipboard =====
  const onCopy = (e: React.ClipboardEvent) => {
    if (editing) return;
    const text = buildClipboardText(rows, columns, sel);
    if (text == null) return;
    e.clipboardData.setData('text/plain', text);
    e.preventDefault();
  };
  const onCut = (e: React.ClipboardEvent) => {
    if (editing) return;
    const text = buildClipboardText(rows, columns, sel);
    if (text == null) return;
    e.clipboardData.setData('text/plain', text);
    e.preventDefault();
    void emit(planClear(rows, columns, sel), 'cut', 'изрязване');
  };
  const onPaste = (e: React.ClipboardEvent) => {
    if (editing) return;
    const text = e.clipboardData.getData('text/plain');
    e.preventDefault();
    if (!text) return;
    void emit(planPaste(rows, columns, sel, text), 'paste', 'поставяне');
  };

  // ===== mouse =====
  const cellFromEvent = (e: React.MouseEvent | MouseEvent): CellPos | null => {
    const el = scrollRef.current;
    if (!el) return null;
    const rect = el.getBoundingClientRect();
    const x = e.clientX - rect.left + el.scrollLeft;
    const y = e.clientY - rect.top + el.scrollTop - HEAD_H;
    if (y < 0) return null;
    const r = Math.floor(y / ROW_H);
    let c = -1;
    if (x < GUTTER_W + el.scrollLeft && e.clientX - rect.left < GUTTER_W) c = -1;
    else {
      for (let i = 0; i < columns.length; i++) {
        if (x >= offsets[i] && x < offsets[i + 1]) {
          c = i;
          break;
        }
      }
      if (c < 0 && x >= offsets[columns.length]) c = columns.length - 1;
    }
    return { r: Math.max(0, Math.min(rows.length - 1, r)), c };
  };

  const onMouseDown = (e: React.MouseEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    const target = e.target as HTMLElement;
    if (target.closest('.dg-head') || target.closest('.dg-editor')) return;
    const p = cellFromEvent(e);
    if (!p || rows.length === 0) return;
    if (editing) void commitEdit((document.querySelector('.dg-editor') as HTMLInputElement | null)?.value ?? editing.value);
    setCombo(null);
    scrollRef.current?.focus({ preventScroll: true });
    const additive = e.ctrlKey || e.metaKey;
    // in a row-select grid a click still selects the whole row
    const here = (q: CellPos): Selection =>
      props.rowSelect ? { ranges: [{ r1: q.r, c1: 0, r2: q.r, c2: columns.length - 1 }], anchor: q, active: q } : single(q);

    // checkbox glyph: toggle on click (row-select grids too)
    if (p.c >= 0 && columns[p.c]?.kind === 'check' && target.closest('.dg-check') && !e.shiftKey && !additive) {
      setSel(here(p));
      void toggleCheck(p);
      return;
    }

    // the ▾ of a dropdown cell: open the list on one click, as Excel's arrow does
    if (p.c >= 0 && columns[p.c]?.kind === 'combo' && target.closest('.chev') && !e.shiftKey && !additive && canEdit(columns[p.c])) {
      e.preventDefault();
      setSel(here(p));
      beginEdit(p);
      return;
    }

    if (p.c < 0 || props.rowSelect) {
      // row header / row-select grid: whole rows
      const row = p.r;
      const lastCol = columns.length - 1;
      setSel((s) => {
        if (e.shiftKey) {
          const ranges = s.ranges.slice();
          ranges[ranges.length - 1] = { r1: s.anchor.r, c1: 0, r2: row, c2: lastCol };
          return { ranges, anchor: s.anchor, active: s.anchor };
        }
        const rr: Range = { r1: row, c1: 0, r2: row, c2: lastCol };
        const anchor = { r: row, c: p.c < 0 ? 0 : p.c };
        return additive ? { ranges: [...s.ranges, rr], anchor, active: anchor } : { ranges: [rr], anchor, active: anchor };
      });
      dragRef.current = { mode: 'rows', anchor: { r: row, c: 0 }, additive };
      return;
    }


    setSel((s) => {
      if (e.shiftKey) {
        const ranges = s.ranges.slice();
        ranges[ranges.length - 1] = { r1: s.anchor.r, c1: s.anchor.c, r2: p.r, c2: p.c };
        return { ranges, anchor: s.anchor, active: s.anchor };
      }
      if (additive) return { ranges: [...s.ranges, { r1: p.r, c1: p.c, r2: p.r, c2: p.c }], anchor: p, active: p };
      return single(p);
    });
    dragRef.current = { mode: 'cells', anchor: e.shiftKey ? sel.anchor : p, additive };
  };

  useEffect(() => {
    const onMove = (e: MouseEvent) => {
      if (resizeRef.current) {
        const r = resizeRef.current;
        const w = Math.max(40, Math.round(r.startW + e.clientX - r.startX));
        setUserWidths((u) => ({ ...u, [r.key]: w }));
        return;
      }
      const d = dragRef.current;
      if (!d || !(e.buttons & 1)) return;
      const p = cellFromEvent(e);
      if (!p) return;
      // autoscroll near the edges
      const el = scrollRef.current;
      if (el) {
        const rect = el.getBoundingClientRect();
        if (e.clientY > rect.bottom - 18) el.scrollTop += ROW_H;
        else if (e.clientY < rect.top + HEAD_H + 6) el.scrollTop -= ROW_H;
        if (e.clientX > rect.right - 18) el.scrollLeft += 30;
        else if (e.clientX < rect.left + GUTTER_W + 6) el.scrollLeft -= 30;
      }
      setSel((s) => {
        const ranges = s.ranges.slice();
        if (d.mode === 'rows') ranges[ranges.length - 1] = { r1: d.anchor.r, c1: 0, r2: p.r, c2: columns.length - 1 };
        else ranges[ranges.length - 1] = { r1: d.anchor.r, c1: d.anchor.c, r2: p.r, c2: p.c < 0 ? 0 : p.c };
        return { ...s, ranges };
      });
    };
    const onUp = () => {
      dragRef.current = null;
      if (resizeRef.current) {
        resizeRef.current = null;
        setResizing(null);
        setUserWidths((u) => {
          saveWidths(props.storageKey, u);
          return u;
        });
      }
    };
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', onUp);
    return () => {
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', onUp);
    };
  });

  const onDoubleClick = (e: React.MouseEvent) => {
    const target = e.target as HTMLElement;
    if (target.closest('.dg-head')) return;
    const p = cellFromEvent(e);
    if (!p || p.c < 0) return;
    if (props.onRowDoubleClick && rows[p.r]) {
      props.onRowDoubleClick(rows[p.r]);
      return;
    }
    if (columns[p.c]?.kind === 'check') return;
    beginEdit(p);
  };

  // ===== header actions =====
  const onHeaderClick = (col: GridColumn) => {
    if (!props.onViewChange || !props.view) return;
    const v = props.view;
    const asc = v.sort.key === col.key ? !v.sort.asc : true;
    props.onViewChange({ ...v, sort: { key: col.key, asc } });
  };

  // ===== combo dropdown =====
  const comboOptions = useMemo(() => {
    if (!combo) return [] as { value: string; caption: string }[];
    const col = columns[combo.c];
    const opts = col?.options ?? [];
    const caps = col?.optionCaptions;
    const list = opts.map((o, i) => ({ value: o, caption: caps?.[i] ?? (o === '' ? '—' : o) }));
    const f = combo.filter.trim().toLowerCase();
    return f ? list.filter((o) => o.caption.toLowerCase().includes(f) || o.value.toLowerCase().includes(f)) : list;
  }, [combo, columns]);

  const comboKey = (e: React.KeyboardEvent) => {
    if (!combo) return;
    if (e.key === 'Escape') {
      e.preventDefault();
      setCombo(null);
      return;
    }
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      setCombo({ ...combo, hl: Math.min(comboOptions.length - 1, combo.hl + 1) });
      return;
    }
    if (e.key === 'ArrowUp') {
      e.preventDefault();
      setCombo({ ...combo, hl: Math.max(0, combo.hl - 1) });
      return;
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      const opt = comboOptions[combo.hl] ?? (comboOptions.length === 1 ? comboOptions[0] : undefined);
      if (opt) void pickCombo(opt.value);
      else setCombo(null);
      return;
    }
  };

  // ===== render =====
  const b = bounds(sel);
  const lastRange = sel.ranges.length ? norm(sel.ranges[sel.ranges.length - 1]) : null;
  const multi = cellCount(sel) > 1;

  const rowEls: ReactNode[] = [];
  for (let i = first; i <= last; i++) {
    const row = rows[i];
    if (!row) continue;
    const rowSelected = b.r1 <= i && i <= b.r2 && multi && isSelectedRow(sel, i, columns.length);
    const cells: ReactNode[] = [];
    for (let c = 0; c < columns.length; c++) {
      const col = columns[c];
      const w = widths[c];
      const v = row.v[col.key];
      const locked = isLocked(col);
      const selected = multi && isSelected(sel, i, c);
      const active = sel.active.r === i && sel.active.c === c;
      const bg = props.cellBackground?.(row, col, c);
      const invalid = row.inv?.includes(col.key);
      let cls = 'dg-cell';
      if (col.align === 'right') cls += ' right';
      else if (col.align === 'center' || col.kind === 'check') cls += ' center';
      if (col.readOnly) cls += ' ro';
      else if (locked) cls += ' locked';
      if (col.kind === 'combo') cls += ' combo';
      if (col.calc) cls += ' calc';
      if (invalid) cls += ' invalid';
      if (bg) cls += ' tinted';
      if (selected) cls += ' sel';
      if (active) cls += ' active';
      const extra = props.cellExtraClass?.(row, col);
      if (extra) cls += ' ' + extra;

      let content: ReactNode;
      if (col.kind === 'check') {
        content = (
          <span className={`dg-check ${v ? 'on' : ''}`}>{v ? <Check strokeWidth={3.2} /> : null}</span>
        );
      } else {
        const text = v === null || v === undefined ? '' : String(v);
        content = (
          <>
            <span className="t" title={props.cellTitle?.(row, col) ?? (text.length > 22 ? text : undefined)}>
              {text}
            </span>
            {col.kind === 'combo' && !col.readOnly && !locked ? <ChevronDown className="chev" /> : null}
          </>
        );
      }
      cells.push(
        <div key={col.key} className={cls} style={{ width: w, backgroundColor: invalid ? undefined : bg }}>
          {content}
        </div>,
      );
    }
    rowEls.push(
      <div key={row.id} className="dg-row" style={{ top: i * ROW_H, width: totalWidth }}>
        <div className={`dg-gut ${rowSelected || (sel.active.r === i) ? 'sel' : ''}`} style={{ width: GUTTER_W }}>
          {i + 1}
        </div>
        {cells}
      </div>,
    );
  }

  const editor = editing && rows[editing.r] && columns[editing.c] && (
    <EditorInput
      key={editing.r + ':' + editing.c}
      left={offsets[editing.c]}
      top={editing.r * ROW_H}
      width={Math.max(widths[editing.c], 140)}
      initial={editing.value}
      replace={editing.replace}
      maxLength={columns[editing.c].maxLength}
      align={columns[editing.c].align}
      onCommit={(v, dir) => {
        const to =
          dir === 'down' ? { r: editing.r + 1, c: editing.c } :
          dir === 'up' ? { r: editing.r - 1, c: editing.c } :
          dir === 'right' ? { r: editing.r, c: editing.c + 1 } :
          dir === 'left' ? { r: editing.r, c: editing.c - 1 } : undefined;
        void commitEdit(v, to);
      }}
      onCancel={() => {
        setEditing(null);
        scrollRef.current?.focus({ preventScroll: true });
      }}
    />
  );

  const comboRect = combo && scrollRef.current ? cellRect(scrollRef.current, offsets, combo.r, combo.c, widths[combo.c]) : null;

  return (
    <div
      ref={scrollRef}
      className={`dg ${props.className ?? ''}`}
      style={props.style}
      tabIndex={0}
      onScroll={onScroll}
      onKeyDown={onKeyDown}
      onMouseDown={onMouseDown}
      onDoubleClick={onDoubleClick}
      onCopy={onCopy}
      onCut={onCut}
      onPaste={onPaste}
    >
      <div className="dg-canvas" style={{ width: totalWidth, height: totalHeight + HEAD_H }}>
        <div className="dg-head" style={{ width: totalWidth }}>
          <div
            className="dg-corner"
            style={{ width: GUTTER_W }}
            title="Избери всички (Ctrl+A)"
            onMouseDown={(e) => {
              e.preventDefault();
              if (rows.length && columns.length)
                setSel({ ranges: [{ r1: 0, c1: 0, r2: rows.length - 1, c2: columns.length - 1 }], active: { r: 0, c: 0 }, anchor: { r: 0, c: 0 } });
              scrollRef.current?.focus({ preventScroll: true });
            }}
          >
            N
          </div>
          {columns.map((col, c) => {
            const filtered = !!props.view?.filters[col.key];
            const sorted = props.view?.sort.key === col.key;
            const inSel = c >= b.c1 && c <= b.c2 && multi;
            return (
              <div
                key={col.key}
                className={`dg-hcell ${col.align === 'right' ? 'right' : col.align === 'center' || col.kind === 'check' ? 'center' : ''} ${inSel ? 'sel-col' : ''} ${col.calc ? 'calc' : ''}`}
                style={{ width: widths[c] }}
                title={col.toolTip || col.header}
                onClick={(e) => {
                  if ((e.target as HTMLElement).closest('.dg-funnel, .dg-resize')) return;
                  onHeaderClick(col);
                }}
              >
                {isLocked(col) && <Lock className="dg-lockic" />}
                {col.calc && <span className="dg-calcic" aria-hidden>ƒ</span>}
                <span className="dg-htext">{col.header}</span>
                {sorted && <span className="dg-sort">{props.view!.sort.asc ? '▲' : '▼'}</span>}
                {props.onViewChange && (
                  <button
                    className={`dg-funnel ${filtered ? 'active' : ''}`}
                    title={filtered ? 'Филтрирано — щракнете за промяна' : 'Филтър'}
                    onMouseDown={(e) => e.stopPropagation()}
                    onClick={(e) => {
                      e.stopPropagation();
                      const r = (e.currentTarget.parentElement as HTMLElement).getBoundingClientRect();
                      setFilterFor({ key: col.key, x: r.left, y: r.bottom });
                    }}
                  >
                    <Filter />
                  </button>
                )}
                <div
                  className={`dg-resize ${resizing === col.key ? 'dragging' : ''}`}
                  onMouseDown={(e) => {
                    e.preventDefault();
                    e.stopPropagation();
                    resizeRef.current = { key: col.key, startX: e.clientX, startW: widths[c] };
                    setResizing(col.key);
                  }}
                  onDoubleClick={(e) => {
                    e.stopPropagation();
                    setUserWidths((u) => {
                      const n = { ...u };
                      delete n[col.key];
                      saveWidths(props.storageKey, n);
                      return n;
                    });
                  }}
                />
              </div>
            );
          })}
        </div>
        <div className="dg-body" style={{ height: totalHeight }}>
          {rowEls}
          {lastRange && multi && (
            <div
              className="dg-range"
              style={{
                left: offsets[lastRange.c1],
                top: lastRange.r1 * ROW_H,
                width: (offsets[lastRange.c2 + 1] ?? offsets[lastRange.c1]) - offsets[lastRange.c1],
                height: (lastRange.r2 - lastRange.r1 + 1) * ROW_H,
              }}
            />
          )}
          {editor}
        </div>
        {rows.length === 0 && (
          <div className="dg-empty">
            <TableProperties />
            {props.emptyText ?? 'Няма редове'}
          </div>
        )}
      </div>

      {/* Both popups render at page level (a portal), not inside the grid's
          scroll box: anything focused inside the box — the list's search
          field, a clicked item — made the browser scroll the grid, which
          closed the list and threw the grid back to its left edge. */}
      {combo && comboRect && createPortal(
        <ComboPopover
          rect={comboRect}
          options={comboOptions}
          current={displayText(rows[combo.r]?.v[columns[combo.c]?.key])}
          filter={combo.filter}
          hl={combo.hl}
          onFilter={(f) => setCombo({ ...combo, filter: f, hl: 0 })}
          onHl={(hl) => setCombo({ ...combo, hl })}
          onPick={(v) => void pickCombo(v)}
          onClose={() => {
            setCombo(null);
            scrollRef.current?.focus({ preventScroll: true });
          }}
        />,
        document.body,
      )}

      {filterFor && props.view && props.onViewChange && createPortal(
        <FilterPopup
          x={filterFor.x}
          y={filterFor.y}
          column={columns.find((c) => c.key === filterFor.key)!}
          rows={props.allRows ?? rows}
          view={props.view}
          onApply={(allowed) => {
            const v = props.view!;
            const filters = { ...v.filters };
            if (allowed === null) delete filters[filterFor.key];
            else filters[filterFor.key] = allowed;
            props.onViewChange!({ ...v, filters });
            setFilterFor(null);
            scrollRef.current?.focus({ preventScroll: true });
          }}
          onClose={() => {
            setFilterFor(null);
            scrollRef.current?.focus({ preventScroll: true });
          }}
        />,
        document.body,
      )}
    </div>
  );
});

function isSelectedRow(sel: Selection, r: number, colCount: number): boolean {
  for (const raw of sel.ranges) {
    const x = norm(raw);
    if (r >= x.r1 && r <= x.r2 && x.c1 === 0 && x.c2 === colCount - 1) return true;
  }
  return false;
}

function cellRect(el: HTMLDivElement, offsets: number[], r: number, c: number, w: number) {
  const box = el.getBoundingClientRect();
  return {
    left: box.left + offsets[c] - el.scrollLeft,
    top: box.top + HEAD_H + r * ROW_H - el.scrollTop,
    width: w,
    height: ROW_H,
  };
}

// ===== in-cell text editor =====

function EditorInput(props: {
  left: number;
  top: number;
  width: number;
  initial: string;
  replace: boolean;
  maxLength?: number;
  align?: string;
  onCommit: (v: string, dir?: 'down' | 'up' | 'right' | 'left') => void;
  onCancel: () => void;
}) {
  const ref = useRef<HTMLInputElement>(null);
  const [value, setValue] = useState(props.initial);
  const committed = useRef(false);
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    el.focus({ preventScroll: true });
    if (props.replace) el.setSelectionRange(el.value.length, el.value.length);
    else el.select();
  }, []);
  const commit = (dir?: 'down' | 'up' | 'right' | 'left') => {
    if (committed.current) return;
    committed.current = true;
    props.onCommit(value, dir);
  };
  return (
    <input
      ref={ref}
      className="dg-editor"
      style={{ left: props.left, top: props.top, width: props.width, textAlign: props.align === 'right' ? 'right' : 'left' }}
      value={value}
      maxLength={props.maxLength && props.maxLength > 0 ? props.maxLength : undefined}
      onChange={(e) => setValue(e.target.value)}
      onBlur={() => commit()}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === 'Enter') {
          e.preventDefault();
          commit(e.shiftKey ? 'up' : 'down');
        } else if (e.key === 'Tab') {
          e.preventDefault();
          commit(e.shiftKey ? 'left' : 'right');
        } else if (e.key === 'Escape') {
          e.preventDefault();
          committed.current = true;
          props.onCancel();
        } else if (props.replace && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
          e.preventDefault();
          commit(e.key === 'ArrowDown' ? 'down' : 'up');
        }
      }}
      onMouseDown={(e) => e.stopPropagation()}
      onCopy={(e) => e.stopPropagation()}
      onPaste={(e) => e.stopPropagation()}
      onCut={(e) => e.stopPropagation()}
    />
  );
}

// ===== dropdown for combo cells =====

function ComboPopover(props: {
  rect: { left: number; top: number; width: number; height: number };
  options: { value: string; caption: string }[];
  current: string;
  filter: string;
  hl: number;
  onFilter: (f: string) => void;
  onHl: (i: number) => void;
  onPick: (v: string) => void;
  onClose: () => void;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  useEffect(() => {
    // preventScroll: the popover lives inside the grid's scroll box, and a
    // focus-scroll there closes it (onScroll) the instant it opens
    inputRef.current?.focus({ preventScroll: true });
    const onDown = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) props.onClose();
    };
    // Attached a tick later: when the list opens on a mouse press (the ▾),
    // that same press is still on its way up to window and would count as
    // a click outside, closing the list as it opens.
    const t = window.setTimeout(() => window.addEventListener('mousedown', onDown), 0);
    return () => {
      window.clearTimeout(t);
      window.removeEventListener('mousedown', onDown);
    };
  }, []);
  const below = props.rect.top + props.rect.height + 300 < window.innerHeight;
  const style: React.CSSProperties = {
    left: Math.min(props.rect.left, window.innerWidth - 260),
    minWidth: Math.max(props.rect.width, 180),
  };
  if (below) style.top = props.rect.top + props.rect.height;
  else style.bottom = window.innerHeight - props.rect.top;
  return (
    <div
      className="popover"
      style={style}
      ref={ref}
      // a portal still bubbles through the React tree: keep the grid's
      // mouse, key and clipboard handlers out of the list
      onMouseDown={(e) => e.stopPropagation()}
      onDoubleClick={(e) => e.stopPropagation()}
      onKeyDown={(e) => e.stopPropagation()}
      onCopy={(e) => e.stopPropagation()}
      onCut={(e) => e.stopPropagation()}
      onPaste={(e) => e.stopPropagation()}
    >
      <div className="dg-combo">
        {props.options.length > 7 || props.filter ? (
          <input
            ref={inputRef}
            className="input sm dg-combo-search"
            placeholder="Търсене…"
            value={props.filter}
            onChange={(e) => props.onFilter(e.target.value)}
            onKeyDown={(e) => {
              e.stopPropagation();
              if (e.key === 'Escape') props.onClose();
              else if (e.key === 'ArrowDown') props.onHl(Math.min(props.options.length - 1, props.hl + 1));
              else if (e.key === 'ArrowUp') props.onHl(Math.max(0, props.hl - 1));
              else if (e.key === 'Enter') {
                const o = props.options[props.hl] ?? (props.options.length === 1 ? props.options[0] : undefined);
                if (o) props.onPick(o.value);
              }
            }}
          />
        ) : (
          <input
            ref={inputRef}
            style={{ position: 'absolute', opacity: 0, width: 1, height: 1 }}
            onKeyDown={(e) => {
              e.stopPropagation();
              if (e.key === 'Escape') props.onClose();
              else if (e.key === 'ArrowDown') props.onHl(Math.min(props.options.length - 1, props.hl + 1));
              else if (e.key === 'ArrowUp') props.onHl(Math.max(0, props.hl - 1));
              else if (e.key === 'Enter') {
                const o = props.options[props.hl];
                if (o) props.onPick(o.value);
              }
            }}
          />
        )}
        {props.options.length === 0 && <div className="muted small" style={{ padding: 8 }}>Няма стойности</div>}
        {props.options.map((o, i) => (
          <button
            key={o.value + i}
            className={`dg-combo-item ${i === props.hl ? 'hl' : ''} ${o.value === props.current ? 'cur' : ''}`}
            onMouseEnter={() => props.onHl(i)}
            onMouseDown={(e) => e.preventDefault()}
            onClick={() => props.onPick(o.value)}
          >
            {o.caption}
          </button>
        ))}
      </div>
    </div>
  );
}

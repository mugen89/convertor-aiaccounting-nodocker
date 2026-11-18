import type { CellValue, GridColumn, GridRow, ViewState } from './types';

// ===== search / column filters / sort — the desktop's BindGrid pipeline =====
//
//   search box  → free-text sweep over every string property of the row
//                 (the server sends the lower-cased blob in row.s)
//   filters     → per column, a set of allowed DISPLAY tokens; columns AND,
//                 values within a column OR (Excel semantics)
//   sort        → by the typed value when the column has one, else text

export const BLANK_TOKEN = '(празни)';

/** GridFilter.Token — blank-ish collapses to one token, everything else is trimmed display text. */
export function token(v: CellValue): string {
  let s: string;
  if (v === null || v === undefined) s = '';
  else if (typeof v === 'boolean') s = v ? 'True' : 'False';
  else s = String(v);
  s = s.trim();
  return s.length === 0 ? BLANK_TOKEN : s;
}

export function displayText(v: CellValue): string {
  if (v === null || v === undefined) return '';
  if (typeof v === 'boolean') return v ? 'True' : 'False';
  return String(v);
}

const collator = new Intl.Collator('bg', { sensitivity: 'variant', numeric: false });

function compareRows(a: GridRow, b: GridRow, key: string): number {
  const ka = a.k?.[key];
  const kb = b.k?.[key];
  const typed = (a.k && key in a.k) || (b.k && key in b.k);
  if (typed) {
    // Comparer<object>.Default: null sorts first.
    if (ka == null && kb == null) return 0;
    if (ka == null) return -1;
    if (kb == null) return 1;
    return ka < kb ? -1 : ka > kb ? 1 : 0;
  }
  const va = a.v[key];
  const vb = b.v[key];
  if (typeof va === 'boolean' || typeof vb === 'boolean') {
    const na = va ? 1 : 0;
    const nb = vb ? 1 : 0;
    return na - nb;
  }
  const sa = va == null ? '' : String(va);
  const sb = vb == null ? '' : String(vb);
  if (sa === '' && sb === '') return 0;
  if (sa === '') return -1;
  if (sb === '') return 1;
  return collator.compare(sa, sb);
}

export function matchesFilters(row: GridRow, filters: Record<string, string[]>, except?: string): boolean {
  for (const key in filters) {
    if (key === except) continue;
    const allowed = filters[key];
    if (!allowed) continue;
    if (!allowed.includes(token(row.v[key]))) return false;
  }
  return true;
}

export function applyView(rows: GridRow[], view: ViewState): GridRow[] {
  let out = rows;
  const needle = view.search.trim().toLowerCase();
  if (needle) out = out.filter((r) => (r.s ?? '').includes(needle));
  if (Object.keys(view.filters).length > 0) out = out.filter((r) => matchesFilters(r, view.filters));
  if (view.sort.key) {
    const key = view.sort.key;
    const dir = view.sort.asc ? 1 : -1;
    // Stable: equal keys keep file order.
    out = out
      .map((r, i) => ({ r, i }))
      .sort((x, y) => {
        const c = compareRows(x.r, y.r, key);
        return c !== 0 ? c * dir : x.i - y.i;
      })
      .map((x) => x.r);
  } else if (out === rows) {
    out = rows.slice();
  }
  return out;
}

/** Distinct tokens of one column over the rows the OTHER filters allow (Excel's list). */
export function distinctTokens(rows: GridRow[], view: ViewState, key: string): string[] {
  const needle = view.search.trim().toLowerCase();
  const set = new Set<string>();
  for (const r of rows) {
    if (needle && !(r.s ?? '').includes(needle)) continue;
    if (!matchesFilters(r, view.filters, key)) continue;
    set.add(token(r.v[key]));
  }
  return Array.from(set).sort((a, b) => {
    if (a === BLANK_TOKEN) return -1;
    if (b === BLANK_TOKEN) return 1;
    return collator.compare(a, b);
  });
}

/** Drop filters whose column is no longer on the grid — an invisible filter hiding rows is the worst state. */
export function pruneFilters(view: ViewState, columns: GridColumn[]): ViewState {
  const live = new Set(columns.map((c) => c.key));
  let changed = false;
  const filters: Record<string, string[]> = {};
  for (const k in view.filters) {
    if (live.has(k)) filters[k] = view.filters[k];
    else changed = true;
  }
  const sort = view.sort.key && !live.has(view.sort.key) ? { key: null, asc: true } : view.sort;
  if (!changed && sort === view.sort) return view;
  return { ...view, filters, sort };
}

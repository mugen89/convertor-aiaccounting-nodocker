import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { GridColumn, GridRow, ViewState } from '@/components/grid/types';
import { emptyView } from '@/components/grid/types';
import { applyView, pruneFilters } from '@/components/grid/view';

/** The page's copy of the server rows; updates arrive as whole rows keyed by id. */
export function useRowStore() {
  const [rows, setRows] = useState<GridRow[]>([]);

  const replace = useCallback((all: GridRow[]) => setRows(all ?? []), []);

  const merge = useCallback((updated: GridRow[] | undefined | null) => {
    if (!updated || updated.length === 0) return;
    const byId = new Map(updated.map((r) => [r.id, r]));
    setRows((prev) => prev.map((r) => byId.get(r.id) ?? r));
  }, []);

  const remove = useCallback((ids: number[]) => {
    const set = new Set(ids);
    setRows((prev) => prev.filter((r) => !set.has(r.id)));
  }, []);

  return { rows, replace, merge, remove };
}

/**
 * Search box + column filters + sort, applied in the browser to the rows the
 * server sent. The search is debounced (180 ms, as on the desktop) so a large
 * import does not re-filter on every keystroke.
 */
export function useGridView(rows: GridRow[], columns: GridColumn[]) {
  const [view, setView] = useState<ViewState>(emptyView);
  const [searchText, setSearchText] = useState('');
  const timer = useRef<number | undefined>(undefined);

  useEffect(() => {
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => setView((v) => (v.search === searchText ? v : { ...v, search: searchText })), 180);
    return () => window.clearTimeout(timer.current);
  }, [searchText]);

  // A column that left the grid takes its filter with it.
  useEffect(() => {
    setView((v) => pruneFilters(v, columns));
  }, [columns]);

  const viewRows = useMemo(() => applyView(rows, view), [rows, view]);

  const filterActive = Object.keys(view.filters).length > 0;
  const narrowed = filterActive || view.search.trim().length > 0;

  const clearFilters = useCallback(() => setView((v) => ({ ...v, filters: {} })), []);
  const resetView = useCallback(() => {
    setSearchText('');
    setView(emptyView());
  }, []);

  return {
    view,
    setView,
    viewRows,
    searchText,
    setSearchText,
    filterActive,
    filterCount: Object.keys(view.filters).length,
    narrowed,
    clearFilters,
    resetView,
  };
}

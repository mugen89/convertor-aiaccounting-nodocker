// Document numbers that came with Greek letters (2026-12-03). The import file
// is Windows-1251, so the server puts them in Latin as it reads the file or an
// edit (server/Domain/AiAccounting/GreekLetters.cs) and marks the cell: its
// tint is 'greek', and x.greek[key] keeps the number as the file had it.
import type { GridColumn, GridRow } from '@/components/grid/types';
import './greek.css';

/** the cell's soft blue (cellBackground) … */
export const GREEK_TINT = 'var(--info-soft)';
/** … and its blue bar on the left edge (cellExtraClass, greek.css) */
export const GREEK_CLASS = 'ail-greek';

export function isGreekCell(row: GridRow, col: GridColumn): boolean {
  return row.cellTint?.[col.key] === 'greek';
}

/** cellExtraClass for a grid that has no other cell class */
export function greekClass(row: GridRow, col: GridColumn): string | undefined {
  return isGreekCell(row, col) ? GREEK_CLASS : undefined;
}

/** the cell's tooltip: the number as it came (from the file or typed) → as it is written */
export function greekTitle(row: GridRow, col: GridColumn): string | undefined {
  const original = (row.x?.greek as Record<string, string> | undefined)?.[col.key];
  if (!original) return undefined;
  return `Гръцките букви са заменени с латински: ${original} → ${String(row.v[col.key] ?? '')}`;
}

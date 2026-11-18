export type ColumnKind = 'text' | 'check' | 'combo';

export interface GridColumn {
  key: string;
  header: string;
  kind: ColumnKind;
  align?: 'left' | 'right' | 'center';
  width?: number;
  readOnly?: boolean;
  /** Padlock group guarding the column ("eik", "payment", …). */
  lock?: string | null;
  toolTip?: string | null;
  options?: string[] | null;
  optionCaptions?: string[] | null;
  maxLength?: number;
  /** computed for display — painted as a calculated column (italic, ƒ in the header) */
  calc?: boolean;
}

export type CellValue = string | boolean | number | null | undefined;

export interface GridRow {
  id: number;
  /** display values per column key */
  v: Record<string, CellValue>;
  /** numeric sort keys for typed columns */
  k?: Record<string, number | null> | null;
  /** lower-cased search blob */
  s?: string | null;
  /** invalid column keys */
  inv?: string[] | null;
  /** diary tint (#rrggbb) for the band left of the diary column */
  tint?: string | null;
  cellTint?: Record<string, string> | null;
  x?: Record<string, unknown> | null;
}

export interface CellWrite {
  id: number;
  key: string;
  value: string;
}

export type EditOp = 'edit' | 'paste' | 'fill' | 'clear' | 'cut';

export interface CellPos {
  r: number;
  c: number;
}

export interface Range {
  r1: number;
  c1: number;
  r2: number;
  c2: number;
}

export interface Selection {
  ranges: Range[];
  active: CellPos;
  anchor: CellPos;
}

export interface SortState {
  key: string | null;
  asc: boolean;
}

export interface ViewState {
  search: string;
  /** column key → allowed tokens (absent = unfiltered) */
  filters: Record<string, string[]>;
  sort: SortState;
}

export const emptyView = (): ViewState => ({ search: '', filters: {}, sort: { key: null, asc: true } });

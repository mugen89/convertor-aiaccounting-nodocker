import type { CellValue, CellWrite, GridColumn, GridRow } from '@/components/grid/types';

// A small adapter that lets the shared Excel-style DataGrid edit a plain array
// held by a dialog (the settings tables): every item carries a local key `_k`
// that serves as the grid row id, each column says how to read and write it,
// and a batch of writes (typing, paste, fill, clear) is applied in one go.
// Nothing here talks to the server — the dialog sends its arrays on „Запази".

export interface Keyed {
  _k: number;
}

export interface LocalColumn<T> {
  col: GridColumn;
  get: (item: T) => CellValue;
  /** Returns the updated item, or null when the value is refused. */
  set?: (item: T, value: string, op: string) => T | null;
}

let seq = 1;
export const nextKey = () => seq++;

export function keyed<T>(items: T[]): (T & Keyed)[] {
  return items.map((i) => ({ ...i, _k: nextKey() }));
}

export function toRows<T extends Keyed>(items: T[], cols: LocalColumn<T>[]): GridRow[] {
  return items.map((item) => {
    const v: Record<string, CellValue> = {};
    for (const c of cols) v[c.col.key] = c.get(item);
    return { id: item._k, v };
  });
}

/** Applies grid writes; `after` may adjust the whole list once a cell changed (e.g. one default only). */
export function applyWrites<T extends Keyed>(
  items: T[],
  cols: LocalColumn<T>[],
  writes: CellWrite[],
  op: string,
  after?: (all: T[], changed: T, key: string) => T[],
): { items: T[]; written: number; refused: number } {
  let list = items.slice();
  let written = 0;
  let refused = 0;
  for (const w of writes) {
    const idx = list.findIndex((x) => x._k === w.id);
    const c = cols.find((x) => x.col.key === w.key);
    if (idx < 0 || !c) continue;
    if (!c.set || c.col.readOnly) {
      refused++;
      continue;
    }
    const next = c.set(list[idx], w.value ?? '', op);
    if (!next) {
      refused++;
      continue;
    }
    list[idx] = next;
    written++;
    if (after) list = after(list, next, w.key);
  }
  return { items: list, written, refused };
}

// GridClipboard.TryParseBool — a checkbox column copied out of Excel can come
// back as "True", "1", "да" or "✓"; blank clears it.
export function parseBool(raw: string): boolean | null {
  const s = (raw ?? '').trim().toLowerCase();
  if (s === '') return false;
  if (['1', 'true', 't', 'y', 'yes', 'да', 'истина', '✓', 'x'].includes(s)) return true;
  if (['0', 'false', 'f', 'n', 'no', 'не', 'лъжа'].includes(s)) return false;
  return null;
}

export function textCol<T>(
  key: string,
  header: string,
  width: number,
  read: (item: T) => string | null | undefined,
  write: (item: T, value: string) => T,
  opts?: { maxLength?: number; truncatePaste?: boolean },
): LocalColumn<T> {
  return {
    col: { key, header, kind: 'text', width, maxLength: opts?.maxLength },
    get: (i) => read(i) ?? '',
    set: (i, value, op) => {
      let v = value;
      if (opts?.maxLength && v.length > opts.maxLength) {
        // A typed value is capped by the editor; a pasted one is either cut
        // to the cap (the протоколи grid's own paste does that) or refused.
        if (!opts.truncatePaste || op === 'edit') return null;
        v = v.slice(0, opts.maxLength);
      }
      return write(i, v);
    },
  };
}

export function checkCol<T>(key: string, header: string, width: number, read: (item: T) => boolean, write: (item: T, v: boolean) => T): LocalColumn<T> {
  return {
    col: { key, header, kind: 'check', width, align: 'center' },
    get: (i) => read(i),
    set: (i, value) => {
      const b = parseBool(value);
      return b === null ? null : write(i, b);
    },
  };
}

export function roCol<T>(key: string, header: string, width: number, read: (item: T) => CellValue, align?: 'left' | 'right' | 'center'): LocalColumn<T> {
  return { col: { key, header, kind: 'text', width, readOnly: true, align }, get: read };
}

// A combo whose stored value differs from what it shows. A paste matches the
// caption first (that is what a copy produced), then the raw value; anything
// else is refused rather than coerced.
export function comboCol<T, V extends string | number>(
  key: string,
  header: string,
  width: number,
  choices: { value: V; text: string }[],
  read: (item: T) => V,
  write: (item: T, v: V) => T,
): LocalColumn<T> {
  return {
    col: {
      key,
      header,
      kind: 'combo',
      width,
      options: choices.map((c) => String(c.value)),
      optionCaptions: choices.map((c) => c.text),
    },
    get: (i) => {
      const v = read(i);
      return choices.find((c) => String(c.value) === String(v))?.text ?? String(v ?? '');
    },
    set: (i, value) => {
      const t = value.trim().toLowerCase();
      const hit =
        choices.find((c) => c.text.trim().toLowerCase() === t) ?? choices.find((c) => String(c.value).toLowerCase() === t);
      return hit ? write(i, hit.value) : null;
    },
  };
}

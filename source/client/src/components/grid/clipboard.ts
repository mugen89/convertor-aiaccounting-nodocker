import type { CellWrite, GridColumn, GridRow, Range, Selection } from './types';

// ===== selection geometry + the Excel clipboard gestures =====
//
// A port of the desktop GridClipboard's geometry: the BOUNDING BOX of the
// selection is what copy, paste and fill act on (Excel does the same), a
// single copied value over a multi-cell selection fills exactly the selected
// cells, and a block tiles only when the selection is an exact multiple of it.
// What a write MEANS — parsing, validation, the padlocks, side effects — is the
// server's job; this file only works out which cell gets which text.

export function norm(r: Range): Range {
  return {
    r1: Math.min(r.r1, r.r2),
    r2: Math.max(r.r1, r.r2),
    c1: Math.min(r.c1, r.c2),
    c2: Math.max(r.c1, r.c2),
  };
}

export function bounds(sel: Selection): Range {
  if (sel.ranges.length === 0) return { r1: sel.active.r, r2: sel.active.r, c1: sel.active.c, c2: sel.active.c };
  let r1 = Infinity, c1 = Infinity, r2 = -1, c2 = -1;
  for (const raw of sel.ranges) {
    const r = norm(raw);
    r1 = Math.min(r1, r.r1);
    c1 = Math.min(c1, r.c1);
    r2 = Math.max(r2, r.r2);
    c2 = Math.max(c2, r.c2);
  }
  return { r1, c1, r2, c2 };
}

export function isSelected(sel: Selection, r: number, c: number): boolean {
  for (const raw of sel.ranges) {
    const x = norm(raw);
    if (r >= x.r1 && r <= x.r2 && c >= x.c1 && c <= x.c2) return true;
  }
  return false;
}

export function cellCount(sel: Selection): number {
  // Overlapping ranges are rare (ctrl-click); counting the bounding area is
  // enough for "single vs multiple" decisions.
  let n = 0;
  for (const raw of sel.ranges) {
    const r = norm(raw);
    n += (r.r2 - r.r1 + 1) * (r.c2 - r.c1 + 1);
  }
  return n;
}

export function selectedRowIndexes(sel: Selection, rowCount: number): number[] {
  const set = new Set<number>();
  for (const raw of sel.ranges) {
    const r = norm(raw);
    for (let i = r.r1; i <= r.r2 && i < rowCount; i++) if (i >= 0) set.add(i);
  }
  if (set.size === 0 && sel.active.r >= 0 && sel.active.r < rowCount) set.add(sel.active.r);
  return Array.from(set).sort((a, b) => a - b);
}

/** The "formatted value" a cell contributes to copy and fill. */
export function formatted(row: GridRow, col: GridColumn): string {
  const v = row.v[col.key];
  if (col.kind === 'check') return v ? 'True' : 'False';
  if (v === null || v === undefined) return '';
  return String(v);
}

function quoteForExcel(s: string): string {
  if (!s) return '';
  if (s.indexOf('\t') < 0 && s.indexOf('\n') < 0 && s.indexOf('\r') < 0 && s.indexOf('"') < 0) return s;
  return '"' + s.replace(/"/g, '""') + '"';
}

/** Tab-separated, CRLF-terminated, Excel quoting — pastes straight into Excel and back. */
export function buildClipboardText(rows: GridRow[], cols: GridColumn[], sel: Selection): string | null {
  if (rows.length === 0 || cols.length === 0) return null;
  const b = bounds(sel);
  let out = '';
  for (let r = b.r1; r <= b.r2; r++) {
    if (r >= rows.length) break;
    for (let c = b.c1; c <= b.c2; c++) {
      if (c > b.c1) out += '\t';
      if (c >= cols.length) continue;
      out += quoteForExcel(formatted(rows[r], cols[c]));
    }
    out += '\r\n';
  }
  return out;
}

/** Excel-flavoured TSV: quoted fields, doubled quotes, quoted fields may span lines. */
export function parseClipboard(text: string): string[][] {
  const rows: string[][] = [];
  let cur: string[] = [];
  let field = '';
  let quoted = false;

  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (quoted) {
      if (c === '"') {
        if (i + 1 < text.length && text[i + 1] === '"') {
          field += '"';
          i++;
        } else quoted = false;
      } else field += c;
      continue;
    }
    if (c === '"' && field.length === 0) {
      quoted = true;
      continue;
    }
    if (c === '\t') {
      cur.push(field);
      field = '';
      continue;
    }
    if (c === '\r' || c === '\n') {
      if (c === '\r' && i + 1 < text.length && text[i + 1] === '\n') i++;
      cur.push(field);
      field = '';
      rows.push(cur);
      cur = [];
      continue;
    }
    field += c;
  }
  if (field.length > 0 || cur.length > 0) {
    cur.push(field);
    rows.push(cur);
  }
  // Excel terminates the last row with CRLF, leaving a trailing empty line.
  while (rows.length > 0) {
    const last = rows[rows.length - 1];
    if (last.length === 1 && last[0].length === 0) rows.pop();
    else break;
  }
  return rows;
}

/** Ctrl+V. */
export function planPaste(rows: GridRow[], cols: GridColumn[], sel: Selection, text: string): CellWrite[] {
  const writes: CellWrite[] = [];
  if (!text) return writes;
  const block = parseClipboard(text);
  if (block.length === 0) return writes;

  const r = bounds(sel);
  const height = r.r2 - r.r1 + 1;
  const width = r.c2 - r.c1 + 1;

  // ONE value over a multi-cell selection fills the whole selection.
  const fillMode = block.length === 1 && block[0].length === 1 && (height > 1 || width > 1);
  const blockH = block.length;
  const blockW = block.reduce((w, l) => Math.max(w, l.length), 0);

  // TILING — never narrower than the copy; grows past it only when the
  // selection is an exact multiple of the block.
  let nRows: number, nCols: number;
  if (fillMode) {
    nRows = height;
    nCols = width;
  } else {
    nRows = height > blockH && height % blockH === 0 ? height : blockH;
    nCols = width > blockW && width % blockW === 0 ? width : blockW;
  }

  for (let dr = 0; dr < nRows; dr++) {
    const gridRow = r.r1 + dr;
    if (gridRow >= rows.length) break;
    for (let dc = 0; dc < nCols; dc++) {
      const gridCol = r.c1 + dc;
      if (gridCol >= cols.length) break;

      let value: string | undefined;
      if (fillMode) value = block[0][0];
      else {
        const line = block[dr % blockH];
        const sc = dc % blockW;
        value = sc < line.length ? line[sc] : undefined;
      }
      if (value === undefined) continue;

      // In fill mode only paint cells the user actually selected.
      if (fillMode && !isSelected(sel, gridRow, gridCol)) continue;

      writes.push({ id: rows[gridRow].id, key: cols[gridCol].key, value });
    }
  }
  return writes;
}

/** Ctrl+D (down: copy the TOP row of the selection over the rest) / Ctrl+R (right: copy the LEFT column across). */
export function planFill(rows: GridRow[], cols: GridColumn[], sel: Selection, down: boolean): CellWrite[] {
  const writes: CellWrite[] = [];
  const r = bounds(sel);
  if (down ? r.r2 - r.r1 < 1 : r.c2 - r.c1 < 1) return writes;
  for (let row = r.r1; row <= r.r2 && row < rows.length; row++) {
    for (let col = r.c1; col <= r.c2 && col < cols.length; col++) {
      if (down ? row === r.r1 : col === r.c1) continue;
      if (!isSelected(sel, row, col)) continue;
      const srcRow = down ? r.r1 : row;
      const srcCol = down ? col : r.c1;
      writes.push({ id: rows[row].id, key: cols[col].key, value: formatted(rows[srcRow], cols[srcCol]) });
    }
  }
  return writes;
}

/** Delete — blanks the selected cells (checkboxes go to false). */
export function planClear(rows: GridRow[], cols: GridColumn[], sel: Selection): CellWrite[] {
  const writes: CellWrite[] = [];
  const seen = new Set<string>();
  const ranges = sel.ranges.length ? sel.ranges : [{ r1: sel.active.r, r2: sel.active.r, c1: sel.active.c, c2: sel.active.c }];
  for (const raw of ranges) {
    const r = norm(raw);
    for (let row = r.r1; row <= r.r2 && row < rows.length; row++) {
      for (let col = r.c1; col <= r.c2 && col < cols.length; col++) {
        const k = row + ':' + col;
        if (seen.has(k)) continue;
        seen.add(k);
        writes.push({ id: rows[row].id, key: cols[col].key, value: '' });
      }
    }
  }
  return writes;
}

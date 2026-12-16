// The two stateless AI Accounting lanes — „Приходи/ Продажби" and „Разходи/
// Покупки" (+ its foreign mode „Чуждестранни покупки") — share one page shape:
// launcher → fix-issues editor / operation-name editor / positions. This file
// holds the per-lane wording (taken from the desktop forms), the wire types and
// a small API wrapper that knows each lane's URL prefix.
import { moduleApi, type ApiOptions } from '@/lib/api';
import type { GridColumn, GridRow } from '@/components/grid/types';

export type LaneKind = 'sales' | 'purchases' | 'foreign';

export interface LaneConfig {
  kind: LaneKind;
  module: 'ai-sales' | 'ai-purchases';
  prefix: string;
  /** lblHeader of the launcher */
  title: string;
  /** the hub's name of the lane */
  hubTitle: string;
  sub: string;
  accDateHint: string;
  saveTitle: string;
  hasSubtotal: boolean;
  storage: string;
  badge?: { kind: 'ok' | 'warn' | 'info'; text: string };
}

export const LANES: Record<LaneKind, LaneConfig> = {
  sales: {
    kind: 'sales',
    module: 'ai-sales',
    prefix: '',
    // titles name the target („Счетоводство Плюс — …“); the files come from AI Accounting (2026-11-17)
    title: 'Счетоводство Плюс — Приходи',
    hubTitle: 'Счетоводство Плюс - Приходи',
    sub: 'OCR експорт от AI Accounting → файл за импорт на приходи (BMScety V3.0, Windows-1251)',
    accDateHint: '(изключено = сч. дата се определя според колона «Данъчен период на експорта»)',
    saveTitle: 'Запази BMScety файл',
    hasSubtotal: true,
    storage: 'ai-sales',
  },
  purchases: {
    kind: 'purchases',
    module: 'ai-purchases',
    prefix: '/ordinary',
    title: 'Счетоводство Плюс — Разходи',
    hubTitle: 'Счетоводство Плюс - Разходи',
    sub: 'OCR експорт от AI Accounting → файл за импорт на разходи (BMScety V3.0, Windows-1251)',
    accDateHint: '(изключено = сч. дата се определя според «Данъчен период» и се проверява за разминаване с датата на документа)',
    saveTitle: 'Запази BMScety файл (Разходи)',
    hasSubtotal: false,
    storage: 'ai-purchases',
  },
  foreign: {
    kind: 'foreign',
    module: 'ai-purchases',
    prefix: '/foreign',
    title: 'Счетоводство Плюс — Чуждестранни разходи',
    hubTitle: 'Счетоводство Плюс - Чуждестранни разходи',
    sub: 'Разходи от чужд доставчик → само статия 1 и 2 (бруто в евро, без 4531, без дневник); ДДС-то се начислява с протокол',
    accDateHint: '(изключено = сч. дата се определя според «Данъчен период» и се проверява за разминаване с датата на документа)',
    saveTitle: 'Запази BMScety файл (Чуждестранни разходи)',
    hasSubtotal: false,
    storage: 'ai-foreign',
    badge: { kind: 'warn', text: 'Само статия 1 и 2 · суми в евро' },
  },
};

// ===== wire types =====

export interface SubtotalButton {
  enabled: boolean;
  caption: string;
  pending: number;
  applied: number;
}

export interface LaneCounts {
  docs: number;
  clean: number;
  problem: number;
  missing?: number;
  duplicates?: number;
  dateViolations?: number;
  subtotalExcluded?: number;
  subtotalApplied?: number;
  cash?: number;
  /** documents not in EUR, and their currencies ("USD"): always on the foreign lane, on the ordinary purchases when there
   *  are any (2026-12-15), on sales with „Вид Клиент" (2026-12-06 as „Клиент във валута") */
  currency?: number;
  currencies?: string;
}

export interface LaneState {
  lane: string;
  title: string;
  foreign?: boolean;
  fileName: string | null;
  quantities: boolean;
  /** purchases lanes: „Доставчик неколичествен - валута" picked under „Вид Доставчик" (false = „Доставчик - количество");
   *  sales: „Вид Клиент" on (2026-12-06 as „Клиент във валута" under «Количествени сметки»; on its own since 2026-12-07) */
  currency?: boolean;
  /** purchases lanes: the payable's code for „Доставчик неколичествен - валута" ("PN");
   *  sales: the receivable's code for „Клиент - количество" ("AV") */
  marker?: string | null;
  /** purchases lanes: the payable's code for „Доставчик - количество" ("PV") */
  quantityMarker?: string | null;
  /** sales (2026-12-07): „Клиент неколичествен - валута" picked under „Вид Клиент" (false = „Клиент - количество") */
  nonQuantity?: boolean;
  /** sales (2026-12-07): the receivable's code for „Клиент неколичествен - валута" ("AN") */
  nonQuantityMarker?: string | null;
  accDate: boolean;
  tested: boolean;
  seq: number;
  status: string;
  actions: { fix: boolean; split: boolean; convert: boolean; operations: boolean; operationsVisible: boolean };
  subtotal: SubtotalButton | null;
  client: { name: string | null; eik: string | null } | null;
  counts: LaneCounts | null;
  columns: GridColumn[];
  docs: GridRow[] | null;
  /** sales (2026-12-06) and ordinary purchases (2026-12-15): the grid shows the rates — «Курс към дата…» applies */
  rateDates?: boolean;
}

export interface ClientLabel {
  text: string;
  name: string;
  eik: string;
  docs: number;
  issues: number;
}

export interface OpsFields {
  code: string;
  name: string;
  cashCode: string;
  cashName: string;
  folder: string;
  isCash?: boolean;
}

export interface DetailData {
  id: number;
  header: string;
  hint: string;
  hasIssues: boolean;
  issues: string;
  rows: GridRow[];
  ops: OpsFields;
}

export interface FixData {
  seq: number;
  title: string;
  fileLabel: string;
  client: ClientLabel;
  columns: GridColumn[];
  rows: GridRow[];
  detailColumns: GridColumn[];
  subtotal: SubtotalButton | null;
  subtotalVisible: boolean;
  opNameMax: number;
  cashHint: string;
}

export interface EditorReply {
  seq: number;
  /** purchases (2026-12-15): the documents grid's columns — a currency typed in [T] brings the rate's */
  columns?: GridColumn[];
  rows: GridRow[];
  client: ClientLabel;
  detail: DetailData | null;
  subtotal: SubtotalButton | null;
  message: string | null;
  fields?: OpsFields;
}

export interface ConfirmReply {
  needsConfirm: true;
  title: string;
  message: string;
}

export interface OpsData {
  seq: number;
  title: string;
  client: string;
  hint: string;
  nameLabel: string;
  maxLength: number;
  columns: GridColumn[];
  rows: GridRow[];
  changes: { title: string; text: string; count: number };
  name: string | null;
}

export interface PositionsData {
  title: string;
  header: string;
  columns: GridColumn[];
  rows: GridRow[];
}

export interface FileOut {
  fileName: string;
  mime: string;
  base64: string;
  docs?: number;
}

/** The partner account's codes („Дефиниране на подсметка"): `marker` / `quantityMarker` on the purchases lanes
 *  (PN / PV), `marker` / `nonQuantityMarker` on the sales lane (AV / AN, 2026-12-07). */
export interface LaneCodes {
  marker?: string;
  quantityMarker?: string;
  nonQuantityMarker?: string;
}

/** The launcher's switches; `currency` / `nonQuantity` are each lane's choices (see LaneState). */
export interface LaneOptions extends LaneCodes {
  quantities?: boolean;
  accDate?: boolean;
  currency?: boolean;
  nonQuantity?: boolean;
}

export function laneApi(cfg: LaneConfig) {
  const api = moduleApi(cfg.module);
  const p = (path: string) => cfg.prefix + path;
  return {
    state: () => api.get<LaneState>(p('/state')),
    /** „Чуждестранни разходи" only: drop the tab's file, test and choices (the page keeps nothing between visits) */
    reset: (opts?: ApiOptions) => api.post<LaneState>(p('/reset'), {}, opts),
    upload: (file: File) => {
      const fd = new FormData();
      fd.append('file', file, file.name);
      return api.post<LaneState>(p('/file'), fd, { busy: 'Качване на файла…' });
    },
    options: (o: LaneOptions) => api.post<LaneState>(p('/options'), o),
    test: () => api.post<LaneState>(p('/test'), {}, { busy: 'Проверка на файла…' }),
    /** `codes`: the code boxes as shown (a box commits on leaving it — Конвертирай may come first) */
    convert: (fileName: string, quantities: boolean, codes: LaneCodes = {}) =>
      api.post<{ file?: FileOut; state: LaneState }>(p('/convert'), { fileName, quantities, ...codes }, { busy: 'Конвертиране…' }),
    split: () => api.post<{ ok?: FileOut; issues?: FileOut; state: LaneState }>(p('/split'), {}, { busy: 'Разделяне на файла…' }),
    /** sales with „Вид Клиент", ordinary purchases: the rate's day (yyyy-MM-dd, null = the document date) for documents
     *  (none = all in a currency) */
    rateDate: (seq: number, docIds: number[], date: string | null) =>
      api.post<{ changed: number; state: LaneState }>(p('/rate-date'), { seq, docIds, date }, { busy: 'Курсове…' }),
    subtotal: (confirm: boolean) => api.post<ConfirmReply | { applied?: boolean; state: LaneState }>(p('/subtotal'), { confirm }),

    fix: () => api.get<FixData>(p('/fix'), { busy: 'Отваряне…' }),
    detail: (seq: number, id: number, opts?: ApiOptions) => api.get<DetailData>(p(`/fix/doc/${id}?seq=${seq}`), opts),
    cells: (body: { seq: number; doc: number; op: string; writes: { id: number; key: string; value: string }[] }) =>
      api.post<EditorReply>(p('/fix/cells'), body),
    flash: (body: { seq: number; doc: number; row: number; key: string }) => api.post<EditorReply>(p('/fix/flash'), body),
    applyOps: (body: {
      seq: number;
      current: number;
      docIds: number[];
      code: string;
      name: string;
      cashCode: string;
      cashName: string;
      folder: string;
    }) => api.post<EditorReply>(p('/fix/ops'), body, { busy: 'Записване…' }),
    fixSubtotal: (seq: number, current: number | null, confirm: boolean) =>
      api.post<ConfirmReply | EditorReply>(p('/fix/subtotal'), { seq, current, confirm }),
    fixClose: () => api.post<LaneState>(p('/fix/close'), {}),

    ops: () => api.get<OpsData>(p('/ops'), { busy: 'Отваряне…' }),
    applyName: (seq: number, docIds: number[], name: string) => api.post<OpsData>(p('/ops/apply'), { seq, docIds, name }),
    revertName: (seq: number, docIds: number[]) => api.post<OpsData>(p('/ops/revert'), { seq, docIds }),
    opsClose: () => api.post<LaneState>(p('/ops/close'), {}),

    positions: (seq: number, id: number) => api.get<PositionsData>(p(`/positions/${id}?seq=${seq}`)),
  };
}

export type LaneApi = ReturnType<typeof laneApi>;

export function isConfirm(x: unknown): x is ConfirmReply {
  return !!x && typeof x === 'object' && (x as { needsConfirm?: boolean }).needsConfirm === true;
}

// ===== column widths from the content =====
// The desktop sized these grids to their cells (AutoSizeColumnsMode.AllCells).
// Text is measured with the grid's own fonts; a header may wrap to two lines
// (the grid clamps it), but never inside a word.
const GRID_FONT = '"Segoe UI", system-ui, -apple-system, "Helvetica Neue", Arial, sans-serif';
let measureCtx: CanvasRenderingContext2D | null | undefined;

function measure(font: string): (s: string) => number {
  if (measureCtx === undefined) {
    try {
      measureCtx = document.createElement('canvas').getContext('2d');
    } catch {
      measureCtx = null;
    }
  }
  const ctx = measureCtx;
  if (!ctx) return (s: string) => s.length * 7.4;
  return (s: string) => {
    ctx.font = font;
    return ctx.measureText(s).width;
  };
}

export function autoWidths(columns: GridColumn[], rows: GridRow[], max = 300): Record<string, number> {
  const cellText = measure('400 12.5px ' + GRID_FONT);
  const headText = measure('650 12px ' + GRID_FONT);
  const out: Record<string, number> = {};
  const n = Math.min(rows.length, 400);
  for (const c of columns) {
    let body = 0;
    for (let i = 0; i < n; i++) {
      const v = rows[i].v[c.key];
      if (v === null || v === undefined || v === '') continue;
      const w = cellText(String(v));
      if (w > body) body = w;
    }
    const words = c.header.split(/\s+/).filter(Boolean);
    let longest = 0;
    for (const w of words) longest = Math.max(longest, headText(w));
    const twoLines = headText(c.header) / 2 + 12;
    // header chrome: 8 + 4 padding, the filter funnel (18 + 4) and the sort arrow
    const head = Math.max(longest, Math.min(twoLines, 170)) + 46;
    const cell = body + 22; // 7 + 7 padding, border, a little air
    out[c.key] = Math.round(Math.max(52, Math.min(max, Math.max(head, cell))));
  }
  return out;
}

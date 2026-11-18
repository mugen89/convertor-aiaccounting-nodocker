// What /api/diary-compare answers — see server/Web/DiaryCompare/DiaryCompareView.cs.

export interface MonthDto {
  key: string; // 2025-05
  label: string; // 05.2025
  short: string; // 05.25
  year: number;
  month: number;
  index: number;
}

export interface FileRow {
  id: number;
  fileName: string;
  period: string;
  rows: string;
  tone: '' | 'warn' | 'error' | 'muted';
  tip: string;
}

export interface CoverageMonth {
  key: string;
  label: string;
  short: string;
  month: number;
  index: number;
  nap: number;
  acc: number;
}

export interface LogRow {
  side: string;
  file: string;
  level: number; // 0 info, 1 warning, 2 error
  levelText: string;
  row: number | null;
  message: string;
  tip: string;
}

export interface Step {
  title: string;
  status: string;
  done: boolean;
}

export interface DcState {
  nap: FileRow[];
  acc: FileRow[];
  filesVersion: number;
  window: { from: MonthDto; to: MonthDto; months: number; info: string; setByUser: boolean };
  coverage: CoverageMonth[];
  napOk: boolean;
  accOk: boolean;
  napRecords: number;
  accRecords: number;
  statusRight: string;
  importLog: LogRow[];
  filesTab: string;
  notice: string | null;
  steps: Step[];
  hasResult: boolean;
  resultFilesVersion: number;
  resultWindow: { from: MonthDto; to: MonthDto } | null;
  status: string | null;
}

export interface DcOptions {
  tolerance: number;
  compareNames: boolean;
  compareDescriptions: boolean;
  weakMatching: boolean;
  weakMatchMaxDays: number;
  col8aMode: 'auto' | 'code' | 'amount';
  /** months after the document's date the books may take it – against NAP's report (2026-11-17), 0 … 24 */
  periodDelayMonths: number;
  /** set „Не се очакват в НАП“ apart (2026-11-17) – off by default */
  setApartNotInReport: boolean;
}

export interface Kpi {
  value: string;
  sub: string;
  details: string;
}

export interface ItemRow {
  id: number;
  cat: number;
  method: string;
  napPeriod: string | null;
  napPeriodKey: number | null;
  accPeriod: string | null;
  accPeriodKey: number | null;
  docType: string;
  docNo: string;
  date: string;
  dateKey: number | null;
  cp: string;
  cpName: string;
  napTotal: number | null;
  accTotal: number | null;
  dTotal: number;
  napVat: number | null;
  accVat: number | null;
  dVat: number;
  summary: string;
  red: string[];
  /** a month within the allowed delay (2026-11-17) – information, not red */
  soft?: string[];
  /** „Различно ДДС третиране“ (2026-11-17) */
  vat?: boolean;
  issue: boolean;
  dup: boolean;
  s: string[];
}

export interface PeriodRow {
  label: string;
  key: number;
  jump: string | null;
  total: boolean;
  napCount: number;
  accCount: number;
  napBase: number;
  accBase: number;
  dBase: number;
  napVat: number;
  accVat: number;
  dVat: number;
  nap9: number;
  acc9: number;
  d9: number;
  nap8a: number;
  acc8a: number;
  d8a: number;
  napTotal: number;
  accTotal: number;
  dTotal: number;
  issues: number;
  different: number;
  probable: number;
  otherPeriod: number;
  onlyNap: number;
  onlyAcc: number;
}

export interface CpRow {
  key: string;
  id: string;
  name: string;
  napCount: number;
  accCount: number;
  napTotal: number;
  accTotal: number;
  dTotal: number;
  napVat: number;
  accVat: number;
  dVat: number;
  issues: number;
  jump: string;
}

export interface IssueRow {
  sev: number; // 0 info, 1 warning, 2 critical
  sevText: string;
  kind: string;
  side: string;
  period: string | null;
  periodKey: number | null;
  docType: string;
  docNo: string;
  date: string;
  dateKey: number | null;
  cpId: string;
  cpName: string;
  total: number;
  message: string;
  source: string;
}

export interface DcResult {
  filesVersion: number;
  window: { from: MonthDto; to: MonthDto };
  options: DcOptions;
  windowLabel: string;
  overview: string;
  status: string;
  kpis: Record<string, Kpi>;
  chips: Record<string, number>;
  categories: { key: number; text: string; longText: string }[];
  items: ItemRow[];
  has8a: boolean;
  periods: PeriodRow[];
  counterparties: CpRow[];
  issues: IssueRow[];
  checksTab: string;
}

export interface DetailRow {
  field: string;
  nap: string;
  acc: string;
  delta: string;
  sev: number | null;
  section: boolean;
  tip: string | null;
}

export interface DetailDto {
  id: number;
  cat: number;
  label: string;
  title: string;
  meaning: string;
  fixAccounting: string;
  fixNap: string;
  /** the НАП side is NAP's report of the suppliers' declarations (2026-11-17) */
  napDeclared?: boolean;
  match: boolean;
  /** „Различно ДДС третиране“: what is worth checking (2026-11-17) */
  check?: string | null;
  tip: string;
  rows: DetailRow[];
}

export interface RecordRow {
  id: number;
  nap: boolean;
  side: string;
  period: string | null;
  periodKey: number | null;
  lineNo: number | null;
  docType: string;
  docNo: string;
  date: string;
  dateKey: number | null;
  cpId: string;
  cpName: string;
  description: string;
  col8a: string;
  a: number[];
  total: number;
  source: string;
  file: string;
}

export interface RecordsDto {
  filesVersion: number;
  amountColumns: { label: string; tip: string }[];
  rows: RecordRow[];
}

export interface FilePayloadDto {
  fileName: string;
  mime: string;
  base64: string;
}

/** ResultFilter of the desktop. */
export type ResultFilter = 'issues' | 'all' | 'different' | 'probable' | 'otherPeriod' | 'onlyNap' | 'onlyAcc' | 'notInReport' | 'periodOnly' | 'match' | 'duplicates' | 'vatTreatment';

/** ResultCategory (server enum order). */
export const Cat = { Match: 0, Different: 1, Probable: 2, OtherPeriod: 3, OnlyNap: 4, OnlyAccounting: 5, NotInReport: 6, PeriodOnly: 7 } as const;

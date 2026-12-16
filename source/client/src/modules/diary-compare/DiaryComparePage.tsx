import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { ArrowRightLeft, FileSpreadsheet, PanelLeftClose, PanelLeftOpen, Play } from 'lucide-react';
import { downloadFile, moduleApi } from '@/lib/api';
import { ui } from '@/lib/ui';
import { DcTable, type DcColumn } from './DcTable';
import {
  CatPill,
  CoverageStrip,
  DEFAULT_OPTIONS,
  DetailView,
  FilePanel,
  GettingStarted,
  HelpPanel,
  KpiRow,
  MonthSpinner,
  NumberSpinner,
  PopMenu,
  SectionHeader,
  SettingsDialog,
  SevPill,
  modeText,
  type MenuItem,
} from './parts';
import { Help } from './help';
import { count, money } from './format';
import {
  Cat,
  type CpRow,
  type DcOptions,
  type DcResult,
  type DcState,
  type DetailDto,
  type FilePayloadDto,
  type IssueRow,
  type ItemRow,
  type LogRow,
  type PeriodRow,
  type RecordRow,
  type RecordsDto,
  type ResultFilter,
} from './types';
import './diaryCompare.css';

// „Сравнение на дневници" — the standalone app's MainForm in the browser:
// sidebar (① НАП, ② счетоводство, ③ период, ④ настройки, Сравни / Отчети),
// banners, coverage strip, KPI tiles, six tabs. The engine and every text that
// comes out of it run on the server (Web/DiaryCompare, Domain/DiaryCompare); the
// options live in this browser (the desktop's settings.json).

export const dcApi = moduleApi('diary-compare');

const TAB_RESULTS = 0,
  TAB_PERIODS = 1,
  TAB_COUNTERPARTIES = 2,
  TAB_CHECKS = 3,
  TAB_FILES = 4,
  TAB_RECORDS = 5;

// ===== options (AppSettings) — per browser

const OPTIONS_KEY = 'scheti.diarycompare.options';

function sanitize(o: Partial<DcOptions>): DcOptions {
  const t = Number(o.tolerance);
  const d = Math.round(Number(o.weakMatchMaxDays));
  const pd = Math.round(Number(o.periodDelayMonths));
  return {
    tolerance: Number.isFinite(t) ? Number(Math.min(1000, Math.max(0, t)).toFixed(2)) : DEFAULT_OPTIONS.tolerance,
    compareNames: typeof o.compareNames === 'boolean' ? o.compareNames : DEFAULT_OPTIONS.compareNames,
    compareDescriptions: typeof o.compareDescriptions === 'boolean' ? o.compareDescriptions : DEFAULT_OPTIONS.compareDescriptions,
    weakMatching: typeof o.weakMatching === 'boolean' ? o.weakMatching : DEFAULT_OPTIONS.weakMatching,
    weakMatchMaxDays: Number.isFinite(d) ? Math.min(90, Math.max(1, d)) : DEFAULT_OPTIONS.weakMatchMaxDays,
    col8aMode: o.col8aMode === 'code' || o.col8aMode === 'amount' ? o.col8aMode : 'auto',
    periodDelayMonths: Number.isFinite(pd) ? Math.min(24, Math.max(0, pd)) : DEFAULT_OPTIONS.periodDelayMonths,
    setApartNotInReport: typeof o.setApartNotInReport === 'boolean' ? o.setApartNotInReport : DEFAULT_OPTIONS.setApartNotInReport,
  };
}

function loadOptions(): DcOptions {
  try {
    const raw = localStorage.getItem(OPTIONS_KEY);
    if (raw) return sanitize(JSON.parse(raw));
  } catch {
    /* private window / damaged value — defaults */
  }
  return DEFAULT_OPTIONS;
}

function saveOptions(o: DcOptions) {
  try {
    localStorage.setItem(OPTIONS_KEY, JSON.stringify(o));
  } catch {
    /* settings are a convenience */
  }
}

// ===== the left column folded into a rail (the owner, 2026-11-17: more room for the results) — per browser

const SIDE_KEY = 'scheti.diarycompare.sideCollapsed';

function loadSideCollapsed(): boolean {
  try {
    return localStorage.getItem(SIDE_KEY) === '1';
  } catch {
    return false;
  }
}

// ===== the results follow the period window at once (the owner, 2026-11-17) — on by default, per browser

const AUTO_PERIOD_KEY = 'scheti.diarycompare.autoPeriod';

function loadAutoPeriod(): boolean {
  try {
    return localStorage.getItem(AUTO_PERIOD_KEY) !== '0';
  } catch {
    return true;
  }
}

function saveAutoPeriod(v: boolean) {
  try {
    if (v) localStorage.removeItem(AUTO_PERIOD_KEY);
    else localStorage.setItem(AUTO_PERIOD_KEY, '0');
  } catch {
    /* a convenience */
  }
}

function saveSideCollapsed(v: boolean) {
  try {
    if (v) localStorage.setItem(SIDE_KEY, '1');
    else localStorage.removeItem(SIDE_KEY);
  } catch {
    /* a convenience */
  }
}

function sameOptions(a: DcOptions, b: DcOptions | null | undefined) {
  return (
    !!b &&
    a.tolerance === Number(b.tolerance) &&
    a.compareNames === b.compareNames &&
    a.compareDescriptions === b.compareDescriptions &&
    a.weakMatching === b.weakMatching &&
    a.weakMatchMaxDays === b.weakMatchMaxDays &&
    a.col8aMode === b.col8aMode &&
    a.periodDelayMonths === Number(b.periodDelayMonths) &&
    a.setApartNotInReport === !!b.setApartNotInReport
  );
}

// ===== result filter chips (BuildResultsPage)

interface ChipDef {
  f: ResultFilter;
  text: string;
  bg: string;
  fg: string;
  tip: string;
}

const CHIPS: ChipDef[] = [
  { f: 'issues', text: 'За преглед', bg: 'var(--dc-accent-soft)', fg: 'var(--dc-accent)', tip: 'Всички документи, които изискват внимание (всичко освен „Съвпадат“, „Само период“ и „Не се очакват“).' },
  { f: 'different', text: 'С разлики', bg: 'var(--dc-c1-bg)', fg: 'var(--dc-c1)', tip: 'Документът е и в двете страни, но се различава сумата, датата, периодът или видът.' },
  { f: 'probable', text: 'Вероятни', bg: 'var(--dc-c2-bg)', fg: 'var(--dc-c2)', tip: 'Вероятно е същият документ, но с различен номер или ИН. Проверете ръчно.' },
  { f: 'otherPeriod', text: 'Друг период', bg: 'var(--dc-c3-bg)', fg: 'var(--dc-c3)', tip: 'Документът е от другата страна, но в месец извън избрания период.' },
  { f: 'onlyNap', text: 'Само в НАП', bg: 'var(--dc-c4-bg)', fg: 'var(--dc-c4)', tip: 'Доставчикът го е обявил в НАП, но липсва в счетоводството за периода.' },
  { f: 'onlyAcc', text: 'Само в счет.', bg: 'var(--dc-c5-bg)', fg: 'var(--dc-c5)', tip: 'Има го в счетоводството, но доставчикът не го е обявил в НАП.' },
  { f: 'notInReport', text: 'Не се очакват', bg: 'var(--dc-c6-bg)', fg: 'var(--dc-c6)', tip: 'Протоколи за самоначисляване, митнически документи, документи от чуждестранни доставчици и от месеци, които справката не обхваща – НАП не ги съдържа. Не се сравняват и не са в сумите.' },
  { f: 'periodOnly', text: 'Само период', bg: 'var(--dc-c7-bg)', fg: 'var(--dc-c7)', tip: 'Документът съвпада, различен е само месецът – в рамките на допустимото закъснение след датата на документа. Не е за преглед.' },
  { f: 'match', text: 'Съвпадат', bg: 'var(--dc-c0-bg)', fg: 'var(--dc-c0)', tip: 'Документи, които съвпадат напълно.' },
  { f: 'duplicates', text: 'Дублирани', bg: 'var(--dc-dup-bg)', fg: 'var(--dc-dup)', tip: 'Документи, записани повече от веднъж в едната или в двете страни.' },
  { f: 'vatTreatment', text: 'Различно ДДС третиране', bg: 'var(--dc-vat-bg)', fg: 'var(--dc-vat)', tip: 'Документи, които съвпадат, но ДДС е третирано различно – без право на кредит (кол. 9), частичен кредит (кол. 12 и 13) или касова отчетност само от едната страна. Обикновено е наред, но си струва да се провери.' },
  { f: 'all', text: 'Всички', bg: 'var(--dc-all-bg)', fg: 'var(--text)', tip: 'Всички документи.' },
];

function matches(i: ItemRow, f: ResultFilter): boolean {
  switch (f) {
    case 'issues':
      return i.issue;
    case 'all':
      return true;
    case 'different':
      return i.cat === Cat.Different;
    case 'probable':
      return i.cat === Cat.Probable;
    case 'otherPeriod':
      return i.cat === Cat.OtherPeriod;
    case 'onlyNap':
      return i.cat === Cat.OnlyNap;
    case 'onlyAcc':
      return i.cat === Cat.OnlyAccounting;
    case 'notInReport':
      return i.cat === Cat.NotInReport;
    case 'periodOnly':
      return i.cat === Cat.PeriodOnly;
    case 'match':
      return i.cat === Cat.Match;
    case 'duplicates':
      return i.dup;
    case 'vatTreatment':
      return !!i.vat;
  }
}

const lower = (s: string) => s.toLocaleLowerCase('bg');

// ===== the tables' columns (MainForm.*Columns)

const SHORT_CAT = ['Съвпада', 'Разлики', 'Вероятно', 'Друг период', 'Само в НАП', 'Само в счет.', 'Не се очаква', 'Само период'];

// red: a difference that matters; soft: a month within the allowed delay (information, 2026-11-17)
const red = (i: ItemRow, k: string) => (i.red.includes(k) ? 'neg' : i.soft?.includes(k) ? (k === 'period' ? 'soft' : 'vatc') : undefined);

const RESULT_COLUMNS: DcColumn<ItemRow>[] = [
  {
    key: 'cat',
    header: 'Статус',
    width: 108,
    text: (i) => SHORT_CAT[i.cat] ?? '',
    sort: (i) => i.cat,
    tip: 'Резултатът от сравнението. Щракнете „Какво означават?“ над таблицата за обяснение.',
    render: (i) => <CatPill cat={i.cat} text={SHORT_CAT[i.cat] ?? ''} />,
  },
  { key: 'method', header: 'Как е свързан', width: 124, text: (i) => i.method, cellClass: () => 'muted', tip: 'По какви данни е намерен документът от другата страна.' },
  { key: 'napPeriod', header: 'Период НАП', width: 82, tint: 'nap', text: (i) => i.napPeriod ?? '', sort: (i) => i.napPeriodKey, cellClass: (i) => red(i, 'period'), tip: 'Месецът, за който документът е подаден в НАП.' },
  { key: 'accPeriod', header: 'Период счет.', width: 82, tint: 'acc', text: (i) => i.accPeriod ?? '', sort: (i) => i.accPeriodKey, cellClass: (i) => red(i, 'period'), tip: 'Месецът, в който документът е в счетоводството.' },
  { key: 'docType', header: 'Вид', width: 118, text: (i) => i.docType, cellClass: (i) => red(i, 'docType') },
  { key: 'docNo', header: 'Номер', width: 130, text: (i) => i.docNo, cellClass: (i) => red(i, 'docNo'), tip: 'Номер на документа. „А → Б“ означава: в НАП е А, в счетоводството е Б.' },
  { key: 'date', header: 'Дата', width: 82, text: (i) => i.date, sort: (i) => i.dateKey, cellClass: (i) => red(i, 'docDate') },
  { key: 'cp', header: 'ИН', width: 116, text: (i) => i.cp, cellClass: (i) => red(i, 'cpId'), tip: 'Идентификационен номер (ЕИК / ДДС номер) на контрагента.' },
  { key: 'cpName', header: 'Контрагент', width: 190, text: (i) => i.cpName },
  { key: 'napTotal', header: 'Общо НАП', width: 96, align: 'right', tint: 'nap', text: (i) => money(i.napTotal), sort: (i) => i.napTotal, tip: 'Сума на колони 9–15 в НАП.' },
  { key: 'accTotal', header: 'Общо счет.', width: 96, align: 'right', tint: 'acc', text: (i) => money(i.accTotal), sort: (i) => i.accTotal, tip: 'Сума на колони 9–15 в счетоводството.' },
  {
    key: 'dTotal',
    header: 'Разлика общо',
    width: 92,
    align: 'right',
    text: (i) => (i.dTotal === 0 ? '' : money(i.dTotal)),
    sort: (i) => i.dTotal,
    cellClass: (i) => (i.dTotal !== 0 ? 'neg b' : undefined),
    tip: 'Счетоводство минус НАП.',
  },
  { key: 'napVat', header: 'ДДС НАП', width: 88, align: 'right', tint: 'nap', text: (i) => money(i.napVat), sort: (i) => i.napVat, tip: 'ДДС кредит в НАП (кол. 11 + 13).' },
  { key: 'accVat', header: 'ДДС счет.', width: 88, align: 'right', tint: 'acc', text: (i) => money(i.accVat), sort: (i) => i.accVat, tip: 'ДДС кредит в счетоводството (кол. 11 + 13).' },
  {
    key: 'dVat',
    header: 'Разлика ДДС',
    width: 90,
    align: 'right',
    text: (i) => (i.dVat === 0 ? '' : money(i.dVat)),
    sort: (i) => i.dVat,
    cellClass: (i) => (i.dVat !== 0 ? 'neg b' : undefined),
    tip: 'Разлика в ДДС кредита: счетоводство минус НАП.',
  },
  { key: 'summary', header: 'Разлики / бележки', width: 240, fill: 100, text: (i) => i.summary, tip: 'Кратко описание на разликите: стойност в НАП → стойност в счетоводството.' },
];

function periodColumns(has8a: boolean): DcColumn<PeriodRow>[] {
  const m = (header: string, value: (r: PeriodRow) => number, tint?: 'nap' | 'acc', delta = false, tip?: string): DcColumn<PeriodRow> => ({
    key: header,
    header,
    width: delta ? 96 : 112,
    align: 'right',
    tint,
    tip,
    text: (r) => (delta && value(r) === 0 ? '' : money(value(r))),
    sort: (r) => value(r),
    cellClass: (r) => [r.total || (delta && value(r) !== 0) ? 'b' : '', delta && value(r) !== 0 ? 'neg' : ''].join(' ').trim() || undefined,
  });
  const c = (header: string, value: (r: PeriodRow) => number, tint?: 'nap' | 'acc'): DcColumn<PeriodRow> => ({
    key: header,
    header,
    width: 70,
    align: 'right',
    tint,
    text: (r) => (value(r) === 0 ? '' : count(value(r))),
    sort: (r) => value(r),
    cellClass: (r) => (r.total ? 'b' : undefined),
  });
  const cols: DcColumn<PeriodRow>[] = [
    { key: 'label', header: 'Период', width: 80, text: (r) => r.label, sort: (r) => r.key, cellClass: (r) => (r.total ? 'b' : undefined) },
    c('Бр. НАП', (r) => r.napCount, 'nap'),
    c('Бр. счет.', (r) => r.accCount, 'acc'),
    m('ДО НАП (10+12)', (r) => r.napBase, 'nap', false, 'Данъчна основа с право на кредит (кол. 10 + 12) в НАП.'),
    m('ДО счет.', (r) => r.accBase, 'acc'),
    m('Разлика ДО', (r) => r.dBase, undefined, true),
    m('ДДС НАП (11+13)', (r) => r.napVat, 'nap', false, 'ДДС кредит (кол. 11 + 13) в НАП.'),
    m('ДДС счет.', (r) => r.accVat, 'acc'),
    m('Разлика ДДС', (r) => r.dVat, undefined, true),
    m('Кол. 9 НАП', (r) => r.nap9, 'nap', false, 'Без право на данъчен кредит.'),
    m('Кол. 9 счет.', (r) => r.acc9, 'acc'),
    m('Разлика 9', (r) => r.d9, undefined, true),
  ];
  if (has8a) {
    cols.push(m('Кол. 8а НАП', (r) => r.nap8a, 'nap', false, 'Суми в колона 8а (не влизат в „Общо“).'));
    cols.push(m('Кол. 8а счет.', (r) => r.acc8a, 'acc'));
    cols.push(m('Разлика 8а', (r) => r.d8a, undefined, true));
  }
  cols.push(
    m('Общо НАП', (r) => r.napTotal, 'nap'),
    m('Общо счет.', (r) => r.accTotal, 'acc'),
    m('Разлика общо', (r) => r.dTotal, undefined, true),
    c('За преглед', (r) => r.issues),
    c('С разлики', (r) => r.different),
    c('Вероятни', (r) => r.probable),
    c('Друг период', (r) => r.otherPeriod),
    c('Само НАП', (r) => r.onlyNap),
    c('Само счет.', (r) => r.onlyAcc),
  );
  return cols;
}

const negIf = (d: number) => (d !== 0 ? 'neg' : undefined);

const CP_COLUMNS: DcColumn<CpRow>[] = [
  { key: 'id', header: 'ИН', width: 130, text: (r) => r.id },
  { key: 'name', header: 'Контрагент', width: 260, text: (r) => r.name },
  { key: 'napCount', header: 'Бр. НАП', width: 70, align: 'right', tint: 'nap', text: (r) => count(r.napCount), sort: (r) => r.napCount },
  { key: 'accCount', header: 'Бр. счет.', width: 70, align: 'right', tint: 'acc', text: (r) => count(r.accCount), sort: (r) => r.accCount },
  { key: 'napTotal', header: 'Общо НАП', width: 112, align: 'right', tint: 'nap', text: (r) => money(r.napTotal), sort: (r) => r.napTotal },
  { key: 'accTotal', header: 'Общо счет.', width: 112, align: 'right', tint: 'acc', text: (r) => money(r.accTotal), sort: (r) => r.accTotal },
  { key: 'dTotal', header: 'Разлика общо', width: 104, align: 'right', text: (r) => (r.dTotal === 0 ? '' : money(r.dTotal)), sort: (r) => r.dTotal, cellClass: (r) => negIf(r.dTotal) },
  { key: 'napVat', header: 'ДДС НАП', width: 104, align: 'right', tint: 'nap', text: (r) => money(r.napVat), sort: (r) => r.napVat },
  { key: 'accVat', header: 'ДДС счет.', width: 104, align: 'right', tint: 'acc', text: (r) => money(r.accVat), sort: (r) => r.accVat },
  {
    key: 'dVat',
    header: 'Разлика ДДС',
    width: 104,
    align: 'right',
    text: (r) => (r.dVat === 0 ? '' : money(r.dVat)),
    sort: (r) => r.dVat,
    cellClass: (r) => (r.dVat !== 0 ? 'neg b' : undefined),
  },
  { key: 'issues', header: 'За преглед', width: 80, fill: 10, align: 'right', text: (r) => (r.issues === 0 ? '' : count(r.issues)), sort: (r) => r.issues },
];

const ISSUE_COLUMNS: DcColumn<IssueRow & { i: number }>[] = [
  { key: 'sev', header: 'Ниво', width: 96, text: (i) => i.sevText, sort: (i) => -i.sev, render: (i) => <SevPill sev={i.sev} text={i.sevText} /> },
  { key: 'kind', header: 'Проверка', width: 150, text: (i) => i.kind },
  { key: 'side', header: 'Страна', width: 100, text: (i) => i.side },
  { key: 'period', header: 'Период', width: 72, text: (i) => i.period ?? '', sort: (i) => i.periodKey },
  { key: 'docType', header: 'Вид', width: 110, text: (i) => i.docType },
  { key: 'docNo', header: 'Номер', width: 116, text: (i) => i.docNo },
  { key: 'date', header: 'Дата', width: 82, text: (i) => i.date, sort: (i) => i.dateKey },
  { key: 'cpId', header: 'ИН', width: 116, text: (i) => i.cpId },
  { key: 'cpName', header: 'Контрагент', width: 170, text: (i) => i.cpName },
  { key: 'total', header: 'Общо', width: 92, align: 'right', text: (i) => money(i.total), sort: (i) => i.total },
  { key: 'message', header: 'Съобщение', width: 260, fill: 100, text: (i) => i.message, cellTip: (i) => i.message },
  { key: 'source', header: 'Източник', width: 180, text: (i) => i.source },
];

const LOG_COLUMNS: DcColumn<LogRow & { i: number }>[] = [
  { key: 'side', header: 'Страна', width: 110, text: (r) => r.side },
  { key: 'file', header: 'Файл', width: 230, text: (r) => r.file },
  { key: 'level', header: 'Ниво', width: 96, text: (r) => r.levelText, sort: (r) => -r.level, render: (r) => <SevPill sev={r.level} text={r.levelText} /> },
  { key: 'row', header: 'Ред', width: 60, align: 'right', text: (r) => (r.row === null ? '' : String(r.row)), sort: (r) => r.row },
  { key: 'message', header: 'Съобщение', width: 400, fill: 100, text: (r) => r.message, cellTip: (r) => r.tip },
];

function recordColumns(amounts: { label: string; tip: string }[]): DcColumn<RecordRow>[] {
  const cols: DcColumn<RecordRow>[] = [
    { key: 'side', header: 'Страна', width: 100, text: (r) => r.side, cellClass: (r) => (r.nap ? 'nap-c' : 'acc-c') },
    { key: 'period', header: 'Период', width: 72, text: (r) => r.period ?? '', sort: (r) => r.periodKey },
    { key: 'lineNo', header: '№', width: 56, align: 'right', text: (r) => (r.lineNo === null ? '' : String(r.lineNo)), sort: (r) => r.lineNo },
    { key: 'docType', header: 'Вид', width: 120, text: (r) => r.docType },
    { key: 'docNo', header: 'Номер', width: 120, text: (r) => r.docNo },
    { key: 'date', header: 'Дата', width: 82, text: (r) => r.date, sort: (r) => r.dateKey },
    { key: 'cpId', header: 'ИН по ЗДДС', width: 120, text: (r) => r.cpId },
    { key: 'cpName', header: 'Контрагент', width: 200, text: (r) => r.cpName },
    { key: 'description', header: 'Вид стока / услуга', width: 160, text: (r) => r.description },
    { key: 'col8a', header: '8а', width: 60, text: (r) => r.col8a, tip: 'Колона 8а – попълва се рядко (код или сума).' },
  ];
  amounts.forEach((a, k) =>
    cols.push({
      key: 'a' + k,
      header: a.label,
      width: 90,
      align: 'right',
      tip: a.tip,
      text: (r) => (r.a[k] === 0 ? '' : money(r.a[k])),
      sort: (r) => r.a[k],
    }),
  );
  cols.push({ key: 'total', header: 'Общо', width: 96, align: 'right', text: (r) => money(r.total), sort: (r) => r.total });
  cols.push({ key: 'source', header: 'Файл : ред', width: 200, fill: 100, text: (r) => r.source });
  return cols;
}

// ===================================================================== the page

export default function DiaryComparePage() {
  const [state, setState] = useState<DcState | null>(null);
  const [result, setResult] = useState<DcResult | null>(null);
  const [options, setOptionsState] = useState<DcOptions>(loadOptions);
  const [tab, setTab] = useState(TAB_RESULTS);
  const [filter, setFilter] = useState<ResultFilter>('issues');
  const [searchText, setSearchText] = useState('');
  const [query, setQuery] = useState('');
  const [cpSearch, setCpSearch] = useState('');
  const [dataSearch, setDataSearch] = useState('');
  const [dataQuery, setDataQuery] = useState('');
  const [records, setRecords] = useState<RecordsDto | null>(null);
  const [current, setCurrent] = useState<ItemRow | null>(null);
  const [detail, setDetail] = useState<DetailDto | null>(null);
  const [status, setStatus] = useState('Готово');
  const [busy, setBusy] = useState(0);
  const [help, setHelp] = useState<string | null>(null);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [menu, setMenu] = useState<'help' | 'export' | null>(null);
  const [sideCollapsed, setSideCollapsedState] = useState(loadSideCollapsed);
  const [autoPeriod, setAutoPeriodState] = useState(loadAutoPeriod);
  const autoTimer = useRef<number | undefined>(undefined);
  const shownRef = useRef<ItemRow[]>([]);
  const searchRef = useRef<HTMLInputElement>(null);
  const exportBtn = useRef<HTMLButtonElement>(null);
  const railExportBtn = useRef<HTMLButtonElement>(null);
  const helpBtn = useRef<HTMLButtonElement>(null);
  const detailCache = useRef(new Map<number, DetailDto>());
  const detailSeq = useRef(0);

  const isBusy = busy > 0;

  const setSideCollapsed = (v: boolean) => {
    setMenu(null);
    setSideCollapsedState(v);
    saveSideCollapsed(v);
  };

  const setOptions = useCallback((o: DcOptions) => {
    const s = sanitize(o);
    setOptionsState(s);
    saveOptions(s);
  }, []);

  const applyState = useCallback((s: DcState | null | undefined) => {
    if (!s) return;
    setState(s);
    if (s.status) setStatus(s.status);
  }, []);

  const applyResult = useCallback((r: DcResult | null) => {
    detailCache.current = new Map();
    setResult(r);
    if (!r) {
      setCurrent(null);
      setDetail(null);
    }
  }, []);

  // one request at a time from this page, like the desktop's SetBusy
  const run = useCallback(async <T,>(work: () => Promise<T>): Promise<T | undefined> => {
    setBusy((b) => b + 1);
    try {
      return await work();
    } catch {
      return undefined; // the api layer has shown the dialog
    } finally {
      setBusy((b) => Math.max(0, b - 1));
    }
  }, []);

  // ===== first load (a reload of the tab restores its files and results)
  useEffect(() => {
    let alive = true;
    void dcApi.get<{ state: DcState; result: DcResult | null }>('/state').then((r) => {
      if (!alive) return;
      applyState(r.state);
      applyResult(r.result);
    });
    return () => {
      alive = false;
    };
  }, [applyState, applyResult]);

  // ===== search debounce (the desktop's 250 ms timer)
  useEffect(() => {
    const t = setTimeout(() => setQuery(searchText), 250);
    return () => clearTimeout(t);
  }, [searchText]);
  useEffect(() => {
    const t = setTimeout(() => setDataQuery(dataSearch), 150);
    return () => clearTimeout(t);
  }, [dataSearch]);

  // ===== derived
  const stale = useMemo(() => {
    if (!state || !result) return false;
    return (
      state.filesVersion !== result.filesVersion ||
      state.window.from.key !== result.window.from.key ||
      state.window.to.key !== result.window.to.key ||
      !sameOptions(options, result.options)
    );
  }, [state, result, options]);

  const q = query.trim();
  const shown = useMemo(() => {
    if (!result) return [] as ItemRow[];
    const lq = lower(q);
    return result.items.filter((i) => matches(i, filter) && (lq.length === 0 || i.s.some((p) => p.includes(lq))));
  }, [result, filter, q]);

  const onShownView = useCallback((rows: ItemRow[]) => {
    shownRef.current = rows;
  }, []);

  const periodCols = useMemo(() => periodColumns(!!result?.has8a), [result?.has8a]);
  const cpRows = useMemo(() => {
    if (!result) return [] as CpRow[];
    const lq = lower(cpSearch.trim());
    if (!lq) return result.counterparties;
    return result.counterparties.filter((r) => lower(r.id).includes(lq) || lower(r.name).includes(lq));
  }, [result, cpSearch]);
  const logRows = useMemo(() => (state ? state.importLog.map((r, i) => ({ ...r, i })) : []), [state]);
  const issueRows = useMemo(() => (result ? result.issues.map((r, i) => ({ ...r, i })) : []), [result]);
  const recordCols = useMemo(() => recordColumns(records?.amountColumns ?? []), [records?.amountColumns]);
  const recordRows = useMemo(() => {
    if (!records) return [] as RecordRow[];
    const raw = dataQuery.trim();
    const lq = lower(raw);
    if (!lq) return records.rows;
    return records.rows.filter(
      (r) =>
        lower(r.docNo).includes(lq) ||
        lower(r.cpId).includes(lq) ||
        lower(r.cpName).includes(lq) ||
        (r.period ?? '').includes(raw) ||
        lower(r.file).includes(lq),
    );
  }, [records, dataQuery]);

  // ===== „Всички записи" is fetched when the tab is shown and the files changed
  useEffect(() => {
    if (tab !== TAB_RECORDS || !state) return;
    if (records && records.filesVersion === state.filesVersion) return;
    let alive = true;
    void dcApi.get<RecordsDto>('/records').then((r) => {
      if (alive) setRecords(r);
    });
    return () => {
      alive = false;
    };
  }, [tab, state, records]);

  // ===== DetailView: the current row's details
  useEffect(() => {
    if (!current || !result) {
      setDetail(null);
      return;
    }
    const cached = detailCache.current.get(current.id);
    if (cached) {
      setDetail(cached);
      return;
    }
    const seq = ++detailSeq.current;
    const t = setTimeout(() => {
      void dcApi
        .get<DetailDto>(`/item/${current.id}`, { silent: true })
        .then((d) => {
          detailCache.current.set(d.id, d);
          if (seq === detailSeq.current) setDetail(d);
        })
        .catch(() => undefined);
    }, 60);
    return () => clearTimeout(t);
  }, [current, result]);

  // ===================================================================== actions

  const addFiles = (side: 'nap' | 'acc', files: File[]) =>
    run(async () => {
      const caption = `Четене на ${files.length} файл(а)…`;
      setStatus(caption);
      const fd = new FormData();
      fd.append('side', side);
      for (const f of files) fd.append('files', f, f.name);
      const r = await dcApi.post<{ state: DcState; failedTitle: string | null; failedText: string | null; misplacedIds: number[]; misplacedText: string | null }>(
        '/file',
        fd,
        { busy: caption },
      );
      applyState({ ...r.state, status: null });
      if (r.failedTitle) await ui.warn(r.failedTitle, r.failedText ?? '');
      if (r.misplacedIds.length > 0 && r.misplacedText) {
        const move = await ui.confirm({ title: 'Файлът е в другото поле?', text: r.misplacedText, yes: 'Премести', no: 'Остави тук' });
        if (move) {
          const m = await dcApi.post<{ state: DcState }>('/move', { ids: r.misplacedIds }, { busy: `Четене на ${r.misplacedIds.length} файл(а)…` });
          applyState({ ...m.state, status: null });
        }
      }
      if (r.state.status) setStatus(r.state.status);
    });

  const removeFiles = (ids: number[]) => {
    if (ids.length === 0) {
      setStatus('Изберете файл от списъка, който да бъде премахнат.');
      return;
    }
    void run(async () => applyState((await dcApi.post<{ state: DcState }>('/remove', { ids })).state));
  };

  const sortFiles = () => void run(async () => applyState((await dcApi.post<{ state: DcState }>('/sort', { side: 'acc' })).state));

  // the owner (2026-11-17): once compared, the results follow the period at once (a short pause lets the spinners settle);
  // „Обновявай резултатите веднага“ above the coverage strip turns it off – then the banner asks for „Сравни“ as before
  const auto = useRef({ on: autoPeriod, compared: false, options });
  auto.current = { on: autoPeriod, compared: !!result, options };
  const setAutoPeriod = (v: boolean) => {
    setAutoPeriodState(v);
    saveAutoPeriod(v);
  };

  const refreshForWindow = () =>
    void run(async () => {
      const r = await dcApi.post<{ state: DcState; result: DcResult }>('/compare', auto.current.options, { busy: 'Сравняване…' });
      applyState(r.state);
      applyResult(r.result);
      setStatus(r.result.status);
    });

  const setWindow = (body: { preset?: string; from?: string; to?: string; changed?: string }) =>
    void run(async () => {
      const st = (await dcApi.post<{ state: DcState }>('/window', body)).state;
      applyState(st);
      const a = auto.current;
      if (a.on && a.compared && st.napRecords > 0 && st.accRecords > 0) {
        window.clearTimeout(autoTimer.current);
        autoTimer.current = window.setTimeout(refreshForWindow, 350);
      }
    });

  // RunCompareAsync
  const compare = async () => {
    if (isBusy || !state) return;
    if (state.napRecords === 0 && state.accRecords === 0) {
      await ui.info('Няма какво да се сравни', 'Първо добавете справката от НАП (поле 1) и дневника от счетоводството (поле 2).\n\nМоже да ги плъзнете с мишката в полетата вляво.');
      return;
    }
    if (state.napRecords === 0 || state.accRecords === 0) {
      const missing = state.napRecords === 0 ? 'справката от НАП' : 'дневника от счетоводството';
      const go = await ui.confirm({
        title: 'Заредена е само едната страна',
        text:
          `Не сте добавили ${missing}. Всички документи ще излязат като налични само от едната страна, ` +
          'но проверките на данните (ЕИК, дати, ставки, дублирани документи) ще бъдат направени.\n\nДа продължа ли?',
        yes: 'Продължи',
        no: 'Отказ',
      });
      if (!go) return;
    }
    await run(async () => {
      setStatus('Сравняване…');
      const r = await dcApi.post<{ state: DcState; result: DcResult }>('/compare', options, { busy: 'Сравняване…' });
      applyState(r.state);
      applyResult(r.result);
      setTab(TAB_RESULTS);
      setStatus(r.result.status);
    });
  };

  // NewCheck
  const newCheck = async () => {
    if (isBusy || !state) return;
    if ((state.nap.length > 0 || state.acc.length > 0) &&
        !(await ui.confirm({ title: 'Нова проверка', text: 'Да изчистя ли всички добавени файлове и резултати, за да започнете нова проверка?', yes: 'Изчисти', no: 'Отказ' })))
      return;
    await run(async () => {
      const r = await dcApi.post<{ state: DcState }>('/reset');
      applyResult(null);
      setRecords(null);
      setFilter('issues');
      setSearchText('');
      setQuery('');
      setTab(TAB_RESULTS);
      applyState(r.state);
    });
  };

  // ShowResultsFor
  const showResultsFor = (text: string | null) => {
    if (!result || !text) return;
    setFilter('all');
    setSearchText(text);
    setQuery(text);
    setTab(TAB_RESULTS);
  };

  // ===== reports
  const runExport = (path: string, body: unknown) =>
    run(async () => {
      setStatus('Записване на отчета…');
      const r = await dcApi.post<{ file: FilePayloadDto; status: string }>(path, body, { busy: 'Записване на отчета…' });
      downloadFile(r.file);
      setStatus(r.status);
      ui.toast('Отчетът е изтеглен: ' + r.file.fileName);
    });

  const exportCorrections = (target: 'acc' | 'nap') => {
    if (!result) return;
    if (result.chips.issues === 0) {
      void ui.info('Няма какво да се коригира', 'Всички документи в избрания период съвпадат – списъкът би бил празен.');
      return;
    }
    void runExport('/export/corrections', { target });
  };

  const exportShown = () => {
    if (!result) return;
    const items = shownRef.current;
    if (items.length === 0) {
      void ui.info('Няма показани редове', 'В таблицата „Резултати“ няма редове с избрания филтър и търсене.');
      return;
    }
    const chip = CHIPS.find((c) => c.f === filter)?.text ?? '';
    const qq = searchText.trim();
    const description = `филтър „${chip}“` + (qq.length > 0 ? `, търсене „${qq}“` : '');
    void runExport('/export/shown', { ids: items.map((i) => i.id), description });
  };

  // ShowExportMenu
  const openExport = () => {
    if (isBusy) return;
    if (!result) {
      void ui.info('Все още няма резултати', 'Първо натиснете „Сравни“ – след това ще можете да запишете отчетите в Excel.');
      return;
    }
    setMenu('export');
  };

  const exportItems: MenuItem[] = [
    {
      text: 'Пълен отчет (всички листове)…',
      tip: 'Всички резултати, суми по месеци и по контрагенти, проверки на данните и прочетените записи.',
      onClick: () => void runExport('/export/full', {}),
    },
    {
      text: 'Списък за корекции в счетоводството…',
      tip: 'Само документите с проблем и какво да се промени в счетоводството, за да съвпадне с обявеното от доставчиците в НАП.',
      onClick: () => exportCorrections('acc'),
    },
    {
      text: 'Списък за изясняване с доставчиците…',
      tip: 'Само документите с проблем и какво да се изясни с доставчика, ако за вярно се приеме счетоводството.',
      onClick: () => exportCorrections('nap'),
    },
    { separator: true },
    { text: 'Само показаните в таблицата редове…', tip: 'Точно това, което виждате в „Резултати“ в момента – след избрания филтър и търсенето.', onClick: exportShown },
  ];

  const about = () =>
    void ui.info(
      'Сравнение на дневници за покупки',
      'Версия 1.1 (уеб)\n\nСравнява справката на НАП за обявените от доставчиците продажби към фирмата с дневника за покупките ' +
        'от счетоводната програма – по месеци, документи и колони – и показва какво да се коригира или изясни с доставчика.\n\n' +
        'Настройките се пазят в този браузър. Качените файлове и резултатите се пазят само докато работите в този раздел на браузъра — после се изтриват автоматично.',
    );

  const helpItems: MenuItem[] = [
    { text: 'Как се работи', keys: 'F1', onClick: () => setHelp(Help.Start) },
    { text: 'Какво означават резултатите', onClick: () => setHelp(Help.Results) },
    { text: 'Как се свързват документите', onClick: () => setHelp(Help.Matching) },
    { text: 'Проверки на данните', onClick: () => setHelp(Help.Checks) },
    { text: 'Колона 8а', onClick: () => setHelp(Help.Col8a) },
    { text: 'Отчети в Excel', onClick: () => setHelp(Help.Exports) },
    { text: 'Клавишни комбинации', onClick: () => setHelp(Help.Keys) },
    { text: 'Често задавани въпроси', onClick: () => setHelp(Help.Faq) },
    { separator: true },
    { text: 'За програмата', onClick: about },
  ];

  // CurrentHelpTopic
  const currentHelpTopic = () => {
    switch (tab) {
      case TAB_PERIODS:
        return Help.Period;
      case TAB_COUNTERPARTIES:
        return Help.Results;
      case TAB_CHECKS:
        return Help.Checks;
      case TAB_FILES:
      case TAB_RECORDS:
        return Help.Files;
      default:
        return result ? Help.Results : Help.Start;
    }
  };

  // ===== keys (ProcessCmdKey). Ctrl+1 … Ctrl+6 belong to the browser — Alt+1 … Alt+6 here.
  const keyState = useRef({ compare, openExport, currentHelpTopic, settingsOpen });
  keyState.current = { compare, openExport, currentHelpTopic, settingsOpen };
  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (ui.queue.length > 0 || keyState.current.settingsOpen) return;
      if (e.key === 'F1') {
        e.preventDefault();
        setHelp(keyState.current.currentHelpTopic());
      } else if (e.key === 'F5') {
        e.preventDefault();
        void keyState.current.compare();
      } else if ((e.ctrlKey || e.metaKey) && !e.altKey && e.code === 'KeyE') {
        e.preventDefault();
        keyState.current.openExport();
      } else if ((e.ctrlKey || e.metaKey) && !e.altKey && e.code === 'KeyF') {
        e.preventDefault();
        setTab(TAB_RESULTS);
        const focus = () => {
          searchRef.current?.focus();
          searchRef.current?.select();
        };
        // at once when the box is on screen, so the next key lands in it; else after the tab renders
        if (searchRef.current) focus();
        else requestAnimationFrame(focus);
      } else if (e.altKey && !e.ctrlKey && /^Digit[1-6]$/.test(e.code)) {
        e.preventDefault();
        setTab(Number(e.code.slice(5)) - 1);
      }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, []);

  // ===================================================================== render

  const s = state;
  const months = s?.window.months ?? 1;
  const tabs = ['Резултати', 'По периоди', 'По контрагенти', result?.checksTab ?? 'Проверки на данните', s?.filesTab ?? 'Файлове', 'Всички записи'];
  const canCompare = !!s && (s.napOk || s.accOk) && !isBusy;
  const summary =
    `Имена: ${options.compareNames ? 'да' : 'не'} · вид стока: ${options.compareDescriptions ? 'да' : 'не'} · ` +
    `несигурни съвпадения: ${options.weakMatching ? `до ${options.weakMatchMaxDays} дни` : 'не'} · кол. 8а: ${modeText(options.col8aMode)}` +
    ` · „не се очакват“: ${options.setApartNotInReport ? 'отделно' : 'не'}`;
  // the folded column: its four steps (as the section headers) and its two buttons
  const fileCount = (n: number) => (n === 1 ? '1 файл' : `${count(n)} файла`);
  const railSteps = [
    { n: '1', text: `Справка от НАП – ${fileCount(s?.nap.length ?? 0)}`, color: 'var(--dc-nap)', done: !!s?.napOk },
    { n: '2', text: `Дневник от счетоводството – ${fileCount(s?.acc.length ?? 0)}`, color: 'var(--dc-acc)', done: !!s?.accOk },
    { n: '3', text: `Период за проверка – ${months === 1 ? '1 месец' : `${months} месеца`}`, color: 'var(--dc-accent)', done: !!s && s.napOk && s.accOk },
    { n: '4', text: `Настройки – ${summary}`, color: 'var(--dc-accent)', done: false },
  ];
  const exportAnchor = sideCollapsed ? railExportBtn.current : exportBtn.current;

  const resultsInfo = !result
    ? ''
    : shown.length === 0
      ? q.length > 0
        ? `Няма документи, които отговарят на „${q}“ – изтрийте търсенето или изберете „Всички“.`
        : 'Няма документи в тази група.'
      : `Показани ${count(shown.length)} от ${count(result.items.length)} документа` + (q.length > 0 ? ` · търсене „${q}“` : '') + ' · щракнете върху ред – подробностите са отдолу';

  return (
    <div className="dc dc-tokens">
      <div className="dc-frame">
        {/* ===== header */}
        <div className="dc-head">
          <button
            type="button"
            className="dc-hbtn dc-sidetoggle"
            onClick={() => setSideCollapsed(!sideCollapsed)}
            aria-expanded={!sideCollapsed}
            aria-label={sideCollapsed ? 'Покажи панела с файловете и настройките' : 'Скрий панела с файловете и настройките'}
            title={sideCollapsed ? 'Покажи панела с файловете и настройките' : 'Скрий панела с файловете и настройките – повече място за резултатите'}
          >
            {sideCollapsed ? <PanelLeftOpen /> : <PanelLeftClose />}
          </button>
          <span className="dc-logo">
            <ArrowRightLeft />
          </span>
          <div className="dc-title">
            <b>Сравнение на дневници за покупки</b>
            <span>НАП ⇄ Счетоводство · по периоди, документи и колони на дневника</span>
          </div>
          <span className="spacer" />
          <button className="dc-hbtn" onClick={() => void newCheck()} title="Изчиства всички файлове и резултати, за да започнете проверка на друга фирма или период.">
            Нова проверка
          </button>
          <button ref={helpBtn} className={`dc-hbtn${menu === 'help' ? ' open' : ''}`} onClick={() => setMenu(menu === 'help' ? null : 'help')} title="Ръководство, обяснение на резултатите, клавишни комбинации (F1)">
            ?&nbsp;&nbsp;Помощ&nbsp;&nbsp;▾
          </button>
        </div>

        <div className="dc-body">
          {/* ===== sidebar — or, folded, a rail (the sidebar stays mounted: the file lists keep their selection) */}
          {sideCollapsed && (
            <div className="dc-rail">
              <button type="button" className="dc-rail-btn" onClick={() => setSideCollapsed(false)} title="Покажи панела с файловете и настройките" aria-label="Покажи панела с файловете и настройките">
                <PanelLeftOpen />
              </button>
              {railSteps.map((st) => (
                <button
                  key={st.n}
                  type="button"
                  className="dc-rail-step"
                  style={{ background: st.done ? 'var(--dc-acc)' : st.color }}
                  title={`${st.n}. ${st.text}\nЩракнете, за да покажете панела.`}
                  aria-label={`${st.n}. ${st.text}`}
                  onClick={() => setSideCollapsed(false)}
                >
                  {st.done ? '✓' : st.n}
                </button>
              ))}
              <span className="spacer" />
              <button type="button" className="dc-rail-act primary" disabled={!canCompare} onClick={() => void compare()} title="Сравни (F5)" aria-label="Сравни">
                <Play />
              </button>
              <button ref={railExportBtn} type="button" className="dc-rail-act" disabled={isBusy} onClick={openExport} title="Отчети в Excel (Ctrl+E)" aria-label="Отчети в Excel">
                <FileSpreadsheet />
              </button>
            </div>
          )}
          <div className={`dc-side${sideCollapsed ? ' collapsed' : ''}`}>
            <SectionHeader
              n="1"
              text="Справка от НАП"
              color="var(--dc-nap)"
              done={s?.napOk}
              tip="Справката на НАП „Обявени продажби от регистрирани по ЗДДС лица към ЗЛ“ – Excel (.xlsx или .xls): какво са обявили доставчиците като продажби към фирмата. Може да обхваща много месеци."
              onHelp={() => setHelp(Help.Files)}
            />
            <FilePanel side="nap" files={s?.nap ?? []} showSort={false} busy={isBusy} onAdd={(f) => void addFiles('nap', f)} onRemove={removeFiles} onSort={sortFiles} />
            <SectionHeader
              n="2"
              text="Дневник от счетоводството"
              color="var(--dc-acc)"
              done={s?.accOk}
              tip="Дневникът за покупките от Счетоводство+ – месечни Excel файлове или натрупаният дневник като текстов файл (CSV); от Microinvest Делта Pro – Excel файлът с ДДС дневниците и декларацията; от друга счетоводна програма – файловете ПОКУПКИ.TXT за НАП. Файлове за различни месеци се сравняват заедно. Може да плъзнете и цяла папка."
              onHelp={() => setHelp(Help.Files)}
            />
            <FilePanel side="acc" files={s?.acc ?? []} showSort busy={isBusy} onAdd={(f) => void addFiles('acc', f)} onRemove={removeFiles} onSort={sortFiles} />
            <SectionHeader
              n="3"
              text="Период за проверка"
              color="var(--dc-accent)"
              done={!!s && s.napOk && s.accOk}
              tip="Месеците от дневника, които искате да проверите. Може да заредите повече месеци, а да проверите само част от тях."
              onHelp={() => setHelp(Help.Period)}
            />
            {s && (
              <div className="dc-period">
                <label>От</label>
                <MonthSpinner
                  value={s.window.from}
                  title="Първият месец за проверка. Щракнете върху месеца или годината и използвайте стрелките."
                  onChange={(key) => setWindow({ from: key, to: s.window.to.key, changed: 'from' })}
                />
                <label>До</label>
                <MonthSpinner
                  value={s.window.to}
                  title="Последният месец за проверка. Щракнете върху месеца или годината и използвайте стрелките."
                  onChange={(key) => setWindow({ from: s.window.from.key, to: key, changed: 'to' })}
                />
                <div className="dc-links">
                  <button className="dc-link" title="Месеците, за които има данни и от двете страни" onClick={() => setWindow({ preset: 'common' })}>
                    Общ период
                  </button>
                  <button className="dc-link" title="Всички заредени месеци" onClick={() => setWindow({ preset: 'all' })}>
                    Всички месеци
                  </button>
                  <span className="info">{months === 1 ? '1 месец' : `${months} месеца`}</span>
                </div>
              </div>
            )}
            <SectionHeader n="4" text="Настройки" color="var(--dc-accent)" tip="Допустимата разлика в сумите и други настройки на сравнението." onHelp={() => setHelp(Help.Settings)} />
            <div className="dc-opts">
              <span title="0,00 = точно сравнение. 0,01 – ако има разлики от закръгляне (напр. при превръщане в евро). Разлики до тази стойност не се отчитат.">
                Допустима разлика в сумите
              </span>
              <NumberSpinner
                className="num"
                value={options.tolerance}
                min={0}
                max={1000}
                step={0.01}
                decimals={2}
                title="0,00 = точно сравнение. 0,01 – ако има разлики от закръгляне (напр. при превръщане в евро). Разлики до тази стойност не се отчитат."
                onChange={(v) => setOptions({ ...options, tolerance: v })}
              />
              <span title="Колко месеца след датата на документа може да е включен в счетоводството. По закон – до 12 (чл. 72 ЗДДС). В тези граници различният месец е само за сведение („Само период“); месец преди датата на документа винаги е грешка. Важи за справката на НАП.">
                Допустимо закъснение в месеци
              </span>
              <NumberSpinner
                className="num"
                value={options.periodDelayMonths}
                min={0}
                max={24}
                step={1}
                decimals={0}
                title="Колко месеца след датата на документа може да е включен в счетоводството (0 – само в месеца на документа). По закон – до 12 (чл. 72 ЗДДС)."
                onChange={(v) => setOptions({ ...options, periodDelayMonths: v })}
              />
              <button className="dc-link more" title="Имена на контрагентите, „Вид стока / услуга“, по-несигурни съвпадения, колона 8а" onClick={() => setSettingsOpen(true)}>
                Още настройки…
              </button>
              <div className="sum">{summary}</div>
            </div>
            <div className="dc-actions">
              <button className="dc-primary" disabled={!canCompare} onClick={() => void compare()} title="Сравнява двата дневника за избрания период.">
                {'Сравни   (F5)'}
              </button>
              <button
                ref={exportBtn}
                className="dc-btn"
                disabled={isBusy}
                onClick={openExport}
                title="Пълен отчет, списък за корекции в счетоводството, списък за изясняване с доставчиците или само показаните редове."
              >
                {'Отчети в Excel  ▾      (Ctrl+E)'}
              </button>
            </div>
          </div>

          {/* ===== content */}
          <div className="dc-main">
            {stale && (
              <div className="dc-banner stale" onClick={() => void compare()}>
                ⚠&nbsp;&nbsp;Файловете, периодът или настройките са променени след последното сравнение – щракнете тук или натиснете „Сравни“ (F5), за да обновите резултатите.
              </div>
            )}
            {s?.notice && (
              <div className="dc-banner notice" title="Щракнете, за да видите подробностите в раздел „Файлове“." onClick={() => setTab(TAB_FILES)}>
                {s.notice}
              </div>
            )}
            <div className="dc-card dc-cov">
              <div className="dc-cov-top">
                <b>Покритие по периоди</b>
                {s && s.coverage.length > 0 && (
                  <span className="dc-covsel" title="Избраният период за проверка – щракнете или влачете върху месеците, за да го смените.">
                    {s.window.from.key === s.window.to.key ? s.window.from.label : `${s.window.from.label} – ${s.window.to.label}`}
                    <small>{months === 1 ? '1 месец' : `${months} месеца`}</small>
                  </span>
                )}
                <span className="hint">колко реда има всеки месец от двете страни · щракнете или влачете върху месеците, за да изберете период</span>
                <label
                  className="dc-autochk"
                  title="Включено – след смяна на периода резултатите се обновяват веднага (след първото „Сравни“). Изключено – обновяват се с „Сравни“ (F5)."
                >
                  <input type="checkbox" checked={autoPeriod} onChange={(e) => setAutoPeriod(e.target.checked)} />
                  Обновявай резултатите веднага
                </label>
              </div>
              {s && (
                <CoverageStrip
                  months={s.coverage}
                  from={s.window.from}
                  to={s.window.to}
                  onSelect={(from, to) => setWindow({ from, to, changed: 'range' })}
                />
              )}
            </div>
            <KpiRow
              kpis={result?.kpis ?? null}
              hide={result?.options?.setApartNotInReport ? undefined : ['notInReport']}
              onFilter={(f) => {
                setFilter(f as ResultFilter);
                setTab(TAB_RESULTS);
              }}
            />
            <div className="dc-tabs" role="tablist">
              {tabs.map((t, i) => (
                <button key={i} role="tab" aria-selected={i === tab} className={i === tab ? 'on' : ''} onClick={() => setTab(i)}>
                  {t}
                </button>
              ))}
            </div>
            <div className="dc-card dc-host">
              {tab === TAB_RESULTS &&
                (result ? (
                  <ResultsPage
                    result={result}
                    shown={shown}
                    filter={filter}
                    setFilter={setFilter}
                    searchText={searchText}
                    setSearchText={setSearchText}
                    searchRef={searchRef}
                    info={resultsInfo}
                    onShownView={onShownView}
                    onCurrent={setCurrent}
                    detail={detail}
                    onMeaning={() => setHelp(Help.Results)}
                  />
                ) : (
                  <GettingStarted steps={s?.steps ?? []} canCompare={canCompare} onCompare={() => void compare()} onHelp={() => setHelp(Help.Start)} />
                ))}
              {tab === TAB_PERIODS && (
                <div className="dc-page">
                  <div className="dc-pageinfo">
                    Суми по колони на дневника за всеки месец от избрания период. „Разлика“ = счетоводство − НАП. Двоен клик върху месец показва документите му. Пълната разбивка по колони 9–15 е в пълния Excel отчет.
                  </div>
                  <DcTable
                    columns={periodCols}
                    rows={result?.periods ?? []}
                    rowKey={(r) => r.key}
                    rowClass={(r) => (r.total ? 'total' : undefined)}
                    onActivate={(r) => showResultsFor(r.jump)}
                  />
                </div>
              )}
              {tab === TAB_COUNTERPARTIES && (
                <div className="dc-page">
                  <div className="dc-bar">
                    <input className="dc-search" style={{ width: 260 }} placeholder="Търсене: ИН или име…" value={cpSearch} onChange={(e) => setCpSearch(e.target.value)} />
                    <span className="cap">Подредени по най-голяма разлика в ДДС. Двоен клик показва документите на контрагента.</span>
                  </div>
                  <DcTable columns={CP_COLUMNS} rows={cpRows} rowKey={(r) => r.key} onActivate={(r) => showResultsFor(r.jump)} />
                </div>
              )}
              {tab === TAB_CHECKS && (
                <div className="dc-page">
                  <div className="dc-pageinfo">
                    Проверки на отделните записи в избрания период, независимо от другата страна: ЕИК/ЕГН с невалидна контролна цифра, дата след периода, документи над 12 периода, нестандартна ставка на ДДС, дублирани документи.
                  </div>
                  <DcTable columns={ISSUE_COLUMNS} rows={issueRows} rowKey={(r) => r.i} />
                </div>
              )}
              {tab === TAB_FILES && (
                <div className="dc-page">
                  <div className="dc-pageinfo">
                    Какво е прочетено от всеки файл: разпознат вид, фирма, период, контролни суми, колона 8а, пропуснати или съмнителни редове.
                  </div>
                  <DcTable columns={LOG_COLUMNS} rows={logRows} rowKey={(r) => r.i} />
                </div>
              )}
              {tab === TAB_RECORDS && (
                <div className="dc-page">
                  <div className="dc-bar">
                    <input className="dc-search" style={{ width: 260 }} placeholder="Търсене в прочетените записи…" value={dataSearch} onChange={(e) => setDataSearch(e.target.value)} />
                    <span className="cap">Всички прочетени записи от двете страни, независимо от избрания период.</span>
                  </div>
                  <DcTable columns={recordCols} rows={recordRows} rowKey={(r) => r.id} emptyText={records ? undefined : 'Зареждане…'} />
                </div>
              )}
            </div>
          </div>
        </div>

        {/* ===== status bar */}
        <div className="dc-status">
          <span className="l">{status}</span>
          {isBusy && <span className="dc-marquee" />}
          <span className="r">{s?.statusRight ?? ''}</span>
        </div>
      </div>

      {menu === 'help' && helpBtn.current && <PopMenu anchor={helpBtn.current} items={helpItems} align="right" onClose={() => setMenu(null)} />}
      {menu === 'export' && exportAnchor && <PopMenu anchor={exportAnchor} items={exportItems} align="left" onClose={() => setMenu(null)} />}
      {help && <HelpPanel topic={help} onTopic={setHelp} onClose={() => setHelp(null)} />}
      {settingsOpen && (
        <SettingsDialog
          options={options}
          onClose={() => setSettingsOpen(false)}
          onHelp={() => setHelp(Help.Settings)}
          onSave={(o) => {
            setOptions(o);
            setSettingsOpen(false);
          }}
        />
      )}
    </div>
  );
}

// ===================================================================== „Резултати"

function ResultsPage(props: {
  result: DcResult;
  shown: ItemRow[];
  filter: ResultFilter;
  setFilter: (f: ResultFilter) => void;
  searchText: string;
  setSearchText: (s: string) => void;
  searchRef: React.RefObject<HTMLInputElement>;
  info: string;
  onShownView: (rows: ItemRow[]) => void;
  onCurrent: (row: ItemRow | null) => void;
  detail: DetailDto | null;
  onMeaning: () => void;
}) {
  const { result } = props;
  const splitRef = useRef<HTMLDivElement>(null);
  const [top, setTop] = useState<number | null>(null);

  // ApplyDefaultSplit: the table gets 42 %, the details the rest
  useLayoutEffect(() => {
    const el = splitRef.current;
    if (!el || top !== null) return;
    setTop(Math.max(110, Math.round(el.clientHeight * 0.42)));
  }, [top]);

  const drag = (e: React.MouseEvent) => {
    e.preventDefault();
    const el = splitRef.current;
    if (!el) return;
    const rect = el.getBoundingClientRect();
    const move = (ev: MouseEvent) => {
      const y = ev.clientY - rect.top;
      setTop(Math.max(110, Math.min(rect.height - 170 - 5, Math.round(y))));
    };
    const up = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  };

  return (
    <div className="dc-page">
      <div className="dc-overview">{result.overview}</div>
      <div className="dc-chips">
        {CHIPS.filter((c) => c.f !== 'notInReport' || result.options?.setApartNotInReport).map((c) => {
          const n = result.chips[c.f];
          return (
            <button
              key={c.f}
              className={`dc-chip${props.filter === c.f ? ' on' : ''}`}
              style={{ '--chip-bg': c.bg, '--chip-fg': c.fg } as React.CSSProperties}
              title={c.tip}
              onClick={() => props.setFilter(c.f)}
            >
              {n === undefined ? c.text : `${c.text}  ${count(n)}`}
            </button>
          );
        })}
      </div>
      <div className="dc-inforow">
        <span className="info">{props.info}</span>
        <button className="dc-link" title="Обяснение на цветовете и какво да направите при всеки резултат." onClick={props.onMeaning}>
          Какво означават?
        </button>
        <input
          ref={props.searchRef}
          className="dc-search"
          placeholder="Търсене: ИН, контрагент, номер, месец…"
          title="Напишете част от номер, ИН, име на контрагент или месец (напр. 05.2025). Ctrl+F"
          value={props.searchText}
          onChange={(e) => props.setSearchText(e.target.value)}
        />
      </div>
      <div className="dc-split" ref={splitRef}>
        <div className="dc-split-top" style={{ height: top ?? '42%', flex: 'none' }}>
          <DcTable columns={RESULT_COLUMNS} rows={props.shown} rowKey={(i) => i.id} onCurrentChange={props.onCurrent} onViewChange={props.onShownView} id="dc-results" />
        </div>
        <div className="dc-split-bar" onMouseDown={drag} title="Плъзнете, за да промените височината на таблицата" />
        <div className="dc-split-bottom">
          <DetailView detail={props.detail} categories={result.categories} />
        </div>
      </div>
    </div>
  );
}

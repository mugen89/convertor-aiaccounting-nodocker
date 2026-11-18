import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  BookmarkPlus,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Columns3,
  Download,
  Eye,
  FileUp,
  Filter,
  HelpCircle,
  Lock,
  Plus,
  RefreshCw,
  Search,
  Settings,
  Trash2,
  Undo2,
  Unlock,
  UserX,
  X,
} from 'lucide-react';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { Callout, LockToggle } from '@/components/ui';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { useDocTypesSaved } from '@/lib/docTypes';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import { LedgerDialog, type LedgerView } from '@/modules/shared/LedgerDialog';
import { DynamicImportDialog } from '@/modules/shared/DynamicImportDialog';
import { ColumnSettingsDialog } from '@/modules/sales/ColumnSettingsDialog';
import { purchasesApi } from './api';
import type { ConfirmReply, ImportReply, Locks, PurchasesState, PurchasesSummary, RowsReply } from './types';
import { AddClientDialog } from './AddClientDialog';
import { ClientSettingsDialog } from './ClientSettingsDialog';
import { VatDialog } from './VatDialog';
import { MissingEikDialog } from './MissingEikDialog';
import { PurchaseShortcutsDialog } from './PurchaseShortcutsDialog';
import './purchases.css';

// Column widths the catalog leaves to the grid.
const WIDTHS: Record<string, number> = {
  DocTypeStr: 120, DocumentTypeCode: 78, FolderId: 84, DocID: 136, DocDate: 96, TaxPeriod: 84, AccountingDate: 98,
  CounterpartyName: 230, CounterpartyEIK: 116, CounterpartyVAT: 150, CounterpartyIsBulgarian: 86, RawPaymentType: 160,
  PaymentMatched: 84, DocumentTypeMatched: 84, PaymentKey: 150, AmountNet: 96, AmountTax: 90, AmountTotal: 100,
  Quantity: 86, TreatmentDisplay: 196, ExpenseAccount: 96, ExpenseSubAccount: 96, PayableAccount: 104,
  PayableSubAccount: 96, HasSecondStatement: 94, CashAccount: 72, CashSubAccount: 96, MainOperationCode: 104,
  MainOperationName: 180, CashOperationCode: 116, CashOperationName: 180, Comment: 220,
};

// БГ проверка — the three choices of cmbOrigin.
const ORIGINS = [
  { value: 'auto', label: 'Автоматично (по ДДС №)' },
  { value: 'bg', label: 'БГ контрагент' },
  { value: 'foreign', label: 'Чужд контрагент' },
];

// Сч. дата — the three modes of cmbAccDateMode.
const ACCDATE_MODES = [
  { value: 'fixed', label: 'Избраната дата' },
  { value: 'doc', label: '= датата на документа' },
  { value: 'auto', label: 'Автоматично (по период)' },
];

// Чужд контрагент — not a problem, a different correct treatment: a soft tint
// of the foreign-documents accent, distinct from the amber warnings.
const FOREIGN_TINT = 'color-mix(in srgb, var(--mod-foreign) 16%, var(--surface))';

type Dialog = null | 'import' | 'settings' | 'columns' | 'vat' | 'missingEik' | 'addClient' | 'shortcuts';

function todayIso() {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

export default function PurchasesPage() {
  const [state, setState] = useState<PurchasesState | null>(null);
  const [summary, setSummary] = useState<PurchasesSummary | null>(null);
  const store = useRowStore();
  const columns: GridColumn[] = state?.columns ?? [];
  const gv = useGridView(store.rows, columns);
  const gridRef = useRef<GridHandle>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  const [locks, setLocks] = useState<Locks>({ eik: true, payment: true, treatment: true });
  const [scopeAll, setScopeAll] = useState(false);
  const [settersOpen, setSettersOpen] = useState(true);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [ledger, setLedger] = useState<LedgerView | null>(null);
  const [ledgerBypass, setLedgerBypass] = useState(false);
  const [status, setStatus] = useState<{ text: string; warn: boolean } | null>(null);
  const [selInfo, setSelInfo] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });

  // setter values
  const [folderText, setFolderText] = useState('');
  const [eikText, setEikText] = useState('');
  const [paymentIndex, setPaymentIndex] = useState(0);
  const [origin, setOrigin] = useState('auto');
  const [expense, setExpense] = useState('');
  const [expenseSub, setExpenseSub] = useState('');
  const [treatmentId, setTreatmentId] = useState<number | null>(null);
  const [accDate, setAccDate] = useState(todayIso);
  const [accMode, setAccMode] = useState('fixed');

  // ===== state loading =====
  // `client` = the client changed (first load, switch, settings saved): the
  // setters re-read their defaults and the treatment padlock takes the client's
  // own preference (RefreshCmbTreatment / RefreshFolderSetter).
  const applyState = useCallback(
    (s: PurchasesState, opts?: { client?: boolean; resetSort?: boolean; clearSearch?: boolean }) => {
      setState(s);
      setSummary(s.summary);
      store.replace(s.rows);
      setTreatmentId((prev) => (prev != null && s.treatments.some((t) => t.id === prev) ? prev : s.treatments[0]?.id ?? null));
      setPaymentIndex((prev) => (prev < s.paymentTypes.length ? prev : 0));
      if (opts?.client) {
        setFolderText(s.client?.folderText ?? '0');
        setLocks((l) => ({ ...l, treatment: s.client?.treatmentLocked ?? true }));
      }
      if (opts?.resetSort) gv.setView((v) => ({ ...v, sort: { key: null, asc: true } }));
      if (opts?.clearSearch) gv.setSearchText('');
      setStatus(null);
    },
    [store.replace, gv.setView, gv.setSearchText],
  );

  const load = useCallback(async () => {
    const s = await purchasesApi.get<PurchasesState>('/state');
    applyState(s, { client: true });
  }, [applyState]);

  useEffect(() => {
    void load();
  }, [load]);

  // Номенклатура документи saved (top bar or settings): the codes may change
  useDocTypesSaved(() => void load());

  const applyRows = useCallback(
    (r: RowsReply) => {
      store.merge(r.rows);
      if (r.summary) setSummary(r.summary);
      if (r.message) setStatus({ text: r.message, warn: !!r.warn });
    },
    [store.merge],
  );

  // ===== grid editing =====
  const onEdit = useCallback(
    async (writes: CellWrite[], op: EditOp, label: string) => {
      const r = await purchasesApi.post<RowsReply>('/cells', { op, label, locks, writes });
      applyRows(r);
      if (op === 'edit' && !r.message) setStatus(null);
    },
    [locks, applyRows],
  );

  const undo = useCallback(async () => {
    const r = await purchasesApi.post<RowsReply>('/undo', locks);
    applyRows(r);
  }, [locks, applyRows]);

  // ===== scope (GetTargetRows) =====
  const rowCount = store.rows.length;
  const scopeSuffix = scopeAll ? (gv.narrowed ? ` (показани ${gv.viewRows.length})` : ' (всички)') : ' (избрани)';

  const targetFor = (): { scope: string; rowIds: number[] } | null => {
    if (scopeAll) {
      if (gv.narrowed) return { scope: 'shown', rowIds: gv.viewRows.map((r) => r.id) };
      return { scope: 'all', rowIds: [] };
    }
    const ids = gridRef.current?.selectedRowIds() ?? selInfo.rowIds;
    return { scope: 'selected', rowIds: ids };
  };

  // Runs a setter; a setter that must ask first (БГ проверка, Запомни) answers
  // with the question, and the confirmed call repeats the same target.
  const runSetter = async (path: string, extra: Record<string, unknown>) => {
    const target = targetFor();
    if (!target) return;
    if (target.scope !== 'all' && target.rowIds.length === 0) {
      await ui.info('Масова промяна', 'Няма избрани редове. Маркирайте редове или включете „Всички редове“.');
      return;
    }
    let r = await purchasesApi.post<RowsReply | ConfirmReply>(path, { locks, target: { ...target, ...extra } });
    if ((r as ConfirmReply).needsConfirm) {
      const q = r as ConfirmReply;
      const ok = await ui.confirm({ title: q.title, text: q.message, level: 'warning', defaultNo: true });
      if (!ok) return;
      r = await purchasesApi.post<RowsReply>(path, { locks, target: { ...target, ...extra, confirm: true } });
    }
    const rows = r as RowsReply;
    applyRows(rows);
    if (rows.folderText !== undefined) setFolderText(rows.folderText);
  };

  // ===== toolbar actions =====
  const hasData = !!state?.hasData;
  const invalid = summary?.invalidCount ?? 0;
  const strict = state?.strict ?? true;
  const canGenerate = hasData && (!strict || invalid === 0);

  const generate = async () => {
    if (!hasData) {
      await ui.info('Генериране', 'Няма заредени редове.');
      return;
    }
    const name = await ui.prompt({ title: 'Генерирай файл', label: 'Име на файла (.txt, Windows-1251):', value: state?.suggestedFileName ?? '', ok: 'Генерирай' });
    if (name === null) return;
    // The file first, then „Готово — N документа от M реда." — the desktop
    // saved the file before it said so.
    const r = await purchasesApi.raw<FilePayload & { summary: PurchasesSummary }>('POST', '/generate', { fileName: name }, { busy: 'Генериране…', keepNotices: true });
    if (r.data?.base64) {
      downloadFile(r.data);
      if (r.data.summary) setSummary(r.data.summary);
    }
    for (const n of r.notices) await ui.notice(n);
  };

  const toggleStrict = async () => {
    if (!state) return;
    const r = await purchasesApi.post<{ strict: boolean; summary: PurchasesSummary }>('/strict', { on: !state.strict });
    setState({ ...state, strict: r.strict });
    setSummary(r.summary);
  };

  const refresh = async () => {
    gv.resetView();
    const s = await purchasesApi.post<PurchasesState>('/refresh', {}, { busy: 'Преизчисляване…' });
    applyState(s);
  };

  const deleteSelected = async () => {
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!hasData || !ids.length) {
      await ui.info('Изтриване', 'Няма избрани редове.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text: `Да се изтрият ли ${ids.length} реда?`,
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await purchasesApi.post<{ removed: number[]; summary: PurchasesSummary }>('/rows/delete', { rowIds: ids });
    store.remove(r.removed);
    setSummary(r.summary);
  };

  const selectClient = async (id: number) => {
    const s = await purchasesApi.post<PurchasesState>('/client/select', { clientId: id }, { busy: 'Смяна на клиента…' });
    applyState(s, { client: true, resetSort: true });
  };

  const openLedger = async (bypass: boolean) => {
    if (!hasData) {
      await ui.info('Дневник покупки', 'Няма заредени данни за преглед. Първо импортирайте файл.');
      return;
    }
    const v = await purchasesApi.get<LedgerView>('/diary-preview?ignoreForeign=' + bypass, { busy: 'Подготовка на дневника…' });
    setLedgerBypass(bypass);
    setLedger(v);
  };

  const openMissingEik = async () => {
    if (!summary?.missingEik) {
      await ui.info('Редове без ЕИК', 'Няма задържани редове без ЕИК.');
      return;
    }
    setDialog('missingEik');
  };

  const afterImport = (r: ImportReply) => {
    applyState(r.state, { resetSort: true, clearSearch: true });
    gridRef.current?.scrollToTop();
    // Everything landed in the holding area — open it, otherwise the user
    // faces an empty grid with no explanation.
    setDialog(r.result.openMissingEik ? 'missingEik' : null);
  };

  // ===== keyboard shortcuts (window level) =====
  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (dialog || ledger || ui.queue.length) return;
      const ctrl = e.ctrlKey || e.metaKey;
      const inField = (e.target as HTMLElement)?.closest?.('input, textarea, select');
      if (e.key === 'F1' && !ctrl) {
        e.preventDefault();
        setDialog('shortcuts');
      } else if (ctrl && (e.key === 'F1' || (e.code === 'KeyQ' && !e.shiftKey && !e.altKey))) {
        // Ctrl+Q (by physical key — works on the Bulgarian layout too) = Ctrl+F1
        e.preventDefault();
        setSettersOpen((o) => !o);
      } else if (ctrl && !e.shiftKey && e.key.toLowerCase() === 'f') {
        e.preventDefault();
        searchRef.current?.focus();
        searchRef.current?.select();
      } else if (e.key === 'F5') {
        e.preventDefault();
        void refresh();
      } else if (ctrl && e.shiftKey && e.key.toLowerCase() === 'l') {
        e.preventDefault();
        gv.clearFilters();
      } else if (ctrl && !e.shiftKey && e.key.toLowerCase() === 'z' && !inField) {
        e.preventDefault();
        void undo();
      }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  });

  // ===== cell tints (gridMain_CellFormatting) =====
  const treatmentColIndex = useMemo(() => columns.findIndex((c) => c.key === 'TreatmentDisplay'), [columns]);
  const vatTint = !!state?.vatTint;
  const foreignTint = !!state?.foreignTint;
  const cellBackground = useCallback(
    (row: GridRow, col: GridColumn, ci: number): string | undefined => {
      let bg: string | undefined;
      // Treatment tint — at or left of the treatment column, only for rows not
      // on the client's default.
      if (treatmentColIndex >= 0 && ci <= treatmentColIndex && row.tint) bg = row.tint;
      if (col.key === 'FolderId' && row.x?.folderZero) bg = 'var(--grid-folder0)';
      if (vatTint && col.key === 'CounterpartyVAT') bg = 'var(--grid-vat)';
      if (foreignTint && row.x?.foreign && (col.key === 'CounterpartyIsBulgarian' || col.key === 'CounterpartyVAT')) bg = FOREIGN_TINT;
      // A manually set БГ check wins the cell — "derived" and "decided" must not look the same.
      if (col.key === 'CounterpartyIsBulgarian' && row.x?.originSet) bg = 'var(--info-soft)';
      return bg;
    },
    [treatmentColIndex, vatTint, foreignTint],
  );

  const lockMap = useMemo(() => ({ eik: locks.eik, payment: locks.payment, treatment: locks.treatment }), [locks]);
  const parked = summary?.missingEik ?? 0;

  return (
    <div className="ws">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-purchases)' }} />
            Конвертор за импорт разходи
          </h1>
          <div className="sub">
            Подготовка на импорт файл за <b>Разходи</b> към Счетоводство+
            {state?.template ? ` · Импорт с шаблон „${state.template}“` : ''}
            {state?.client ? ` · Клиент: ${state.client.name}` : ''}
          </div>
        </div>
        <button className="btn ghost sm" onClick={() => setDialog('shortcuts')} title="Клавишни комбинации (F1)">
          <HelpCircle /> Клавиши
        </button>
      </div>

      <div className="ribbon pur-ribbon">
        <div className="rgroup">
          <div className="ritems">
            <select
              className="select"
              style={{ width: 210 }}
              value={state?.activeClientId ?? ''}
              onChange={(e) => void selectClient(Number(e.target.value))}
              title="Активен клиент"
            >
              {(state?.clients ?? []).map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
            <button className="btn icon" title="Нов клиент" onClick={() => setDialog('addClient')}>
              <Plus />
            </button>
            <button className="btn" onClick={() => setDialog('settings')} title="Настройки клиент — начини на плащане, ДДС третирания, речник по доставчик">
              <Settings /> Настройки
            </button>
          </div>
          <div className="rlabel">Клиент</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button className="btn info" onClick={() => setDialog('import')} title="Динамичен импорт от Excel">
              <FileUp /> Импорт
            </button>
            <button className="btn icon" title="Refresh — преизчисли сметките от настройките и покажи всичко (F5)" onClick={() => void refresh()} disabled={!hasData}>
              <RefreshCw />
            </button>
            <button
              className="btn"
              disabled={!state?.columnSettingsEnabled}
              title={state?.columnSettingsEnabled ? 'Колони на клиента' : 'След импорт колоните следват шаблона'}
              onClick={() => setDialog('columns')}
            >
              <Columns3 /> Колони
            </button>
            <button className="btn" onClick={() => setDialog('vat')}>
              ДДС № Речник…
            </button>
          </div>
          <div className="rlabel">Данни</div>
        </div>

        {/* Left configures, right produces: what you press when you are done. */}
        <div className="rgroup push-right">
          <div className="ritems">
            <button
              className="btn primary"
              disabled={!canGenerate}
              onClick={() => void generate()}
              title={!canGenerate && hasData ? 'Строгата проверка блокира генерирането — има невалидни клетки' : 'Генерирай файл за Счетоводство+'}
            >
              <Download /> Генерирай
            </button>
            <button className="btn" title="Дневник покупки — преглед (Приложение № 11)" onClick={() => void openLedger(false)}>
              <Eye /> Дневник покупки
            </button>
            <span className="rsep" />
            <button className="btn danger icon" title="Изтрий избраните редове" onClick={() => void deleteSelected()} disabled={!hasData}>
              <Trash2 />
            </button>
            <span className="rsep" />
            <button
              className={`toggle ${strict ? 'lock-closed' : 'lock-open'}`}
              onClick={() => void toggleStrict()}
              title={strict ? 'Строга проверка: включена — Generate е блокиран при невалидни клетки' : 'Строга проверка: ИЗКЛЮЧЕНА — щракнете, за да я включите'}
            >
              {strict ? <Lock /> : <Unlock />} Строга проверка
            </button>
          </div>
          <div className="rlabel">Резултат</div>
        </div>

        <div className="rgroup full">
          <div className="ritems">
            <div className="search" title="търси в: № документ · контрагент · ЕИК · ДДС № · Дт сметка · операция · коментар (Ctrl+F)">
              <Search />
              <input
                ref={searchRef}
                className="input"
                placeholder="Търси (Ctrl+F)"
                value={gv.searchText}
                onChange={(e) => gv.setSearchText(e.target.value)}
              />
            </div>
            {gv.searchText && (
              <button className="btn ghost icon sm" title="Изчисти търсенето" onClick={() => gv.setSearchText('')}>
                <X />
              </button>
            )}
            <button
              className={`toggle ${scopeAll ? 'amber' : 'scope-sel'}`}
              onClick={() => setScopeAll((v) => !v)}
              title="Обхват на бутоните „Задай…“ — избраните редове или всички редове (при филтър: всички показани)"
            >
              {scopeAll ? 'Обхват: всички' : 'Обхват: избраните'}
            </button>
            <span className="rsep" />
            <LockToggle locked={locks.eik} onChange={(v) => setLocks({ ...locks, eik: v })} label="ЕИК" title="ЕИК / ДДС № — клетките и „Задай ЕИК“" />
            <LockToggle locked={locks.payment} onChange={(v) => setLocks({ ...locks, payment: v })} label="Плащане" title="Начин на плащане — клетката и „Задай плащане“" />
            <LockToggle locked={locks.treatment} onChange={(v) => setLocks({ ...locks, treatment: v })} label="ДДС третиране" title="ДДС третиране — клетката, „Задай третиране“ и „Запомни“" />
            <span className="rsep" />
            <button className="btn icon" title="Върни последната промяна (Ctrl+Z)" disabled={!summary?.undoCount} onClick={() => void undo()}>
              <Undo2 />
            </button>
            <div className="spacer" />
            <button className="btn ghost" onClick={() => setSettersOpen((o) => !o)} title="Масови промени (Ctrl+Q / Ctrl+F1)">
              {settersOpen ? <ChevronUp /> : <ChevronDown />} Масови промени
            </button>
          </div>
        </div>
      </div>

      {settersOpen && (
        <div className="setters">
          <div className="setter">
            <span className="slabel">Папка:</span>
            <input
              className={`input sm ${folderText.trim() === '0' ? 'warn-tint' : ''}`}
              style={{ width: 56 }}
              value={folderText}
              onChange={(e) => setFolderText(e.target.value.replace(/[^0-9.,]/g, ''))}
            />
            <button className="btn sm" onClick={() => void runSetter('/set/folder', { text: folderText })}>
              Задай{scopeSuffix}
            </button>
          </div>

          <div className={`setter ${locks.eik ? 'locked' : ''}`}>
            <LockToggle sm locked={locks.eik} onChange={(v) => setLocks({ ...locks, eik: v })} />
            <span className="slabel">ЕИК:</span>
            <input className="input sm mono" style={{ width: 120 }} value={eikText} disabled={locks.eik} onChange={(e) => setEikText(e.target.value)} />
            <button className="btn sm" disabled={locks.eik} onClick={() => void runSetter('/set/eik', { text: eikText })}>
              Задай{scopeSuffix}
            </button>
          </div>

          <div className={`setter ${locks.payment ? 'locked' : ''}`}>
            <LockToggle sm locked={locks.payment} onChange={(v) => setLocks({ ...locks, payment: v })} />
            <span className="slabel">Плащане:</span>
            <select className="select sm" style={{ width: 170 }} value={paymentIndex} disabled={locks.payment} onChange={(e) => setPaymentIndex(Number(e.target.value))}>
              {(state?.paymentTypes ?? []).map((p, i) => (
                <option key={i} value={i}>
                  {p || '(без име)'}
                </option>
              ))}
            </select>
            <button className="btn sm" disabled={locks.payment || !state?.paymentTypes.length} onClick={() => void runSetter('/set/payment', { index: paymentIndex })}>
              Задай{scopeSuffix}
            </button>
          </div>

          <div className="setter">
            <span className="slabel">БГ проверка:</span>
            <select className="select sm" value={origin} onChange={(e) => setOrigin(e.target.value)}>
              {ORIGINS.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </select>
            <button className="btn sm" onClick={() => void runSetter('/set/origin', { choice: origin })}>
              Задай{scopeSuffix}
            </button>
          </div>

          <div className="setter">
            <span className="slabel">Дт / анал.:</span>
            <input className="input sm mono" style={{ width: 70 }} placeholder="сметка" value={expense} onChange={(e) => setExpense(e.target.value)} />
            <input className="input sm mono" style={{ width: 70 }} placeholder="анал." value={expenseSub} onChange={(e) => setExpenseSub(e.target.value)} />
            <button className="btn sm" onClick={() => void runSetter('/set/expense', { text: expense, sub: expenseSub })}>
              Задай{scopeSuffix}
            </button>
          </div>

          <div className={`setter ${locks.treatment ? 'locked' : ''}`}>
            <LockToggle sm locked={locks.treatment} onChange={(v) => setLocks({ ...locks, treatment: v })} />
            <span className="slabel">ДДС третиране:</span>
            <select
              className="select sm"
              style={{ width: 220 }}
              value={treatmentId ?? ''}
              disabled={locks.treatment}
              onChange={(e) => setTreatmentId(Number(e.target.value))}
            >
              {(state?.treatments ?? []).map((t) => (
                <option key={t.id} value={t.id}>
                  {t.label}
                </option>
              ))}
            </select>
            <button className="btn sm" disabled={locks.treatment} onClick={() => void runSetter('/set/treatment', { treatmentId })}>
              Задай{scopeSuffix}
            </button>
            <button
              className="btn sm"
              disabled={locks.treatment}
              title="Запомни ДДС третирането на доставчиците на тези редове — при следващ импорт идва автоматично"
              onClick={() => void runSetter('/set/remember', {})}
            >
              <BookmarkPlus /> Запомни{scopeSuffix}
            </button>
          </div>

          <div className="setter">
            <span className="slabel">Сч. дата:</span>
            <input
              type="date"
              className="input sm"
              style={{ width: 132 }}
              value={accDate}
              disabled={accMode !== 'fixed'}
              onChange={(e) => setAccDate(e.target.value)}
            />
            <select className="select sm" value={accMode} onChange={(e) => setAccMode(e.target.value)}>
              {ACCDATE_MODES.map((m) => (
                <option key={m.value} value={m.value}>
                  {m.label}
                </option>
              ))}
            </select>
            <button className="btn sm" onClick={() => void runSetter('/set/accdate', { mode: accMode, date: accDate })}>
              Задай{scopeSuffix}
            </button>
          </div>
        </div>
      )}

      {parked > 0 && (
        <div className="ws-banner warn">
          <UserX /> {parked} {parked === 1 ? 'ред е задържан' : 'реда са задържани'} извън таблицата, защото {parked === 1 ? 'няма' : 'нямат'} ЕИК — не
          влизат във файла, докато не им въведете ЕИК или ДДС №. Нищо не е изтрито.
          <button className="btn warn sm" style={{ marginLeft: 6 }} onClick={() => void openMissingEik()}>
            Редове без ЕИК ({parked})…
          </button>
        </div>
      )}
      {summary?.folderZero && (
        <div className="ws-banner warn">
          <AlertTriangle /> Има записи със счетоводна папка код „0“. Уверете се, че всичко е коректно.
        </div>
      )}
      {gv.filterActive && (
        <div className="ws-banner filter" onClick={gv.clearFilters} title="Щракнете, за да изчистите филтрите (Ctrl+Shift+L)">
          <Filter /> Филтър по {gv.filterCount} {gv.filterCount === 1 ? 'колона' : 'колони'} — показани {gv.viewRows.length} от {rowCount} реда. „Обхват: всички“ действа само върху показаните. (щракнете тук, за да изчистите)
        </div>
      )}

      <div className="ws-grid">
        <DataGrid
          ref={gridRef}
          columns={columns}
          rows={gv.viewRows}
          allRows={store.rows}
          view={gv.view}
          onViewChange={gv.setView}
          locks={lockMap}
          cellBackground={cellBackground}
          onEdit={onEdit}
          onSelectionChange={setSelInfo}
          storageKey="purchases"
          widthFor={(c) => WIDTHS[c.key]}
          emptyText={
            hasData ? (
              'Няма редове, които да отговарят на търсенето / филтрите.'
            ) : parked > 0 ? (
              <span>
                Всички редове са задържани в <b>„Редове без ЕИК“</b> — въведете ЕИК, за да ги добавите.
              </span>
            ) : (
              <span>
                Няма заредени данни. Натиснете <b>Импорт</b>, за да заредите файл.
              </span>
            )
          }
        />
      </div>

      <div className="statusbar">
        {status ? (
          <span className={`st ${status.warn ? 'warn' : 'good'}`}>
            {status.warn ? <AlertTriangle /> : <CheckCircle2 />} {status.text}
          </span>
        ) : invalid === 0 ? (
          <span className="st ok">
            <CheckCircle2 /> Всички редове са валидни.
          </span>
        ) : (
          <span className="st bad">
            <AlertTriangle /> Невалидни клетки: {invalid} — оцветени в червено.
          </span>
        )}
        <span className="sep" />
        <span title="Редовете с еднакъв № документ и ЕИК се обединяват в един документ — грешно въведен номер слива две фактури.">
          Редове: <b>{summary?.rowCount ?? 0}</b> → Документи: <b>{summary?.docCount ?? 0}</b>
        </span>
        {gv.narrowed && (
          <>
            <span className="sep" />
            <span>
              Показани: {gv.viewRows.length} от {rowCount}
            </span>
          </>
        )}
        {selInfo.cells > 1 && (
          <>
            <span className="sep" />
            <span>
              Избрани: {selInfo.cells} клетки · {selInfo.rowIds.length} реда
            </span>
          </>
        )}
        <div className="spacer" />
        {summary?.undoCount ? <span className="muted">Ctrl+Z: {summary.undoNext}</span> : null}
        {!strict && <span className="badge warn">Строгата проверка е изключена</span>}
      </div>

      {dialog === 'import' && (
        <DynamicImportDialog<ImportReply>
          module="purchases"
          title="Динамичен импорт — Разходи"
          intro={
            <Callout kind="info">
              Дт / Кт сметките, аналитичността и ДДС третирането не се маркират — идват от настройките на клиента (по начина на плащане), от
              речника по доставчик и от сумите. Редовете без ЕИК се задържат отделно — нищо не се губи.
            </Callout>
          }
          onClose={() => setDialog(null)}
          onImported={afterImport}
        />
      )}
      {dialog === 'addClient' && (
        <AddClientDialog
          onClose={() => setDialog(null)}
          onCreated={(s) => {
            applyState(s, { client: true, resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'settings' && (
        <ClientSettingsDialog
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s, { client: true, resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'columns' && (
        <ColumnSettingsDialog
          module="purchases"
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s as PurchasesState, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'vat' && <VatDialog onClose={() => setDialog(null)} onRows={applyRows} />}
      {dialog === 'missingEik' && (
        <MissingEikDialog
          onClose={(s) => {
            if (s) applyState(s);
            setDialog(null);
          }}
        />
      )}
      {dialog === 'shortcuts' && <PurchaseShortcutsDialog onClose={() => setDialog(null)} />}
      {ledger && (
        <LedgerDialog
          key={ledgerBypass ? 'bypass' : 'real'}
          view={ledger}
          onClose={() => setLedger(null)}
          footerExtra={
            ledger.extra?.hasForeign ? (
              <label className="check" title="Само преглед — нищо не се променя в данните и във файла">
                <input type="checkbox" checked={ledgerBypass} onChange={(e) => void openLedger(e.target.checked)} />
                Покажи чуждите контрагенти като български (само преглед)
              </label>
            ) : null
          }
        />
      )}
    </div>
  );
}

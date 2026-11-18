import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  CalendarClock,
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
  Save,
  Search,
  Settings,
  Trash2,
  Undo2,
  Unlock,
  UserX,
  BookOpen,
} from 'lucide-react';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { LockToggle } from '@/components/ui';
import { downloadFile, moduleApi, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { useDocTypesSaved } from '@/lib/docTypes';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import { LedgerDialog, type LedgerView } from '@/modules/shared/LedgerDialog';
import { ShortcutsDialog } from '@/modules/shared/ShortcutsDialog';
import type { RowsReply, SalesState, SalesSummary } from './types';
import './sales.css';
import { ImportDialog } from './ImportDialog';
import { ClientSettingsDialog } from './ClientSettingsDialog';
import { ColumnSettingsDialog } from './ColumnSettingsDialog';
import { VatDialog } from './VatDialog';
import { MissingEikDialog } from './MissingEikDialog';
import { CheckpointsDialog } from './CheckpointsDialog';
import { AccountingDateDialog } from './AccountingDateDialog';
import { AddClientDialog } from './AddClientDialog';

export const salesApi = moduleApi('sales');

// Column widths the catalog leaves to the grid (the desktop DataGridView
// defaulted everything to 100px; these read better).
const WIDTHS: Record<string, number> = {
  DocTypeStr: 120, DocumentTypeCode: 74, FolderId: 84, DocID: 112, DocDate: 96, AccountingDate: 96,
  CounterpartyName: 230, CounterpartyEIK: 112, CounterpartyVAT: 124, RawPaymentType: 150, PaymentMatched: 92,
  DocumentTypeMatched: 92, AmountNet: 96, AmountTax: 90, AmountTotal: 100, DDSKeyDisplay: 112, Diff_Base_Bool: 76,
  DebitAccount: 78, DebitSubAccount: 82, CreditAccount: 78, CreditSubAccount: 86, HasSecondStatement: 80,
  CashAccount: 72, CashSubAccount: 80, MainOperationCode: 104, MainOperationName: 170, CashOperationCode: 112,
  CashOperationStr: 170, MiscRelatedDocument: 150, Country: 100, Product: 160, IBAN: 180, Comment: 220,
  Subject_Location: 140, PaymentCurrency: 90, DocumentCurrency: 74, IssuerMain: 140, IssuerSub: 120, Marker8a: 64,
};

const EIK_TARGETS = ['ЕИК + ДДС №', 'само ЕИК', 'само ДДС №'];
const MARKER8A = [
  { value: '', caption: '—' },
  { value: '01', caption: '01 — отпадъци / цветни метали' },
  { value: '02', caption: '02 — зърнени / технически култури' },
];

type Dialog =
  | null
  | 'import'
  | 'settings'
  | 'columns'
  | 'vat'
  | 'missingEik'
  | 'checkpoints'
  | 'accdate'
  | 'addClient'
  | 'shortcuts';

export default function SalesPage() {
  const [state, setState] = useState<SalesState | null>(null);
  const [summary, setSummary] = useState<SalesSummary | null>(null);
  const store = useRowStore();
  const columns: GridColumn[] = state?.columns ?? [];
  const gv = useGridView(store.rows, columns);
  const gridRef = useRef<GridHandle>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  const [locks, setLocks] = useState({ eik: true, payment: true });
  const [scopeAll, setScopeAll] = useState(false);
  const [noDiary, setNoDiary] = useState(false);
  const [settersOpen, setSettersOpen] = useState(false);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [ledger, setLedger] = useState<LedgerView | null>(null);
  const [status, setStatus] = useState<{ text: string; warn: boolean } | null>(null);
  const [selInfo, setSelInfo] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });

  // setter values
  const [diaryPick, setDiaryPick] = useState<number | null>(null);
  const [diffBasePick, setDiffBasePick] = useState(false);
  const [folderText, setFolderText] = useState('0');
  const [eikText, setEikText] = useState('');
  const [eikTarget, setEikTarget] = useState(0);
  const [paymentPick, setPaymentPick] = useState('');
  const [marker8aPick, setMarker8aPick] = useState('');

  // ===== state loading =====
  const applyState = useCallback((s: SalesState, opts?: { resetSort?: boolean; clearSearch?: boolean }) => {
    setState(s);
    setSummary(s.summary);
    store.replace(s.rows);
    setFolderText(s.client?.folderText ?? '0');
    setDiaryPick((prev) => {
      if (prev != null && s.diaries.some((d) => d.id === prev)) return prev;
      return s.mainDiaryId ?? s.diaries[0]?.id ?? null;
    });
    setPaymentPick((prev) => (prev && s.paymentTypes.includes(prev) ? prev : s.paymentTypes[0] ?? ''));
    if (opts?.resetSort) gv.setView((v) => ({ ...v, sort: { key: null, asc: true } }));
    if (opts?.clearSearch) gv.setSearchText('');
    setStatus(null);
  }, [store.replace, gv.setView, gv.setSearchText]);

  const load = useCallback(async () => {
    const s = await salesApi.get<SalesState>('/state');
    applyState(s);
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
      const r = await salesApi.post<RowsReply>('/cells', { op, label, locks, writes });
      applyRows(r);
      if (op === 'edit' && !r.message) setStatus(null);
    },
    [locks, applyRows],
  );

  const undo = useCallback(async () => {
    const r = await salesApi.post<RowsReply>('/undo', locks);
    applyRows(r);
  }, [locks, applyRows]);

  // ===== scope =====
  const targetFor = useCallback((): { scope: string; rowIds: number[] } | null => {
    if (scopeAll) {
      if (gv.narrowed) return { scope: 'shown', rowIds: gv.viewRows.map((r) => r.id) };
      return { scope: 'all', rowIds: [] };
    }
    const ids = gridRef.current?.selectedRowIds() ?? selInfo.rowIds;
    if (!ids.length) {
      void ui.info('Няма избрани редове', 'Изберете редове от таблицата, преди да приложите частично.');
      return null;
    }
    return { scope: 'selected', rowIds: ids };
  }, [scopeAll, gv.narrowed, gv.viewRows, selInfo.rowIds]);

  const setCaption = scopeAll
    ? gv.narrowed
      ? `Set (F) ${gv.viewRows.length}`
      : `Set (G) ${store.rows.length}`
    : 'Set (S)';

  const runSetter = async (path: string, extra: Record<string, unknown>, opts?: { selectionOnly?: boolean }) => {
    if (!state?.hasData) {
      await ui.info('Няма данни', 'Първо импортирайте файл.');
      return;
    }
    let target: { scope: string; rowIds: number[] } | null;
    if (opts?.selectionOnly) {
      const ids = gridRef.current?.selectedRowIds() ?? [];
      if (!ids.length) {
        await ui.info(
          'Няма избрани редове',
          'Изберете редове в таблицата, преди да приложите.\n\nТози сетер работи само върху маркираните редове — превключвателят Всички / Избрани не важи за него.',
        );
        return;
      }
      target = { scope: 'selected', rowIds: ids };
    } else target = targetFor();
    if (!target) return;
    const r = await salesApi.post<RowsReply>(path, { locks, target: { ...target, ...extra } });
    applyRows(r);
    if (r.folderText !== undefined) setFolderText(r.folderText);
  };

  // ===== toolbar actions =====
  const generate = async () => {
    if (!state?.hasData) return;
    const name = await ui.prompt({ title: 'Генерирай файл', label: 'Име на файла (.txt, Windows-1251):', value: 'export', ok: 'Генерирай' });
    if (name === null) return;
    let r = await salesApi.post<any>('/generate', { noDiary, confirmInvalid: false, fileName: name }, { busy: 'Генериране…' });
    if (r?.needsConfirm) {
      const ok = await ui.confirm({
        title: 'Внимание',
        text: 'Има невалидни клетки в таблицата. Искате ли да продължите?',
        level: 'warning',
        defaultNo: true,
      });
      if (!ok) return;
      r = await salesApi.post<any>('/generate', { noDiary, confirmInvalid: true, fileName: name }, { busy: 'Генериране…' });
    }
    if (r?.base64) {
      downloadFile(r as FilePayload);
      if (r.summary) setSummary(r.summary);
      ui.toast('Файлът е генериран: ' + r.fileName);
    }
  };

  const toggleStrict = async () => {
    if (!state) return;
    if (state.strictLocked) {
      const pw = await ui.prompt({ title: 'Заключване', label: 'Въведете парола, за да изключите строга валидация:', password: true });
      if (pw === null) return;
      const r = await salesApi.post<{ strictLocked: boolean }>('/strict', { locked: false, password: pw });
      setState({ ...state, strictLocked: r.strictLocked });
    } else {
      const r = await salesApi.post<{ strictLocked: boolean }>('/strict', { locked: true });
      setState({ ...state, strictLocked: r.strictLocked });
    }
  };

  const refresh = async () => {
    if (!state?.hasData) return;
    gv.resetView();
    const s = await salesApi.post<SalesState>('/refresh', {}, { busy: 'Преизчисляване…' });
    applyState(s);
  };

  const deleteSelected = async () => {
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!ids.length) {
      await ui.info('Няма избрани редове', 'Изберете редове от таблицата, преди да изтриете.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Потвърждение за изтриване',
      text: `Сигурни ли сте, че искате да изтриете ${ids.length} ред(а)?\n\nДействието е необратимо.`,
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await salesApi.post<{ removed: number[]; summary: SalesSummary }>('/rows/delete', { rowIds: ids });
    store.remove(r.removed);
    setSummary(r.summary);
  };

  const selectClient = async (id: number) => {
    const s = await salesApi.post<SalesState>('/client/select', { clientId: id }, { busy: 'Смяна на клиента…' });
    applyState(s, { resetSort: true });
  };

  const openDiaryPreview = async () => {
    if (!state?.hasData || store.rows.length === 0) {
      await ui.info('Дневник продажби', 'Няма заредени данни за преглед. Първо импортирайте файл.');
      return;
    }
    const v = await salesApi.get<LedgerView>('/diary-preview?noDiary=' + noDiary, { busy: 'Подготовка на дневника…' });
    setLedger(v);
  };

  const afterImport = useCallback(
    (s: SalesState, result?: { seedDiaryId?: number | null; openMissingEik?: boolean }) => {
      applyState(s, { resetSort: true, clearSearch: true });
      if (result?.seedDiaryId != null) setDiaryPick(result.seedDiaryId);
      gridRef.current?.scrollToTop();
      if (result?.openMissingEik) setDialog('missingEik');
      else setDialog(null);
    },
    [applyState],
  );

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
      } else if (ctrl && !e.shiftKey && e.key.toLowerCase() === 's') {
        e.preventDefault();
        setDialog('checkpoints');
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

  // ===== cell tints (Form1.gridMain_CellFormatting) =====
  const diaryColIndex = useMemo(() => columns.findIndex((c) => c.key === 'DDSKeyDisplay'), [columns]);
  const cellBackground = useCallback(
    (row: GridRow, col: GridColumn, ci: number): string | undefined => {
      // „ДДС %" keeps its own rate shades, never the diary band
      if (col.key === 'VatRate') return undefined;
      let bg: string | undefined;
      if (diaryColIndex >= 0 && ci <= diaryColIndex && row.tint) bg = row.tint;
      if (col.key === 'FolderId' && row.x?.folderZero) bg = 'var(--grid-folder0)';
      if (state?.vatTint && col.key === 'CounterpartyVAT') bg = 'var(--grid-vat)';
      return bg;
    },
    [diaryColIndex, state?.vatTint],
  );

  // „ДДС %": 20 / 9 / 0 each their own shade, anything else flagged (vr-odd)
  const cellExtraClass = useCallback((row: GridRow, col: GridColumn): string | undefined => {
    if (col.key !== 'VatRate') return undefined;
    const r = row.x?.vatRate;
    return typeof r === 'string' ? 'vr vr-' + r : undefined;
  }, []);

  const lockMap = useMemo(() => ({ eik: locks.eik, payment: locks.payment }), [locks]);
  const invalid = summary?.invalidCount ?? 0;
  const strict = state?.strictLocked ?? true;
  const canGenerate = !!state?.hasData && (!strict || invalid === 0);
  const has8a = !!state?.client?.has8a;
  const diffLocked = state?.client?.diffBaseLocked ?? true;

  return (
    <div className="ws">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-sales)' }} />
            Конвертор за импорт приходи
          </h1>
          <div className="sub">
            Подготовка на импорт файл за <b>Приходи</b> към Счетоводство+
            {state?.importSourceLabel ? ` · Импорт: ${state.importSourceLabel}${state.dynamicTemplate ? ' („' + state.dynamicTemplate + '“)' : ''}` : ''}
            {state?.hasData ? ` · ${summary?.rowCount ?? 0} реда` : ''}
          </div>
        </div>
        <button className="btn ghost sm" onClick={() => setDialog('shortcuts')} title="Клавишни комбинации (F1)">
          <HelpCircle /> Клавиши
        </button>
      </div>

      <div className="ribbon sales-ribbon">
        <div className="rgroup">
          <div className="ritems">
            <select
              className="select"
              style={{ width: 230 }}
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
            <button className="btn icon" title="Добави клиент" onClick={() => setDialog('addClient')}>
              <Plus />
            </button>
            <button className="btn" onClick={() => setDialog('settings')} title="Настройки на клиента">
              <Settings /> Настройки
            </button>
          </div>
          <div className="rlabel">Клиент</div>
        </div>

        {/* Left to right the way the work goes: client → import → edit →
            reference data → the output file. */}
        <div className="rgroup">
          <div className="ritems">
            <button className="btn info" onClick={() => setDialog('import')}>
              <FileUp /> Импорт
            </button>
            <button className="btn icon" title="Refresh — преизчисли и покажи всичко (F5)" onClick={() => void refresh()} disabled={!state?.hasData}>
              <RefreshCw />
            </button>
            <button
              className="btn"
              disabled={!state?.columnSettingsEnabled}
              title={state?.columnSettingsEnabled ? 'Колони на клиента' : 'Импортът използва фиксиран набор колони'}
              onClick={() => setDialog('columns')}
            >
              <Columns3 /> Колони
            </button>
            {(summary?.missingEik ?? 0) > 0 && (
              <button className="btn warn" onClick={() => setDialog('missingEik')}>
                <UserX /> Редове без ЕИК ({summary?.missingEik})
              </button>
            )}
          </div>
          <div className="rlabel">Импорт</div>
        </div>

        <div className="rgroup grow edit">
          <div className="ritems">
            <div className="search">
              <Search />
              <input
                ref={searchRef}
                className="input"
                placeholder="Търсене (Ctrl+F)"
                value={gv.searchText}
                onChange={(e) => gv.setSearchText(e.target.value)}
              />
            </div>
            <div className="seg" title="Обхват на масовите промени">
              <button className={!scopeAll ? 'active' : ''} onClick={() => setScopeAll(false)}>
                Избрани
              </button>
              <button className={scopeAll ? 'active amber' : ''} onClick={() => setScopeAll(true)}>
                Всички
              </button>
            </div>
            <LockToggle locked={locks.eik} onChange={(v) => setLocks({ ...locks, eik: v })} label="ЕИК / ДДС" sm={false} />
            <LockToggle locked={locks.payment} onChange={(v) => setLocks({ ...locks, payment: v })} label="Плащане" />
            <div className="spacer" />
            <button className="btn icon" title="Върни последната промяна (Ctrl+Z)" disabled={!summary?.undoCount} onClick={() => void undo()}>
              <Undo2 />
            </button>
            <button className="btn danger icon" title="Изтрий избраните редове" onClick={() => void deleteSelected()} disabled={!state?.hasData}>
              <Trash2 />
            </button>
          </div>
          <div className="rlabel">Редакция</div>
        </div>

        <div className="rgroup push-right">
          <div className="ritems">
            <button className="btn" onClick={() => setDialog('vat')}>
              ДДС № Речник…
            </button>
            <button className="btn icon" title="Запазени състояния (Ctrl+S)" onClick={() => setDialog('checkpoints')}>
              <Save />
            </button>
          </div>
          <div className="rlabel">Данни</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button
              className={`toggle ${noDiary ? 'on' : ''}`}
              onClick={() => setNoDiary((v) => !v)}
              title="Без дневник — файлът съдържа само статия 1 и 2"
            >
              <BookOpen /> Без дневник
            </button>
            <button
              className={`toggle ${strict ? 'lock-closed' : 'lock-open'}`}
              onClick={() => void toggleStrict()}
              title={strict ? 'Строга валидация: включена (изключването изисква парола)' : 'Строга валидация: ИЗКЛЮЧЕНА — щракнете за заключване'}
            >
              {strict ? <Lock /> : <Unlock />} Строга
            </button>
            <button className="btn icon" title="Дневник продажби — преглед (Приложение № 10)" onClick={() => void openDiaryPreview()}>
              <Eye />
            </button>
            <button
              className="btn primary"
              disabled={!canGenerate}
              onClick={() => void generate()}
              title={!canGenerate && state?.hasData ? 'Строгата валидация блокира генерирането — има невалидни клетки' : 'Генерирай файл за Счетоводство+'}
            >
              <Download /> Генерирай файл
            </button>
          </div>
          <div className="rlabel">Изход</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button className="btn ghost" onClick={() => setSettersOpen((o) => !o)} title="Масови промени (Ctrl+Q / Ctrl+F1)">
              {settersOpen ? <ChevronUp /> : <ChevronDown />} Масови промени
            </button>
          </div>
          <div className="rlabel">&nbsp;</div>
        </div>
      </div>

      {settersOpen && (
        <div className="setters">
          <div className="setter">
            <span className="slabel">ДДС дневник</span>
            <select className="select sm" value={diaryPick ?? ''} onChange={(e) => setDiaryPick(Number(e.target.value))} style={{ width: 130 }}>
              {(state?.diaries ?? []).map((d) => (
                <option key={d.id} value={d.id}>
                  {d.key}
                </option>
              ))}
            </select>
            <button className="btn sm" onClick={() => void runSetter('/set/diary', { diaryId: diaryPick })}>
              {setCaption}
            </button>
          </div>

          <div className={`setter ${diffLocked ? 'locked' : ''}`} title={diffLocked ? 'Заключено от настройките на клиента' : undefined}>
            <span className="slabel">Раз. основа</span>
            <label className={`check ${diffLocked ? 'disabled' : ''}`}>
              <input type="checkbox" checked={diffBasePick} disabled={diffLocked} onChange={(e) => setDiffBasePick(e.target.checked)} />
            </label>
            <button className="btn sm" disabled={diffLocked} onClick={() => void runSetter('/set/diffbase', { value: diffBasePick })}>
              {setCaption}
            </button>
          </div>

          <div className="setter">
            <span className="slabel">Счет. папка</span>
            <input
              className={`input sm ${folderText.trim() === '0' ? 'warn-tint' : ''}`}
              style={{ width: 60 }}
              value={folderText}
              onChange={(e) => setFolderText(e.target.value.replace(/[^0-9.,]/g, ''))}
            />
            <button className="btn sm" onClick={() => void runSetter('/set/folder', { text: folderText })}>
              {setCaption}
            </button>
          </div>

          <div className={`setter ${locks.eik ? 'locked' : ''}`}>
            <LockToggle sm locked={locks.eik} onChange={(v) => setLocks({ ...locks, eik: v })} />
            <span className="slabel">ЕИК</span>
            <input className="input sm" style={{ width: 120 }} value={eikText} disabled={locks.eik} onChange={(e) => setEikText(e.target.value)} />
            <select className="select sm" value={eikTarget} disabled={locks.eik} onChange={(e) => setEikTarget(Number(e.target.value))}>
              {EIK_TARGETS.map((t, i) => (
                <option key={i} value={i}>
                  {t}
                </option>
              ))}
            </select>
            <button className="btn sm" disabled={locks.eik} onClick={() => void runSetter('/set/eik', { text: eikText, target: eikTarget }, { selectionOnly: true })}>
              Set (S)
            </button>
          </div>

          <div className={`setter ${locks.payment ? 'locked' : ''}`}>
            <LockToggle sm locked={locks.payment} onChange={(v) => setLocks({ ...locks, payment: v })} />
            <span className="slabel">Плащане</span>
            <select className="select sm" style={{ width: 150 }} value={paymentPick} disabled={locks.payment} onChange={(e) => setPaymentPick(e.target.value)}>
              {(state?.paymentTypes ?? []).map((p) => (
                <option key={p} value={p}>
                  {p}
                </option>
              ))}
            </select>
            <button className="btn sm" disabled={locks.payment} onClick={() => void runSetter('/set/payment', { name: paymentPick })}>
              {setCaption}
            </button>
          </div>

          {has8a && (
            <div className="setter">
              <span className="slabel">8a (чл.163а)</span>
              <select className="select sm" value={marker8aPick} onChange={(e) => setMarker8aPick(e.target.value)}>
                {MARKER8A.map((m) => (
                  <option key={m.value} value={m.value}>
                    {m.caption}
                  </option>
                ))}
              </select>
              <button className="btn sm" onClick={() => void runSetter('/set/marker8a', { text: marker8aPick })}>
                {setCaption}
              </button>
            </div>
          )}

          <div className="setter">
            <button className="btn sm" onClick={() => (state?.hasData ? setDialog('accdate') : void ui.info('Няма данни', 'Първо импортирайте файл.'))}>
              <CalendarClock /> Дата на осчетоводяване…
            </button>
          </div>
        </div>
      )}

      {summary?.folderZero && (
        <div className="ws-banner warn">
          <AlertTriangle /> Има записи със счетоводна папка код „0". Уверете се че всичко е коректно.
        </div>
      )}
      {(summary?.oddVatRate ?? 0) > 0 && (
        <div className="ws-banner warn">
          <AlertTriangle /> {summary!.oddVatRate} {summary!.oddVatRate === 1 ? 'документ е' : 'документа са'} с нестандартна ставка ДДС (не 20%, 9% или
          0%) — обикновено смесен документ, който изходният файл засега не поддържа. Колона „ДДС %" е оцветена в червено.
        </div>
      )}
      {gv.filterActive && (
        <div className="ws-banner filter" onClick={gv.clearFilters} title="Щракнете, за да изчистите филтрите (Ctrl+Shift+L)">
          <Filter /> Филтър по {gv.filterCount} {gv.filterCount === 1 ? 'колона' : 'колони'} — показани {gv.viewRows.length} от {store.rows.length} реда. (щракнете тук, за да изчистите)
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
          cellExtraClass={cellExtraClass}
          onEdit={onEdit}
          onSelectionChange={setSelInfo}
          storageKey="sales"
          widthFor={(c) => WIDTHS[c.key]}
          emptyText={
            state?.hasData ? (
              'Няма редове, които да отговарят на търсенето / филтрите.'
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
        <span>
          Редове: {gv.narrowed ? `${gv.viewRows.length} от ${store.rows.length}` : store.rows.length}
        </span>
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
        {!strict && <span className="badge warn">Строгата валидация е изключена</span>}
      </div>

      {dialog === 'import' && <ImportDialog onClose={() => setDialog(null)} onImported={afterImport} />}
      {dialog === 'addClient' && (
        <AddClientDialog
          onClose={() => setDialog(null)}
          onCreated={(s) => {
            applyState(s, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'settings' && (
        <ClientSettingsDialog
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'columns' && (
        <ColumnSettingsDialog
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s as SalesState, { resetSort: true });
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
      {dialog === 'checkpoints' && (
        <CheckpointsDialog
          hasData={!!state?.hasData && store.rows.length > 0}
          onClose={() => setDialog(null)}
          onRestored={(s) => {
            applyState(s, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'accdate' && (
        <AccountingDateDialog
          target={targetFor}
          onClose={() => setDialog(null)}
          onApplied={(r) => {
            applyRows(r);
            setDialog(null);
          }}
        />
      )}
      {dialog === 'shortcuts' && <ShortcutsDialog onClose={() => setDialog(null)} />}
      {ledger && <LedgerDialog view={ledger} onClose={() => setLedger(null)} />}
    </div>
  );
}

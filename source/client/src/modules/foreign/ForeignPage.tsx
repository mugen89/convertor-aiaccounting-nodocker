import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  Archive,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Columns3,
  Download,
  Eye,
  FileUp,
  Filter,
  HelpCircle,
  Hash,
  Plus,
  RefreshCw,
  Search,
  Settings,
  ShieldCheck,
  ShieldOff,
  Trash2,
  Undo2,
  UserX,
  X,
} from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { ui } from '@/lib/ui';
import { useDocTypesSaved } from '@/lib/docTypes';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import { LedgerDialog, type LedgerView } from '@/modules/shared/LedgerDialog';
import { DynamicImportDialog } from '@/modules/shared/DynamicImportDialog';
import { ColumnSettingsDialog } from '@/modules/sales/ColumnSettingsDialog';
import { foreignApi, type ForeignState, type ForeignSummary, type GenerateReply, type RowsReply } from './types';
import { AddClientDialog } from './AddClientDialog';
import { SettingsDialog } from './SettingsDialog';
import { TempTableDialog } from './TempTableDialog';
import { ArchiveDialog } from './ArchiveDialog';
import { GenerateDialog } from './GenerateDialog';
import { HelpDialog } from './HelpDialog';
import './foreign.css';

// Column widths the catalog leaves to the grid.
const WIDTHS: Record<string, number> = {
  DocTypeStr: 110, DocumentTypeName: 120, DocumentTypeCode: 70, DocumentTypeMatched: 80, DocID: 130, DocDate: 96,
  TaxPeriod: 84, SupplierName: 210, SupplierEIK: 110, SupplierVAT: 140, IsBulgarian: 84, MakesPurchase: 82,
  MakesProtocol: 86, RawAmountNet: 92, RawAmountTax: 84, RawAmountTotal: 96, Quantity: 84, RawPaymentType: 150,
  PaymentMatched: 86, PaymentKey: 120, TreatmentDisplay: 190, AccountingDate: 96, ExpenseAccount: 92,
  ExpenseSubAccount: 92, PayableAccount: 96, PayableSubAccount: 92, HasSecondStatement: 92, CashAccount: 72,
  CashSubAccount: 92, MainOperationCode: 100, MainOperationName: 170, CashOperationCode: 110, CashOperationName: 170,
  Comment: 200, ProtocolNo: 112, RawProtocolDate: 98, RawProtocolAccountingDate: 104, Marker: 86, GroundDisplay: 96,
  GroundBasis: 140, ProdColumnsDisplay: 104, GroundVerified: 86, VatRateDisplay: 70, ProtocolBase: 100,
  ProtocolTax: 96, CreditRightDisplay: 190, DifferentBase: 80, FolderId: 84, OperationCode: 120,
  OperationNameSales: 170, OperationNamePurchases: 170, ProtocolComment: 200,
};

type Dialog = null | 'import' | 'addClient' | 'settings' | 'columns' | 'temp' | 'archive' | 'help';

const QUICK_KEY = 'scheti.foreign.quickOpen';

function loadQuickOpen(): boolean {
  try {
    return localStorage.getItem(QUICK_KEY) !== '0';
  } catch {
    return true;
  }
}

export default function ForeignPage() {
  const [state, setState] = useState<ForeignState | null>(null);
  const [summary, setSummary] = useState<ForeignSummary | null>(null);
  const store = useRowStore();
  const columns: GridColumn[] = state?.columns ?? [];
  const gv = useGridView(store.rows, columns);
  const gridRef = useRef<GridHandle>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  const [dialog, setDialog] = useState<Dialog>(null);
  const [ledger, setLedger] = useState<null | { kind: 'purchases' | 'prod' | 'pok'; view: LedgerView; asBulgarian: boolean }>(null);
  const [generated, setGenerated] = useState<GenerateReply | null>(null);
  const [status, setStatus] = useState<{ text: string; warn: boolean } | null>(null);
  const [selInfo, setSelInfo] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });
  const [quickOpen, setQuickOpen] = useState(loadQuickOpen);

  // ===== „Бързи настройки" values (ForeignForm.RefreshSetters) =====
  const [onlySelected, setOnlySelected] = useState(false);
  const [folderText, setFolderText] = useState('0');
  const [paymentPick, setPaymentPick] = useState('');
  const [treatmentPick, setTreatmentPick] = useState('');
  const [originPick, setOriginPick] = useState('');
  const [ratePick, setRatePick] = useState('');
  const [markerText, setMarkerText] = useState('');
  const [creditPick, setCreditPick] = useState('');
  const [purchDate, setPurchDate] = useState('');
  const [protoDate, setProtoDate] = useState('');
  const [lastNo, setLastNo] = useState('');
  const [nextNo, setNextNo] = useState('');

  // ===== state loading =====
  // Depends only on the hooks' STABLE functions — never on the `store` / `gv`
  // objects, which are new on every render.
  const applyState = useCallback(
    (s: ForeignState, opts?: { resetView?: boolean; resetSetters?: boolean }) => {
      setState(s);
      setSummary(s.summary);
      store.replace(s.rows);
      setLastNo(s.numbering.lastNo);
      setNextNo(s.numbering.nextNo);
      const pick = (prev: string, list: string[], fallback?: string) =>
        !opts?.resetSetters && prev && list.includes(prev) ? prev : fallback ?? list[0] ?? '';
      setPaymentPick((p) => pick(p, s.setters.payments));
      setTreatmentPick((p) => pick(p, s.setters.treatments));
      // чужд — this module's normal case (cmbOrigin.SelectedIndex = 1)
      setOriginPick((p) => pick(p, s.setters.origins, s.setters.origins[1]));
      setRatePick((p) => pick(p, s.setters.rates));
      setCreditPick((p) => pick(p, s.setters.credits));
      if (opts?.resetSetters) {
        setFolderText(s.client?.folderText ?? '0');
        setMarkerText('');
      }
      setPurchDate((d) => d || s.setters.purchDate);
      setProtoDate((d) => d || s.setters.protoDate);
      if (opts?.resetView) {
        gv.setView((v) => ({ ...v, sort: { key: null, asc: true }, filters: {} }));
        gv.setSearchText('');
      }
      setStatus(null);
    },
    [store.replace, gv.setView, gv.setSearchText],
  );

  useEffect(() => {
    void foreignApi.get<ForeignState>('/state').then((s) => applyState(s, { resetSetters: true }));
  }, [applyState]);

  // Номенклатура документи saved (top bar or settings): the codes may change
  useDocTypesSaved(() => void foreignApi.get<ForeignState>('/state').then((s) => applyState(s)));

  const applyRows = useCallback(
    (r: RowsReply) => {
      store.merge(r.rows);
      if (r.summary) setSummary(r.summary);
      if (r.numbering) {
        setLastNo(r.numbering.lastNo);
        setNextNo(r.numbering.nextNo);
      }
      if (r.protoDate) setProtoDate(r.protoDate);
      if (r.message) setStatus({ text: r.message, warn: !!r.warn });
    },
    [store.merge],
  );

  // ===== grid editing =====
  const onEdit = useCallback(
    async (writes: CellWrite[], op: EditOp, label: string) => {
      const r = await foreignApi.post<RowsReply>('/cells', { op, label, writes });
      applyRows(r);
      if (op === 'edit' && !r.message) setStatus(null);
    },
    [applyRows],
  );

  const undo = useCallback(async () => {
    const r = await foreignApi.post<RowsReply>('/undo', {});
    applyRows(r);
  }, [applyRows]);

  // ===== scope (ForeignForm.Scope) =====
  // „Само маркираните редове" off → every row, or every row SHOWN while a
  // search / filter narrows the grid; on → the selected rows.
  const target = (): { scope: string; rowIds: number[] } => {
    if (onlySelected) return { scope: 'selected', rowIds: gridRef.current?.selectedRowIds() ?? selInfo.rowIds };
    if (gv.narrowed) return { scope: 'shown', rowIds: gv.viewRows.map((r) => r.id) };
    return { scope: 'all', rowIds: [] };
  };

  const runSetter = async (path: string, body: Record<string, unknown>) => {
    const r = await foreignApi.post<RowsReply>(path, { target: target(), ...body });
    applyRows(r);
  };

  const scopeCaption = onlySelected
    ? 'Бързи настройки — прилагат се САМО върху маркираните редове'
    : 'Бързи настройки — прилагат се върху всички редове (или само върху маркираните)';
  const scopeCount = onlySelected
    ? `маркирани: ${selInfo.rowIds.length}`
    : gv.narrowed
      ? `показани: ${gv.viewRows.length} от ${store.rows.length}`
      : `всички: ${store.rows.length}`;

  // ===== actions =====
  const selectClient = async (id: number) => {
    const s = await foreignApi.post<ForeignState>('/client/select', { clientId: id }, { busy: 'Смяна на клиента…' });
    applyState(s, { resetView: true, resetSetters: true });
  };

  const refresh = async () => {
    const s = await foreignApi.post<ForeignState>('/refresh', {}, { busy: 'Преизчисляване…' });
    applyState(s);
  };

  const deleteSelected = async () => {
    if (!state?.hasData) return;
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!ids.length) {
      await ui.info('Изтриване', 'Маркирайте редове за изтриване.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Изтриване',
      text: `Да се премахнат ли ${ids.length} документа от таблицата?\n\nФайлът-източник не се променя — премахват се само заредените редове.`,
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const s = await foreignApi.post<ForeignState>('/rows/delete', { rowIds: ids });
    applyState(s);
  };

  const renumber = async () => {
    const s = await foreignApi.post<ForeignState>('/renumber', { lastNo });
    applyState(s);
  };

  const toggleStrict = async () => {
    if (!state) return;
    const s = await foreignApi.post<ForeignState>('/strict', { on: !state.strict });
    applyState(s);
  };

  const openPreview = async (kind: 'purchases' | 'prod' | 'pok', asBulgarian = false) => {
    const path = kind === 'purchases' ? '/preview/purchases?asBulgarian=' + asBulgarian : kind === 'prod' ? '/preview/prod' : '/preview/pok';
    const view = await foreignApi.get<LedgerView>(path, { busy: 'Подготовка на дневника…' });
    setLedger({ kind, view, asBulgarian });
  };

  const generate = async () => {
    const confirmed: string[] = [];
    for (;;) {
      const r = await foreignApi.post<GenerateReply>('/generate', { confirmed }, { busy: 'Генериране…' });
      if (r.needsConfirm && r.key) {
        const ok = await ui.confirm({ title: r.title ?? 'Генериране', text: r.message ?? '', level: 'warning' });
        if (!ok) return;
        confirmed.push(r.key);
        continue;
      }
      if (r.state) applyState(r.state);
      if (r.done) setGenerated(r);
      return;
    }
  };

  const toggleQuick = () =>
    setQuickOpen((o) => {
      try {
        localStorage.setItem(QUICK_KEY, o ? '0' : '1');
      } catch {
        /* per-viewer convenience only */
      }
      return !o;
    });

  // ===== keyboard shortcuts (window level) =====
  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (dialog || ledger || generated || ui.queue.length) return;
      const ctrl = e.ctrlKey || e.metaKey;
      const inField = (e.target as HTMLElement)?.closest?.('input, textarea, select');
      if (e.key === 'F1' && !ctrl) {
        e.preventDefault();
        setDialog('help');
      } else if (ctrl && (e.key === 'F1' || (e.code === 'KeyQ' && !e.shiftKey && !e.altKey))) {
        // Ctrl+Q (by physical key — works on the Bulgarian layout too) = Ctrl+F1
        e.preventDefault();
        toggleQuick();
      } else if (ctrl && !e.shiftKey && e.key.toLowerCase() === 'f') {
        e.preventDefault();
        if (!quickOpen) toggleQuick();
        setTimeout(() => {
          searchRef.current?.focus();
          searchRef.current?.select();
        }, 0);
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

  // ===== colours (ForeignForm.gridMain_CellFormatting) =====
  //   сиво    — български контрагент: влиза в покупките, без протокол
  //   червено — чужд документ без разпознато основание
  //   кехлибар — ръчно зададен „БГ контрагент"
  const cellBackground = useCallback((row: GridRow, col: GridColumn): string | undefined => {
    if (col.key === 'IsBulgarian' && row.x?.ov) return 'var(--warn-soft)';
    if (row.x?.u) return 'var(--danger-soft)';
    if (row.x?.bg) return 'var(--surface-3)';
    return undefined;
  }, []);
  const cellExtraClass = useCallback((row: GridRow) => (row.x?.bg ? 'fg-muted' : undefined), []);

  const s = state?.setters;
  const sum = summary;
  const missing = sum?.missingEik ?? 0;
  const strict = state?.strict ?? true;
  const hasData = !!state?.hasData;

  return (
    <div className="ws foreign">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-foreign)' }} />
            Чуждестранни документи — разходи + протоколи
          </h1>
          <div className="sub">
            Един импорт → файл <b>разходи</b> и файл <b>протоколи</b> за Счетоводство+ · признакът „БГ контрагент“ решава и двата
            {state?.template ? ` · Шаблон: „${state.template}“` : ''}
          </div>
        </div>
        <button className="btn ghost sm" onClick={() => setDialog('help')} title="Клавиши и правила (F1)">
          <HelpCircle /> Помощ
        </button>
      </div>

      <div className="ribbon">
        {/* ===== рамка 1: КЛИЕНТ ===== */}
        <div className="rgroup">
          <div className="ritems">
            <select
              className="select"
              style={{ width: 230 }}
              value={state?.activeClientId ?? ''}
              onChange={(e) => void selectClient(Number(e.target.value))}
              title="Клиент"
            >
              {(state?.clients ?? []).map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
            <button className="btn" onClick={() => setDialog('addClient')} title="Нов клиент">
              <Plus /> Нов клиент
            </button>
            <button className="btn" onClick={() => setDialog('settings')} title="Настройки на клиента — разходи, протоколи, файлове">
              <Settings /> Настройки
            </button>
            <button className="btn" onClick={() => setDialog('columns')} title="Кои колони се виждат и в какъв ред">
              <Columns3 /> Колони
            </button>
          </div>
          <div className="rlabel">Клиент</div>
        </div>

        {/* ===== рамка 2: ДАННИ ===== */}
        <div className="rgroup">
          <div className="ritems">
            <button className="btn info" onClick={() => setDialog('import')}>
              <FileUp /> Импорт
            </button>
            {missing > 0 && (
              <button className="btn warn" onClick={() => setDialog('temp')} title="Документи без ЕИК и без ДДС № — не са в таблицата">
                <UserX /> Редове без ЕИК ({missing})
              </button>
            )}
            <button className="btn icon" title="Обнови — преизчисли двете половини от настройките (F5)" onClick={() => void refresh()}>
              <RefreshCw />
            </button>
            <button className="btn icon" title="Върни последната промяна (Ctrl+Z)" disabled={!sum?.undoCount} onClick={() => void undo()}>
              <Undo2 />
            </button>
            <button className="btn danger" title="Премахни маркираните редове от таблицата" onClick={() => void deleteSelected()} disabled={!hasData}>
              <Trash2 /> Изтрий редове
            </button>
          </div>
          <div className="rlabel">Данни</div>
        </div>

        {/* ===== рамка 4: ИЗХОД ===== */}
        <div className="rgroup">
          <div className="ritems">
            <button className="btn" onClick={() => void openPreview('purchases')} title="Дневник покупки — преглед (Приложение № 11)">
              <Eye /> Дневник покупки
            </button>
            <button className="btn" onClick={() => void openPreview('prod')} title="Протоколи · дневник продажби — преглед (Приложение № 10)">
              <Eye /> Прот. · дн. продажби
            </button>
            <button className="btn" onClick={() => void openPreview('pok')} title="Протоколи · дневник покупки — преглед (Приложение № 11)">
              <Eye /> Прот. · дн. покупки
            </button>
            <button
              className={`toggle ${strict ? 'on' : 'amber'}`}
              onClick={() => void toggleStrict()}
              title={strict ? 'Строга проверка: включена — невалидните клетки спират генерирането' : 'Строга проверка: ИЗКЛЮЧЕНА'}
            >
              {strict ? <ShieldCheck /> : <ShieldOff />} Строга проверка
            </button>
            <button className="btn" onClick={() => setDialog('archive')} title="Предишни генерирания — архив и PDF протоколи">
              <Archive /> Предишни генерирания
            </button>
            <button className="btn primary" disabled={!hasData} onClick={() => void generate()} title="Генерирай двата файла за Счетоводство+">
              <Download /> Генерирай
            </button>
          </div>
          <div className="rlabel">Изход</div>
        </div>
      </div>

      {/* ===== рамка 3: БЪРЗИ НАСТРОЙКИ ===== */}
      <div className={`fq ${quickOpen ? '' : 'closed'}`}>
        <div className="fq-head">
          <button className="btn ghost sm" onClick={toggleQuick} title="Скрий / покажи (Ctrl+Q / Ctrl+F1)">
            {quickOpen ? <ChevronUp /> : <ChevronDown />}
          </button>
          <span className={`fq-title ${onlySelected ? 'only' : ''}`}>{scopeCaption}</span>
          <div className="seg" title="Обхват на бързите настройки">
            <button className={!onlySelected ? 'active' : ''} onClick={() => setOnlySelected(false)}>
              Всички
            </button>
            <button className={onlySelected ? 'active amber' : ''} onClick={() => setOnlySelected(true)}>
              Само маркираните редове
            </button>
          </div>
          <span className="muted small">{scopeCount}</span>
          <div className="spacer" />
          <div className="search">
            <Search />
            <input
              ref={searchRef}
              className="input"
              placeholder="Търсене (Ctrl+F)"
              title="№ документ, доставчик, ЕИК, ДДС №, № протокол, маркер, основание, коментари"
              value={gv.searchText}
              onChange={(e) => gv.setSearchText(e.target.value)}
            />
          </div>
          <button className="btn ghost sm" disabled={!gv.searchText} onClick={() => gv.setSearchText('')} title="Изчисти търсенето">
            <X /> Изчисти
          </button>
        </div>

        {quickOpen && (
          <div className="fq-body">
            {/* линия 1: като какво се осчетоводява */}
            <div className="fq-line">
              <div className="setter">
                <span className="slabel">Папка:</span>
                <input
                  className={`input sm ${folderText.trim() === '0' ? 'warn-tint' : ''}`}
                  style={{ width: 56 }}
                  value={folderText}
                  onChange={(e) => setFolderText(e.target.value.replace(/[^0-9.,]/g, ''))}
                />
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/folder', { text: folderText })}>
                  Приложи
                </button>
              </div>
              <div className="setter key" title="Прикачва сметките, аналитичностите, операциите и касата от „Настройки“ → „Разходи · Плащания“">
                <span className="slabel">Плащане:</span>
                <select className="select sm" style={{ width: 190 }} value={paymentPick} onChange={(e) => setPaymentPick(e.target.value)}>
                  {(s?.payments ?? []).map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/payment', { text: paymentPick })}>
                  Приложи
                </button>
              </div>
              <div className="setter">
                <span className="slabel">ДДС третиране:</span>
                <select className="select sm" style={{ width: 210 }} value={treatmentPick} onChange={(e) => setTreatmentPick(e.target.value)}>
                  {(s?.treatments ?? []).map((t) => (
                    <option key={t} value={t}>
                      {t}
                    </option>
                  ))}
                </select>
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/treatment', { text: treatmentPick })}>
                  Приложи
                </button>
              </div>
              <div className="setter key" title="✓ български → пълен документ в разходите, без протокол · ✗ чужд → съкратен документ + протокол">
                <span className="slabel">Произход:</span>
                <select className="select sm" style={{ width: 196 }} value={originPick} onChange={(e) => setOriginPick(e.target.value)}>
                  {(s?.origins ?? []).map((o) => (
                    <option key={o} value={o}>
                      {o}
                    </option>
                  ))}
                </select>
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/origin', { text: originPick })}>
                  Приложи
                </button>
              </div>
            </div>

            {/* линия 2: класификация и дати */}
            <div className="fq-line">
              <div className="setter">
                <span className="slabel">Ставка:</span>
                <select className="select sm" style={{ width: 76 }} value={ratePick} onChange={(e) => setRatePick(e.target.value)}>
                  {(s?.rates ?? []).map((r) => (
                    <option key={r} value={r}>
                      {r}
                    </option>
                  ))}
                </select>
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/rate', { text: ratePick })}>
                  Приложи
                </button>
              </div>
              <div className="setter" title="Пуска търсенето в „Основания и маркери“ — както писането в клетката „Маркер“">
                <span className="slabel">Маркер:</span>
                <input className="input sm" style={{ width: 130 }} list="foreign-markers" value={markerText} onChange={(e) => setMarkerText(e.target.value)} />
                <datalist id="foreign-markers">
                  {(s?.markers ?? []).map((m) => (
                    <option key={m} value={m} />
                  ))}
                </datalist>
                <button className="btn sm" disabled={!hasData || !markerText.trim()} onClick={() => void runSetter('/set/marker', { text: markerText })}>
                  Приложи
                </button>
              </div>
              <div className="setter">
                <span className="slabel">Данъчен кредит:</span>
                <select className="select sm" style={{ width: 210 }} value={creditPick} onChange={(e) => setCreditPick(e.target.value)}>
                  {(s?.credits ?? []).map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
                <button className="btn sm" disabled={!hasData} onClick={() => void runSetter('/set/credit', { text: creditPick })}>
                  Приложи
                </button>
              </div>
              <div className="setter" title="Счетоводна дата на РАЗХОДИТЕ — никога преди датата на документа">
                <span className="slabel">Сч. дата пок.:</span>
                <DateInput className="input sm" style={{ width: 132 }} value={purchDate} onChange={setPurchDate} ariaLabel="Сч. дата пок." />
                <button className="btn sm" disabled={!hasData || !purchDate} onClick={() => void runSetter('/set/purchdate', { date: purchDate })}>
                  Приложи
                </button>
              </div>
            </div>

            {/* линия 3: дата на протоколите и номерация */}
            <div className="fq-line">
              <div className="setter" title="Счетоводна дата на ПРОТОКОЛИТЕ — периодът, в който се декларират">
                <span className="slabel">Сч. дата прот.:</span>
                <DateInput className="input sm" style={{ width: 132 }} value={protoDate} onChange={setProtoDate} ariaLabel="Сч. дата прот." />
                <button className="btn sm" disabled={!hasData || !protoDate} onClick={() => void runSetter('/set/protodate', { date: protoDate })}>
                  Приложи
                </button>
              </div>
              <div className="setter">
                <span className="slabel">Последен използван № протокол:</span>
                <input className="input sm mono" style={{ width: 120 }} value={lastNo} onChange={(e) => setLastNo(e.target.value)} />
                <button className="btn sm" onClick={() => void renumber()}>
                  <Hash /> Преномерирай
                </button>
                {nextNo && <span className="muted small nowrap">{nextNo}</span>}
              </div>
            </div>
          </div>
        )}
      </div>

      {gv.filterActive && (
        <div className="ws-banner filter" onClick={gv.clearFilters} title="Щракнете, за да изчистите филтрите (Ctrl+Shift+L)">
          <Filter /> Филтър по {gv.filterCount} {gv.filterCount === 1 ? 'колона' : 'колони'} — показани {gv.viewRows.length} от {store.rows.length} документа.
          „Всички“ в бързите настройки значи „показаните“. (щракнете тук, за да изчистите)
        </div>
      )}
      {!!sum?.warning && <div className="ws-banner warn">{sum.warning}</div>}

      <div className="ws-grid">
        <DataGrid
          ref={gridRef}
          columns={columns}
          rows={gv.viewRows}
          allRows={store.rows}
          view={gv.view}
          onViewChange={gv.setView}
          cellBackground={cellBackground}
          cellExtraClass={cellExtraClass}
          onEdit={onEdit}
          onSelectionChange={setSelInfo}
          storageKey="foreign"
          widthFor={(c) => WIDTHS[c.key]}
          emptyText={
            hasData ? (
              'Няма документи, които да отговарят на търсенето / филтрите.'
            ) : (
              <span>
                Няма заредени документи. Натиснете <b>Импорт</b>, за да заредите файл.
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
        ) : (
          <span>{sum?.status ?? ''}</span>
        )}
        {status && sum?.status && (
          <>
            <span className="sep" />
            <span>{sum.status}</span>
          </>
        )}
        {!!sum?.invalidText && (
          <>
            <span className="sep" />
            <span className="st bad">
              <AlertTriangle /> {sum.invalidText}
            </span>
          </>
        )}
        {gv.narrowed && (
          <>
            <span className="sep" />
            <span>
              Показани: {gv.viewRows.length} от {store.rows.length}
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
        {sum?.undoCount ? <span className="muted">Ctrl+Z: {sum.undoNext}</span> : null}
        {!strict && <span className="badge warn">Строгата проверка е изключена</span>}
      </div>

      {dialog === 'import' && (
        <DynamicImportDialog<{ imported: boolean; openMissingEik?: boolean; state?: ForeignState }>
          module="foreign"
          title="Динамичен импорт (Чуждестранни)"
          intro={
            <div className="muted small">
              Един ред от файла = един документ → един разход и (освен за български контрагент) един протокол.
              Маркирайте колоната „ДДС №“ — без нея всеки ред получава ЕИК-а си и се разчита като БЪЛГАРСКИ.
            </div>
          }
          onClose={() => setDialog(null)}
          onImported={(r) => {
            if (!r.imported || !r.state) {
              setDialog(null);
              return;
            }
            applyState(r.state, { resetView: true, resetSetters: true });
            gridRef.current?.scrollToTop();
            setDialog(r.openMissingEik ? 'temp' : null);
          }}
        />
      )}
      {dialog === 'addClient' && (
        <AddClientDialog
          onClose={() => setDialog(null)}
          onCreated={(st) => {
            applyState(st, { resetView: true, resetSetters: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'settings' && (
        <SettingsDialog
          onClose={() => setDialog(null)}
          onSaved={(st) => {
            applyState(st, { resetSetters: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'columns' && (
        <ColumnSettingsDialog
          module="foreign"
          onClose={() => setDialog(null)}
          onSaved={(st) => {
            applyState(st as ForeignState);
            setDialog(null);
          }}
        />
      )}
      {dialog === 'temp' && (
        <TempTableDialog
          onClose={(st) => {
            if (st) applyState(st);
            setDialog(null);
          }}
        />
      )}
      {dialog === 'archive' && <ArchiveDialog initialClientId={state?.activeClientId ?? 0} onClose={() => setDialog(null)} />}
      {dialog === 'help' && <HelpDialog onClose={() => setDialog(null)} />}
      {generated && <GenerateDialog result={generated} onClose={() => setGenerated(null)} />}
      {ledger && (
        <LedgerDialog
          key={ledger.kind + (ledger.asBulgarian ? ':bg' : '')}
          view={ledger.view}
          onClose={() => setLedger(null)}
          footerExtra={
            ledger.kind === 'purchases' && ledger.view.extra?.canBypassForeign ? (
              <label className="check small" title="Само преглед — файлът не се променя">
                <input type="checkbox" checked={ledger.asBulgarian} onChange={(e) => void openPreview('purchases', e.target.checked)} />
                Покажи чуждите контрагенти като български (само преглед)
              </label>
            ) : undefined
          }
        />
      )}
    </div>
  );
}

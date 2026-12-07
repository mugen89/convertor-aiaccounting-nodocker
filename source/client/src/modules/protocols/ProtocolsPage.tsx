import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  BookOpenCheck,
  CalendarDays,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Columns3,
  FileUp,
  Filter,
  FileText,
  HelpCircle,
  ListOrdered,
  Plus,
  Search,
  Settings,
  SlidersHorizontal,
  Trash2,
  Undo2,
  UserX,
} from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { DataGrid, type GridHandle, type SelectionInfo } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { Callout } from '@/components/ui';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui, type Notice } from '@/lib/ui';
import { useDocTypesSaved } from '@/lib/docTypes';
import { useGridView, useRowStore } from '@/modules/shared/useGrid';
import { LedgerDialog, type LedgerView } from '@/modules/shared/LedgerDialog';
import { DynamicImportDialog } from '@/modules/shared/DynamicImportDialog';
import { ColumnSettingsDialog } from '@/modules/sales/ColumnSettingsDialog';
import { protocolsApi as api, type ConfirmReply, type ProtocolSummary, type ProtocolsState, type RowsReply } from './types';
import { AddProtocolClientDialog } from './AddClientDialog';
import { ProtocolSettingsDialog } from './ClientSettingsDialog';
import { ProtocolMissingEikDialog } from './MissingEikDialog';
import { ProtocolShortcutsDialog } from './ShortcutsDialog';
import './protocols.css';

// Column widths the catalog leaves to the grid.
const WIDTHS: Record<string, number> = {
  IncludedInFile: 86, ProtocolNo: 116, RawProtocolDate: 104, RawAccountingDate: 104, FolderId: 92,
  SupplierName: 220, SupplierVat: 160, SupplierEik: 116, IsBulgarianVat: 92, IsEuVat: 62,
  DocumentNo: 156, DocTypeStr: 116, DocumentTypeName: 120, RawDocumentDate: 112, DocumentDate: 100,
  AmountGross: 110, VatRateDisplay: 82, AmountNet: 104, AmountTax: 100,
  Marker: 100, GroundDisplay: 104, ProdColumnsDisplay: 112, GroundVerified: 98, CreditRightDisplay: 196, DifferentBase: 86,
  OperationCode: 104, OperationNameSales: 180, OperationNamePurchases: 180, CommentDisplay: 240,
};

const GENERATE_FILE_LABEL = 'Име на файла (.txt, Windows-1251):';

type Dialog = null | 'import' | 'addClient' | 'settings' | 'columns' | 'missingEik' | 'shortcuts';

export default function ProtocolsPage() {
  const [state, setState] = useState<ProtocolsState | null>(null);
  const [summary, setSummary] = useState<ProtocolSummary | null>(null);
  const store = useRowStore();
  const columns: GridColumn[] = state?.columns ?? [];
  const gv = useGridView(store.rows, columns);
  const gridRef = useRef<GridHandle>(null);
  const searchRef = useRef<HTMLInputElement>(null);

  const [dialog, setDialog] = useState<Dialog>(null);
  const [ledger, setLedger] = useState<LedgerView | null>(null);
  const [status, setStatus] = useState<{ text: string; warn: boolean } | null>(null);
  const [selInfo, setSelInfo] = useState<SelectionInfo>({ rowIds: [], cells: 0, active: null, activeColumn: null });
  const [settersOpen, setSettersOpen] = useState(true);

  // „Номерация и дати“
  const [lastNo, setLastNo] = useState('');
  const [accDate, setAccDate] = useState('');
  const [protoDate, setProtoDate] = useState('');
  const [accFromDoc, setAccFromDoc] = useState(false);
  const lastNoTimer = useRef<number | undefined>(undefined);

  // масови настройки
  const [scopeSelected, setScopeSelected] = useState(true);
  const [markerText, setMarkerText] = useState('');
  const [creditPick, setCreditPick] = useState('');
  const [ratePick, setRatePick] = useState('');
  const [folderText, setFolderText] = useState('');

  // ===== state loading =====
  const applyState = useCallback(
    (s: ProtocolsState, opts?: { resetSort?: boolean; clearSearch?: boolean; keepFolder?: boolean }) => {
      setState(s);
      setSummary(s.summary);
      store.replace(s.rows);
      setLastNo(s.client?.lastNo ?? '');
      setAccDate(s.ui.accountingDate ?? '');
      setProtoDate(s.ui.protocolDate ?? '');
      setAccFromDoc(!!s.ui.accountingFromDoc);
      setCreditPick((prev) => (prev && s.creditCaptions.includes(prev) ? prev : s.creditCaptions[0] ?? ''));
      setRatePick((prev) => (prev && s.vatRateCaptions.includes(prev) ? prev : s.vatRateCaptions[0] ?? ''));
      if (!opts?.keepFolder) setFolderText(s.client?.folderText ?? '');
      if (opts?.resetSort) gv.setView((v) => ({ ...v, sort: { key: null, asc: true } }));
      if (opts?.clearSearch) gv.setSearchText('');
      setStatus(null);
    },
    [store.replace, gv.setView, gv.setSearchText],
  );

  const load = useCallback(async () => {
    const s = await api.get<ProtocolsState>('/state');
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
      const r = await api.post<RowsReply>('/cells', { op, label, writes });
      applyRows(r);
      if (op === 'edit' && !r.message) setStatus(null);
    },
    [applyRows],
  );

  const undo = useCallback(async () => {
    const r = await api.post<RowsReply>('/undo', {});
    applyRows(r);
  }, [applyRows]);

  // ===== scope (ProtocolForm.GetTargetRows) =====
  const scopeInfo = useMemo(() => {
    if (scopeSelected) return `избрани: ${selInfo.rowIds.length}`;
    if (gv.narrowed) return `показани: ${gv.viewRows.length}`;
    return `всички: ${store.rows.length}`;
  }, [scopeSelected, selInfo.rowIds.length, gv.narrowed, gv.viewRows.length, store.rows.length]);

  const targetFor = (): { scope: string; rowIds: number[] } | null => {
    if (!scopeSelected) {
      if (gv.narrowed) return { scope: 'shown', rowIds: gv.viewRows.map((r) => r.id) };
      return { scope: 'all', rowIds: [] };
    }
    const ids = gridRef.current?.selectedRowIds() ?? selInfo.rowIds;
    if (!ids.length) {
      void ui.info(
        'Масови настройки',
        'Няма избрани редове.\n\nИзберете редове в таблицата, или махнете отметката „Само избраните“, за да се приложи върху всички редове.',
      );
      return null;
    }
    return { scope: 'selected', rowIds: ids };
  };

  const runSetter = async (path: string, extra: Record<string, unknown>) => {
    if (!state?.hasData) {
      await ui.info('Масови настройки', 'Няма заредени протоколи.');
      return;
    }
    const target = targetFor();
    if (!target) return;
    let r = await api.post<RowsReply | ConfirmReply>(path, { target, ...extra });
    if ((r as ConfirmReply).needsConfirm) {
      const c = r as ConfirmReply;
      const ok = await ui.confirm({ title: c.title, text: c.message, level: 'info' });
      if (!ok) return;
      r = await api.post<RowsReply>(path, { target, ...extra, confirm: true });
    }
    applyRows(r as RowsReply);
  };

  // ===== номерация и дати =====
  const onLastNoChange = (v: string) => {
    setLastNo(v);
    window.clearTimeout(lastNoTimer.current);
    lastNoTimer.current = window.setTimeout(() => {
      void api.post<{ nextNo: string }>('/numbering/last', { text: v }).then((r) => setSummary((s) => (s ? { ...s, nextNo: r.nextNo } : s)));
    }, 250);
  };

  const renumber = async () => {
    window.clearTimeout(lastNoTimer.current);
    const s = await api.post<ProtocolsState>('/numbering/renumber', { text: lastNo }, { busy: 'Номериране…' });
    applyState(s, { keepFolder: true });
  };

  const pushUi = (patch: { accountingDate?: string; protocolDate?: string; accountingFromDoc?: boolean }) => {
    void api.post('/ui', patch);
  };

  const setProtocolFromDoc = async (value: boolean) => {
    if (!state?.client) return;
    await api.post('/dates/mode', { protocolFromDoc: value });
    setState({ ...state, client: { ...state.client, protocolDateFromDoc: value } });
  };

  const applyDates = async () => {
    if (!state?.hasData) return;
    const s = await api.post<ProtocolsState>(
      '/dates/apply',
      { accountingDate: accDate, protocolDate: protoDate, accountingFromDoc: accFromDoc },
      { busy: 'Прилагане на датите…' },
    );
    applyState(s, { keepFolder: true });
  };

  const setSkipBulgarian = async (value: boolean) => {
    if (!state?.client) return;
    const r = await api.post<RowsReply>('/skip-bulgarian', { value });
    setState({ ...state, client: { ...state.client, skipBulgarian: value } });
    applyRows(r);
  };

  // ===== actions (pnlActions) =====
  const generate = async () => {
    if (!state?.hasData) {
      await ui.info('Генериране', 'Няма заредени протоколи.');
      return;
    }
    const name = await ui.prompt({
      title: 'Генериране',
      label: GENERATE_FILE_LABEL,
      value: state.client?.suggestedFileName ?? 'Протоколи.txt',
      ok: 'Генерирай',
    });
    if (name === null) return;
    const body: Record<string, unknown> = { fileName: name, confirmBulgarian: false, confirmAccounting: false };
    for (let i = 0; i < 4; i++) {
      const reply = await api.raw<any>('POST', '/generate', body, { busy: 'Генериране…', keepNotices: true });
      const r = reply.data;
      if (r?.needsConfirm) {
        for (const n of reply.notices as Notice[]) await ui.notice(n);
        const ok = await ui.confirm({ title: r.title, text: r.message, level: 'warning' });
        if (!ok) return;
        body[r.flag] = true;
        continue;
      }
      if (r?.base64) {
        downloadFile(r as FilePayload);
        applyState(r.state, { keepFolder: true });
      }
      // The V3 switch and the „Готово“ report — after the download, as the
      // desktop showed them after the file was written.
      for (const n of reply.notices as Notice[]) await ui.notice(n);
      return;
    }
  };

  const deleteSelected = async () => {
    if (!state?.hasData) {
      await ui.info('Изтриване', 'Няма заредени протоколи.');
      return;
    }
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!ids.length) {
      await ui.info('Изтриване', 'Няма избрани редове.\n\nИзберете редове в таблицата, преди да ги изтриете.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Потвърждение за изтриване',
      text:
        `Да се изтрият ли ${ids.length} ред(а)?\n\n` +
        'Действието е необратимо. Номерата на останалите протоколи НЕ се променят — натиснете „Преномерирай“, ако искате последователност без празнини.',
      danger: true,
      defaultNo: true,
      level: 'warning',
    });
    if (!ok) return;
    const r = await api.post<{ removed: number[]; summary: ProtocolSummary }>('/rows/delete', { rowIds: ids });
    store.remove(r.removed);
    setSummary(r.summary);
  };

  const openLedger = async (which: 'sales' | 'purchases') => {
    if (!state?.hasData) {
      await ui.info('Преглед', 'Няма заредени протоколи.');
      return;
    }
    const v = await api.get<LedgerView>('/ledger/' + which, { busy: 'Подготовка на дневника…' });
    setLedger(v);
  };

  const selectClient = async (id: number) => {
    const s = await api.post<ProtocolsState>('/client/select', { clientId: id }, { busy: 'Смяна на клиента…' });
    applyState(s, { resetSort: true });
  };

  const afterImport = useCallback(
    (r: { result: { missingEik: number }; state: ProtocolsState }) => {
      applyState(r.state, { resetSort: true, clearSearch: true });
      gridRef.current?.scrollToTop();
      setDialog(null);
    },
    [applyState],
  );

  const refresh = async () => {
    gv.resetView();
    await load();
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
  const cellBackground = useCallback((row: GridRow, col: GridColumn): string | undefined => {
    const corrected = row.cellTint?.[col.key];
    if (corrected) return corrected;
    const st = row.x?.state;
    if (st === 'excluded') return 'var(--surface-3)';
    if (st === 'invalid') return 'var(--danger-soft)';
    if (st === 'accBefore') return 'var(--warn-soft)';
    return row.tint ?? undefined;
  }, []);

  const cellExtraClass = useCallback((row: GridRow): string | undefined => {
    const st = row.x?.state;
    if (st === 'excluded') return 'pr-struck';
    if (st === 'invalid') return 'pr-bad';
    if (st === 'accBefore') return 'pr-late';
    return undefined;
  }, []);

  const hasData = !!state?.hasData;
  const client = state?.client ?? null;
  const missing = summary?.missingEik ?? 0;
  const version = client?.outputVersion ?? 2;

  return (
    <div className="ws">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-protocols)' }} />
            Протоколи за самоначисляване на ДДС
          </h1>
          <div className="sub">
            Протокол по чл.117 ЗДДС — един ред в дневник продажби и един в дневник покупки
            {state?.templateName ? ` · Импорт: „${state.templateName}“` : ''}
            {hasData ? ` · ${summary?.rowCount ?? 0} реда` : ''}
          </div>
        </div>
        <span className="pr-version" title="Версия на изходния файл — сменя се от Настройки → Документ и номерация">
          BMScety V{version}.0
        </span>
        <button className="btn ghost sm" onClick={() => setDialog('shortcuts')} title="Клавишни комбинации (F1)">
          <HelpCircle /> Клавиши
        </button>
      </div>

      <div className="pr-top">
        <div className="pr-top-main">
          <div className="ribbon">
            <div className="rgroup">
              <div className="ritems">
                <select
                  className="select"
                  style={{ width: 250 }}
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
                <button className="btn" onClick={() => setDialog('settings')} title="Настройки на клиента">
                  <Settings /> Настройки
                </button>
                <button className="btn" onClick={() => setDialog('columns')} title="Видими колони и подредба">
                  <Columns3 /> Колони
                </button>
              </div>
              <div className="rlabel">Клиент</div>
            </div>

            <div className="rgroup">
              <div className="ritems">
                <button className="btn info" onClick={() => setDialog('import')}>
                  <FileUp /> Импорт от Excel
                </button>
                <button className="btn" onClick={() => void openLedger('sales')} title="Дневник продажби — преглед (Приложение № 10)">
                  <BookOpenCheck /> Дневник продажби
                </button>
                <button className="btn" onClick={() => void openLedger('purchases')} title="Дневник покупки — преглед (Приложение № 11)">
                  <BookOpenCheck /> Дневник покупки
                </button>
              </div>
              <div className="rlabel">Импорт и прегледи</div>
            </div>

            <div className="rgroup">
              <div className="ritems">
                <div className="search">
                  <Search />
                  <input
                    ref={searchRef}
                    className="input"
                    style={{ width: 200 }}
                    placeholder="Търсене (Ctrl+F)"
                    value={gv.searchText}
                    onChange={(e) => gv.setSearchText(e.target.value)}
                    title="№ на протокола, доставчик, ДДС №, ЕИК, № документ, основание, коментар"
                  />
                </div>
                <button className="btn icon" title="Върни последната промяна (Ctrl+Z)" disabled={!summary?.undoCount} onClick={() => void undo()}>
                  <Undo2 />
                </button>
              </div>
              <div className="rlabel">Търсене и връщане</div>
            </div>
          </div>

          <div className="pr-band">
            <div className="pr-band-title">
              <ListOrdered /> Номерация и дати
            </div>
            <div className="pr-band-items">
            <div className="setter">
              <span className="slabel">Последен използван №</span>
              <input
                className="input sm mono"
                style={{ width: 130 }}
                value={lastNo}
                disabled={!client}
                onChange={(e) => onLastNoChange(e.target.value)}
                title="Номерът, който вече е използван в Счетоводство+. Номерът на протокола е винаги 10-цифрен."
              />
              <span className="muted">{summary?.nextNo ?? ''}</span>
              <button className="btn sm" disabled={!client} onClick={() => void renumber()}>
                Преномерирай
              </button>
            </div>
            <div className="setter">
              <label className="check">
                <input type="checkbox" checked={client?.protocolDateFromDoc ?? true} disabled={!client} onChange={(e) => void setProtocolFromDoc(e.target.checked)} />
                Дата на протокола = документа
              </label>
              <DateInput
                className="input sm"
                value={protoDate}
                disabled={client?.protocolDateFromDoc ?? true}
                onChange={(v) => {
                  setProtoDate(v);
                  if (v) pushUi({ protocolDate: v });
                }}
                ariaLabel="Дата на протокола"
              />
            </div>
            <div className="setter">
              <label className="check">
                <input
                  type="checkbox"
                  checked={accFromDoc}
                  onChange={(e) => {
                    setAccFromDoc(e.target.checked);
                    pushUi({ accountingFromDoc: e.target.checked });
                  }}
                />
                Счетоводна дата = документа
              </label>
              <DateInput
                className="input sm"
                value={accDate}
                disabled={accFromDoc}
                onChange={(v) => {
                  setAccDate(v);
                  if (v) pushUi({ accountingDate: v });
                }}
                ariaLabel="Счетоводна дата"
              />
            </div>
            <div className="setter">
              <button className="btn sm" disabled={!hasData} onClick={() => void applyDates()} title="Презаписва датите на всички протоколи и преномерира">
                <CalendarDays /> Приложи датите към всички
              </button>
            </div>
            </div>
          </div>

          <div className="pr-band">
            <button className="pr-band-title" onClick={() => setSettersOpen((o) => !o)} title={settersOpen ? 'Скрий масовите настройки (Ctrl+Q / Ctrl+F1)' : 'Покажи масовите настройки (Ctrl+Q / Ctrl+F1)'}>
              <SlidersHorizontal /> Масови настройки {settersOpen ? <ChevronUp /> : <ChevronDown />}
            </button>
            {!settersOpen ? (
              <div className="pr-band-items collapsed">Скрити — щракнете заглавието или Ctrl+Q.</div>
            ) : (
            <div className="pr-band-items">
              <div className="setter pr-scope" title="Отметнато — само маркираните редове. Без отметка — всички редове (при активен филтър / търсене — всички показани).">
                <label className="check">
                  <input type="checkbox" checked={scopeSelected} onChange={(e) => setScopeSelected(e.target.checked)} />
                  Само избраните
                </label>
                <span className="muted">{scopeInfo}</span>
              </div>
              <div className="setter">
                <span className="slabel">Маркер</span>
                <input
                  className="input sm"
                  style={{ width: 120 }}
                  list="pr-markers"
                  value={markerText}
                  onChange={(e) => setMarkerText(e.target.value)}
                  placeholder="напр. USL"
                  title="Маркерът прикачва целия ред от „Основания и маркери“. Празно поле изчиства маркера."
                />
                <datalist id="pr-markers">
                  {(state?.markers ?? []).map((m) => (
                    <option key={m} value={m} />
                  ))}
                </datalist>
                <button className="btn sm" onClick={() => void runSetter('/set/marker', { text: markerText })}>
                  Задай маркер
                </button>
              </div>
              <div className="setter">
                <span className="slabel">Данъчен кредит</span>
                <select className="select sm" style={{ width: 210 }} value={creditPick} onChange={(e) => setCreditPick(e.target.value)}>
                  {(state?.creditCaptions ?? []).map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
                <button className="btn sm" onClick={() => void runSetter('/set/credit', { text: creditPick })}>
                  Задай кредит
                </button>
              </div>
              <div className="setter">
                <span className="slabel">Счетоводна папка</span>
                <input
                  className={`input sm ${folderText.trim() === '0' ? 'warn-tint' : ''}`}
                  style={{ width: 56 }}
                  value={folderText}
                  onChange={(e) => setFolderText(e.target.value.replace(/[^0-9.,]/g, ''))}
                />
                <button className="btn sm" onClick={() => void runSetter('/set/folder', { text: folderText })}>
                  Задай папка
                </button>
              </div>
              <div className="setter">
                <span className="slabel">Ставка</span>
                <select className="select sm" style={{ width: 74 }} value={ratePick} onChange={(e) => setRatePick(e.target.value)}>
                  {(state?.vatRateCaptions ?? []).map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
                <button className="btn sm" onClick={() => void runSetter('/set/vatrate', { text: ratePick })}>
                  Задай %
                </button>
              </div>
              <div className="setter" title="Българските контрагенти се импортират и се виждат винаги; това решава само дали влизат във ФАЙЛА.">
                <label className="check">
                  <input type="checkbox" checked={client?.skipBulgarian ?? true} disabled={!client} onChange={(e) => void setSkipBulgarian(e.target.checked)} />
                  Не извеждай български контрагенти във файла
                </label>
              </div>
            </div>
            )}
          </div>
        </div>

        <div className="pr-actions">
          <div className="pr-actions-title">Действия</div>
          <button
            className="btn primary pr-generate"
            disabled={!summary?.canGenerate}
            onClick={() => void generate()}
            title={summary?.canGenerate ? 'Генерирай файла за Счетоводство+' : 'Няма протоколи с дата — няма какво да се генерира'}
          >
            <FileText /> Генерирай файл
          </button>
          <div className="pr-slot">
            {missing > 0 && (
              <button className="btn warn" onClick={() => setDialog('missingEik')} title="Временна таблица — редове без ЕИК и без ДДС №">
                <UserX /> Редове без ЕИК ({missing})
              </button>
            )}
          </div>
          <div className="pr-sep" />
          <button className="btn danger" disabled={!hasData} onClick={() => void deleteSelected()} title="Изтрива маркираните редове (не следва „Само избраните“)">
            <Trash2 /> Изтрий избраните
          </button>
        </div>
      </div>

      {(summary?.unclassified ?? 0) > 0 && (
        <div className="ws-banner warn">
          <AlertTriangle /> {summary?.unclassified} протокола за файла са без основание — маркерът им не съвпада с „Основания и маркери“. Генерирането ще бъде
          отказано, докато не им зададете маркер (колоните „Маркер“ / „Основание“ са в червено).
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
          cellBackground={cellBackground}
          cellExtraClass={cellExtraClass}
          onEdit={onEdit}
          onSelectionChange={setSelInfo}
          storageKey="protocols"
          widthFor={(c) => WIDTHS[c.key]}
          emptyText={
            hasData ? (
              'Няма редове, които да отговарят на търсенето / филтрите.'
            ) : (
              <span>
                Няма заредени протоколи. Натиснете <b>Импорт от Excel</b> и посочете файла с документите за самоначисляване.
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
        ) : hasData && summary ? (
          <span className={`st pr-status ${summary.statusBad ? 'bad' : 'ok'}`} title={summary.statusText}>
            {summary.statusBad ? <AlertTriangle /> : <CheckCircle2 />} {summary.statusText}
          </span>
        ) : (
          <span className="muted">Няма заредени протоколи.</span>
        )}
        <div className="spacer" />
        {hasData && summary && (
          <span title="Редове, които ще влязат във файла">
            Във файла: {summary.included}
            {summary.droppedBg > 0 ? ` · БГ (не влизат): ${summary.droppedBg}` : ''}
          </span>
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
        {summary?.undoCount ? <span className="muted">Ctrl+Z: {summary.undoNext}</span> : null}
      </div>

      {dialog === 'import' && (
        <DynamicImportDialog<{ result: { missingEik: number }; state: ProtocolsState }>
          module="protocols"
          title="Динамичен импорт — Протоколи"
          intro={
            <Callout kind="info">
              Файлът съдържа ДОКУМЕНТИТЕ, които се самоначисляват (фактурите на доставчика), а не протоколи. № и дата на протокола се създават тук — от
              „Последен използван №“ и от датата на документа или една дата за пакета. Свържете поне една от сумите — „Обща сума по документа“, „Без
              ДДС“ или „ДДС по документа“; данъкът по протокола се изчислява по ставката.
            </Callout>
          }
          onClose={() => setDialog(null)}
          onImported={afterImport}
        />
      )}
      {dialog === 'addClient' && (
        <AddProtocolClientDialog
          onClose={() => setDialog(null)}
          onCreated={(s) => {
            applyState(s, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'settings' && (
        <ProtocolSettingsDialog
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s, { resetSort: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'columns' && (
        <ColumnSettingsDialog
          module="protocols"
          onClose={() => setDialog(null)}
          onSaved={(s) => {
            applyState(s as ProtocolsState, { resetSort: true, keepFolder: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'missingEik' && (
        <ProtocolMissingEikDialog
          onClose={(s) => {
            if (s) applyState(s, { keepFolder: true });
            setDialog(null);
          }}
        />
      )}
      {dialog === 'shortcuts' && <ProtocolShortcutsDialog onClose={() => setDialog(null)} />}
      {ledger && (
        <LedgerDialog
          view={ledger}
          onClose={() => setLedger(null)}
          footerExtra={
            typeof ledger.extra?.sdMap === 'string' ? (
              <span className="mono small" style={{ color: 'var(--text-2)', marginRight: 8 }}>
                {ledger.extra.sdMap as string}
              </span>
            ) : null
          }
        />
      )}
    </div>
  );
}

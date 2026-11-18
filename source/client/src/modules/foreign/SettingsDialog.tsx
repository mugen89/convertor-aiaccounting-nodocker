import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { FileCog, Plus, Trash2 } from 'lucide-react';
import { DocTypesDialog } from '@/components/DocTypesDialog';
import { DataGrid, type GridHandle } from '@/components/grid/DataGrid';
import type { CellWrite, EditOp, GridColumn, GridRow } from '@/components/grid/types';
import { Callout, Field, LockToggle, Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { foreignApi, type ForeignState } from './types';
import { applyWrites, checkCol, comboCol, keyed, nextKey, roCol, textCol, toRows, type Keyed, type LocalColumn } from './localGrid';

// ===== wire shapes (ForeignSettingsDto) =====

interface Payment {
  id: number;
  name: string;
  hasSecondStatement: boolean;
  mainOperationCode: string;
  mainOperationName: string;
  expenseAccount: string;
  expenseSubAccount: string;
  payableAccount: string;
  payableSubAccount: string;
  cashAccount: string;
  cashSubAccount: string;
  cashOperationCode: string;
  cashOperationName: string;
  keywords: string;
  exactMatch: boolean;
}

interface Treatment {
  id: number;
  label: string;
  isVisible: boolean;
  isDefault: boolean;
  ddsVid: string;
  diaryIndex: number;
  k8a: string;
}

interface Supplier {
  id: number;
  supplierKey: string;
  supplierName: string;
  treatmentId: number;
}

interface Ground {
  id: number;
  seedId: number;
  marker: string;
  operationCode: string;
  ledgerNameSales: string;
  ledgerNamePurchases: string;
  salesDiaryKey: string;
  purchaseTreatmentId: number;
  r: number;
  g: number;
  b: number;
  verified: boolean;
}

interface Settings {
  id: number;
  name: string;
  eik: string;
  vat: string;
  folderText: string;
  emitPurchases: boolean;
  emitProtocols: boolean;
  archiveOnGenerate: boolean;
  payments: Payment[];
  treatments: Treatment[];
  suppliers: Supplier[];
  includeQuantities: boolean;
  equalizeRow2: boolean;
  accountingDateEqualsDocDate: boolean;
  treatmentLocked: boolean;
  inferTreatmentFromAmounts: boolean;
  foreignHeaderOnly: boolean;
  grounds: Ground[];
  taxDebitAccount: string;
  taxCreditAccount: string;
  noCreditDebitAccount: string;
  commentPrefix: string;
  commentIncludeDate: boolean;
  vatRateText: string;
  outputVersion: number;
  autoAdvanceNumbering: boolean;
}

interface SettingsReply {
  settings: Settings;
  diaryChoices: { value: string; text: string }[];
  groundTreatments: { value: number; text: string }[];
  supplierTreatments: { value: number; text: string }[];
  defaultTreatmentId: number;
  groundDefaults: { operationCode: string; ledgerName: string };
  lastExportFolder: string;
  clientCount: number;
}

type TabKey = 'identity' | 'payments' | 'grounds' | 'module' | 'treatments' | 'suppliers' | 'prefs' | 'document';
type Group = 'module' | 'purchases' | 'protocols';

// ForeignClientSettingsForm.AdoptPages — the four everyday tabs first, in the
// order a month's work touches them, then the set-up-once rest. The colour
// says whose settings a tab edits.
const TABS: { key: TabKey; label: string; group: Group }[] = [
  { key: 'identity', label: 'Клиент', group: 'module' },
  { key: 'payments', label: 'Разходи · Плащания', group: 'purchases' },
  { key: 'grounds', label: 'Протоколи · Основания', group: 'protocols' },
  { key: 'module', label: 'Файлове и архив', group: 'module' },
  { key: 'treatments', label: 'Разходи · ДДС третирания', group: 'purchases' },
  { key: 'suppliers', label: 'Разходи · По доставчик', group: 'purchases' },
  { key: 'prefs', label: 'Разходи · Изход', group: 'purchases' },
  { key: 'document', label: 'Протоколи · Документ', group: 'protocols' },
];

const OP_MAX = 30;

export function SettingsDialog({ onClose, onSaved }: { onClose: () => void; onSaved: (s: ForeignState) => void }) {
  const [meta, setMeta] = useState<SettingsReply | null>(null);
  const [s, setS] = useState<Settings | null>(null);
  const [tab, setTab] = useState<TabKey>('identity');
  // Номенклатура документи — the account's list, opened over these settings
  const [docTypes, setDocTypes] = useState(false);
  const [payments, setPayments] = useState<(Payment & Keyed)[]>([]);
  const [treatments, setTreatments] = useState<(Treatment & Keyed)[]>([]);
  const [suppliers, setSuppliers] = useState<(Supplier & Keyed)[]>([]);
  const [grounds, setGrounds] = useState<(Ground & Keyed)[]>([]);
  const [deleteLocked, setDeleteLocked] = useState(true);
  const payGrid = useRef<GridHandle>(null);
  const supGrid = useRef<GridHandle>(null);
  const groundGrid = useRef<GridHandle>(null);

  useEffect(() => {
    void foreignApi.get<SettingsReply>('/client/settings').then((r) => {
      setMeta(r);
      setS(r.settings);
      setPayments(keyed(r.settings.payments));
      setTreatments(keyed(r.settings.treatments));
      setSuppliers(keyed(r.settings.suppliers));
      setGrounds(keyed(r.settings.grounds));
    });
  }, []);

  const patch = (p: Partial<Settings>) => setS((x) => (x ? { ...x, ...p } : x));

  // ===== payments (PurchaseClientSettingsForm.SetupPaymentsGridColumns) =====
  const payCols = useMemo<LocalColumn<Payment & Keyed>[]>(() => {
    const t = (key: keyof Payment, header: string, width: number, max?: number) =>
      textCol<Payment & Keyed>(key, header, width, (i) => i[key] as string, (i, v) => ({ ...i, [key]: v }), { maxLength: max });
    return [
      roCol<Payment & Keyed>('id', 'ID', 50, (i) => (i.id ? String(i.id) : ''), 'right'),
      t('name', 'Начин на плащане', 200),
      checkCol<Payment & Keyed>('hasSecondStatement', 'Второ пл.', 70, (i) => i.hasSecondStatement, (i, v) => ({ ...i, hasSecondStatement: v })),
      t('mainOperationCode', 'Код на счет. операция', 110),
      t('mainOperationName', 'Име на счет. операция', 160, OP_MAX),
      t('expenseAccount', 'Дебит с-ка', 88),
      t('expenseSubAccount', 'Дефиниция на сметка', 115),
      t('payableAccount', 'Кредит с-ка', 88),
      t('payableSubAccount', 'Кредит под-с-ка', 100),
      t('cashAccount', 'Каса с-ка', 82),
      t('cashSubAccount', 'Каса под-с-ка', 100),
      t('cashOperationCode', '2-ра статия Код Операция', 120),
      t('cashOperationName', '2-ра статия Име Операция', 160, OP_MAX),
    ];
  }, []);
  const OPERATION_KEYS = useMemo(() => new Set(['mainOperationCode', 'mainOperationName', 'cashOperationCode', 'cashOperationName']), []);

  // ===== treatments (LoadTreatmentsTab) =====
  const treatCols = useMemo<LocalColumn<Treatment & Keyed>[]>(
    () => [
      textCol<Treatment & Keyed>('label', 'Наименование (ключ при импорт)', 260, (i) => i.label, (i, v) => ({ ...i, label: v })),
      checkCol<Treatment & Keyed>('isVisible', 'Видимо', 70, (i) => i.isVisible, (i, v) => ({ ...i, isVisible: v })),
      checkCol<Treatment & Keyed>('isDefault', 'По подр.', 70, (i) => i.isDefault, (i, v) => ({ ...i, isDefault: v })),
      roCol<Treatment & Keyed>('ddsVid', 'ДДС вид', 70, (i) => i.ddsVid, 'center'),
      roCol<Treatment & Keyed>('diaryIndex', 'STTV', 60, (i) => String(i.diaryIndex), 'center'),
      roCol<Treatment & Keyed>('k8a', 'K8a', 60, (i) => i.k8a, 'center'),
    ],
    [],
  );

  // ===== suppliers (LoadSuppliersTab) =====
  const supCols = useMemo<LocalColumn<Supplier & Keyed>[]>(
    () => [
      textCol<Supplier & Keyed>('supplierKey', 'ЕИК / ДДС №', 200, (i) => i.supplierKey, (i, v) => ({ ...i, supplierKey: v })),
      textCol<Supplier & Keyed>('supplierName', 'Доставчик (за информация)', 320, (i) => i.supplierName, (i, v) => ({ ...i, supplierName: v })),
      comboCol<Supplier & Keyed, number>('treatmentId', 'ДДС третиране', 260, meta?.supplierTreatments ?? [], (i) => i.treatmentId, (i, v) => ({ ...i, treatmentId: v })),
    ],
    [meta],
  );

  // ===== основания и маркери (ProtocolClientSettingsForm.BindGrounds) =====
  const groundCols = useMemo<LocalColumn<Ground & Keyed>[]>(
    () => [
      textCol<Ground & Keyed>('marker', 'Маркер', 110, (i) => i.marker, (i, v) => ({ ...i, marker: v })),
      textCol<Ground & Keyed>('operationCode', 'Код операция', 100, (i) => i.operationCode, (i, v) => ({ ...i, operationCode: v }), { maxLength: 3, truncatePaste: true }),
      textCol<Ground & Keyed>('ledgerNameSales', 'Основание дн. продажби', 215, (i) => i.ledgerNameSales, (i, v) => ({ ...i, ledgerNameSales: v }), { maxLength: OP_MAX, truncatePaste: true }),
      textCol<Ground & Keyed>('ledgerNamePurchases', 'Основание дн. покупки', 215, (i) => i.ledgerNamePurchases, (i, v) => ({ ...i, ledgerNamePurchases: v }), { maxLength: OP_MAX, truncatePaste: true }),
      comboCol<Ground & Keyed, string>('salesDiaryKey', 'Дневник продажби', 200, meta?.diaryChoices ?? [], (i) => i.salesDiaryKey ?? '', (i, v) => ({ ...i, salesDiaryKey: v })),
      comboCol<Ground & Keyed, number>('purchaseTreatmentId', 'Дневник покупки (ДДС третиране)', 250, meta?.groundTreatments ?? [], (i) => i.purchaseTreatmentId, (i, v) => ({ ...i, purchaseTreatmentId: v })),
    ],
    [meta],
  );

  if (!s || !meta) return null;

  // ===== grid edit handlers =====
  const report = (written: number, refused: number) => {
    if (refused > 0) ui.toast(`Записани ${written} · отхвърлени ${refused} (невалидна стойност)`, 'warn');
  };

  const onPayEdit = (writes: CellWrite[], op: EditOp) => {
    const r = applyWrites(payments, payCols, writes, op);
    setPayments(r.items);
    report(r.written, r.refused);
  };

  // Exactly one default; a default must also be visible
  // (gridTreatments_CellValueChanged).
  const onTreatEdit = (writes: CellWrite[], op: EditOp) => {
    const r = applyWrites(treatments, treatCols, writes, op, (all, changed, key) =>
      key === 'isDefault' && changed.isDefault
        ? all.map((t) => (t._k === changed._k ? { ...t, isVisible: true } : { ...t, isDefault: false }))
        : all,
    );
    setTreatments(r.items);
    report(r.written, r.refused);
  };

  const onSupEdit = (writes: CellWrite[], op: EditOp) => {
    const r = applyWrites(suppliers, supCols, writes, op);
    setSuppliers(r.items);
    report(r.written, r.refused);
  };

  const onGroundEdit = (writes: CellWrite[], op: EditOp) => {
    const r = applyWrites(grounds, groundCols, writes, op);
    setGrounds(r.items);
    report(r.written, r.refused);
  };

  // ===== add / delete rows =====
  const addPayment = () =>
    setPayments((p) => [
      ...p,
      {
        _k: nextKey(), id: 0, name: 'НОВО', hasSecondStatement: false, mainOperationCode: '', mainOperationName: '',
        expenseAccount: '', expenseSubAccount: '', payableAccount: '401', payableSubAccount: '', cashAccount: '',
        cashSubAccount: '', cashOperationCode: '', cashOperationName: '', keywords: '', exactMatch: false,
      },
    ]);

  const deletePayments = async () => {
    const ids = new Set(payGrid.current?.selectedRowIds() ?? []);
    const doomed = payments.filter((p) => ids.has(p._k));
    if (!doomed.length) return;
    const what = doomed.length === 1 ? `плащането „${doomed[0].name}“` : `${doomed.length} плащания`;
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text: `Да се изтрие ли ${what}?\n\nПромяната се записва в базата при натискане на „Запази“.`,
      danger: true,
      defaultNo: true,
    });
    if (ok) setPayments((p) => p.filter((x) => !ids.has(x._k)));
  };

  // A new row starts on the client's default treatment.
  const addSupplier = () =>
    setSuppliers((x) => [...x, { _k: nextKey(), id: 0, supplierKey: '', supplierName: '', treatmentId: meta.defaultTreatmentId }]);

  const deleteSuppliers = async () => {
    const ids = new Set(supGrid.current?.selectedRowIds() ?? []);
    if (!ids.size || !suppliers.some((x) => ids.has(x._k))) {
      await ui.info('Настройки', 'Изберете ред за изтриване.');
      return;
    }
    setSuppliers((x) => x.filter((r) => !ids.has(r._k)));
  };

  // „Добави основание" — a rule-set with a marker already filled in
  // (МАРКЕР1, МАРКЕР2 …), so it is usable the moment it exists.
  const addGround = () => {
    let marker = '';
    for (let n = 1; n < 1000; n++) {
      const candidate = 'МАРКЕР' + n;
      if (!grounds.some((g) => (g.marker ?? '').trim().toUpperCase() === candidate)) {
        marker = candidate;
        break;
      }
    }
    setGrounds((x) => [
      ...x,
      {
        _k: nextKey(), id: 0, seedId: 0, marker, salesDiaryKey: '', purchaseTreatmentId: 0,
        operationCode: meta.groundDefaults.operationCode, ledgerNameSales: meta.groundDefaults.ledgerName,
        ledgerNamePurchases: meta.groundDefaults.ledgerName, r: 255, g: 255, b: 255, verified: false,
      },
    ]);
  };

  const deleteGrounds = async () => {
    const ids = new Set(groundGrid.current?.selectedRowIds() ?? []);
    const doomed = grounds.filter((g) => ids.has(g._k));
    if (!doomed.length) return;
    const ok = await ui.confirm({ title: 'Потвърждение', text: `Да се изтрият ли ${doomed.length} реда?`, danger: true, defaultNo: true });
    if (ok) setGrounds((x) => x.filter((g) => !ids.has(g._k)));
  };

  // ===== delete the client (identity tab) =====
  const deleteClient = async () => {
    if (meta.clientCount <= 1) {
      await ui.warn('Изтриване', 'Трябва да остане поне един клиент.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text:
        `Да се изтрие ли клиентът „${s.name}“ заедно с всичките му настройки?\n\n` +
        '⚠ Изтрива се и ЦЕЛИЯТ му архив от генерирания — заедно с данните за печат на протоколите. ' +
        'Записаните .txt файлове на диска не се засягат.',
      danger: true,
      defaultNo: true,
      level: 'warning',
    });
    if (!ok) return;
    try {
      const st = await foreignApi.post<ForeignState>('/client/delete', {}, { busy: 'Изтриване…' });
      onSaved(st);
    } catch {
      /* shown */
    }
  };

  // ===== save (btnOk_Click) =====
  const save = async () => {
    const strip = <T extends Keyed>(list: T[]) => list.map(({ _k, ...rest }) => rest);
    const dto = {
      ...s,
      payments: strip(payments),
      treatments: strip(treatments),
      suppliers: strip(suppliers),
      grounds: strip(grounds),
    };
    try {
      const st = await foreignApi.put<ForeignState>('/client/settings', dto, { busy: 'Запис на настройките…' });
      onSaved(st);
    } catch {
      /* the message is shown — the dialog stays open */
    }
  };

  const grid = (
    ref: React.RefObject<GridHandle>,
    cols: LocalColumn<any>[],
    rows: GridRow[],
    onEdit: (w: CellWrite[], op: EditOp) => void,
    storageKey: string,
    tint?: (row: GridRow, col: GridColumn) => string | undefined,
  ) => (
    <DataGrid
      ref={ref}
      columns={cols.map((c) => c.col)}
      rows={rows}
      onEdit={(w, op) => onEdit(w, op)}
      cellBackground={tint}
      storageKey={storageKey}
      emptyText="Няма редове."
    />
  );

  const active = TABS.find((t) => t.key === tab)!;

  let body: ReactNode = null;
  switch (tab) {
    case 'identity':
      body = (
        <div className="fs-page narrow">
          <div className="fs-form">
            <Field label="Име (етикет):">
              <input className="input" value={s.name ?? ''} onChange={(e) => patch({ name: e.target.value })} />
            </Field>
            <Field label="ЕИК:">
              <input className="input mono" value={s.eik ?? ''} onChange={(e) => patch({ eik: e.target.value })} />
            </Field>
            <Field label="ДДС №:">
              <input className="input mono" value={s.vat ?? ''} onChange={(e) => patch({ vat: e.target.value })} />
            </Field>
            <Field label="Счетоводна папка:">
              <input className="input" style={{ width: 110 }} value={s.folderText ?? ''} onChange={(e) => patch({ folderText: e.target.value.replace(/[^0-9.,]/g, '') })} />
            </Field>
          </div>
          <div className="muted small fs-hint">
            Тези данни се записват в ДВАТА изходни файла — ЕИК-ът става BULSTAT реда, а папката отива в ред 1 и на разхода, и на протокола.
            Затова се въвеждат само тук, веднъж: другите раздели описват само как се осчетоводява, не кой е клиентът.
          </div>
          <div className="fs-danger">
            <div className="row" style={{ gap: 10 }}>
              <LockToggle locked={deleteLocked} onChange={setDeleteLocked} label="Заключено изтриване на клиента" />
            </div>
            <div className={`small ${deleteLocked ? 'muted' : 'danger-text'}`}>
              {deleteLocked ? 'Отключете, за да изтриете клиента.' : 'Ще бъде изтрит: ' + s.name}
            </div>
            <button className="btn danger" disabled={deleteLocked} onClick={() => void deleteClient()}>
              <Trash2 /> Изтрий клиента и архива му
            </button>
          </div>
        </div>
      );
      break;

    case 'payments':
      body = (
        <div className="fs-page fill">
          <div className="muted small fs-hint">
            Редът от импорта се разпознава ЕДНО КЪМ ЕДНО по „Начин на плащане“ — текстът на плащането трябва да СЪВПАДА точно (без значение малки/главни букви).
            Различен изпис = нов ред тук („Добави ред“).
            <br />
            ВНИМАНИЕ — посоката е обратна на приходите: „Дебит с-ка“ е разходната/стоковата сметка (601, 602, 304…), „Кредит с-ка“ е сметката на доставчика (401).
            „Второ пл.“ включва втора статия Дт доставчик / Кт каса.
          </div>
          <div className="fs-grid">
            {grid(payGrid, payCols, toRows(payments, payCols), onPayEdit, 'foreign.set.payments', (_r, col) =>
              OPERATION_KEYS.has(col.key) ? 'var(--accent-soft)' : undefined,
            )}
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button className="btn" onClick={addPayment}>
              <Plus /> Добави ред
            </button>
            <button className="btn danger" onClick={() => void deletePayments()}>
              <Trash2 /> Изтрий реда
            </button>
          </div>
        </div>
      );
      break;

    case 'grounds':
      body = (
        <div className="fs-page fill">
          <div className="muted small fs-hint">
            Един ред = едно пълно правило. Разпознаваме „Маркер“ от вашия файл и закачаме целия ред. Маркерите са примерни — сменете ги с вашите кодове.
            Ctrl+C / Ctrl+V работят като в Excel. Ред, оцветен в жълто, още не е потвърден срещу приет от Счетоводство+ файл.
          </div>
          <div className="fs-grid">
            {grid(groundGrid, groundCols, toRows(grounds, groundCols), onGroundEdit, 'foreign.set.grounds', (row) => {
              const g = grounds.find((x) => x._k === row.id);
              return g && !g.verified ? 'var(--warn-soft)' : undefined;
            })}
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button className="btn" onClick={addGround}>
              <Plus /> Добави основание
            </button>
            <button className="btn danger" onClick={() => void deleteGrounds()}>
              <Trash2 /> Изтрий избраните
            </button>
          </div>
        </div>
      );
      break;

    case 'module':
      body = (
        <div className="fs-page narrow">
          <fieldset className="fgroup">
            <legend>Кои файлове се генерират</legend>
            <label className="check">
              <input type="checkbox" checked={s.emitPurchases} onChange={(e) => patch({ emitPurchases: e.target.checked })} /> Файл РАЗХОДИ
            </label>
            <label className="check">
              <input type="checkbox" checked={s.emitProtocols} onChange={(e) => patch({ emitProtocols: e.target.checked })} /> Файл ПРОТОКОЛИ
            </label>
            <div className="muted small">
              И двата са включени по подразбиране — това е причината модулът да съществува. Изключването на единия е за рядкото повторно генериране само
              на другата половина.
            </div>
          </fieldset>
          <fieldset className="fgroup">
            <legend>Архив</legend>
            <label className="check">
              <input type="checkbox" checked={s.archiveOnGenerate} onChange={(e) => patch({ archiveOnGenerate: e.target.checked })} /> Записвай всяко
              генериране в архива
            </label>
            <div className="small warn-text">
              ⚠ Архивът е ЕДИНСТВЕНИЯТ източник на PDF протоколите. Изключен, данните за печат се губят безвъзвратно — изходните .txt файлове не ги
              съдържат в четим вид.
            </div>
          </fieldset>
          <Callout kind="info">
            В уеб версията двата файла се изтеглят от браузъра (в папката за изтегляния), под имената, които им дава и настолното приложение.
          </Callout>
        </div>
      );
      break;

    case 'treatments':
      body = (
        <div className="fs-page fill">
          <div className="muted small fs-hint">
            Тези стойности определят Дневник Покупки автоматично — не се избират при всеки експорт. „По подразбиране“ се прилага на всеки импортиран ред
            (само едно може да е отметнато). „Наименование“ е и ключът, по който се разпознава колона „ДДС третиране“ във файла — преименувайте го, за да
            съвпада с текста на клиента. Колоните ДДС вид / STTV / K8a са само за информация — идват от нормативната логика.
          </div>
          <div className="fs-grid">{grid({ current: null }, treatCols, toRows(treatments, treatCols), onTreatEdit, 'foreign.set.treatments')}</div>
        </div>
      );
      break;

    case 'suppliers':
      body = (
        <div className="fs-page fill">
          <div className="muted small fs-hint">
            При импорт всеки ред се търси тук по ЕИК, а ако няма — по ДДС №. Намереният доставчик получава третирането оттук; останалите — третирането по
            подразбиране. Ключът се сравнява без интервали и тирета — „123456789“, „BG123456789“ и „US EIN 12-3456789“ работят еднакво добре.
          </div>
          <div className="fs-grid">{grid(supGrid, supCols, toRows(suppliers, supCols), onSupEdit, 'foreign.set.suppliers')}</div>
          <div className="row" style={{ gap: 8 }}>
            <button className="btn" onClick={addSupplier}>
              <Plus /> Добави ред
            </button>
            <button className="btn danger" onClick={() => void deleteSuppliers()}>
              <Trash2 /> Изтрий реда
            </button>
          </div>
        </div>
      );
      break;

    case 'prefs':
      body = (
        <div className="fs-page narrow">
          <div className="muted small fs-hint">Настройки, които влияят на генерирания файл.</div>
          <div className="col" style={{ gap: 10 }}>
            <label className="check">
              <input type="checkbox" checked={s.includeQuantities} onChange={(e) => patch({ includeQuantities: e.target.checked })} />
              Количествени сметки — записва количества в статия 2 и в плащането в брой
            </label>
            <label className="check">
              <input type="checkbox" checked={s.equalizeRow2} onChange={(e) => patch({ equalizeRow2: e.target.checked })} />
              Изравняване на статия 2 — коригира закръгленията, за да съвпадат дебит и кредит
            </label>
            <label className="check">
              <input type="checkbox" checked={s.accountingDateEqualsDocDate} onChange={(e) => patch({ accountingDateEqualsDocDate: e.target.checked })} />
              Сч. дата = дата на документа (иначе се извежда от данъчния период)
            </label>
            <label className="check">
              <input type="checkbox" checked={s.treatmentLocked} onChange={(e) => patch({ treatmentLocked: e.target.checked })} />
              🔒 Заключено ДДС третиране в таблицата (предпазва от случайна промяна)
            </label>
            <label className="check">
              <input type="checkbox" checked={s.inferTreatmentFromAmounts} onChange={(e) => patch({ inferTreatmentFromAmounts: e.target.checked })} />
              Определяй ДДС третирането по сумите при импорт (ДДС = 20% → пълен · друг % → частичен · без ДДС → без кредит)
            </label>
            <label className="check">
              <input type="checkbox" checked={s.foreignHeaderOnly} onChange={(e) => patch({ foreignHeaderOnly: e.target.checked })} />
              Чужд контрагент → само статия 1 и 2 (ДДС-то се декларира с отделен протокол за самоначисляване)
            </label>
          </div>
        </div>
      );
      break;

    case 'document':
      body = (
        <div className="fs-page narrow">
          <fieldset className="fgroup">
            <legend>Счетоводни сметки (статия 2)</legend>
            <div className="fs-form">
              <Field label="Дт сметка (данъчен кредит):">
                <input className="input mono" style={{ width: 140 }} value={s.taxDebitAccount ?? ''} onChange={(e) => patch({ taxDebitAccount: e.target.value })} />
              </Field>
              <Field label="Кт сметка (начислен ДДС):">
                <input className="input mono" style={{ width: 140 }} value={s.taxCreditAccount ?? ''} onChange={(e) => patch({ taxCreditAccount: e.target.value })} />
              </Field>
              <Field label="Дт при без ДК (разход):">
                <input className="input mono" style={{ width: 140 }} value={s.noCreditDebitAccount ?? ''} onChange={(e) => patch({ noCreditDebitAccount: e.target.value })} />
              </Field>
            </div>
            <div className="muted small">Празно = ползва се сметката за данъчен кредит. Статия 2 се състои САМО от тези сметки.</div>
          </fieldset>
          <fieldset className="fgroup">
            <legend>Коментар и ставка</legend>
            <div className="fs-form">
              <Field label="Представка в коментара:">
                <input className="input" style={{ width: 160 }} value={s.commentPrefix ?? ''} onChange={(e) => patch({ commentPrefix: e.target.value })} />
              </Field>
              <Field label="Ставка по подразбиране %:">
                <input className="input" style={{ width: 90 }} value={s.vatRateText ?? ''} onChange={(e) => patch({ vatRateText: e.target.value })} />
              </Field>
            </div>
            <label className="check">
              <input type="checkbox" checked={s.commentIncludeDate} onChange={(e) => patch({ commentIncludeDate: e.target.checked })} /> Добавяй и датата на
              фактурата
            </label>
            <div className="muted small">Коментарът е единствената връзка към заместената фактура. Ставката се поправя и по ред.</div>
          </fieldset>
          <fieldset className="fgroup">
            <legend>Генериране</legend>
            <Field label="Версия на изходния файл:">
              <select className="select" style={{ width: 360 }} value={s.outputVersion} onChange={(e) => patch({ outputVersion: Number(e.target.value) })}>
                <option value={2}>V2.0 — както в приетия образец</option>
                <option value={3}>V3.0 — с поле за чл.163а (непробвано)</option>
              </select>
            </Field>
            <label className="check">
              <input type="checkbox" checked={s.autoAdvanceNumbering} onChange={(e) => patch({ autoAdvanceNumbering: e.target.checked })} /> Обновявай номера
              автоматично след генериране
            </label>
            <div className="muted small">
              Разликата е ЕДНА: V3.0 добавя поле за маркера по чл.163а в двата дневника и измества всички следващи колони с една позиция надясно. Статии 1, 2
              и STTV са еднакви. V2.0 е по подразбиране, защото това е единственият формат, за който имаме приет от Счетоводство+ файл. При основание по
              чл.163а изходът се превключва на V3.0 АВТОМАТИЧНО — маркерът няма къде да отиде във V2.0.
            </div>
          </fieldset>
        </div>
      );
      break;
  }

  return (
    <>
    <Modal
      title="Настройки на клиент (Чуждестранни документи)"
      sub={s.name}
      onClose={onClose}
      width="min(1460px, 97vw)"
      height="88vh"
      flush
      footer={
        <>
          <button className="btn" onClick={() => setDocTypes(true)} title="Видовете документи и кодовете им — общи за всички клиенти и конвертори">
            <FileCog /> Номенклатура документи
          </button>
          <span className="small muted">Промените влизат в сила при „Запази“ — двете половини се преизчисляват от новите настройки.</span>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void save()}>
            Запази
          </button>
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="fs-tabs" role="tablist">
        {TABS.map((t) => (
          <button key={t.key} role="tab" className={`fs-tab ${t.group} ${t.key === tab ? 'active' : ''}`} onClick={() => setTab(t.key)}>
            {t.label}
          </button>
        ))}
      </div>
      <div className={`fs-body ${active.group}`}>{body}</div>
    </Modal>
    {docTypes && <DocTypesDialog onClose={() => setDocTypes(false)} />}
    </>
  );
}

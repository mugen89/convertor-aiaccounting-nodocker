import { useEffect, useState } from 'react';
import { FileCog, Minus, Plus, Trash2 } from 'lucide-react';
import { DocTypesDialog } from '@/components/DocTypesDialog';
import { Callout, Field, LockToggle, Modal, Tabs } from '@/components/ui';
import { ui } from '@/lib/ui';
import { purchasesApi } from './api';
import type { PurchasesState } from './types';

interface Payment {
  id: number;
  name: string;
  hasSecondStatement: boolean;
  mainOperationCode: string | null;
  mainOperationName: string | null;
  expenseAccount: string | null;
  expenseSubAccount: string | null;
  payableAccount: string | null;
  payableSubAccount: string | null;
  cashAccount: string | null;
  cashSubAccount: string | null;
  cashOperationCode: string | null;
  cashOperationName: string | null;
  keywords: string | null;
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
  supplierKey: string;
  supplierName: string;
  treatmentId: number;
}

interface Prefs {
  includeQuantities: boolean;
  equalizeRow2: boolean;
  accountingDateEqualsDocDate: boolean;
  treatmentLocked: boolean;
  inferTreatmentFromAmounts: boolean;
  foreignHeaderOnly: boolean;
}

interface Settings {
  id: number;
  name: string;
  eik: string;
  folderText: string;
  payments: Payment[];
  treatments: Treatment[];
  suppliers: Supplier[];
  prefs: Prefs;
}

interface SettingsReply {
  settings: Settings;
  copySources: { id: number; name: string }[];
  defaultTreatmentId: number;
  canDelete: boolean;
}

const OP_MAX = 30;

// Column set, order and the 30-char guard are those of the sales settings form,
// so the two grids stay recognisable — but the DIRECTION is the purchases one:
// „Дебит с-ка" is the expense account, „Кредит с-ка" the supplier.
const PAY_COLS: { key: keyof Payment; header: string; width: number; op?: boolean; max?: number; check?: boolean }[] = [
  { key: 'name', header: 'Начин на плащане', width: 190 },
  { key: 'hasSecondStatement', header: 'Второ пл.', width: 68, check: true },
  { key: 'mainOperationCode', header: 'Код на счет. операция', width: 104, op: true },
  { key: 'mainOperationName', header: 'Име на счет. операция', width: 160, op: true, max: OP_MAX },
  { key: 'expenseAccount', header: 'Дебит с-ка', width: 86 },
  { key: 'expenseSubAccount', header: 'Дефиниция на сметка', width: 108 },
  { key: 'payableAccount', header: 'Кредит с-ка', width: 86 },
  { key: 'payableSubAccount', header: 'Кредит под-с-ка', width: 100 },
  { key: 'cashAccount', header: 'Каса с-ка', width: 80 },
  { key: 'cashSubAccount', header: 'Каса под-с-ка', width: 96 },
  { key: 'cashOperationCode', header: '2-ра статия Код Операция', width: 110, op: true },
  { key: 'cashOperationName', header: '2-ра статия Име Операция', width: 160, op: true, max: OP_MAX },
];

const PREF_ROWS: { key: keyof Prefs; label: string }[] = [
  { key: 'includeQuantities', label: 'Количествени сметки — записва количества в статия 2 и в плащането в брой' },
  { key: 'equalizeRow2', label: 'Изравняване на статия 2 — коригира закръгленията, за да съвпадат дебит и кредит' },
  { key: 'accountingDateEqualsDocDate', label: 'Сч. дата = дата на документа (иначе се извежда от данъчния период)' },
  { key: 'treatmentLocked', label: '🔒 Заключено ДДС третиране в таблицата (предпазва от случайна промяна)' },
  {
    key: 'inferTreatmentFromAmounts',
    label: 'Определяй ДДС третирането по сумите при импорт (ДДС = 20% → пълен · друг % → частичен · без ДДС → без кредит)',
  },
  { key: 'foreignHeaderOnly', label: 'Чужд контрагент → само статия 1 и 2 (ДДС-то се декларира с отделен протокол за самоначисляване)' },
];

type Tab = 'payments' | 'treatments' | 'suppliers' | 'prefs';

// PurchaseClientSettingsForm — four tabs (the desktop's „Клиент" tab now sits
// on top of „Клиент и плащания", as on the sales settings), almost full screen —
// still a window over the page, so it does not read as a page to go „Back" from. The dialog edits a COPY: „Запази"
// sends it (one PurchaseRepository.Save), „Отказ" discards it.
export function ClientSettingsDialog({ onClose, onSaved }: { onClose: () => void; onSaved: (s: PurchasesState) => void }) {
  const [s, setS] = useState<Settings | null>(null);
  const [meta, setMeta] = useState<Omit<SettingsReply, 'settings'> | null>(null);
  const [tab, setTab] = useState<Tab>('payments');
  // Номенклатура документи — the account's list, opened over these settings
  const [docTypes, setDocTypes] = useState(false);
  const [selPay, setSelPay] = useState<number | null>(null);
  const [selSup, setSelSup] = useState<number | null>(null);
  const [copyLocked, setCopyLocked] = useState(true);
  const [copyFrom, setCopyFrom] = useState<number | ''>('');
  const [deleteLocked, setDeleteLocked] = useState(true);

  useEffect(() => {
    void purchasesApi.get<SettingsReply>('/client/settings').then((r) => {
      setS(r.settings);
      setMeta({ copySources: r.copySources, defaultTreatmentId: r.defaultTreatmentId, canDelete: r.canDelete });
      setCopyFrom(r.copySources[0]?.id ?? '');
    });
  }, []);

  if (!s || !meta) return null;

  const setPay = (i: number, key: keyof Payment, value: unknown) => setS({ ...s, payments: s.payments.map((p, j) => (j === i ? { ...p, [key]: value } : p)) });
  const setTreat = (id: number, patch: Partial<Treatment>) => setS({ ...s, treatments: s.treatments.map((t) => (t.id === id ? { ...t, ...patch } : t)) });
  const setSup = (i: number, patch: Partial<Supplier>) => setS({ ...s, suppliers: s.suppliers.map((x, j) => (j === i ? { ...x, ...patch } : x)) });

  const addPayment = () => {
    setS({
      ...s,
      payments: [
        ...s.payments,
        {
          id: 0, name: 'НОВО', hasSecondStatement: false, mainOperationCode: '', mainOperationName: '', expenseAccount: '', expenseSubAccount: '',
          payableAccount: '401', payableSubAccount: '', cashAccount: '', cashSubAccount: '', cashOperationCode: '', cashOperationName: '', keywords: '', exactMatch: false,
        },
      ],
    });
    setSelPay(s.payments.length);
  };

  const deletePayment = async () => {
    if (selPay == null || !s.payments[selPay]) return;
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text: `Да се изтрие ли плащането „${s.payments[selPay].name}“?\n\nПромяната се записва в базата при натискане на „Запази“.`,
      defaultNo: true,
    });
    if (!ok) return;
    setS({ ...s, payments: s.payments.filter((_, i) => i !== selPay) });
    setSelPay(null);
  };

  const copyPayments = async () => {
    if (!copyFrom) return;
    const src = meta.copySources.find((x) => x.id === copyFrom);
    const r = await purchasesApi.get<{ name: string; payments: Payment[] }>('/client/copy-source/' + copyFrom);
    const ok = await ui.confirm({
      title: 'Зареждане на настройки',
      text:
        `Зареди настройките за плащания от „${src?.name}“?\n\n` +
        `Това ще замени текущите ${s.payments.length} плащания на „${s.name}“ с ${r.payments.length} плащания от източника.\n\n` +
        'Промяната не се записва веднага — натиснете „Запази“, за да я приложите.',
      level: 'warning',
      defaultNo: true,
    });
    if (!ok) return;
    setS({ ...s, payments: r.payments });
    setSelPay(null);
  };

  // Exactly one default; a default must also be selectable in the grid
  // dropdown (gridTreatments_CellValueChanged).
  const setDefault = (id: number, on: boolean) => {
    if (!on) {
      setTreat(id, { isDefault: false });
      return;
    }
    setS({ ...s, treatments: s.treatments.map((t) => ({ ...t, isDefault: t.id === id, isVisible: t.id === id ? true : t.isVisible })) });
  };

  const addSupplier = () => {
    const def = s.treatments.find((t) => t.isDefault)?.id ?? meta.defaultTreatmentId;
    setS({ ...s, suppliers: [...s.suppliers, { supplierKey: '', supplierName: '', treatmentId: def }] });
    setSelSup(s.suppliers.length);
  };

  const deleteSupplier = async () => {
    if (selSup == null || !s.suppliers[selSup]) {
      await ui.info('Настройки', 'Изберете ред за изтриване.');
      return;
    }
    setS({ ...s, suppliers: s.suppliers.filter((_, i) => i !== selSup) });
    setSelSup(null);
  };

  const save = async () => {
    try {
      const st = await purchasesApi.put<PurchasesState>('/client/settings', s, { busy: 'Запис…' });
      onSaved(st);
    } catch {
      /* the refusal was shown — stay open */
    }
  };

  const deleteClient = async () => {
    if (!meta.canDelete) {
      await ui.warn('Изтриване', 'Трябва да остане поне един клиент.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text: `Да се изтрие ли клиентът „${s.name}“ заедно с всичките му настройки?`,
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    try {
      const st = await purchasesApi.post<PurchasesState>('/client/delete', { clientId: s.id }, { busy: 'Изтриване…' });
      onSaved(st);
    } catch {
      /* shown */
    }
  };

  const folderZero = (() => {
    const t = s.folderText.trim().replace(',', '.');
    return t !== '' && !isNaN(Number(t)) && Number(t) === 0;
  })();

  return (
    <>
    <Modal
      title="Настройки на клиент (Разходи)"
      sub={s.name}
      onClose={onClose}
      width="calc(100vw - 48px)"
      height="calc(100vh - 48px)"
      flush
      footer={
        <>
          <button className="btn primary" onClick={() => void save()}>
            Запази
          </button>
          <button className="btn" onClick={() => setDocTypes(true)} title="Видовете документи и кодовете им — общи за всички клиенти и конвертори">
            <FileCog /> Номенклатура документи
          </button>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <Tabs
        tabs={[
          { key: 'payments', label: 'Клиент и плащания' },
          { key: 'treatments', label: 'ДДС третирания' },
          { key: 'suppliers', label: 'Третиране по доставчик' },
          { key: 'prefs', label: 'Настройки' },
        ]}
        value={tab}
        onChange={setTab}
      />

      {tab === 'payments' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="row wrap" style={{ gap: 16, alignItems: 'flex-start' }}>
            <Field label="Име (етикет):">
              <input className="input" style={{ width: 300 }} value={s.name} onChange={(e) => setS({ ...s, name: e.target.value })} />
            </Field>
            <Field label="ЕИК:" hint="Само цифрите се пазят; ДДС № на клиента е „BG“ + ЕИК.">
              <input className="input mono" style={{ width: 160 }} value={s.eik} onChange={(e) => setS({ ...s, eik: e.target.value })} />
            </Field>
            <Field
              label="Счетоводна папка:"
              hint={folderZero ? <span style={{ color: 'var(--danger)', fontWeight: 600 }}>Папка 0 — проверете дали е вярно!</span> : 'Цяло число 0–99; при десетична част — с точка или запетая.'}
            >
              <input
                className={`input ${folderZero ? 'warn-tint' : ''}`}
                style={{ width: 100 }}
                value={s.folderText}
                onChange={(e) => setS({ ...s, folderText: e.target.value.replace(/[^0-9.,]/g, '') })}
              />
            </Field>
            <div className="spacer" />
            <div className="pur-danger-zone row" style={{ gap: 10 }}>
              <LockToggle
                locked={deleteLocked}
                onChange={setDeleteLocked}
                label={deleteLocked ? 'Заключено изтриване' : 'Изтриването е отключено'}
              />
              <span className="small" style={{ color: deleteLocked ? 'var(--text-3)' : 'var(--danger)', fontWeight: 600 }}>
                {deleteLocked ? 'Отключете, за да изтриете клиента.' : 'Ще бъде изтрит: ' + s.name}
              </span>
              <button className="btn danger" disabled={deleteLocked} onClick={() => void deleteClient()}>
                <Trash2 /> Изтрий клиента
              </button>
            </div>
          </div>
          <div className="pur-hint">
            Редът от импорта се разпознава ЕДНО КЪМ ЕДНО по „Начин на плащане“ — текстът на плащането трябва да СЪВПАДА точно (без значение малки/главни
            букви). Различен изпис = нов ред тук („Добави ред“).{'\n'}
            ВНИМАНИЕ — посоката е обратна на приходите: „Дебит с-ка“ е разходната/стоковата сметка (601, 602, 304…), „Кредит с-ка“ е сметката на
            доставчика (401). „Второ пл.“ включва втора статия Дт доставчик / Кт каса.
          </div>
          <div className="row wrap" style={{ gap: 8, padding: '8px 10px', background: 'var(--surface-2)', border: '1px solid var(--border)', borderRadius: 6 }}>
            <span className="field-label">Зареди от клиент:</span>
            <LockToggle locked={copyLocked} onChange={setCopyLocked} />
            <select
              className="select"
              style={{ width: 280, color: copyLocked ? 'transparent' : undefined, background: copyLocked ? 'var(--surface-3)' : undefined }}
              disabled={copyLocked || meta.copySources.length === 0}
              value={copyFrom}
              onChange={(e) => setCopyFrom(Number(e.target.value))}
            >
              {meta.copySources.length === 0 ? <option value="">(няма други клиенти)</option> : null}
              {meta.copySources.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
            <button className="btn" disabled={copyLocked || !copyFrom} onClick={() => void copyPayments()}>
              Зареди настройките
            </button>
            <span className="small muted">Само за клиенти от разходи — речникът на приходите е различен.</span>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple pur-table" style={{ tableLayout: 'fixed', minWidth: PAY_COLS.reduce((a, c) => a + c.width, 50) }}>
              <thead>
                <tr>
                  <th style={{ width: 50 }}>ID</th>
                  {PAY_COLS.map((c) => (
                    <th key={c.key} style={{ width: c.width }} className={c.check ? 'center' : ''}>
                      {c.header}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {s.payments.map((p, i) => (
                  <tr key={i} className={selPay === i ? 'selected' : ''} onMouseDown={() => setSelPay(i)}>
                    <td className="ro">{p.id || ''}</td>
                    {PAY_COLS.map((c) =>
                      c.check ? (
                        <td key={c.key} className="center">
                          <input type="checkbox" checked={!!p[c.key]} onChange={(e) => setPay(i, c.key, e.target.checked)} />
                        </td>
                      ) : (
                        <td key={c.key} className={c.op ? 'op' : ''}>
                          <input
                            className="cell-input"
                            value={(p[c.key] as string) ?? ''}
                            maxLength={c.max}
                            onChange={(e) => setPay(i, c.key, e.target.value)}
                            style={c.max && ((p[c.key] as string) ?? '').length > c.max ? { background: 'var(--grid-invalid)' } : undefined}
                          />
                        </td>
                      ),
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="row">
            <span className="small muted">„Име на счет. операция“ и „2-ра статия Име Операция“ — до 30 знака.</span>
            <div className="spacer" />
            <button className="btn danger" disabled={selPay == null} onClick={() => void deletePayment()}>
              <Minus /> Изтрий реда
            </button>
            <button className="btn" onClick={addPayment}>
              <Plus /> Добави ред
            </button>
          </div>
        </div>
      )}

      {tab === 'treatments' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="pur-hint">
            Тези стойности определят Дневник Покупки автоматично — не се избират при всеки експорт.{'\n'}„По подразбиране“ се прилага на всеки
            импортиран ред (само едно може да е отметнато). „Наименование“ е и ключът, по който се разпознава колона „ДДС третиране“ във файла —
            преименувайте го, за да съвпада с текста на клиента.{'\n'}Колоните ДДС вид / STTV / K8a са само за информация — идват от нормативната
            логика.
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple pur-table" style={{ maxWidth: 900 }}>
              <thead>
                <tr>
                  <th>Наименование (ключ при импорт)</th>
                  <th className="center" style={{ width: 80 }}>Видимо</th>
                  <th className="center" style={{ width: 90 }}>По подр.</th>
                  <th className="center" style={{ width: 80 }}>ДДС вид</th>
                  <th className="center" style={{ width: 70 }}>STTV</th>
                  <th className="center" style={{ width: 70 }}>K8a</th>
                </tr>
              </thead>
              <tbody>
                {s.treatments.map((t) => (
                  <tr key={t.id}>
                    <td>
                      <input className="cell-input" value={t.label} onChange={(e) => setTreat(t.id, { label: e.target.value })} />
                    </td>
                    <td className="center">
                      <input type="checkbox" checked={t.isVisible} disabled={t.isDefault} onChange={(e) => setTreat(t.id, { isVisible: e.target.checked })} />
                    </td>
                    <td className="center">
                      <input type="checkbox" checked={t.isDefault} onChange={(e) => setDefault(t.id, e.target.checked)} />
                    </td>
                    <td className="center ro">{t.ddsVid}</td>
                    <td className="center ro">{t.diaryIndex}</td>
                    <td className="center ro">{t.k8a}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'suppliers' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="pur-hint">
            При импорт всеки ред се търси тук по ЕИК, а ако няма — по ДДС №. Намереният доставчик получава третирането оттук; останалите — третирането
            по подразбиране.{'\n'}Ключът се сравнява без интервали и тирета — „123456789“, „BG123456789“ и „US EIN 12-3456789“ работят еднакво
            добре.{'\n'}Най-лесно се попълва от таблицата: задайте третирането на редовете и натиснете „Запомни“.
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple pur-table">
              <thead>
                <tr>
                  <th style={{ width: 220 }}>ЕИК / ДДС №</th>
                  <th>Доставчик (за информация)</th>
                  <th style={{ width: 280 }}>ДДС третиране</th>
                </tr>
              </thead>
              <tbody>
                {s.suppliers.length === 0 && (
                  <tr>
                    <td colSpan={3} className="muted" style={{ padding: 14 }}>
                      Речникът е празен.
                    </td>
                  </tr>
                )}
                {s.suppliers.map((x, i) => (
                  <tr key={i} className={selSup === i ? 'selected' : ''} onMouseDown={() => setSelSup(i)}>
                    <td>
                      <input className="cell-input mono" value={x.supplierKey} onChange={(e) => setSup(i, { supplierKey: e.target.value })} />
                    </td>
                    <td>
                      <input className="cell-input" value={x.supplierName} onChange={(e) => setSup(i, { supplierName: e.target.value })} />
                    </td>
                    <td>
                      <select className="cell-select" value={x.treatmentId} onChange={(e) => setSup(i, { treatmentId: Number(e.target.value) })}>
                        {!s.treatments.some((t) => t.id === x.treatmentId) && <option value={x.treatmentId}>(няма такова третиране — {x.treatmentId})</option>}
                        {s.treatments.map((t) => (
                          <option key={t.id} value={t.id}>
                            {t.label}
                          </option>
                        ))}
                      </select>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="row">
            <div className="spacer" />
            <button className="btn danger" disabled={selSup == null} onClick={() => void deleteSupplier()}>
              <Minus /> Изтрий реда
            </button>
            <button className="btn" onClick={addSupplier}>
              <Plus /> Добави ред
            </button>
          </div>
        </div>
      )}

      {tab === 'prefs' && (
        <div className="col pur-prefs" style={{ padding: 16, gap: 12 }}>
          <div className="pur-hint">Настройки, които влияят на генерирания файл.</div>
          {PREF_ROWS.map((p) => (
            <label key={p.key} className="check">
              <input type="checkbox" checked={s.prefs[p.key]} onChange={(e) => setS({ ...s, prefs: { ...s.prefs, [p.key]: e.target.checked } })} />
              {p.label}
            </label>
          ))}
          <Callout kind="info">
            Промените в сметките и операциите се прилагат върху заредените редове при „Запази“ — сметките на всеки ред се попълват наново от
            начина на плащане (ръчните корекции в таблицата се губят, както в настолната версия).
          </Callout>
        </div>
      )}
    </Modal>
    {docTypes && <DocTypesDialog onClose={() => setDocTypes(false)} />}
    </>
  );
}

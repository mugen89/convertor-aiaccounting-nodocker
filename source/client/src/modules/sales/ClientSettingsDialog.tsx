import { useEffect, useMemo, useState } from 'react';
import { FileCog, Minus, Plus } from 'lucide-react';
import { DocTypesDialog } from '@/components/DocTypesDialog';
import { Callout, Field, LockToggle, Modal, Tabs } from '@/components/ui';
import { ui } from '@/lib/ui';
import { salesApi } from './SalesPage';
import type { SalesState } from './types';

interface Payment {
  id: number;
  name: string;
  hasSecondStatement: boolean;
  mainOperationCode: string | null;
  mainOperationName: string | null;
  debitAccount: string | null;
  debitSubAccount: string | null;
  creditAccount: string | null;
  creditSubAccount: string | null;
  cashAccount: string | null;
  cashSubAccount: string | null;
  cashOperationCode: string | null;
  cashOperationStr: string | null;
  keywords: string | null;
  exactMatch: boolean;
}

interface Diary {
  id: number;
  diaryKey: string;
  isVisible: boolean;
  isMain: boolean;
  info3: string;
  ddsVidParam: number;
  row5Index: number;
  r: number;
  g: number;
  b: number;
}

interface Settings {
  id: number;
  name: string;
  bulstat: string;
  vatNumber: string;
  folderText: string;
  payments: Payment[];
  diaries: Diary[];
  diffBaseDefaultValue: boolean;
  diffBaseLocked: boolean;
  has8aTreatment: boolean;
}

const OP_MAX = 30;

const PAY_COLS: { key: keyof Payment; header: string; width: number; op?: boolean; max?: number; check?: boolean }[] = [
  { key: 'name', header: 'Начин на плащане', width: 170 },
  { key: 'hasSecondStatement', header: 'Второ пл.', width: 74, check: true },
  { key: 'mainOperationCode', header: 'Код на счет. операция', width: 120, op: true },
  { key: 'mainOperationName', header: 'Име на счет. операция', width: 170, op: true, max: OP_MAX },
  { key: 'debitAccount', header: 'Дебит с-ка', width: 86 },
  { key: 'debitSubAccount', header: 'Дефиниция на сметка', width: 110 },
  { key: 'creditAccount', header: 'Кредит с-ка', width: 86 },
  { key: 'creditSubAccount', header: 'Кредит под-с-ка', width: 100 },
  { key: 'cashAccount', header: 'Каса с-ка', width: 80 },
  { key: 'cashSubAccount', header: 'Каса под-с-ка', width: 96 },
  { key: 'cashOperationCode', header: '2-ра статия Код Операция', width: 130, op: true },
  { key: 'cashOperationStr', header: '2-ра статия Име Операция', width: 170, op: true, max: OP_MAX },
];

function hex(r: number, g: number, b: number) {
  const c = (n: number) => Math.max(0, Math.min(255, n | 0)).toString(16).padStart(2, '0');
  return '#' + c(r) + c(g) + c(b);
}

// ClientSettingsForm. The dialog edits a COPY: „Запази" sends it, „Затвори"
// discards it — which is what the desktop's own wording promises.
export function ClientSettingsDialog({ onClose, onSaved }: { onClose: () => void; onSaved: (s: SalesState) => void }) {
  const [s, setS] = useState<Settings | null>(null);
  const [sources, setSources] = useState<{ id: number; name: string }[]>([]);
  const [tab, setTab] = useState<'payments' | 'settings'>('payments');
  // Номенклатура документи — the account's list, opened over these settings
  const [docTypes, setDocTypes] = useState(false);
  const [selPay, setSelPay] = useState<number | null>(null);
  const [selDiary, setSelDiary] = useState<number | null>(null);
  const [copyLocked, setCopyLocked] = useState(true);
  const [copyFrom, setCopyFrom] = useState<number | ''>('');

  useEffect(() => {
    void salesApi.get<{ settings: Settings; copySources: { id: number; name: string }[] }>('/client/settings').then((r) => {
      setS(r.settings);
      setSources(r.copySources);
      setCopyFrom(r.copySources[0]?.id ?? '');
    });
  }, []);

  const folderZero = useMemo(() => {
    if (!s) return false;
    const t = s.folderText.trim().replace(',', '.');
    return t !== '' && !isNaN(Number(t)) && Number(t) === 0;
  }, [s]);

  if (!s) return null;

  const setPay = (i: number, key: keyof Payment, value: unknown) => {
    const payments = s.payments.slice();
    payments[i] = { ...payments[i], [key]: value };
    setS({ ...s, payments });
  };
  const setDiary = (id: number, patch: Partial<Diary>) => setS({ ...s, diaries: s.diaries.map((d) => (d.id === id ? { ...d, ...patch } : d)) });

  const addPayment = () => {
    setS({
      ...s,
      payments: [
        ...s.payments,
        {
          id: 0, name: 'НОВО', hasSecondStatement: false, mainOperationCode: '', mainOperationName: '', debitAccount: '', debitSubAccount: 'AN',
          creditAccount: '', creditSubAccount: '', cashAccount: '', cashSubAccount: '', cashOperationCode: '', cashOperationStr: '', keywords: '', exactMatch: false,
        },
      ],
    });
    setSelPay(s.payments.length);
  };

  const deletePayment = async () => {
    if (selPay == null || !s.payments[selPay]) return;
    const pd = s.payments[selPay];
    const ok = await ui.confirm({
      title: 'Потвърждение',
      text: `Да се изтрие плащането "${pd.name}"?\n\nПромяната се записва в базата при натискане на "Запази".`,
      defaultNo: true,
    });
    if (!ok) return;
    setS({ ...s, payments: s.payments.filter((_, i) => i !== selPay) });
    setSelPay(null);
  };

  const copyPayments = async () => {
    if (!copyFrom) return;
    const src = sources.find((x) => x.id === copyFrom);
    const r = await salesApi.get<{ name: string; payments: Payment[] }>('/client/copy-source/' + copyFrom);
    const ok = await ui.confirm({
      title: 'Зареждане на настройки',
      text:
        `Зареди настройките за плащания от „${src?.name}“?\n\n` +
        `Това ще замени текущите ${s.payments.length} плащания на „${s.name}“ с ${r.payments.length} плащания от източника.\n\n` +
        'Промяната не се записва веднага — натиснете „Запази“, за да я приложите. Натиснете „Затвори“, за да я откажете.',
      level: 'warning',
      defaultNo: true,
    });
    if (!ok) return;
    setS({ ...s, payments: r.payments });
  };

  const save = async () => {
    try {
      const st = await salesApi.put<SalesState>('/client/settings', s, { busy: 'Запис…' });
      onSaved(st);
    } catch {
      /* stays open */
    }
  };

  const visibleDiaries = s.diaries.filter((d) => d.isVisible);
  // A hidden main diary is not offered — the picker shows blank, as the
  // desktop combo does (SelectedIndex = -1), instead of a wrong first entry.
  const mainId = visibleDiaries.find((d) => d.isMain)?.id ?? '';
  const sel = s.diaries.find((d) => d.id === selDiary);

  return (
    <>
    <Modal
      title="Настройки на клиента"
      sub={s.name}
      onClose={onClose}
      width="min(1380px, 96vw)"
      height="90vh"
      footer={
        <>
          <button className="btn" onClick={() => setDocTypes(true)} title="Видовете документи и кодовете им — общи за всички клиенти и конвертори">
            <FileCog /> Номенклатура документи
          </button>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void save()}>
            Запази
          </button>
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 12, height: '100%' }}>
        <div style={{ display: 'grid', gridTemplateColumns: '380px 1fr', gap: 16 }}>
          <div className="col" style={{ gap: 10 }}>
            <Field label="Име:">
              <input className="input" value={s.name} onChange={(e) => setS({ ...s, name: e.target.value })} />
            </Field>
            <Field label="ЕИК:">
              <input className="input mono" value={s.bulstat} onChange={(e) => setS({ ...s, bulstat: e.target.value })} />
            </Field>
            <Field label="Счет. Папка:" hint={folderZero ? <span style={{ color: 'var(--danger)', fontWeight: 600 }}>Папка 0 — проверете дали е вярно!</span> : 'Цяло число 0–99; при десетична част — с точка или запетая (напр. 2,5).'}>
              <input
                className={`input ${folderZero ? 'warn-tint' : ''}`}
                style={{ width: 100 }}
                value={s.folderText}
                onChange={(e) => setS({ ...s, folderText: e.target.value.replace(/[^0-9.,]/g, '') })}
              />
            </Field>
          </div>
          <div className="col" style={{ gap: 8 }}>
            <Callout kind="info">
              Целта на тази форма е да зададете стойностите по подразбиране, които при импорт автоматично ще се попълнят към суровите данни. Връзката се
              прави според начина на плащане — добавяйте или премахвайте редове според нуждите. След масовото попълване можете да коригирате
              индивидуални стойности директно в основната таблица.
            </Callout>
            <Callout kind="warn">
              При нов клиент полето „Дефиниция на сметка“ се попълва с „AN“. AN — Активна/Партидна/Стойностна. AA — Активна/Стойностна/Крайна.
            </Callout>
            <Callout kind="danger">Полетата „Име на счет. операция“ и „2-ра статия Име Операция“ имат лимит от 30 символа (валидиран при запис).</Callout>
          </div>
        </div>

        <div className="row" style={{ gap: 8, padding: '8px 10px', background: 'var(--surface-2)', border: '1px solid var(--border)', borderRadius: 6 }}>
          <LockToggle locked={copyLocked} onChange={setCopyLocked} />
          <span className="field-label">Копирай настройки от:</span>
          <select
            className="select"
            style={{ width: 280, color: copyLocked ? 'transparent' : undefined, background: copyLocked ? 'var(--surface-3)' : undefined }}
            disabled={copyLocked || sources.length === 0}
            value={copyFrom}
            onChange={(e) => setCopyFrom(Number(e.target.value))}
          >
            {sources.length === 0 ? <option value="">(няма други клиенти)</option> : null}
            {sources.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
          <button className="btn" disabled={copyLocked || !copyFrom} onClick={() => void copyPayments()}>
            Зареди
          </button>
          <span className="small muted">Само плащанията; дневниците не се копират.</span>
        </div>

        <div className="col" style={{ flex: 1, minHeight: 0, border: '1px solid var(--border)', borderRadius: 6, overflow: 'hidden', gap: 0 }}>
          <Tabs
            tabs={[
              { key: 'payments', label: 'Плащания' },
              { key: 'settings', label: 'Настройки' },
            ]}
            value={tab}
            onChange={setTab}
          />
          {tab === 'payments' && (
            <div className="col" style={{ flex: 1, minHeight: 0, padding: 10 }}>
              <div className="table-wrap" style={{ flex: 1 }}>
                <table className="simple" style={{ tableLayout: 'fixed', minWidth: PAY_COLS.reduce((a, c) => a + c.width, 50) }}>
                  <thead>
                    <tr>
                      <th style={{ width: 50 }}>ID</th>
                      {PAY_COLS.map((c) => (
                        <th key={c.key} style={{ width: c.width, whiteSpace: 'normal' }}>
                          {c.header}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {s.payments.map((p, i) => (
                      <tr key={i} className={selPay === i ? 'selected' : ''} onMouseDown={() => setSelPay(i)}>
                        <td className="muted">{p.id || ''}</td>
                        {PAY_COLS.map((c) =>
                          c.check ? (
                            <td key={c.key} className="center">
                              <input type="checkbox" checked={!!p[c.key]} onChange={(e) => setPay(i, c.key, e.target.checked)} />
                            </td>
                          ) : (
                            <td key={c.key} style={{ background: c.op ? 'var(--ok-soft)' : undefined }}>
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
              <div className="row" style={{ marginTop: 8 }}>
                <div className="spacer" />
                <button className="btn danger" disabled={selPay == null} onClick={() => void deletePayment()}>
                  <Minus /> Изтрий избрания
                </button>
                <button className="btn" onClick={addPayment}>
                  <Plus /> Добави плащане
                </button>
              </div>
            </div>
          )}

          {tab === 'settings' && (
            <div className="col" style={{ flex: 1, minHeight: 0, padding: 10, gap: 10 }}>
              <div className="row wrap" style={{ gap: 10 }}>
                <span className="field-label">Главен дневник:</span>
                <select
                  className="select"
                  style={{ width: 180 }}
                  value={mainId}
                  onChange={(e) => {
                    const id = Number(e.target.value);
                    setS({ ...s, diaries: s.diaries.map((d) => ({ ...d, isMain: d.id === id })) });
                  }}
                >
                  {mainId === '' && <option value="" disabled hidden />}
                  {visibleDiaries.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.diaryKey}
                    </option>
                  ))}
                </select>
                <span className="field-label" style={{ marginLeft: 12 }}>
                  Цвят на избрания дневник:
                </span>
                <input
                  type="color"
                  disabled={!sel}
                  value={sel ? hex(sel.r, sel.g, sel.b) : '#ffffff'}
                  onChange={(e) => {
                    if (!sel) return;
                    const v = e.target.value;
                    setDiary(sel.id, { r: parseInt(v.slice(1, 3), 16), g: parseInt(v.slice(3, 5), 16), b: parseInt(v.slice(5, 7), 16) });
                  }}
                  style={{ width: 44, height: 30, border: '1px solid var(--border-strong)', borderRadius: 6, padding: 2, background: 'var(--surface)' }}
                  title={sel ? 'Избери цвят…' : 'Изберете ред от таблицата'}
                />
              </div>

              <div className="row wrap" style={{ gap: 12, alignItems: 'stretch' }}>
                <fieldset style={{ border: '1px solid var(--border)', borderRadius: 6, padding: '6px 12px 8px' }}>
                  <legend className="field-label">Колона „Раз. основа" — заключи / стойност по подразбиране</legend>
                  <div className="row" style={{ gap: 18 }}>
                    <label className="check">
                      <input type="checkbox" checked={s.diffBaseDefaultValue} onChange={(e) => setS({ ...s, diffBaseDefaultValue: e.target.checked })} />
                      Стойност по подразбиране е „вярно"
                    </label>
                    <label className="check">
                      <input type="checkbox" checked={s.diffBaseLocked} onChange={(e) => setS({ ...s, diffBaseLocked: e.target.checked })} />
                      Заключи колоната (без редакция от основния екран)
                    </label>
                  </div>
                </fieldset>
                <fieldset style={{ border: '1px solid var(--border)', borderRadius: 6, padding: '6px 12px 8px' }}>
                  <legend className="field-label">Колона „8a" — обратно начисляване по чл.163а ЗДДС</legend>
                  <label className="check">
                    <input type="checkbox" checked={s.has8aTreatment} onChange={(e) => setS({ ...s, has8aTreatment: e.target.checked })} />
                    Този клиент има сделки по чл.163а (отпадъци / цветни метали, зърнени култури)
                  </label>
                </fieldset>
              </div>

              <div className="table-wrap" style={{ flex: 1 }}>
                <table className="simple">
                  <thead>
                    <tr>
                      <th style={{ width: 130 }}>Ключ</th>
                      <th className="center" style={{ width: 70 }}>Видим</th>
                      <th>Инфо</th>
                      <th className="center" style={{ width: 80 }}>Вид ДДС</th>
                      <th className="center" style={{ width: 70 }}>STTV</th>
                      <th className="center" style={{ width: 64 }}>R</th>
                      <th className="center" style={{ width: 64 }}>G</th>
                      <th className="center" style={{ width: 64 }}>B</th>
                    </tr>
                  </thead>
                  <tbody>
                    {s.diaries.map((d) => {
                      const bg = hex(d.r, d.g, d.b);
                      return (
                        <tr key={d.id} className={selDiary === d.id ? 'selected' : ''} onMouseDown={() => setSelDiary(d.id)}>
                          <td style={{ background: bg }}>
                            <input className="cell-input" value={d.diaryKey} onChange={(e) => setDiary(d.id, { diaryKey: e.target.value })} />
                          </td>
                          <td className="center" style={{ background: bg }}>
                            <input
                              type="checkbox"
                              checked={d.isVisible}
                              onChange={(e) => {
                                const isVisible = e.target.checked;
                                setDiary(d.id, { isVisible });
                              }}
                            />
                          </td>
                          <td style={{ background: bg }}>
                            <input className="cell-input" value={d.info3 ?? ''} onChange={(e) => setDiary(d.id, { info3: e.target.value })} />
                          </td>
                          <td className="center" style={{ background: 'var(--surface-3)' }}>
                            {d.ddsVidParam}
                          </td>
                          <td className="center" style={{ background: 'var(--surface-3)' }}>
                            {d.row5Index}
                          </td>
                          {(['r', 'g', 'b'] as const).map((k) => (
                            <td key={k} className="center">
                              <input
                                className="cell-input"
                                style={{ textAlign: 'center' }}
                                value={d[k]}
                                onChange={(e) => {
                                  const n = Number(e.target.value.replace(/\D/g, '') || '0');
                                  setDiary(d.id, { [k]: Math.max(0, Math.min(255, n)) } as Partial<Diary>);
                                }}
                              />
                            </td>
                          ))}
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      </div>
    </Modal>
    {docTypes && <DocTypesDialog onClose={() => setDocTypes(false)} />}
    </>
  );
}

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FileCog, Minus, Plus, Trash2 } from 'lucide-react';
import { DocTypesDialog } from '@/components/DocTypesDialog';
import { DataGrid, type GridHandle } from '@/components/grid/DataGrid';
import type { CellWrite, GridColumn, GridRow } from '@/components/grid/types';
import { Callout, Field, Modal, Tabs } from '@/components/ui';
import { ui } from '@/lib/ui';
import { protocolsApi, type Choice, type Preset, type ProtocolSettings, type ProtocolsState } from './types';

interface SettingsReply {
  settings: ProtocolSettings;
  diaryChoices: Choice[];
  treatmentChoices: Choice[];
  defaults: { operationCode: string; ledgerName: string };
  canDelete: boolean;
}

type LocalPreset = Preset & { _id: number };

const VERSION_CAPTIONS: { value: 2 | 3; text: string }[] = [
  { value: 2, text: 'V2.0 — както в приетия образец' },
  { value: 3, text: 'V3.0 — с поле за чл.163а (непробвано)' },
];

// ProtocolClientSettingsForm — three tabs: Данни · Документ и номерация ·
// Основания и маркери. The dialog edits a COPY: „Запази“ sends everything,
// „Отказ“ discards everything (the desktop's rule-set grid edited the client
// live; here nothing changes until Запази).
export function ProtocolSettingsDialog({ onClose, onSaved }: { onClose: () => void; onSaved: (s: ProtocolsState) => void }) {
  const [s, setS] = useState<ProtocolSettings | null>(null);
  const [presets, setPresets] = useState<LocalPreset[]>([]);
  const [diaries, setDiaries] = useState<Choice[]>([]);
  const [treatments, setTreatments] = useState<Choice[]>([]);
  const [defaults, setDefaults] = useState({ operationCode: '459', ledgerName: 'Самоначислен ДДС' });
  const [canDelete, setCanDelete] = useState(false);
  const [tab, setTab] = useState<'data' | 'document' | 'grounds'>('grounds');
  // Номенклатура документи — the account's list, opened over these settings
  const [docTypes, setDocTypes] = useState(false);
  const gridRef = useRef<GridHandle>(null);
  const nextId = useRef(1);

  useEffect(() => {
    void protocolsApi.get<SettingsReply>('/client/settings').then((r) => {
      setS(r.settings);
      setPresets(r.settings.presets.map((p) => ({ ...p, _id: nextId.current++ })));
      setDiaries(r.diaryChoices);
      setTreatments(r.treatmentChoices);
      setDefaults(r.defaults);
      setCanDelete(r.canDelete);
    });
  }, []);

  const diaryText = useCallback((key: string) => diaries.find((d) => d.value.toLowerCase() === (key ?? '').toLowerCase())?.text ?? key ?? '', [diaries]);
  const treatmentText = useCallback(
    (id: number) => treatments.find((t) => t.value === String(id))?.text ?? String(id),
    [treatments],
  );

  const columns: GridColumn[] = useMemo(
    () => [
      { key: 'marker', header: 'Маркер', kind: 'text', width: 110, toolTip: 'Кодът във ВАШИЯ файл. Променете го според вашите кодове.' },
      { key: 'operationCode', header: 'Код операция', kind: 'text', width: 96, maxLength: 3, toolTip: 'Трицифрен код (ред 2). Празно = кодът по подразбиране.' },
      { key: 'ledgerNameSales', header: 'Основание дн. продажби', kind: 'text', width: 200, maxLength: 30 },
      { key: 'ledgerNamePurchases', header: 'Основание дн. покупки', kind: 'text', width: 200, maxLength: 30 },
      { key: 'diary', header: 'Дневник продажби', kind: 'combo', width: 200, options: diaries.map((d) => d.text) },
      { key: 'treatment', header: 'Дневник покупки (ДДС третиране)', kind: 'combo', width: 250, options: treatments.map((t) => t.text) },
    ],
    [diaries, treatments],
  );

  const rows: GridRow[] = useMemo(
    () =>
      presets.map((p) => ({
        id: p._id,
        v: {
          marker: p.marker,
          operationCode: p.operationCode,
          ledgerNameSales: p.ledgerNameSales,
          ledgerNamePurchases: p.ledgerNamePurchases,
          diary: diaryText(p.salesDiaryKey),
          treatment: treatmentText(p.purchaseTreatmentId),
        },
        x: { verified: p.verified },
      })),
    [presets, diaryText, treatmentText],
  );

  // gridGrounds' paste rules: text columns honour their cap, a value a combo
  // does not offer is ignored rather than refused with a dialog.
  const onEdit = useCallback(
    (writes: CellWrite[]) => {
      setPresets((ps) =>
        ps.map((p) => {
          const mine = writes.filter((w) => w.id === p._id);
          if (!mine.length) return p;
          const n = { ...p };
          for (const w of mine) {
            const v = (w.value ?? '').trim();
            switch (w.key) {
              case 'marker':
                n.marker = v;
                break;
              case 'operationCode':
                n.operationCode = v.slice(0, 3);
                break;
              case 'ledgerNameSales':
                n.ledgerNameSales = v.slice(0, 30);
                break;
              case 'ledgerNamePurchases':
                n.ledgerNamePurchases = v.slice(0, 30);
                break;
              case 'diary': {
                const hit = diaries.find((d) => d.text.toLowerCase() === v.toLowerCase() || d.value.toLowerCase() === v.toLowerCase());
                if (hit) n.salesDiaryKey = hit.value;
                break;
              }
              case 'treatment': {
                const hit = treatments.find((t) => t.text.toLowerCase() === v.toLowerCase());
                if (hit) n.purchaseTreatmentId = Number(hit.value);
                break;
              }
            }
          }
          // Repointing either preset ends the „потвърдено“ claim: it was about
          // the seed's own two presets (ProtocolMarkerPreset.Verified).
          return n;
        }),
      );
    },
    [diaries, treatments],
  );

  const cellBackground = useCallback((row: GridRow) => (row.x?.verified ? undefined : 'var(--warn-soft)'), []);

  if (!s) return null;

  // „Добави основание“ — a rule-set with a marker already filled in.
  const addPreset = () => {
    const taken = new Set(presets.map((p) => p.marker.trim().toLowerCase()));
    let marker = '';
    for (let n = 1; n < 1000; n++) {
      if (!taken.has(('МАРКЕР' + n).toLowerCase())) {
        marker = 'МАРКЕР' + n;
        break;
      }
    }
    setPresets((ps) => [
      ...ps,
      {
        _id: nextId.current++,
        seedId: 0,
        marker,
        salesDiaryKey: '',
        purchaseTreatmentId: 0,
        operationCode: defaults.operationCode,
        ledgerNameSales: defaults.ledgerName,
        ledgerNamePurchases: defaults.ledgerName,
        r: 255,
        g: 255,
        b: 255,
        verified: false,
      },
    ]);
  };

  const deletePresets = async () => {
    const ids = gridRef.current?.selectedRowIds() ?? [];
    if (!ids.length) return;
    const ok = await ui.confirm({ title: 'Потвърждение', text: `Да се изтрият ли ${ids.length} реда?`, defaultNo: true });
    if (!ok) return;
    const gone = new Set(ids);
    setPresets((ps) => ps.filter((p) => !gone.has(p._id)));
  };

  const save = async () => {
    try {
      const body: ProtocolSettings = { ...s, presets: presets.map(({ _id, ...p }) => p) };
      const st = await protocolsApi.put<ProtocolsState>('/client/settings', body, { busy: 'Запис…' });
      onSaved(st);
    } catch {
      /* stays open */
    }
  };

  const deleteClient = async () => {
    const ok = await ui.confirm({
      title: 'Изтриване на клиент',
      text: `Да се изтрие ли клиентът „${s.name}“ с всичките му настройки (основания и маркери, колони, номерация)?\n\nДействието е необратимо.`,
      danger: true,
      defaultNo: true,
      level: 'warning',
    });
    if (!ok) return;
    try {
      const st = await protocolsApi.del<ProtocolsState>('/clients/' + s.id);
      onSaved(st);
    } catch {
      /* stays open */
    }
  };

  const unverified = presets.filter((p) => !p.verified).length;

  return (
    <>
    <Modal
      title="Настройки на клиента (Протоколи)"
      sub={s.name}
      onClose={onClose}
      width="min(1240px, 96vw)"
      height="86vh"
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
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 0, height: '100%', border: '1px solid var(--border)', borderRadius: 6, overflow: 'hidden' }}>
        <Tabs
          tabs={[
            { key: 'data', label: 'Данни' },
            { key: 'document', label: 'Документ и номерация' },
            { key: 'grounds', label: 'Основания и маркери' },
          ]}
          value={tab}
          onChange={setTab}
        />

        {tab === 'data' && (
          <div className="col" style={{ padding: 16, gap: 12, maxWidth: 560 }}>
            <Field label="Име (етикет):">
              <input className="input" value={s.name} onChange={(e) => setS({ ...s, name: e.target.value })} />
            </Field>
            <Field label="ЕИК:" hint="Става ред BULSTAT на всеки файл — пазят се само цифрите.">
              <input className="input mono" value={s.bulstat} onChange={(e) => setS({ ...s, bulstat: e.target.value })} />
            </Field>
            <Field label="ДДС №:">
              <input className="input mono" value={s.vatNumber} onChange={(e) => setS({ ...s, vatNumber: e.target.value })} />
            </Field>
            <Field label="Счетоводна папка:">
              <input
                className={`input ${s.folderText.trim() === '0' ? 'warn-tint' : ''}`}
                style={{ width: 110 }}
                value={s.folderText}
                onChange={(e) => setS({ ...s, folderText: e.target.value.replace(/[^0-9.,]/g, '') })}
              />
            </Field>
            {canDelete && (
              <div style={{ marginTop: 18, paddingTop: 12, borderTop: '1px solid var(--border-soft)' }}>
                <button className="btn danger" onClick={() => void deleteClient()}>
                  <Trash2 /> Изтрий клиента…
                </button>
              </div>
            )}
          </div>
        )}

        {tab === 'document' && (
          <div className="col" style={{ padding: 16, gap: 14, overflow: 'auto' }}>
            <fieldset className="pr-fieldset">
              <legend>Счетоводни сметки (статия 2)</legend>
              <div className="pr-frow">
                <label className="lbl">Дт сметка (данъчен кредит):</label>
                <input className="input mono" value={s.taxDebitAccount} onChange={(e) => setS({ ...s, taxDebitAccount: e.target.value })} />
                <label className="lbl second">Кт сметка (начислен ДДС):</label>
                <input className="input mono" value={s.taxCreditAccount} onChange={(e) => setS({ ...s, taxCreditAccount: e.target.value })} />
              </div>
              <div className="pr-frow">
                <label className="lbl">Дт при без ДК (разход):</label>
                <input className="input mono" value={s.noCreditDebitAccount} onChange={(e) => setS({ ...s, noCreditDebitAccount: e.target.value })} />
                <span className="pr-hint" style={{ marginLeft: 18 }}>
                  Празно = ползва се сметката за данъчен кредит. Статия 2 се състои САМО от тези сметки.
                </span>
              </div>
            </fieldset>

            <fieldset className="pr-fieldset">
              <legend>Коментар и ставка</legend>
              <div className="pr-frow">
                <label className="lbl">Представка в коментара:</label>
                <input className="input" value={s.commentPrefix} onChange={(e) => setS({ ...s, commentPrefix: e.target.value })} />
                <label className="check" style={{ marginLeft: 18 }}>
                  <input type="checkbox" checked={s.commentIncludeDate} onChange={(e) => setS({ ...s, commentIncludeDate: e.target.checked })} />
                  Добавяй и датата на фактурата
                </label>
              </div>
              <div className="pr-frow">
                <label className="lbl">Ставка по подразбиране %:</label>
                <input className="input" style={{ width: 80 }} value={s.vatRateText} onChange={(e) => setS({ ...s, vatRateText: e.target.value.replace(/[^0-9.,]/g, '') })} />
                <span className="pr-hint" style={{ marginLeft: 88 }}>
                  Коментарът е единствената връзка към заместената фактура. Ставката се поправя и по ред.
                </span>
              </div>
            </fieldset>

            <fieldset className="pr-fieldset">
              <legend>Генериране</legend>
              <div className="pr-frow">
                <label className="lbl">Версия на изходния файл:</label>
                <select
                  className="select"
                  style={{ width: 320 }}
                  value={s.outputVersion}
                  onChange={(e) => setS({ ...s, outputVersion: Number(e.target.value) === 3 ? 3 : 2 })}
                >
                  {VERSION_CAPTIONS.map((v) => (
                    <option key={v.value} value={v.value}>
                      {v.text}
                    </option>
                  ))}
                </select>
                <label className="check" style={{ marginLeft: 18 }}>
                  <input type="checkbox" checked={s.autoAdvance} onChange={(e) => setS({ ...s, autoAdvance: e.target.checked })} />
                  Обновявай номера автоматично след генериране
                </label>
              </div>
              <div className="pr-hint">
                {'Разликата е ЕДНА: V3.0 добавя поле за маркера по чл.163а в двата дневника и измества всички следващи колони с една позиция надясно. Статии 1, 2 и STTV са еднакви.\n' +
                  'V2.0 е по подразбиране, защото това е единственият формат, за който имаме приет от Счетоводство+ файл.\n' +
                  'При основание по чл.163а изходът се превключва на V3.0 АВТОМАТИЧНО — маркерът няма къде да отиде във V2.0.'}
              </div>
            </fieldset>
          </div>
        )}

        {tab === 'grounds' && (
          <div className="col" style={{ padding: 12, gap: 10, flex: 1, minHeight: 0 }}>
            <Callout kind="info">
              Един ред = едно пълно правило. Разпознаваме „Маркер“ от вашия файл и закачаме целия ред — дневник продажби, ДДС третиране, операция и
              двете основания. Ред без съвпадащ маркер остава без основание и спира генерирането. Маркерите са примерни — сменете ги с вашите кодове.
              Ctrl+C / Ctrl+V работят като в Excel.
            </Callout>
            <div style={{ flex: 1, minHeight: 220, display: 'flex' }}>
              <DataGrid
                ref={gridRef}
                columns={columns}
                rows={rows}
                cellBackground={cellBackground}
                onEdit={onEdit}
                storageKey="protocols-grounds"
                emptyText="Няма основания — добавете поне едно, иначе нито един ред няма да има основание."
              />
            </div>
            <div className="row" style={{ gap: 8 }}>
              <button className="btn" onClick={addPreset}>
                <Plus /> Добави основание
              </button>
              {unverified > 0 && (
                <span className="small muted">
                  Оцветените редове не са потвърдени срещу приет от Счетоводство+ файл ({unverified}). Ред без маркер не се записва.
                </span>
              )}
              <div className="spacer" />
              <button className="btn danger" onClick={() => void deletePresets()}>
                <Minus /> Изтрий избраните
              </button>
            </div>
          </div>
        )}
      </div>
    </Modal>
    {docTypes && <DocTypesDialog onClose={() => setDocTypes(false)} />}
    </>
  );
}

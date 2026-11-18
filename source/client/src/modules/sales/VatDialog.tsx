import { useEffect, useMemo, useState } from 'react';
import { Download, FileDown, FileUp, Minus, Plus, Save } from 'lucide-react';
import { Callout, LockToggle, Modal, Tabs, pickFiles } from '@/components/ui';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { salesApi } from './SalesPage';
import type { RowsReply } from './types';

interface LookupRow {
  originalVat: string;
  rowCount: number;
  counterpartyName: string;
  proposedVat: string;
  finalVat: string;
  matchedFromDictionary: boolean;
  manually?: boolean;
}

interface Entry {
  id: number;
  vatSearch: string;
  vatSubstitute: string;
  counterpartyName: string;
}

interface VatState {
  client: string;
  lookup: LookupRow[];
  dictionary: Entry[];
  sources: { id: number; name: string; count: number }[];
}

const status = (r: LookupRow) =>
  r.manually ? 'Ръчно' : r.matchedFromDictionary ? 'От речника' : !r.originalVat ? 'Празно' : 'Извън речника';

// VatManagementForm — three tabs: apply to the grid, manage the dictionary,
// transfer another client's dictionary into this one.
export function VatDialog({ onClose, onRows }: { onClose: () => void; onRows: (r: RowsReply) => void }) {
  const [tab, setTab] = useState<'apply' | 'dict' | 'transfer'>('apply');
  const [st, setSt] = useState<VatState | null>(null);
  const [lookup, setLookup] = useState<LookupRow[]>([]);
  const [dict, setDict] = useState<Entry[]>([]);
  const [selEntry, setSelEntry] = useState<number | null>(null);
  const [src, setSrc] = useState<number | ''>('');
  const [srcEntries, setSrcEntries] = useState<Entry[]>([]);
  const [transferLocked, setTransferLocked] = useState(true);

  const take = (s: VatState) => {
    setSt(s);
    setLookup(s.lookup.map((r) => ({ ...r })));
    setDict(s.dictionary.map((e) => ({ ...e })));
  };

  useEffect(() => {
    void salesApi.get<VatState>('/vat').then(take);
  }, []);

  useEffect(() => {
    if (!src) {
      setSrcEntries([]);
      return;
    }
    void salesApi.get<{ entries: Entry[] }>('/vat/source/' + src).then((r) => setSrcEntries(r.entries));
  }, [src]);

  const lookupRows = () => lookup.map((r) => ({ originalVat: r.originalVat, finalVat: r.finalVat, manually: !!r.manually, counterpartyName: r.counterpartyName }));

  const apply = async () => {
    const r = await salesApi.post<{ applied: number; rows?: RowsReply['rows']; summary?: RowsReply['summary']; state: VatState }>('/vat/apply', { rows: lookupRows() });
    if (r.rows && r.summary) onRows({ rows: r.rows, summary: r.summary });
    take(r.state);
  };

  const addManual = async () => {
    const manual = lookup.filter((r) => r.manually && r.originalVat.trim() && r.finalVat.trim());
    if (manual.length === 0) {
      await ui.info('ДДС № Речник', 'Няма ръчно редактирани редове за добавяне в речника.');
      return;
    }
    const ok = await ui.confirm({
      title: 'Добавяне в речника',
      text: `Записване на ${manual.length} ръчно редактиран(и) запис(а) в речника на „${st?.client}“?\n\nUpsert по „ДДС № за търсене“.`,
    });
    if (!ok) return;
    take(await salesApi.post<VatState>('/vat/add-manual', { rows: lookupRows() }));
  };

  const saveDict = async (dedupe = false) => {
    const r = await salesApi.put<any>('/vat/dictionary', { entries: dict, dedupe });
    if (r?.needsConfirm) {
      const ok = await ui.confirm({ title: 'Дубликати', text: r.message, level: 'warning', defaultNo: true });
      if (ok) await saveDict(true);
      return;
    }
    take(r as VatState);
  };

  const importDict = async () => {
    const files = await pickFiles('.xls,.xlsx');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0], files[0].name);
    take(await salesApi.post<VatState>('/vat/import', fd, { busy: 'Импорт на речника…' }));
  };

  const transfer = async () => {
    const s = st?.sources.find((x) => x.id === src);
    if (!s) return;
    const ok = await ui.confirm({
      title: 'Прехвърляне',
      text: `Прехвърляне на ${srcEntries.length} записа от „${s.name}“ към активния клиент „${st?.client}“?\n\nUpsert по „ДДС № за търсене“ — съществуващите записи ще бъдат обновени.`,
    });
    if (!ok) return;
    take(await salesApi.post<VatState>('/vat/transfer', { clientId: s.id }));
  };

  const dl = async (path: string, method: 'get' | 'post' = 'get') => {
    const f = method === 'get' ? await salesApi.get<FilePayload>(path) : await salesApi.post<FilePayload>(path, {});
    downloadFile(f);
  };

  const finalBg = (r: LookupRow) => (r.manually ? 'var(--grid-vat)' : r.matchedFromDictionary ? 'var(--ok-soft)' : 'var(--surface-3)');
  const missingCount = useMemo(() => lookup.filter((r) => !r.matchedFromDictionary && r.originalVat).length, [lookup]);

  return (
    <Modal title="ДДС № Речник" sub={st?.client} onClose={onClose} width="min(1100px, 96vw)" height="86vh" flush footer={<><div className="spacer" /><button className="btn" onClick={onClose}>Затвори</button></>}>
      <Tabs
        tabs={[
          { key: 'apply', label: 'Приложи към таблицата' },
          { key: 'dict', label: 'Управление на речник' },
          { key: 'transfer', label: 'Прехвърляне от друг клиент' },
        ]}
        value={tab}
        onChange={setTab}
      />
      {tab === 'apply' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="small muted">
            Всеки уникален ДДС № от таблицата с предложения заместител от речника. „Краен ДДС №“ може да се редактира — ръчните промени се оцветяват и
            могат да се добавят в речника.
          </div>
          <div className="row wrap" style={{ gap: 8 }}>
            <button className="btn primary" onClick={() => void apply()}>
              Приложи към таблицата
            </button>
            <button className="btn" onClick={() => void addManual()}>
              <Plus /> Добави ръчните в речника
            </button>
            <button className="btn" disabled={missingCount === 0} onClick={() => void dl('/vat/export-missing', 'post')}>
              <FileDown /> Експорт на липсващите ({missingCount})
            </button>
            <button className="btn ghost" onClick={() => void salesApi.get<VatState>('/vat').then(take)}>
              Обнови
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple">
              <thead>
                <tr>
                  <th>ДДС № (текущ)</th>
                  <th className="num">Брой</th>
                  <th>Контрагент</th>
                  <th style={{ width: 190 }}>Предложен ДДС № (от речника)</th>
                  <th style={{ width: 190 }}>Краен ДДС №</th>
                  <th style={{ width: 150 }}>Статус</th>
                </tr>
              </thead>
              <tbody>
                {lookup.map((r, i) => (
                  <tr key={r.originalVat + i}>
                    <td className="mono">{r.originalVat}</td>
                    <td className="num">{r.rowCount}</td>
                    <td>{r.counterpartyName}</td>
                    <td className="mono" style={{ background: r.matchedFromDictionary ? 'var(--ok-soft)' : 'var(--grid-invalid)' }}>
                      {r.proposedVat}
                    </td>
                    <td style={{ background: finalBg(r) }}>
                      <input
                        className="cell-input mono"
                        value={r.finalVat}
                        onChange={(e) => setLookup(lookup.map((x, j) => (j === i ? { ...x, finalVat: e.target.value, manually: true } : x)))}
                        onBlur={(e) => {
                          if (!e.target.value.trim() && r.originalVat) {
                            void ui.warn('ДДС № Речник', '„Краен ДДС №“ не може да остане празен.');
                            setLookup(lookup.map((x, j) => (j === i ? { ...x, finalVat: r.originalVat } : x)));
                          }
                        }}
                      />
                    </td>
                    <td style={{ whiteSpace: 'nowrap' }}>{status(r)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {tab === 'dict' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="small muted">Речникът на активния клиент. Промените се записват с „Запази“; импортът от Excel записва веднага.</div>
          <div className="row wrap" style={{ gap: 8 }}>
            <button className="btn primary" onClick={() => void saveDict()}>
              <Save /> Запази
            </button>
            <button className="btn" onClick={() => { setDict([...dict, { id: 0, vatSearch: '', vatSubstitute: '', counterpartyName: '' }]); setSelEntry(dict.length); }}>
              <Plus /> Добави ред
            </button>
            <button
              className="btn danger"
              disabled={selEntry == null}
              onClick={async () => {
                if (selEntry == null) return;
                const e = dict[selEntry];
                const ok = await ui.confirm({
                  title: 'Потвърждение',
                  text: `Изтриване на запис?\n  Търсене: ${e.vatSearch}\n  Заместител: ${e.vatSubstitute}\n\nПромяната се записва в базата при натискане на „Запази“.`,
                  defaultNo: true,
                });
                if (ok) {
                  setDict(dict.filter((_, j) => j !== selEntry));
                  setSelEntry(null);
                }
              }}
            >
              <Minus /> Изтрий ред
            </button>
            <span style={{ width: 12 }} />
            <button className="btn" onClick={() => void importDict()}>
              <FileUp /> Импорт от Excel
            </button>
            <button className="btn" onClick={() => void dl('/vat/export')}>
              <Download /> Експорт
            </button>
            <button className="btn" onClick={() => void dl('/vat/template')}>
              <FileDown /> Шаблон
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple">
              <thead>
                <tr>
                  <th style={{ width: 70 }}>ID</th>
                  <th>ДДС № за търсене</th>
                  <th>ДДС № заместител</th>
                  <th>Контрагент (опц.)</th>
                </tr>
              </thead>
              <tbody>
                {dict.map((e, i) => (
                  <tr key={i} className={selEntry === i ? 'selected' : ''} onMouseDown={() => setSelEntry(i)}>
                    <td className="muted">{e.id || ''}</td>
                    {(['vatSearch', 'vatSubstitute', 'counterpartyName'] as const).map((k) => (
                      <td key={k}>
                        <input className={`cell-input ${k !== 'counterpartyName' ? 'mono' : ''}`} value={e[k] ?? ''} onChange={(ev) => setDict(dict.map((x, j) => (j === i ? { ...x, [k]: ev.target.value } : x)))} />
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {tab === 'transfer' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <Callout kind="info">
            Записите от избрания клиент се добавят към речника на активния клиент („{st?.client}“). Съвпадащите „ДДС № за търсене“ се обновяват.
          </Callout>
          <div className="row" style={{ gap: 8 }}>
            <LockToggle locked={transferLocked} onChange={setTransferLocked} />
            <span className="field-label">От клиент:</span>
            <select
              className="select"
              style={{ width: 300, color: transferLocked ? 'transparent' : undefined }}
              disabled={transferLocked || !st?.sources.length}
              value={src}
              onChange={(e) => setSrc(e.target.value ? Number(e.target.value) : '')}
            >
              <option value="">{st?.sources.length ? '— изберете —' : 'Няма други клиенти.'}</option>
              {st?.sources.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
            <span className="small muted">{src ? `Записи: ${srcEntries.length}` : '—'}</span>
            <div className="spacer" />
            <button className="btn primary" disabled={transferLocked || !src || srcEntries.length === 0} onClick={() => void transfer()}>
              Прехвърли
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple">
              <thead>
                <tr>
                  <th>ДДС № за търсене</th>
                  <th>ДДС № заместител</th>
                  <th>Контрагент (опц.)</th>
                </tr>
              </thead>
              <tbody>
                {srcEntries.map((e, i) => (
                  <tr key={i}>
                    <td className="mono">{e.vatSearch}</td>
                    <td className="mono">{e.vatSubstitute}</td>
                    <td>{e.counterpartyName}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </Modal>
  );
}

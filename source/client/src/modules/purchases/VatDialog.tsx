import { useEffect, useMemo, useState } from 'react';
import { Download, FileDown, FileUp, Minus, Plus, RefreshCw, Save } from 'lucide-react';
import { Callout, Modal, Tabs, pickFiles } from '@/components/ui';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { purchasesApi } from './api';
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

// VatLookupRow.Status.
const status = (r: LookupRow) => (!r.originalVat.trim() ? 'Празно' : r.manually ? 'Ръчно' : r.matchedFromDictionary ? 'От речника' : 'Извън речника');

// An edit that moves away from what the dictionary proposed (or from the
// original, when there was no proposal) is a manual override — the FinalVat
// setter's own rule, so editing back to the baseline is not "manual".
const isManual = (r: LookupRow, value: string) =>
  value.trim() !== ((r.matchedFromDictionary ? r.proposedVat : r.originalVat) ?? '').trim();

// PurchaseVatManagementForm — the purchases ДДС № речник: apply to the grid,
// manage the dictionary, transfer from another PURCHASES client.
export function VatDialog({ onClose, onRows }: { onClose: () => void; onRows: (r: RowsReply) => void }) {
  const [tab, setTab] = useState<'apply' | 'dict' | 'transfer'>('apply');
  const [st, setSt] = useState<VatState | null>(null);
  const [lookup, setLookup] = useState<LookupRow[]>([]);
  const [dict, setDict] = useState<Entry[]>([]);
  const [selEntry, setSelEntry] = useState<number | null>(null);
  const [src, setSrc] = useState<number | ''>('');
  const [srcEntries, setSrcEntries] = useState<Entry[]>([]);

  const take = (s: VatState) => {
    setSt(s);
    setLookup(s.lookup.map((r) => ({ ...r, manually: false })));
    setDict(s.dictionary.map((e) => ({ ...e })));
    setSrc((prev) => (prev !== '' && s.sources.some((x) => x.id === prev) ? prev : s.sources[0]?.id ?? ''));
  };

  useEffect(() => {
    void purchasesApi.get<VatState>('/vat').then(take);
  }, []);

  useEffect(() => {
    if (!src) {
      setSrcEntries([]);
      return;
    }
    void purchasesApi.get<{ entries: Entry[] }>('/vat/source/' + src).then((r) => setSrcEntries(r.entries));
  }, [src]);

  const rowsPayload = () => lookup.map((r) => ({ originalVat: r.originalVat, finalVat: r.finalVat, manually: !!r.manually, counterpartyName: r.counterpartyName }));

  const reload = async () => take(await purchasesApi.get<VatState>('/vat'));

  const apply = async () => {
    const r = await purchasesApi.post<{ applied: number; rows?: RowsReply['rows']; summary?: RowsReply['summary']; state: VatState }>('/vat/apply', {
      rows: rowsPayload(),
    });
    if (r.rows && r.summary) onRows({ rows: r.rows, summary: r.summary });
    take(r.state);
  };

  const addManual = async () => take(await purchasesApi.post<VatState>('/vat/add-manual', { rows: rowsPayload() }));

  const saveDict = async (dedupe = false) => {
    const r = await purchasesApi.put<any>('/vat/dictionary', { entries: dict, dedupe });
    if (r?.needsConfirm) {
      const ok = await ui.confirm({ title: r.title ?? 'Дубликати', text: r.message, level: 'warning', defaultNo: true });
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
    take(await purchasesApi.post<VatState>('/vat/import', fd, { busy: 'Импорт на речника…' }));
  };

  const transfer = async () => {
    const s = st?.sources.find((x) => x.id === src);
    if (!s || srcEntries.length === 0) return;
    const ok = await ui.confirm({
      title: 'Прехвърляне',
      text: `Да се прехвърлят ли ${srcEntries.length} записа от „${s.name}“ към „${st?.client}“?\n\nСъществуващите записи със същия ключ ще бъдат обновени.`,
    });
    if (!ok) return;
    take(await purchasesApi.post<VatState>('/vat/transfer', { clientId: s.id }));
  };

  const dl = async (path: string, method: 'get' | 'post' = 'get') => {
    const f = method === 'get' ? await purchasesApi.get<FilePayload>(path) : await purchasesApi.post<FilePayload>(path, {});
    downloadFile(f);
  };

  const finalClass = (r: LookupRow) => (r.manually ? 'manual' : r.matchedFromDictionary ? 'match' : 'same');
  const missingCount = useMemo(() => lookup.filter((r) => !r.matchedFromDictionary && r.originalVat).length, [lookup]);

  return (
    <Modal
      title="ДДС № Речник (Разходи)"
      sub={st?.client}
      onClose={onClose}
      width="min(1160px, 96vw)"
      height="86vh"
      flush
      footer={
        <>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <Tabs
        tabs={[
          { key: 'apply', label: 'Приложи към таблицата' },
          { key: 'dict', label: 'Управление на речник' },
          { key: 'transfer', label: 'Прехвърляне между клиенти' },
        ]}
        value={tab}
        onChange={setTab}
      />

      {tab === 'apply' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="small muted">
            Всеки уникален ДДС № от таблицата с предложения заместител от речника (зелено — намерен, червено — липсва). „Краен ДДС №“ може да се
            редактира. „Запиши ръчните в речника“ натиснете ПРЕДИ „Приложи“ — след това редовете вече носят новия номер.
          </div>
          <div className="row wrap" style={{ gap: 8 }}>
            <button className="btn ghost" onClick={() => void reload()}>
              <RefreshCw /> Обнови
            </button>
            <button className="btn" onClick={() => void addManual()}>
              <Plus /> Запиши ръчните в речника
            </button>
            <button className="btn" disabled={missingCount === 0} onClick={() => void dl('/vat/export-missing', 'post')}>
              <FileDown /> Експорт на липсващи ({missingCount})
            </button>
            <div className="spacer" />
            <span className="small muted">Уникални ДДС номера: {lookup.length}</span>
            <button className="btn primary" onClick={() => void apply()}>
              Приложи
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple pur-table">
              <thead>
                <tr>
                  <th>ДДС № (текущ)</th>
                  <th className="num" style={{ width: 70 }}>Брой</th>
                  <th>Доставчик</th>
                  <th>Предложен ДДС № (от речника)</th>
                  <th style={{ width: 210 }}>Краен ДДС №</th>
                  <th style={{ width: 120 }}>Статус</th>
                </tr>
              </thead>
              <tbody>
                {lookup.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted" style={{ padding: 14 }}>
                      Няма заредени редове.
                    </td>
                  </tr>
                )}
                {lookup.map((r, i) => (
                  <tr key={r.originalVat + '|' + i}>
                    <td className="mono">{r.originalVat}</td>
                    <td className="num">{r.rowCount}</td>
                    <td>{r.counterpartyName}</td>
                    <td className={`mono ${r.matchedFromDictionary ? 'match' : 'miss'}`}>{r.proposedVat}</td>
                    <td className={finalClass(r)}>
                      <input
                        className="cell-input mono"
                        value={r.finalVat}
                        onChange={(e) => {
                          const v = e.target.value;
                          setLookup(lookup.map((x, j) => (j === i ? { ...x, finalVat: v, manually: isManual(x, v) } : x)));
                        }}
                        onBlur={(e) => {
                          if (!e.target.value.trim() && r.originalVat.trim()) {
                            void ui.warn('ДДС № Речник (Разходи)', '„Краен ДДС №“ не може да остане празен.');
                            setLookup(lookup.map((x, j) => (j === i ? { ...x, finalVat: x.matchedFromDictionary ? x.proposedVat : x.originalVat, manually: false } : x)));
                          }
                        }}
                      />
                    </td>
                    <td>{status(r)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {tab === 'dict' && (
        <div className="col" style={{ flex: 1, minHeight: 0, padding: 14, gap: 10 }}>
          <div className="small muted">
            Речникът на активния клиент. „Запази“ записва промените; „Импорт“ и „Прехвърли“ записват веднага. Колоните в Excel са текстови, за да не се
            губят водещи нули.
          </div>
          <div className="row wrap" style={{ gap: 8 }}>
            <button
              className="btn"
              onClick={() => {
                setDict([...dict, { id: 0, vatSearch: '', vatSubstitute: '', counterpartyName: '' }]);
                setSelEntry(dict.length);
              }}
            >
              <Plus /> Ред
            </button>
            <button
              className="btn danger"
              disabled={selEntry == null}
              onClick={() => {
                if (selEntry == null) return;
                setDict(dict.filter((_, j) => j !== selEntry));
                setSelEntry(null);
              }}
            >
              <Minus /> Изтрий
            </button>
            <span style={{ width: 10 }} />
            <button className="btn" onClick={() => void dl('/vat/template')}>
              <FileDown /> Шаблон
            </button>
            <button className="btn" onClick={() => void importDict()}>
              <FileUp /> Импорт
            </button>
            <button className="btn" onClick={() => void dl('/vat/export')}>
              <Download /> Експорт
            </button>
            <div className="spacer" />
            <span className="small muted">Записи: {dict.length}</span>
            <button className="btn primary" onClick={() => void saveDict()}>
              <Save /> Запази
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple pur-table">
              <thead>
                <tr>
                  <th style={{ width: 70 }}>ID</th>
                  <th>ДДС № за търсене</th>
                  <th>ДДС № заместител</th>
                  <th>Доставчик (опц.)</th>
                </tr>
              </thead>
              <tbody>
                {dict.map((e, i) => (
                  <tr key={i} className={selEntry === i ? 'selected' : ''} onMouseDown={() => setSelEntry(i)}>
                    <td className="ro">{e.id || ''}</td>
                    {(['vatSearch', 'vatSubstitute', 'counterpartyName'] as const).map((k) => (
                      <td key={k}>
                        <input
                          className={`cell-input ${k !== 'counterpartyName' ? 'mono' : ''}`}
                          value={e[k] ?? ''}
                          onChange={(ev) => setDict(dict.map((x, j) => (j === i ? { ...x, [k]: ev.target.value } : x)))}
                        />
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
            Записите на избрания клиент от разходи се добавят към речника на „{st?.client}“. Съвпадащите „ДДС № за търсене“ се обновяват.
          </Callout>
          <div className="row" style={{ gap: 8 }}>
            <span className="field-label">Източник:</span>
            <select
              className="select"
              style={{ width: 320 }}
              disabled={!st?.sources.length}
              value={src}
              onChange={(e) => setSrc(e.target.value ? Number(e.target.value) : '')}
            >
              {!st?.sources.length && <option value="">Няма други клиенти.</option>}
              {st?.sources.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
            <span className="small muted">Записи: {src ? srcEntries.length : 0}</span>
            <div className="spacer" />
            <button className="btn primary" disabled={!src || srcEntries.length === 0} onClick={() => void transfer()}>
              Прехвърли
            </button>
          </div>
          <div className="table-wrap" style={{ flex: 1 }}>
            <table className="simple">
              <thead>
                <tr>
                  <th>ДДС № за търсене</th>
                  <th>ДДС № заместител</th>
                  <th>Доставчик (опц.)</th>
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

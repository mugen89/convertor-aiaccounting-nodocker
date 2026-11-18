import { useEffect, useMemo, useState } from 'react';
import { ChevronDown, FileDown, FileText, FolderClosed, Printer, RefreshCw, Save, Trash2 } from 'lucide-react';
import { DataGrid } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { LockToggle, Modal } from '@/components/ui';
import { downloadFile } from '@/lib/api';
import { ui } from '@/lib/ui';
import { foreignApi, type GeneratedFile } from './types';

interface Batch {
  id: number;
  clientId: number;
  clientName: string;
  clientBulstat: string;
  createdAt: string;
  date: string;
  time: string;
  period: string;
  periodTo: string | null;
  documentCount: number;
  protocolCount: number;
  bulgarianCount: number;
  totalBase: string;
  totalTax: string;
  note: string;
}

interface Details {
  batch: Batch;
  header: string;
  hasFiles: boolean;
  protocols: Record<string, string | number>[];
  documents: Record<string, string | number>[];
}

const GROUPINGS = ['Клиент → Дата', 'Дата → Клиент', 'Клиент → Месец на документите', 'Без групиране'];
const SORTS = ['Най-нови първо', 'Най-стари първо', 'По клиент (А-Я)', 'По брой протоколи'];

const collator = new Intl.Collator('bg', { sensitivity: 'base' });

// ForeignArchiveForm.BindProtocols / BindDocuments — read-only, in the
// desktop's column order.
const col = (key: string, header: string, width: number, align?: 'left' | 'right' | 'center'): GridColumn => ({
  key,
  header,
  width,
  align,
  kind: 'text',
  readOnly: true,
});

const PROTOCOL_COLS: GridColumn[] = [
  col('seq', '№', 44, 'right'),
  col('protocolNo', '№ протокол', 110),
  col('protocolDate', 'Дата', 92, 'center'),
  col('supplierName', 'Доставчик', 220),
  col('supplierVat', 'ДДС №', 130),
  col('documentNo', '№ документ', 130),
  col('documentDate', 'Дата документ', 104, 'center'),
  col('marker', 'Маркер', 80),
  col('groundLabel', 'Основание', 110),
  col('rate', 'Ставка', 64, 'right'),
  col('amountBase', 'Данъчна основа', 110, 'right'),
  col('amountTax', 'Начислен ДДС', 104, 'right'),
  col('creditRight', 'Данъчен кредит', 170),
  col('comment', 'Коментар', 220),
];

const DOCUMENT_COLS: GridColumn[] = [
  col('seq', '№', 44, 'right'),
  col('docId', '№ документ', 130),
  col('docDate', 'Дата', 92, 'center'),
  col('supplierName', 'Доставчик', 220),
  col('supplierVat', 'ДДС №', 130),
  col('origin', 'Произход', 90),
  col('protocolNo', '→ протокол', 110),
  col('amountNet', 'Без ДДС', 96, 'right'),
  col('amountTax', 'ДДС', 90, 'right'),
  col('amountTotal', 'Общо', 96, 'right'),
  col('treatment', 'ДДС третиране', 180),
  col('expenseAccount', 'Дт сметка', 90),
  col('payableAccount', 'Кт сметка', 90),
  col('comment', 'Коментар', 220),
];

function gridRows(items: Record<string, string | number>[]): GridRow[] {
  return items.map((it, i) => ({ id: i + 1, v: Object.fromEntries(Object.entries(it).map(([k, v]) => [k, v == null ? '' : String(v)])) }));
}

interface TreeNode {
  key: string;
  text: string;
  children: TreeNode[];
  batch?: Batch;
}

function leafText(b: Batch): string {
  let s = `${b.time}  •  ${b.protocolCount} протокола / ${b.documentCount} документа`;
  if (b.periodTo) s += `  •  ${b.period}`;
  if (b.note.trim()) s += `  •  ${b.note}`;
  return s;
}

// ForeignArchiveForm.Sorted + ResolveGroupNode — groups are created in the
// order their first batch appears in the sorted list.
function buildTree(batches: Batch[], grouping: number, sort: number): TreeNode[] {
  const sorted = batches.slice();
  const newest = (a: Batch, b: Batch) => (a.createdAt < b.createdAt ? 1 : a.createdAt > b.createdAt ? -1 : b.id - a.id);
  if (sort === 1) sorted.sort((a, b) => -newest(a, b));
  else if (sort === 2) sorted.sort((a, b) => collator.compare(a.clientName, b.clientName) || newest(a, b));
  else if (sort === 3) sorted.sort((a, b) => b.protocolCount - a.protocolCount || newest(a, b));
  else sorted.sort(newest);

  const roots: TreeNode[] = [];
  const node = (list: TreeNode[], key: string, text: string) => {
    let n = list.find((x) => x.key === key);
    if (!n) {
      n = { key, text, children: [] };
      list.push(n);
    }
    return n;
  };

  for (const b of sorted) {
    const leaf: TreeNode = { key: 'b:' + b.id, text: leafText(b), children: [], batch: b };
    if (grouping === 0) node(node(roots, 'c:' + b.clientId, b.clientName).children, 'd:' + b.date, b.date).children.push(leaf);
    else if (grouping === 1) node(node(roots, 'd:' + b.date, b.date).children, 'c:' + b.clientId, b.clientName).children.push(leaf);
    else if (grouping === 2) {
      const month = b.periodTo ?? 'без период';
      node(node(roots, 'c:' + b.clientId, b.clientName).children, 'm:' + month, month).children.push(leaf);
    } else roots.push(leaf);
  }
  return roots;
}

// „Предишни генерирания" (ForeignArchiveForm).
export function ArchiveDialog({ initialClientId, onClose }: { initialClientId: number; onClose: () => void }) {
  const [clients, setClients] = useState<{ id: number; name: string }[]>([]);
  const [clientId, setClientId] = useState<number>(initialClientId);
  const [grouping, setGrouping] = useState(0);
  const [sort, setSort] = useState(0);
  const [batches, setBatches] = useState<Batch[]>([]);
  const [selected, setSelected] = useState<number | null>(null);
  const [details, setDetails] = useState<Details | null>(null);
  const [tab, setTab] = useState<'protocols' | 'documents'>('protocols');
  const [note, setNote] = useState('');
  const [lockAll, setLockAll] = useState(true);
  const [loaded, setLoaded] = useState(false);

  const reload = async (cid = clientId) => {
    const r = await foreignApi.get<{ clients: { id: number; name: string }[]; batches: Batch[] }>('/archive?clientId=' + cid);
    setClients(r.clients);
    setBatches(r.batches);
    setLoaded(true);
    if (selected != null && !r.batches.some((b) => b.id === selected)) {
      setSelected(null);
      setDetails(null);
    }
  };

  useEffect(() => {
    void reload(clientId);
  }, [clientId]);

  const tree = useMemo(() => buildTree(batches, grouping, sort), [batches, grouping, sort]);

  const select = async (b: Batch) => {
    setSelected(b.id);
    const d = await foreignApi.get<Details>('/archive/' + b.id);
    setDetails(d);
    setNote(d.batch.note);
  };

  const sel = details && details.batch.id === selected ? details : null;
  const clientName = clients.find((c) => c.id === clientId)?.name ?? '';

  const saveNote = async () => {
    if (!sel) return;
    const r = await foreignApi.post<{ note: string }>(`/archive/${sel.batch.id}/note`, { note });
    setBatches((list) => list.map((b) => (b.id === sel.batch.id ? { ...b, note: r.note } : b)));
    setDetails({ ...sel, batch: { ...sel.batch, note: r.note } });
  };

  // „Печат в PDF" — the desktop's honest placeholder: the data is complete,
  // the template of the printed протокол is not there yet.
  const pdf = async () => {
    if (!sel) return;
    await ui.info(
      'Печат в PDF',
      'Печатът в PDF още не е наличен.\n\n' +
        `Данните за ${sel.batch.protocolCount} протокола вече са записани в архива и са пълни — липсва само образецът (шаблонът) на самия протокол.\n\n` +
        'Дотогава списъкът може да се разгледа тук, а .txt файловете да се запишат отново с бутона „Запиши файловете“.',
    );
  };

  // „Запиши файловете" — the stored contents, byte for byte.
  const rewrite = async () => {
    if (!sel) return;
    const r = await foreignApi.get<{ files: GeneratedFile[] }>(`/archive/${sel.batch.id}/files`);
    if (!r.files.length) return;
    for (const [i, f] of r.files.entries()) setTimeout(() => downloadFile(f), i * 400);
    await ui.info('Готово', 'Записани файлове:\n\n' + r.files.map((f) => f.fileName).join('\n'));
  };

  const remove = async () => {
    if (!sel) return;
    const b = sel.batch;
    const ok = await ui.confirm({
      title: 'Изтриване',
      text:
        'Да се изтрие ли това генериране от архива?\n\n' +
        `${b.clientName} — ${b.date} ${b.time}\n${b.protocolCount} протокола, ${b.documentCount} документа.\n\n` +
        'Записаните .txt файлове НЕ се засягат — изтрива се само записът в архива, заедно с данните за печат на протоколите.',
      danger: true,
      defaultNo: true,
      level: 'warning',
    });
    if (!ok) return;
    await foreignApi.del(`/archive/${b.id}`);
    setSelected(null);
    setDetails(null);
    await reload();
  };

  const removeAll = async () => {
    if (!batches.length) return;
    const scope = clientId === 0 ? 'ВСИЧКИ клиенти' : `клиента „${clientName}“`;
    const first = await ui.confirm({
      title: 'Изтрий всички',
      text:
        `Да се изтрие ли ЦЕЛИЯТ архив за ${scope}?\n\n` +
        `${batches.length} генерирания ще бъдат изтрити безвъзвратно, заедно с данните за печат на протоколите в тях.\n\n` +
        'Записаните .txt файлове на диска НЕ се засягат.',
      danger: true,
      defaultNo: true,
      level: 'warning',
    });
    if (!first) return;
    // Second confirmation — this one cannot be undone.
    const second = await ui.confirm({ title: 'Изтрий всички', text: 'Сигурни ли сте? Действието е необратимо.', danger: true, defaultNo: true, level: 'warning' });
    if (!second) return;
    await foreignApi.post('/archive/delete-all', { clientId });
    setLockAll(true);
    setSelected(null);
    setDetails(null);
    await reload();
  };

  const renderNodes = (nodes: TreeNode[], depth: number) =>
    nodes.map((n) =>
      n.batch ? (
        <button
          key={n.key}
          className={`ar-leaf ${selected === n.batch.id ? 'selected' : ''}`}
          style={{ paddingLeft: 10 + depth * 18 }}
          onClick={() => void select(n.batch!)}
          title={n.batch.clientName + ' — ' + n.batch.date + ' ' + n.batch.time}
        >
          <FileText /> <span>{n.text}</span>
        </button>
      ) : (
        <div key={n.key}>
          <div className="ar-group" style={{ paddingLeft: 10 + depth * 18 }}>
            <ChevronDown /> {depth === 0 ? <FolderClosed /> : null} {n.text}
          </div>
          {renderNodes(n.children, depth + 1)}
        </div>
      ),
    );

  return (
    <Modal
      title="Предишни генерирания — Чуждестранни документи"
      onClose={onClose}
      width="min(1380px, 97vw)"
      height="90vh"
      flush
      footer={
        <>
          <button className="btn" disabled={!sel || sel.batch.protocolCount === 0} onClick={() => void pdf()}>
            <Printer /> Печат в PDF
          </button>
          <button className="btn" disabled={!sel} onClick={() => void rewrite()} title="Изтегля съхранените файлове — байт по байт като при генерирането">
            <FileDown /> Запиши файловете
          </button>
          <button className="btn danger" disabled={!sel} onClick={() => void remove()}>
            <Trash2 /> Изтрий
          </button>
          <span className="ar-sep" />
          <LockToggle sm locked={lockAll} onChange={setLockAll} label="Заключено изтриване на всичко" />
          <span className={`small ${lockAll ? 'muted' : 'danger-text'}`}>
            {lockAll ? 'Отключете, за да изтриете целия архив.' : 'Ще бъде изтрит архивът на: ' + (clientId === 0 ? 'ВСИЧКИ клиенти' : clientName)}
          </span>
          <button className="btn danger" disabled={lockAll || batches.length === 0} onClick={() => void removeAll()}>
            Изтрий всички
          </button>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div className="ar-filters">
        <span className="field-label">Клиент:</span>
        <select className="select" style={{ width: 240 }} value={clientId} onChange={(e) => setClientId(Number(e.target.value))}>
          <option value={0}>— всички клиенти —</option>
          {clients.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        <span className="field-label">Групиране:</span>
        <select className="select" value={grouping} onChange={(e) => setGrouping(Number(e.target.value))}>
          {GROUPINGS.map((g, i) => (
            <option key={g} value={i}>
              {g}
            </option>
          ))}
        </select>
        <span className="field-label">Подредба:</span>
        <select className="select" value={sort} onChange={(e) => setSort(Number(e.target.value))}>
          {SORTS.map((g, i) => (
            <option key={g} value={i}>
              {g}
            </option>
          ))}
        </select>
        <button className="btn" onClick={() => void reload()}>
          <RefreshCw /> Обнови
        </button>
        <span className="muted small">{loaded ? (batches.length === 0 ? 'Няма записани генерирания.' : `${batches.length} генерирания.`) : ''}</span>
      </div>

      <div className="ar-split">
        <div className="ar-tree">{renderNodes(tree, 0)}</div>
        <div className="ar-details">
          {!sel ? (
            <div className="muted ar-empty">Изберете генериране от списъка.</div>
          ) : (
            <>
              <div className="ar-header">{sel.header}</div>
              <div className="tabs ar-tabs">
                <button className={tab === 'protocols' ? 'active' : ''} onClick={() => setTab('protocols')}>
                  Протоколи ({sel.protocols.length})
                </button>
                <button className={tab === 'documents' ? 'active' : ''} onClick={() => setTab('documents')}>
                  Документи ({sel.documents.length})
                </button>
              </div>
              <div className="ar-grid">
                <DataGrid
                  key={sel.batch.id + tab}
                  columns={tab === 'protocols' ? PROTOCOL_COLS : DOCUMENT_COLS}
                  rows={gridRows(tab === 'protocols' ? sel.protocols : sel.documents)}
                  readOnly
                  storageKey={'foreign.archive.' + tab}
                  emptyText={tab === 'protocols' ? 'В това генериране няма издадени протоколи.' : 'Няма документи.'}
                />
              </div>
              <div className="ar-note">
                <span className="field-label">Бележка:</span>
                <input className="input" style={{ width: 420 }} value={note} onChange={(e) => setNote(e.target.value)} />
                <button className="btn" onClick={() => void saveNote()}>
                  <Save /> Запази бел.
                </button>
              </div>
            </>
          )}
        </div>
      </div>
    </Modal>
  );
}

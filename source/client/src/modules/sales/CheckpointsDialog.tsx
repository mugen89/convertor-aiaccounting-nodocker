import { useEffect, useMemo, useState } from 'react';
import { Pin, RotateCcw, Save, Search, Trash2 } from 'lucide-react';
import { Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { salesApi } from './SalesPage';
import type { SalesState } from './types';

interface Item {
  id: number;
  module: string;
  takenAt: string;
  kind: string;
  kindLabel: string;
  pinned: boolean;
  label: string;
  client: string;
  otherClient: boolean;
  rows: number;
  source: string;
}

// CheckpointForm — „Запазени състояния": newest first, find box, restore
// (double-click), save now (pinned), delete, clear the automatic ones / all.
export function CheckpointsDialog({ hasData, onClose, onRestored }: { hasData: boolean; onClose: () => void; onRestored: (s: SalesState) => void }) {
  const [items, setItems] = useState<Item[]>([]);
  const [q, setQ] = useState('');
  const [sel, setSel] = useState<number | null>(null);
  const [status, setStatus] = useState('');

  const load = async () => {
    const r = await salesApi.get<{ items: Item[] }>('/checkpoints');
    setItems(r.items);
  };
  useEffect(() => {
    void load();
  }, []);

  const shown = useMemo(() => {
    const n = q.trim().toLowerCase();
    if (!n) return items;
    return items.filter((i) => [i.label, i.client, i.kindLabel, i.takenAt, i.source].some((s) => (s ?? '').toLowerCase().includes(n)));
  }, [items, q]);

  const selected = items.find((i) => i.id === sel);

  const saveNow = async () => {
    if (!hasData) {
      await ui.info('Запазени състояния', 'Няма заредени данни за запазване.');
      return;
    }
    const label = await ui.prompt({ title: 'Запази състояние', label: 'Име (по желание):', value: '' });
    if (label === null) return;
    await salesApi.post('/checkpoints', { label });
    await load();
    setStatus('Състоянието е запазено.');
  };

  const restore = async (it: Item) => {
    const warning = it.otherClient
      ? `\n\n⚠ Състоянието е запазено при клиент „${it.client}“, а активният е различен. ДДС дневникът на редовете може да не се разпознае.`
      : '';
    const ok = await ui.confirm({
      title: 'Възстановяване на състояние',
      text: `Текущата таблица ще бъде заменена със състоянието от ${it.takenAt.slice(0, 16)} (${it.rows} реда).\n\nТекущото състояние се запазва автоматично преди замяната.${warning}\n\nДа продължим ли?`,
      level: 'warning',
      defaultNo: true,
    });
    if (!ok) return;
    try {
      const s = await salesApi.post<SalesState>(`/checkpoints/${it.id}/restore`, {}, { busy: 'Възстановяване…' });
      onRestored(s);
    } catch {
      /* shown */
    }
  };

  const remove = async () => {
    if (!selected) return;
    const ok = await ui.confirm({ title: 'Изтриване', text: `Да се изтрие ли състоянието от ${selected.takenAt.slice(0, 16)}?`, danger: true, defaultNo: true });
    if (!ok) return;
    await salesApi.del(`/checkpoints/${selected.id}`);
    setSel(null);
    await load();
  };

  const clear = async (onlyAuto: boolean) => {
    const what = onlyAuto ? 'всички АВТОМАТИЧНИ състояния (ръчно запазените остават)' : 'ВСИЧКИ състояния, включително ръчно запазените';
    const ok = await ui.confirm({ title: 'Изчистване на състоянията', text: `Да се изтрият ли ${what}?\n\nДействието е необратимо.`, danger: true, defaultNo: true });
    if (!ok) return;
    const r = await salesApi.post<{ removed: number }>('/checkpoints/clear', { onlyAuto });
    await load();
    setStatus(`Изтрити са ${r.removed} състояния.`);
  };

  return (
    <Modal
      title="Запазени състояния"
      sub="Модул: Приходи"
      onClose={onClose}
      width="min(1080px, 96vw)"
      height="80vh"
      footer={
        <>
          <span className="small muted">{status || 'Двойно щракване — възстановява. Автоматичните се пазят до последните 20.'}</span>
          <div className="spacer" />
          <button className="btn" onClick={() => void clear(true)}>
            Изчисти автоматичните
          </button>
          <button className="btn danger" onClick={() => void clear(false)}>
            Изчисти всички
          </button>
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <div className="row" style={{ gap: 8 }}>
          <div className="search">
            <Search />
            <input className="input" placeholder="Търсене…" value={q} onChange={(e) => setQ(e.target.value)} />
          </div>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void saveNow()}>
            <Save /> Запази сега
          </button>
          <button className="btn" disabled={!selected} onClick={() => selected && void restore(selected)}>
            <RotateCcw /> Възстанови
          </button>
          <button className="btn danger" disabled={!selected} onClick={() => void remove()}>
            <Trash2 /> Изтрий
          </button>
        </div>
        <div className="table-wrap" style={{ flex: 1 }}>
          <table className="simple">
            <thead>
              <tr>
                <th style={{ width: 150 }}>Дата</th>
                <th>Име</th>
                <th style={{ width: 170 }}>Повод</th>
                <th>Клиент</th>
                <th className="num" style={{ width: 80 }}>Редове</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((i) => (
                <tr
                  key={i.id}
                  className={sel === i.id ? 'selected' : ''}
                  onMouseDown={() => setSel(i.id)}
                  onDoubleClick={() => void restore(i)}
                  style={i.otherClient ? { background: 'var(--warn-soft)' } : undefined}
                >
                  <td className="nowrap">{i.takenAt}</td>
                  <td>
                    {i.pinned && <Pin size={12} style={{ marginRight: 4, color: 'var(--accent)' }} />}
                    {i.label}
                  </td>
                  <td>{i.kindLabel}</td>
                  <td>{i.client}</td>
                  <td className="num">{i.rows}</td>
                </tr>
              ))}
              {shown.length === 0 && (
                <tr>
                  <td colSpan={5} className="muted" style={{ padding: 16, textAlign: 'center' }}>
                    Няма запазени състояния.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </Modal>
  );
}

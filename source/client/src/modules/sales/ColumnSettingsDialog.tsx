import { useEffect, useState } from 'react';
import { ArrowDown, ArrowUp, GripVertical } from 'lucide-react';
import { Modal } from '@/components/ui';
import { moduleApi } from '@/lib/api';

interface Col {
  key: string;
  header: string;
  visible: boolean;
}

// ColumnSettingsForm — the client's column profile: tick to show, drag (or the
// arrows) to reorder, optionally load another client's profile. The save target
// is always the active client. Shared by the modules that keep a per-client
// column profile (each passes its own api base).
export function ColumnSettingsDialog({
  onClose,
  onSaved,
  module = 'sales',
}: {
  onClose: () => void;
  onSaved: (state: unknown) => void;
  module?: string;
}) {
  const api = moduleApi(module);
  const [cols, setCols] = useState<Col[]>([]);
  const [target, setTarget] = useState('');
  const [sources, setSources] = useState<{ id: number; name: string }[]>([]);
  const [source, setSource] = useState<number | ''>('');
  const [sel, setSel] = useState<number | null>(null);
  const [drag, setDrag] = useState<number | null>(null);

  useEffect(() => {
    void api.get<{ target: string; columns: Col[]; sources: { id: number; name: string }[] }>('/client/columns').then((r) => {
      setCols(r.columns);
      setTarget(r.target);
      setSources(r.sources);
      setSource(r.sources[0]?.id ?? '');
    });
  }, []);

  const moveTo = (from: number, to: number) => {
    if (to < 0 || to >= cols.length || from === to) return;
    const next = cols.slice();
    const [it] = next.splice(from, 1);
    next.splice(to, 0, it);
    setCols(next);
    setSel(to);
  };

  const load = async () => {
    if (!source) return;
    const r = await api.get<{ columns: Col[] }>('/client/columns/from/' + source);
    setCols(r.columns);
  };

  const save = async () => {
    const s = await api.put<unknown>('/client/columns', { columns: cols });
    onSaved(s);
  };

  return (
    <Modal
      title="Колони"
      sub={'Профил за: ' + (target || '(без избран клиент)')}
      onClose={onClose}
      width={520}
      height="80vh"
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void save()}>
            OK
          </button>
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 10, height: '100%' }}>
        <div className="row" style={{ gap: 6 }}>
          <select className="select grow" value={source} disabled={sources.length === 0} onChange={(e) => setSource(Number(e.target.value))}>
            {sources.length === 0 && <option value="">(няма други клиенти)</option>}
            {sources.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </select>
          <button className="btn" disabled={!source} onClick={() => void load()}>
            Зареди
          </button>
          <button className="btn icon" disabled={sel == null || sel === 0} onClick={() => sel != null && moveTo(sel, sel - 1)} title="Нагоре">
            <ArrowUp />
          </button>
          <button className="btn icon" disabled={sel == null || sel === cols.length - 1} onClick={() => sel != null && moveTo(sel, sel + 1)} title="Надолу">
            <ArrowDown />
          </button>
        </div>
        <div className="table-wrap" style={{ flex: 1 }}>
          {cols.map((c, i) => (
            <div
              key={c.key}
              draggable
              onDragStart={() => setDrag(i)}
              onDragOver={(e) => e.preventDefault()}
              onDrop={() => {
                if (drag != null) moveTo(drag, i);
                setDrag(null);
              }}
              onMouseDown={() => setSel(i)}
              className="row"
              style={{
                gap: 8,
                padding: '5px 8px',
                borderBottom: '1px solid var(--grid-line)',
                background: sel === i ? 'var(--accent-soft)' : undefined,
                cursor: 'grab',
              }}
            >
              <GripVertical size={14} color="var(--text-3)" />
              <input
                type="checkbox"
                checked={c.visible}
                onChange={(e) => setCols(cols.map((x, j) => (j === i ? { ...x, visible: e.target.checked } : x)))}
              />
              <span>{c.header}</span>
            </div>
          ))}
        </div>
      </div>
    </Modal>
  );
}

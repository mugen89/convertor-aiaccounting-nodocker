import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { FolderOpen, GripVertical, RefreshCw, Save, Trash2, X } from 'lucide-react';
import { Callout, Modal, pickFiles } from '@/components/ui';
import { moduleApi } from '@/lib/api';
import { ui } from '@/lib/ui';

// The "Динамичен импорт" dialog shared by every module: pick a file, read its
// title row, map source columns onto the module's target fields (drag a column
// onto a field, or pick it from the field's list), optionally save the mapping
// as a template, import. A saved mapping resolves against the loaded file by
// header text first and column index second — survives mild reordering AND
// mild renaming.

export interface TargetField {
  key: string;
  name: string;
  kind: 'mandatory' | 'setLater' | 'fromSettings' | 'optional';
  hint?: string;
}

interface SourceColumn {
  index: number;
  header: string;
  display: string;
  letter: string;
}

interface Template {
  id: number;
  name: string;
  titleRowIndex: number;
  dateOrder: string;
  mappings: { targetField: string; sourceHeader: string; sourceColumnIndex: number }[];
}

interface Mapping {
  // the resolved column, when the file is loaded
  column: SourceColumn | null;
  // the saved (unresolved) reference from a template
  savedHeader?: string;
  savedIndex?: number;
}

const DATE_ORDERS = [
  { code: 'DMY', label: 'Ден.Месец.Година (ден.месец.година)' },
  { code: 'YMD', label: 'Година-Месец-Ден (година-месец-ден)' },
  { code: 'MDY', label: 'Месец/Ден/Година (месец/ден/година)' },
];

export function DynamicImportDialog<R>(props: {
  module: string;
  title?: string;
  intro?: ReactNode;
  onClose: () => void;
  onImported: (result: R) => void;
}) {
  const api = useMemo(() => moduleApi(props.module), [props.module]);
  const [fields, setFields] = useState<TargetField[]>([]);
  const [templates, setTemplates] = useState<Template[]>([]);
  const [templateId, setTemplateId] = useState<number | ''>('');
  const [token, setToken] = useState<string | null>(null);
  const [fileName, setFileName] = useState('');
  const [titleRow, setTitleRow] = useState(1);
  const [dateOrder, setDateOrder] = useState('DMY');
  const [columns, setColumns] = useState<SourceColumn[]>([]);
  const [map, setMap] = useState<Record<string, Mapping>>({});
  const [dragCol, setDragCol] = useState<SourceColumn | null>(null);
  const [dropOver, setDropOver] = useState<string | null>(null);

  useEffect(() => {
    void api.get<{ fields: TargetField[]; templates: Template[] }>('/dynamic/fields').then((r) => {
      setFields(r.fields);
      setTemplates(r.templates);
    });
  }, [api]);

  const resolve = (m: Mapping, cols: SourceColumn[]): Mapping => {
    if (m.column) {
      // re-resolve by the column's header against a refreshed file
      const byHeader = cols.find((c) => c.header.trim().toLowerCase() === m.column!.header.trim().toLowerCase() && m.column!.header.trim() !== '');
      if (byHeader) return { column: byHeader };
      const byIndex = cols[m.column.index];
      return { column: byIndex ?? null, savedHeader: m.column.header, savedIndex: m.column.index };
    }
    if (m.savedIndex === undefined && !m.savedHeader) return m;
    let match: SourceColumn | undefined;
    if (m.savedHeader && m.savedHeader.trim()) match = cols.find((c) => c.header.trim().toLowerCase() === m.savedHeader!.trim().toLowerCase());
    if (!match && m.savedIndex !== undefined && m.savedIndex >= 0 && m.savedIndex < cols.length) match = cols[m.savedIndex];
    return match ? { column: match } : m;
  };

  const refresh = async (useToken?: string, row?: number) => {
    const t = useToken ?? token;
    if (!t) {
      await ui.info('Динамичен импорт', 'Първо изберете файл.');
      return;
    }
    const fd = new FormData();
    fd.append('token', t);
    fd.append('titleRow', String((row ?? titleRow) - 1));
    const r = await api.post<{ token: string; fileName: string; columns: SourceColumn[] }>('/dynamic/inspect', fd, { busy: 'Четене на колоните…' });
    setColumns(r.columns);
    setMap((prev) => {
      const next: Record<string, Mapping> = {};
      for (const k in prev) next[k] = resolve(prev[k], r.columns);
      return next;
    });
  };

  const browse = async () => {
    const files = await pickFiles('.xls,.xlsx');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0], files[0].name);
    fd.append('titleRow', String(titleRow - 1));
    const r = await api.post<{ token: string; fileName: string; columns: SourceColumn[] }>('/dynamic/inspect', fd, { busy: 'Качване на файла…' });
    setToken(r.token);
    setFileName(r.fileName);
    setColumns(r.columns);
    setMap((prev) => {
      const next: Record<string, Mapping> = {};
      for (const k in prev) next[k] = resolve(prev[k], r.columns);
      return next;
    });
  };

  const applyTemplate = (id: number | '') => {
    setTemplateId(id);
    const t = templates.find((x) => x.id === id);
    if (!t) return;
    setTitleRow(Math.max(1, t.titleRowIndex + 1));
    setDateOrder((t.dateOrder || 'DMY').toUpperCase());
    const next: Record<string, Mapping> = {};
    for (const m of t.mappings) {
      if (!fields.some((f) => f.key === m.targetField)) continue;
      next[m.targetField] = resolve({ column: null, savedHeader: m.sourceHeader, savedIndex: m.sourceColumnIndex }, columns);
    }
    setMap(next);
  };

  const buildTemplate = (name: string, id: number): Template => ({
    id,
    name,
    titleRowIndex: titleRow - 1,
    dateOrder,
    mappings: fields
      .filter((f) => map[f.key]?.column)
      .map((f) => ({ targetField: f.key, sourceHeader: map[f.key]!.column!.header ?? '', sourceColumnIndex: map[f.key]!.column!.index })),
  });

  const selected = templates.find((t) => t.id === templateId);

  const saveAs = async () => {
    const name = await ui.prompt({ title: 'Запази шаблон като…', label: 'Име на шаблона:' });
    if (!name || !name.trim()) return;
    if (templates.some((t) => t.name.toLowerCase() === name.trim().toLowerCase())) {
      await ui.info('Динамичен импорт', 'Вече има шаблон с това име.');
      return;
    }
    const r = await api.post<{ id: number; templates: Template[] }>('/templates', { template: buildTemplate(name.trim(), 0), asNew: true });
    setTemplates(r.templates);
    setTemplateId(r.id);
  };

  const save = async () => {
    if (!selected) return saveAs();
    const r = await api.post<{ id: number; templates: Template[] }>('/templates', { template: buildTemplate(selected.name, selected.id), asNew: false });
    setTemplates(r.templates);
    setTemplateId(r.id);
  };

  const remove = async () => {
    if (!selected) return;
    const ok = await ui.confirm({ title: 'Потвърждение', text: `Да изтрия шаблон „${selected.name}“?`, danger: true, defaultNo: true });
    if (!ok) return;
    const r = await api.del<{ templates: Template[] }>('/templates/' + selected.id);
    setTemplates(r.templates);
    setTemplateId('');
  };

  const mandatoryOk = fields.filter((f) => f.kind === 'mandatory').every((f) => map[f.key]?.column);
  const canImport = !!token && columns.length > 0 && mandatoryOk;

  const doImport = async () => {
    if (!token) return;
    const t = buildTemplate(selected?.name ?? '(ad-hoc)', selected?.id ?? 0);
    try {
      const r = await api.post<R>('/dynamic/import', { token, template: t }, { busy: 'Импорт…' });
      props.onImported(r);
    } catch {
      /* dialog stays open */
    }
  };

  const setField = (key: string, col: SourceColumn | null) => setMap((m) => ({ ...m, [key]: { column: col } }));

  const indicator = (f: TargetField) => {
    if (f.kind === 'mandatory') return <span style={{ color: 'var(--danger)', fontWeight: 800 }}>*</span>;
    if (f.kind === 'setLater') return <span style={{ color: 'var(--warn-strong)', fontWeight: 800 }} title="Може да се попълни по-късно от таблицата">!</span>;
    if (f.kind === 'fromSettings') return <span style={{ color: 'var(--text-3)' }} title="Ако липсва — от настройките на клиента">⚙</span>;
    return <span />;
  };

  return (
    <Modal
      title={props.title ?? 'Динамичен импорт'}
      onClose={props.onClose}
      width={1040}
      height="88vh"
      footer={
        <>
          <span className="small muted">
            <span style={{ color: 'var(--danger)', fontWeight: 800 }}>*</span> задължително ·{' '}
            <span style={{ color: 'var(--warn-strong)', fontWeight: 800 }}>!</span> може да се попълни след импорта
          </span>
          <div className="spacer" />
          <button className="btn primary" disabled={!canImport} onClick={() => void doImport()}>
            Импорт
          </button>
          <button className="btn" onClick={props.onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 12, height: '100%' }}>
        {props.intro}
        <div className="row wrap" style={{ gap: 8 }}>
          <span className="field-label">Шаблон:</span>
          <select className="select" style={{ width: 260 }} value={templateId} onChange={(e) => applyTemplate(e.target.value ? Number(e.target.value) : '')}>
            <option value="">— Изберете шаблон —</option>
            {templates.map((t) => (
              <option key={t.id} value={t.id}>
                {t.name}
              </option>
            ))}
          </select>
          <button className="btn" onClick={() => void save()}>
            <Save /> Запази
          </button>
          <button className="btn" onClick={() => void saveAs()}>
            Запази като…
          </button>
          <button className="btn danger" disabled={!selected} onClick={() => void remove()}>
            <Trash2 /> Изтрий
          </button>
        </div>

        <div className="row wrap" style={{ gap: 8 }}>
          <span className="field-label">Файл:</span>
          <input className="input" style={{ width: 300 }} readOnly value={fileName} placeholder="(не е избран)" />
          <button className="btn" onClick={() => void browse()}>
            <FolderOpen /> Преглед…
          </button>
          <span className="field-label" style={{ marginLeft: 10 }}>
            Заглавен ред:
          </span>
          <input
            className="input"
            type="number"
            min={1}
            max={1000}
            style={{ width: 70 }}
            value={titleRow}
            onChange={(e) => setTitleRow(Math.max(1, Math.min(1000, Number(e.target.value) || 1)))}
          />
          <span className="field-label" style={{ marginLeft: 10 }}>
            Формат на датите:
          </span>
          <select className="select" value={dateOrder} onChange={(e) => setDateOrder(e.target.value)}>
            {DATE_ORDERS.map((d) => (
              <option key={d.code} value={d.code}>
                {d.label}
              </option>
            ))}
          </select>
          <button className="btn" disabled={!token} onClick={() => void refresh()}>
            <RefreshCw /> Обнови колоните
          </button>
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: '300px 1fr', gap: 14, flex: 1, minHeight: 0 }}>
          <div className="col" style={{ minHeight: 0 }}>
            <div className="field-label">Колони от файла (плъзнете)</div>
            <div className="table-wrap" style={{ flex: 1, minHeight: 200 }}>
              {columns.length === 0 ? (
                <div className="muted small" style={{ padding: 12 }}>
                  Изберете файл — колоните от заглавния ред ще се покажат тук.
                </div>
              ) : (
                columns.map((c) => (
                  <div
                    key={c.index}
                    draggable
                    onDragStart={(e) => {
                      setDragCol(c);
                      e.dataTransfer.setData('text/plain', String(c.index));
                      e.dataTransfer.effectAllowed = 'copy';
                    }}
                    onDragEnd={() => setDragCol(null)}
                    className="row"
                    style={{ gap: 6, padding: '6px 8px', borderBottom: '1px solid var(--grid-line)', cursor: 'grab', fontSize: 12.5 }}
                  >
                    <GripVertical size={14} color="var(--text-3)" />
                    {c.display}
                  </div>
                ))
              )}
            </div>
          </div>

          <div className="col" style={{ minHeight: 0 }}>
            <div className="field-label">Целеви полета (* = задължителни)</div>
            <div className="table-wrap" style={{ flex: 1 }}>
              <table className="simple">
                <tbody>
                  {fields.map((f) => {
                    const m = map[f.key];
                    const pending = !m?.column && (m?.savedHeader || m?.savedIndex !== undefined);
                    return (
                      <tr
                        key={f.key}
                        onDragOver={(e) => {
                          if (dragCol) {
                            e.preventDefault();
                            setDropOver(f.key);
                          }
                        }}
                        onDragLeave={() => setDropOver((d) => (d === f.key ? null : d))}
                        onDrop={(e) => {
                          e.preventDefault();
                          if (dragCol) setField(f.key, dragCol);
                          setDragCol(null);
                          setDropOver(null);
                        }}
                        style={dropOver === f.key ? { outline: '2px dashed var(--accent)', outlineOffset: -2 } : undefined}
                      >
                        <td style={{ width: 22, textAlign: 'center' }}>{indicator(f)}</td>
                        <td style={{ width: 210, fontWeight: 600 }}>{f.name}</td>
                        <td>
                          {pending ? (
                            <span className="badge warn" title="Шаблонът сочи колона, която ще се свърже след зареждане на файла">
                              {m!.savedHeader ? m!.savedHeader : '[' + toLetter(m!.savedIndex ?? -1) + ']'} (от шаблон, файлът не е зареден)
                            </span>
                          ) : (
                            <select
                              className="select sm"
                              style={{ width: '100%', background: m?.column ? 'var(--accent-soft)' : undefined }}
                              value={m?.column ? String(m.column.index) : ''}
                              disabled={columns.length === 0}
                              onChange={(e) => {
                                const idx = e.target.value === '' ? null : Number(e.target.value);
                                setField(f.key, idx === null ? null : columns.find((c) => c.index === idx) ?? null);
                              }}
                            >
                              <option value="">—</option>
                              {columns.map((c) => (
                                <option key={c.index} value={c.index}>
                                  {c.display}
                                </option>
                              ))}
                            </select>
                          )}
                        </td>
                        <td style={{ width: 34 }}>
                          <button className="btn ghost icon sm" disabled={!m} title="Изчисти" onClick={() => setMap((x) => {
                            const n = { ...x };
                            delete n[f.key];
                            return n;
                          })}>
                            <X />
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            {!mandatoryOk && columns.length > 0 && (
              <div style={{ marginTop: 8 }}>
                <Callout kind="warn">Маркирайте всички задължителни полета (*), за да разрешите импорта.</Callout>
              </div>
            )}
          </div>
        </div>
      </div>
    </Modal>
  );
}

function toLetter(idx: number): string {
  if (idx < 0) return '?';
  let n = idx + 1;
  let s = '';
  while (n > 0) {
    const rem = (n - 1) % 26;
    s = String.fromCharCode(65 + rem) + s;
    n = Math.floor((n - 1) / 26);
  }
  return s;
}

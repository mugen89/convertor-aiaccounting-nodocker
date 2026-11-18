import { useEffect, useState } from 'react';
import { FileSpreadsheet, FileText, HelpCircle, Shuffle, Sparkles, Upload } from 'lucide-react';
import { Callout, Modal, pickFiles } from '@/components/ui';
import { downloadFile, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { salesApi } from './SalesPage';
import type { ImportSourceInfo, ImportTemplate, SalesState } from './types';
import { DynamicImportDialog } from '@/modules/shared/DynamicImportDialog';

interface Props {
  onClose: () => void;
  onImported: (s: SalesState, result?: { seedDiaryId?: number | null; openMissingEik?: boolean }) => void;
}

// ExcelImportForm + ExcelOthersImportForm + CsvImportForm + ForcedImportValuesForm
// in one dialog. Picking a source asks for the file first, then — for the
// "Други формати" without a payment column — the two forced values, exactly in
// the desktop's order (file first, so nobody answers questions only to cancel
// the file dialog).
export function ImportDialog({ onClose, onImported }: Props) {
  const [sources, setSources] = useState<ImportSourceInfo[]>([]);
  const [templates, setTemplates] = useState<ImportTemplate[]>([]);
  const [templateId, setTemplateId] = useState<number | ''>('');
  const [forced, setForced] = useState<null | { source: ImportSourceInfo; files: File[] }>(null);
  const [docType, setDocType] = useState<'invoice' | 'credit'>('invoice');
  const [payment, setPayment] = useState<'cash' | 'bank'>('cash');
  const [dynamicOpen, setDynamicOpen] = useState(false);

  useEffect(() => {
    void salesApi.get<{ sources: ImportSourceInfo[]; templates: ImportTemplate[] }>('/sources').then((r) => {
      setSources(r.sources);
      setTemplates(r.templates);
    });
  }, []);

  const runImport = async (source: ImportSourceInfo, files: File[], extra?: Record<string, string>) => {
    const fd = new FormData();
    fd.append('source', source.key);
    for (const f of files) fd.append('file', f, f.name);
    if (extra) for (const k in extra) fd.append(k, extra[k]);
    const r = await salesApi.post<{ result: any; state: SalesState }>('/import', fd, { busy: 'Импорт на ' + source.label + '…' });
    onImported(r.state, r.result);
  };

  const pick = async (source: ImportSourceInfo) => {
    const files = await pickFiles(source.accept, source.multiFile);
    if (!files.length) return;
    if (source.forced) {
      setForced({ source, files });
      return;
    }
    try {
      await runImport(source, files);
    } catch {
      /* the error dialog was shown; stay on the picker */
    }
  };

  const sample = async (source: ImportSourceInfo) => {
    const f = await salesApi.get<FilePayload>('/samples/' + source.key);
    downloadFile(f);
  };

  const staticTemplate = async () => {
    const f = await salesApi.get<FilePayload>('/static-template');
    downloadFile(f);
  };

  const fromTemplate = async () => {
    const t = templates.find((x) => x.id === templateId);
    if (!t) return;
    const files = await pickFiles('.xls,.xlsx');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0], files[0].name);
    try {
      const r = await salesApi.post<{ result: any; state: SalesState }>(`/templates/${t.id}/import`, fd, { busy: 'Импорт по шаблон „' + t.name + '“…' });
      onImported(r.state, r.result);
    } catch {
      /* stay */
    }
  };

  const main = sources.filter((s) => s.group === 'main' && s.key !== 'Static');
  const others = sources.filter((s) => s.group === 'others');
  const csv = sources.filter((s) => s.group === 'csv');
  const stat = sources.find((s) => s.key === 'Static');

  if (dynamicOpen) {
    return (
      <DynamicImportDialog
        module="sales"
        title="Динамичен импорт — приходи"
        onClose={() => setDynamicOpen(false)}
        onImported={(r: { result: any; state: SalesState }) => onImported(r.state, r.result)}
      />
    );
  }

  if (forced) {
    return (
      <Modal
        title="Задаване на тип документ и плащане"
        sub={forced.source.label + ' · ' + forced.files.map((f) => f.name).join(', ')}
        onClose={() => setForced(null)}
        width={480}
        footer={
          <>
            <div className="spacer" />
            <button
              className="btn primary"
              onClick={async () => {
                try {
                  await runImport(forced.source, forced.files, { docType, payment });
                } catch {
                  /* e.g. no matching payment definition — stay in this step */
                }
              }}
            >
              Продължи
            </button>
            <button className="btn" onClick={() => setForced(null)}>
              Отказ
            </button>
          </>
        }
      >
        <div className="col" style={{ gap: 14 }}>
          <Callout kind="info">
            Файлът „{forced.source.label}“ не съдържа тип плащане/документ. Изберете стойности — те се прилагат на всички редове и остават
            редактируеми в таблицата след импорта.
          </Callout>
          <div className="row" style={{ gap: 28, alignItems: 'flex-start' }}>
            <fieldset style={{ border: '1px solid var(--border)', borderRadius: 6, padding: '8px 14px 10px' }}>
              <legend className="field-label">Тип документ</legend>
              <div className="col" style={{ gap: 6 }}>
                <label className="check">
                  <input type="radio" checked={docType === 'invoice'} onChange={() => setDocType('invoice')} /> Фактура
                </label>
                <label className="check">
                  <input type="radio" checked={docType === 'credit'} onChange={() => setDocType('credit')} /> Кредитно известие
                </label>
              </div>
            </fieldset>
            <fieldset style={{ border: '1px solid var(--border)', borderRadius: 6, padding: '8px 14px 10px' }}>
              <legend className="field-label">Тип плащане</legend>
              <div className="col" style={{ gap: 6 }}>
                <label className="check">
                  <input type="radio" checked={payment === 'cash'} onChange={() => setPayment('cash')} /> В брой
                </label>
                <label className="check">
                  <input type="radio" checked={payment === 'bank'} onChange={() => setPayment('bank')} /> По сметка
                </label>
              </div>
            </fieldset>
          </div>
        </div>
      </Modal>
    );
  }

  // A render helper, not a component: a component declared inside render
  // would be a new type on every render and remount its buttons each time.
  const sourceButton = (s: ImportSourceInfo, icon?: JSX.Element) => (
    <div key={s.key} className="row" style={{ gap: 6 }}>
      <button className="btn lg grow" style={{ justifyContent: 'flex-start' }} onClick={() => void pick(s)}>
        {icon ?? <FileSpreadsheet />} {s.label}
        {s.multiFile && <span className="badge info" style={{ marginLeft: 'auto' }}>няколко файла</span>}
      </button>
      {s.sample && (
        <button className="btn icon lg" title="Примерен файл (само за справка)" onClick={() => void sample(s)}>
          <HelpCircle />
        </button>
      )}
    </div>
  );

  return (
    <Modal
      title="Импорт"
      sub="Изберете формата на файла"
      onClose={onClose}
      width={880}
      footer={
        <>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 16 }}>
        <Callout kind="warn">
          Бутоните „?“ дават примерни шаблони САМО за справка — показват очаквания формат (заглавия, начален ред, формат на датите, валидации) за
          съответния пример. Не въвеждайте собствени данни в тях. Ако няма готов шаблон за Вашия файл, ползвайте „Шаблон“ и „Базов Файл“ или „Динамичен
          импорт“.
        </Callout>

        {sources.length === 0 && <div className="small muted">Зареждане на форматите…</div>}
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 18 }}>
          <div className="col" style={{ gap: 8 }}>
            <div className="field-label">Excel формати</div>
            {main.map((s) => (
              sourceButton(s)
            ))}
            {stat && (
              <div className="row" style={{ gap: 6 }}>
                <button className="btn lg grow" style={{ justifyContent: 'flex-start' }} onClick={() => void pick(stat)}>
                  <FileSpreadsheet /> {stat.label}
                </button>
                <button className="btn lg" title="Празен шаблон с 16-те колони на Базовия файл" onClick={() => void staticTemplate()}>
                  Шаблон
                </button>
              </div>
            )}
          </div>

          <div className="col" style={{ gap: 8 }}>
            <div className="field-label">Други формати</div>
            <div className="small muted" style={{ marginTop: -2 }}>
              Тези формати не съдържат тип плащане (и обикновено тип документ) — след избор на файл ще бъдете попитани какви стойности да се
              приложат. Изключение: „Нотариус“ носи и двете колони.
            </div>
            {others.map((s) => (
              sourceButton(s)
            ))}

            <div className="field-label" style={{ marginTop: 10 }}>
              CSV / TXT
            </div>
            <div className="small muted" style={{ marginTop: -2 }}>
              Може да посочите един или повече файлове наведнъж — документите се обединяват по номер.
            </div>
            {csv.map((s) => (
              sourceButton(s, <FileText />)
            ))}

            <div className="field-label" style={{ marginTop: 10 }}>
              Непознат формат
            </div>
            <button className="btn lg" style={{ justifyContent: 'flex-start' }} onClick={() => setDynamicOpen(true)}>
              <Shuffle /> Динамичен импорт
            </button>
            <div className="row" style={{ gap: 6 }}>
              <select
                className="select grow"
                value={templateId}
                disabled={templates.length === 0}
                onChange={(e) => setTemplateId(e.target.value ? Number(e.target.value) : '')}
              >
                {templates.length === 0 ? <option value="">(няма запазени шаблони)</option> : <option value="">— няма избран шаблон —</option>}
                {templates.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.name}
                  </option>
                ))}
              </select>
              <button className="btn" disabled={!templateId} onClick={() => void fromTemplate()} title="Импорт от запазен шаблон">
                <Sparkles /> Импорт по шаблон…
              </button>
            </div>
          </div>
        </div>
        <div className="small muted row" style={{ gap: 6 }}>
          <Upload size={14} /> Файлът се използва само за обработката; временното копие на сървъра се изтрива автоматично.
        </div>
      </div>
    </Modal>
  );
}

export default ImportDialog;
void ui;

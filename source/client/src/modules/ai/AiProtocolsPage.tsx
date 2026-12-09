import { withBase } from '@/lib/basePath';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  BookOpen,
  ChevronDown,
  ChevronRight,
  ClipboardCheck,
  Download,
  FileSpreadsheet,
  FileText,
  FolderOpen,
  ListChecks,
  PencilLine,
  Save,
  Search,
  TableProperties,
} from 'lucide-react';
import { DateInput } from '@/components/DateInput';
import { LockToggle, pickFiles } from '@/components/ui';
import { DataGrid } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { downloadFile, workspaceId, type FilePayload } from '@/lib/api';
import { ui } from '@/lib/ui';
import { LedgerDialog, type LedgerView } from '@/modules/shared/LedgerDialog';
import { useGridView } from '@/modules/shared/useGrid';
import { GREEK_TINT, greekClass, greekTitle } from './greek';
import { ReviewDialog } from './protocols/ReviewDialog';
import { OperationsDialog } from './protocols/OperationsDialog';
import {
  AIPROT_CAPTION,
  aiProtocolsApi,
  isoToBg,
  padLastNo,
  type AiProtocolOptions,
  type AiProtocolSettings,
  type AiProtocolWork,
  type ReviewView,
} from './protocols/types';
import './protocolsMicro.css';

// AI Accounting — Протоколи (desktop AiProtocolHubForm). The launcher:
//   Преглед…           — choose the OCR протоколи export (.xlsx);
//   Провери            — parse + validate, summarise, unlock the rest;
//   Преглед / Поправи  — the review grid (problems highlighted, editable, ЕИК entry);
//   Конвертирай        — one BMScety протоколи .txt (V2.0 / V3.0, Windows-1251);
//   Дневник продажби / покупки — the two ledger previews.
// The settings are the browser's (they were the form's controls); they are
// saved per user on the server when the page is left, on every successful
// Конвертирай, on ОК in „Операции по дневници" and with „Запази настройките".
// Below the status the page lists the tested протоколи read-only (the review
// grid's key columns) — double-click opens Преглед / Поправи.

type Dialog = null | 'review' | 'operations';

interface StateReply {
  settings: AiProtocolSettings;
  work: AiProtocolWork;
  options: AiProtocolOptions;
}

const DEFAULT_FOLDER = '0';
const NO_COLUMNS: GridColumn[] = [];
const NO_ROWS: GridRow[] = [];
// 'greek' = a № whose Greek letters became Latin (./greek.ts)
const TINT: Record<string, string> = { warn: 'var(--grid-folder0)', ok: 'var(--ok-soft)', greek: GREEK_TINT };

// The review grid's columns the page shows: identity, the two cell keys and
// everything the file will carry („→").
const PREVIEW_KEYS = [
  '_status', '_row', 'ProtocolNo', 'ProtocolDate', 'Name', 'Vat', 'Eik', 'PokCells', 'ProdCells',
  '→No', '→PokCells', '→PokBase', '→PokTax', '→ProdCells', '→ProdBase', '→ProdTax', '→AccDate', '→OpCode', '→NameSales',
];

function settingsSummary(s: AiProtocolSettings): string {
  return (
    (s.v3 ? 'V3.0' : 'V2.0') +
    ' · Дт ' + s.taxDebitAccount + ' / Кт ' + s.taxCreditAccount +
    ' · операции: ' + s.operationRules.length +
    (s.sequentialNumbering && s.lastProtocolNo.length > 0 ? ' · № след ' + s.lastProtocolNo : '') +
    ' · сч. дата ' + (s.accDateEqualsProtocolDate ? '= протокол' : isoToBg(s.fixedAccDate))
  );
}

// „Сч. папка" left empty or at „0" — users forget it (2026-12-07): the field stands out, and Конвертирай asks first.
function folderUnset(folder: string): boolean {
  const f = folder.trim();
  return f.length === 0 || f === DEFAULT_FOLDER;
}

// UpdateClientLabel — the line under the client's fields. „ЕИК на клиента" is hidden since 2026-12-07 (the
// owner: "not really necessary anymore. we used it at the beginning while the original incoming file was in
// development so lets hide it to avoid confusions"): the export names its client above the header and Провери
// takes the ЕИК from there (ApplyClientFromFile). The field shows only when it is needed — a file read without
// an ЕИК of its own, or a Конвертирай that asked for one — so such a file can still be converted.
function clientHint(work: AiProtocolWork | null, typed: string, bulstatShown: boolean): { text: string; tone: '' | 'ok' | 'warn' } {
  if (!work?.client.read) return { text: 'Клиентът се чете от файла при «Провери».', tone: '' };
  const eik = work.client.eik;
  if (!eik) return { text: '⚠ Файлът не съдържа ЕИК на клиента — въведете го (9 или 13 цифри).', tone: 'warn' };
  const name = work.client.name ?? '(без име)';
  if (!bulstatShown || typed.replace(/\D/g, '') === eik) return { text: 'Клиент от файла: ' + name, tone: 'ok' };
  return { text: '⚠ Файлът е на ' + name + ' (' + eik + ') — полето е променено', tone: 'warn' };
}

export default function AiProtocolsPage() {
  const [settings, setSettings] = useState<AiProtocolSettings | null>(null);
  const [work, setWork] = useState<AiProtocolWork | null>(null);
  const [expanded, setExpanded] = useState(false); // collapsed on every open
  // „Версия на файла" sits behind a padlock — locked on every open, so a
  // stray click or wheel cannot switch V2.0 / V3.0.
  const [versionLocked, setVersionLocked] = useState(true);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [ledger, setLedger] = useState<LedgerView | null>(null);
  const [preview, setPreview] = useState<ReviewView | null>(null);
  const bulstatRef = useRef<HTMLInputElement>(null);
  const folderRef = useRef<HTMLInputElement>(null);
  // „ЕИК на клиента" asked for by Конвертирай (focusBulstat): shown until another file is picked, and focused
  // once it is on the page
  const [askBulstat, setAskBulstat] = useState(false);
  const [focusBulstat, setFocusBulstat] = useState(0);
  useEffect(() => {
    if (focusBulstat) bulstatRef.current?.focus();
  }, [focusBulstat]);

  // The latest settings for handlers that outlive a render (save on leave,
  // the preview refresh).
  const settingsRef = useRef<AiProtocolSettings | null>(null);
  settingsRef.current = settings;

  // ===== the launcher opened: LoadSettings(AiProtocolSettingsStore.Load()) =====
  useEffect(() => {
    let alive = true;
    void aiProtocolsApi.get<StateReply>('/state').then((r) => {
      if (!alive) return;
      setSettings(r.settings);
      setWork(r.work);
    });
    return () => {
      alive = false;
    };
  }, []);

  // ===== FormClosing → AiProtocolSettingsStore.Save(ReadSettings()) =====
  // Leaving the page (another module, a reload, closing the tab) saves the
  // settings, as closing the launcher did.
  useEffect(() => {
    const save = () => {
      const s = settingsRef.current;
      if (!s) return; // never loaded — nothing of the user's to save
      try {
        void fetch(withBase('/api/ai-protocols/settings'), {
          method: 'POST',
          keepalive: true,
          headers: { 'Content-Type': 'application/json', 'X-Workspace': workspaceId('ai-protocols') },
          body: JSON.stringify({ settings: s }),
        }).catch(() => undefined);
      } catch {
        /* the page is going away — nothing to report to */
      }
    };
    window.addEventListener('pagehide', save);
    return () => {
      window.removeEventListener('pagehide', save);
      save();
    };
  }, []);

  // ===== Ctrl+Q (or Ctrl+F1) folds the settings frame, as on the converters =====
  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (dialog || ledger || ui.queue.length) return;
      const ctrl = e.ctrlKey || e.metaKey;
      if (ctrl && (e.key === 'F1' || (e.code === 'KeyQ' && !e.shiftKey && !e.altKey))) {
        e.preventDefault();
        setExpanded((x) => !x);
      }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [dialog, ledger]);

  // ===== the read-only протоколи table follows every answer =====
  useEffect(() => {
    if (!work?.tested || !settingsRef.current) {
      setPreview(null);
      return;
    }
    let alive = true;
    void aiProtocolsApi
      .post<ReviewView>('/review', { settings: settingsRef.current }, { silent: true })
      .then((v) => {
        if (alive) setPreview(v);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [work]);

  const previewColumns = useMemo(
    () => (preview ? preview.columns.filter((c) => PREVIEW_KEYS.includes(c.key)).map((c) => ({ ...c, readOnly: true })) : NO_COLUMNS),
    [preview],
  );
  const gv = useGridView(preview?.rows ?? NO_ROWS, previewColumns);
  const cellBackground = useCallback((row: GridRow, col: GridColumn) => {
    const t = row.cellTint?.[col.key];
    return t ? TINT[t] : undefined;
  }, []);
  const cellExtraClass = useCallback(
    (row: GridRow, col: GridColumn) => [row.x?.excluded ? 'aip-excluded' : '', greekClass(row, col) ?? ''].join(' ').trim() || undefined,
    [],
  );

  // ===== settings editing =====

  // SettingChanged — only the settings that feed validation (к.9, сч. дата,
  // numbering) re-validate at once, and only a tested batch.
  const revalidate = useCallback(async (s: AiProtocolSettings) => {
    const w = await aiProtocolsApi.post<AiProtocolWork>('/revalidate', { settings: s });
    setWork(w);
  }, []);

  const change = (patch: Partial<AiProtocolSettings>, validate = false) => {
    if (!settings) return;
    const next = { ...settings, ...patch };
    setSettings(next);
    settingsRef.current = next;
    if (validate && work?.tested) void revalidate(next);
  };

  const saveSettings = async () => {
    if (!settings) return;
    await aiProtocolsApi.post('/settings', { settings });
    ui.toast('Настройките са запазени.');
  };

  // ===== actions =====

  const browse = async () => {
    const files = await pickFiles('.xlsx,.xls');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0]);
    const w = await aiProtocolsApi.post<AiProtocolWork>('/file', fd, { busy: 'Качване на файла…' });
    setAskBulstat(false);
    setWork(w);
  };

  const test = async () => {
    if (!settings) return;
    const r = await aiProtocolsApi.post<{ work: AiProtocolWork; bulstat: string | null }>('/test', { settings }, { busy: 'Проверка…' });
    // ApplyClientFromFile — the file's own ЕИК goes into the field.
    if (r.bulstat) {
      const next = { ...settings, bulstat: r.bulstat };
      setSettings(next);
      settingsRef.current = next;
    }
    setWork(r.work);
  };

  const convert = async () => {
    if (!settings) return;
    // „Сч. папка" empty or „0" (2026-12-07, the owner: "users forget to fill it in … add a warning message (not
    // block but warning)"): asked before the file is written — „Отказ" (the default) goes back to the field,
    // „Конвертирай" writes the file with папка 0 as before.
    if (folderUnset(settings.folder)) {
      const go = await ui.confirm({
        title: AIPROT_CAPTION,
        text:
          '„Сч. папка“ не е попълнена (празна или „0“) — протоколите ще се запишат с папка 0.\n\n' +
          'Попълнете папката или конвертирайте въпреки това.',
        yes: 'Конвертирай',
        no: 'Отказ',
        defaultNo: true,
        level: 'warning',
      });
      if (!go) {
        folderRef.current?.focus();
        folderRef.current?.select();
        return;
      }
    }
    const r = await aiProtocolsApi.post<{
      work: AiProtocolWork;
      file?: FilePayload;
      written?: number;
      focusBulstat?: boolean;
      expandSettings?: boolean;
      askLastNo?: { lastWritten: string; text: string } | null;
    }>('/convert', { settings }, { busy: 'Конвертиране…' });
    setWork(r.work);
    if (r.expandSettings) setExpanded(true);
    if (r.focusBulstat) {
      setAskBulstat(true);
      setFocusBulstat((n) => n + 1);
    }
    if (!r.file) return;

    downloadFile(r.file);
    ui.toast('Файлът е записан: ' + r.file.fileName);

    // Advance „Последен използван №" only on a yes.
    if (r.askLastNo) {
      const yes = await ui.confirm({ title: AIPROT_CAPTION, text: r.askLastNo.text, yes: 'Да', no: 'Не' });
      if (!yes) return;
      const a = await aiProtocolsApi.post<{ work: AiProtocolWork; lastProtocolNo: string }>('/last-no', {
        settings,
        lastWritten: r.askLastNo.lastWritten,
      });
      // The field takes the number WITHOUT a re-validation — the batch keeps
      // the numbers it was written with.
      const next = { ...settings, lastProtocolNo: a.lastProtocolNo };
      setSettings(next);
      settingsRef.current = next;
      setWork(a.work);
    }
  };

  const openLedger = async (which: 'sales' | 'purchases') => {
    if (!settings) return;
    const r = await aiProtocolsApi.post<{ view: LedgerView; work: AiProtocolWork }>('/ledger/' + which, { settings }, { busy: 'Подготовка на дневника…' });
    setWork(r.work);
    setLedger(r.view);
  };

  const closeReview = async () => {
    setDialog(null);
    if (!settingsRef.current) return;
    const w = await aiProtocolsApi.post<AiProtocolWork>('/review/close', { settings: settingsRef.current });
    setWork(w);
  };

  // ===== render =====

  if (!settings || !work) {
    return (
      <div className="ws">
        <div className="ws-head">
          <div className="ws-title grow">
            <h1>
              <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
              Счетоводство Плюс — Протоколи за самоначисляване
            </h1>
            <div className="sub">Зареждане…</div>
          </div>
        </div>
      </div>
    );
  }

  const showBulstat = askBulstat || (work.client.read && !work.client.eik);
  const hint = clientHint(work, settings.bulstat, showBulstat);
  const folderCheck = folderUnset(settings.folder);
  const c = work.counts;

  return (
    <div className="ws">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
            Счетоводство Плюс — Протоколи за самоначисляване
          </h1>
          <div className="sub">
            OCR експорт на протоколи → файл протоколи за импорт (BMScety {settings.v3 ? 'V3.0' : 'V2.0'}, Windows-1251)
            {work.fileName ? ' · ' + work.fileName : ''}
          </div>
        </div>
        <span className="badge warn apm-testing">
          <AlertTriangle size={13} /> В процес на тестване — проверявайте изхода преди импорт
        </span>
      </div>

      <div className="ribbon">
        <div className="rgroup">
          <div className="ritems">
            <div className={`apm-file ${work.fileName ? '' : 'empty'}`} title={work.fileName ?? ''}>
              <FileSpreadsheet />
              <span>{work.fileName ?? 'Няма избран файл'}</span>
            </div>
            <button className="btn" onClick={() => void browse()} title="Изберете файл (Счетоводство Плюс — Протоколи)">
              <FolderOpen /> Преглед…
            </button>
          </div>
          <div className="rlabel">Файл</div>
        </div>

        <div className="rgroup">
          <div className="apm-client">
            <div className="apm-inline">
              {/* hidden unless the file has no ЕИК of its own (2026-12-07) — clientHint */}
              {showBulstat && (
                <>
                  <label htmlFor="aip-bulstat">ЕИК на клиента</label>
                  <input
                    id="aip-bulstat"
                    ref={bulstatRef}
                    className="input mono"
                    style={{ width: 150 }}
                    value={settings.bulstat}
                    onChange={(e) => change({ bulstat: e.target.value })}
                    onBlur={() => {
                      // txtBulstat_Leave — a pasted ДДС № loses its BG.
                      let v = settings.bulstat.trim();
                      if (v.toUpperCase().startsWith('BG')) v = v.slice(2).trim();
                      if (v !== settings.bulstat) change({ bulstat: v });
                    }}
                  />
                </>
              )}
              {/* „Сч. папка" stands out (2026-12-07, the owner: "users forget to fill it in"): in a frame, and in
                  yellow with „Попълнете папката" while it is empty or „0" */}
              <div className={`apm-folder${folderCheck ? ' unset' : ''}`}>
                <label htmlFor="aip-folder">Сч. папка</label>
                <input
                  id="aip-folder"
                  ref={folderRef}
                  className={`input mono${folderCheck ? ' warn-tint' : ''}`}
                  value={settings.folder}
                  title={folderCheck ? 'Папка „0“ — попълнете папката на клиента в Счетоводство Плюс преди конвертиране' : undefined}
                  onChange={(e) => change({ folder: e.target.value })}
                  onBlur={() => {
                    if (settings.folder.trim().length === 0) change({ folder: DEFAULT_FOLDER });
                  }}
                />
                {folderCheck && (
                  <span className="apm-folder-warn">
                    <AlertTriangle aria-hidden="true" /> Попълнете папката
                  </span>
                )}
              </div>
            </div>
            <span className={`apm-hint ${hint.tone}`}>{hint.text}</span>
          </div>
          <div className="rlabel">Клиент и папка</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button className="btn info apm-main" onClick={() => void test()}>
              <ClipboardCheck /> Провери
            </button>
            <button className="btn apm-main" disabled={!work.canFix} onClick={() => setDialog('review')}>
              <PencilLine /> Преглед / Поправи
            </button>
            <button className="btn primary apm-main" disabled={!work.canConvert} onClick={() => void convert()}>
              <Download /> Конвертирай
            </button>
          </div>
          <div className="rlabel">Проверка и запис</div>
        </div>

        <div className="rgroup">
          <div className="ritems">
            <button className="btn" disabled={!work.canLedger} onClick={() => void openLedger('sales')} title="Дневник продажби — преглед (Приложение № 10)">
              <BookOpen /> Дн. продажби
            </button>
            <button className="btn" disabled={!work.canLedger} onClick={() => void openLedger('purchases')} title="Дневник покупки — преглед (Приложение № 11)">
              <BookOpen /> Дн. покупки
            </button>
          </div>
          <div className="rlabel">Дневници</div>
        </div>
      </div>

      <button className="apm-toggle" onClick={() => setExpanded((e) => !e)} aria-expanded={expanded} title="Скрий / покажи (Ctrl+Q)">
        {expanded ? <ChevronDown /> : <ChevronRight />}
        Настройки на изходния файл
        {!expanded && <span className="sum">—&nbsp;&nbsp;{settingsSummary(settings)}</span>}
      </button>

      {expanded && (
        <div className="apm-settings">
          <div className="apm-card">
            <h3>Файл и сметки</h3>
            <div className="row">
              <div className="field">
                <label>Версия на файла</label>
                <div className="apm-inline">
                  <select
                    className="select"
                    style={{ width: 96 }}
                    disabled={versionLocked}
                    title={versionLocked ? 'Заключено — отключете с катинара, за да смените версията' : undefined}
                    value={settings.v3 ? 'v3' : 'v2'}
                    onChange={(e) => change({ v3: e.target.value === 'v3' })}
                  >
                    <option value="v2">V2.0</option>
                    <option value="v3">V3.0</option>
                  </select>
                  <LockToggle
                    sm
                    locked={versionLocked}
                    onChange={setVersionLocked}
                    title={versionLocked ? 'Версията е заключена — щракнете, за да я отключите' : 'Версията е отключена — щракнете, за да я заключите'}
                  />
                </div>
              </div>
              <div className="field">
                <label>Код документ (ако липсва във файла)</label>
                <input className="input" style={{ width: 70 }} value={settings.defaultDocCode} onChange={(e) => change({ defaultDocCode: e.target.value })} />
              </div>
            </div>
            <div className="row">
              <div className="field">
                <label>Дт (дан. кредит)</label>
                <input className="input mono" style={{ width: 92 }} value={settings.taxDebitAccount} onChange={(e) => change({ taxDebitAccount: e.target.value })} />
              </div>
              <div className="field">
                <label>Кт (начислен ДДС)</label>
                <input className="input mono" style={{ width: 92 }} value={settings.taxCreditAccount} onChange={(e) => change({ taxCreditAccount: e.target.value })} />
              </div>
              <div className="field">
                <label>Дт при без ДК</label>
                <input className="input mono" style={{ width: 92 }} value={settings.noCreditDebitAccount} onChange={(e) => change({ noCreditDebitAccount: e.target.value })} />
              </div>
            </div>
          </div>

          <div className="apm-card">
            <h3>Операции и коментар</h3>
            <button className="btn apm-ops-btn" onClick={() => setDialog('operations')}>
              <ListChecks /> Операции по дневници (код + имена по комбинация L / S)… — {settings.operationRules.length} комбинации
            </button>
            <div className="row">
              <div className="field">
                <label>Коментар (префикс)</label>
                <input className="input" style={{ width: 92 }} value={settings.commentPrefix} onChange={(e) => change({ commentPrefix: e.target.value })} />
              </div>
              <label className="check" style={{ alignSelf: 'flex-end', height: 28 }}>
                <input type="checkbox" checked={settings.commentWithInvoiceDate} onChange={(e) => change({ commentWithInvoiceDate: e.target.checked })} />+ датата на фактурата
              </label>
            </div>
            <label className="check">
              <input type="checkbox" checked={settings.grossUpNoCredit} onChange={(e) => change({ grossUpNoCredit: e.target.checked }, true)} />к.9 (без ДК) = основа + ДДС
            </label>
          </div>

          <div className="apm-card">
            <h3>Счетоводна дата и номерация</h3>
            <div className="row">
              <label className="check">
                <input
                  type="checkbox"
                  checked={settings.accDateEqualsProtocolDate}
                  onChange={(e) => change({ accDateEqualsProtocolDate: e.target.checked }, true)}
                />
                Сч. дата = дата на протокола
              </label>
              <DateInput
                style={{ width: 150 }}
                disabled={settings.accDateEqualsProtocolDate}
                value={settings.fixedAccDate}
                onChange={(v) => {
                  if (v) change({ fixedAccDate: v }, true);
                }}
                ariaLabel="Счетоводна дата"
              />
            </div>
            <div className="hint">(попълнена колона „ДАТА“ във файла има предимство)</div>
            <div className="row">
              <label className="check">
                <input type="checkbox" checked={settings.sequentialNumbering} onChange={(e) => change({ sequentialNumbering: e.target.checked }, true)} />
                Последователна номерация след №:
              </label>
              <input
                className="input mono"
                style={{ width: 120 }}
                maxLength={10}
                disabled={!settings.sequentialNumbering}
                value={settings.lastProtocolNo}
                onChange={(e) => change({ lastProtocolNo: e.target.value.replace(/\D/g, '') })}
                onBlur={() => {
                  // txtLastNo_Leave — padded to 10, then SettingChanged.
                  change({ lastProtocolNo: padLastNo(settings.lastProtocolNo) }, true);
                }}
              />
            </div>
            <div className="row">
              <label className={`check ${settings.sequentialNumbering ? '' : 'disabled'}`}>
                <input
                  type="checkbox"
                  disabled={!settings.sequentialNumbering}
                  checked={settings.numberByDate}
                  onChange={(e) => change({ numberByDate: e.target.checked }, true)}
                />
                по дата на протокола
              </label>
              <span className="hint">(изключено = № от файла, кол. E)</span>
            </div>
          </div>

          <div className="apm-settings-foot">
            <span className="hint">
              Настройките се пазят за потребителя — при напускане на страницата, при всяко успешно „Конвертирай“ и при ОК в „Операции по
              дневници“. Фиксираната счетоводна дата не се пази.
            </span>
            <button className="btn sm" onClick={() => void saveSettings()}>
              <Save /> Запази настройките
            </button>
          </div>
        </div>
      )}

      <div className="apm-body">
        {c && (
          <div className="apm-kpis">
            <span className="apm-kpi">
              Протоколи <b>{c.rows}</b>
            </span>
            <span className={`apm-kpi ${c.regular > 0 ? 'good' : ''}`}>
              редовни <b>{c.regular}</b>
            </span>
            <span className={`apm-kpi ${c.issues > 0 ? 'bad' : ''}`}>
              с проблеми <b>{c.issues}</b>
            </span>
            <span className={`apm-kpi ${c.warnings > 0 ? 'warn' : ''}`}>
              с предупреждения <b>{c.warnings}</b>
            </span>
            {c.excluded > 0 && (
              <span className="apm-kpi">
                изключени <b>{c.excluded}</b>
              </span>
            )}
          </div>
        )}
        <div className="apm-panel" style={{ flex: 'none' }}>
          <div className="ph">
            <FileText /> Състояние
          </div>
          <pre className="apm-status">{work.status}</pre>
        </div>
        <div className="apm-panel apm-grow">
          <div className="ph">
            <TableProperties /> Протоколи във файла
            {preview && (
              <span className="muted" style={{ fontWeight: 500 }}>
                — {gv.narrowed ? `${gv.viewRows.length} от ${preview.rows.length}` : preview.rows.length}; „→“ = какво ще бъде записано. Двоен клик —
                „Преглед / Поправи“.
              </span>
            )}
            <div className="spacer" />
            {preview && (
              <div className="search">
                <Search />
                <input className="input" style={{ height: 26, width: 200 }} placeholder="Търсене" value={gv.searchText} onChange={(e) => gv.setSearchText(e.target.value)} />
              </div>
            )}
          </div>
          <div className="apm-gridwrap">
            {previewColumns.length === 0 ? (
              <div className="apm-empty">
                <TableProperties />
                {work.fileName ? 'Натиснете „Провери“, за да видите протоколите.' : 'Изберете файл с „Преглед…“ и натиснете „Провери“.'}
              </div>
            ) : (
              <DataGrid
                columns={previewColumns}
                rows={gv.viewRows}
                allRows={preview?.rows ?? NO_ROWS}
                view={gv.view}
                onViewChange={gv.setView}
                readOnly
                cellBackground={cellBackground}
                cellExtraClass={cellExtraClass}
                cellTitle={greekTitle}
                onRowDoubleClick={() => {
                  if (work.canFix) setDialog('review');
                }}
                storageKey="ai-protocols-page"
                emptyText="Няма редове, които да отговарят на търсенето / филтрите."
              />
            )}
          </div>
        </div>
      </div>

      {dialog === 'review' && (
        <ReviewDialog
          settings={settings}
          onSettings={(s) => {
            setSettings(s);
            settingsRef.current = s;
          }}
          onWork={(w) => setWork(w)}
          onClose={() => void closeReview()}
        />
      )}
      {dialog === 'operations' && (
        <OperationsDialog
          settings={settings}
          onClose={() => setDialog(null)}
          onSaved={(rules, w) => {
            const next = { ...settings, operationRules: rules };
            setSettings(next);
            settingsRef.current = next;
            setWork(w);
            setDialog(null);
          }}
        />
      )}
      {ledger && <LedgerDialog view={ledger} onClose={() => setLedger(null)} />}
    </div>
  );
}

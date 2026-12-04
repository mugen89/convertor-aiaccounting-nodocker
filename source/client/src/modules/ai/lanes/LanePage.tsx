import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  CheckCircle2,
  ClipboardCheck,
  FileDown,
  FileSpreadsheet,
  FolderOpen,
  Info,
  ListChecks,
  Scissors,
  Sigma,
  Tags,
  Wrench,
} from 'lucide-react';
import { DataGrid } from '@/components/grid/DataGrid';
import type { GridColumn, GridRow } from '@/components/grid/types';
import { Callout, pickFiles } from '@/components/ui';
import { downloadFile } from '@/lib/api';
import { ui } from '@/lib/ui';
import { useGridView } from '@/modules/shared/useGrid';
import { GREEK_TINT, greekClass, greekTitle, isGreekCell } from '../greek';
import { AccountCodesInfo, CodeBox } from './AccountCodes';
import { FixEditor } from './FixEditor';
import { OpsEditor } from './OpsEditor';
import { PositionsDialog } from './PositionsDialog';
import { SplitDialog } from './SplitDialog';
import { LANES, autoWidths, isConfirm, laneApi, type FileOut, type LaneConfig, type LaneKind, type LaneState, type PositionsData } from './laneApi';
import './lanes.css';

type View = 'launcher' | 'fix' | 'ops';

const NO_COLS: GridColumn[] = [];
const NO_ROWS: GridRow[] = [];

// One page per lane: the launcher (AiAccountingHubForm / AiPurchaseHubForm),
// and — in place of the desktop's modal windows — the fix-issues editor and the
// operation-name editor, which return here when closed.
export function LanePage({ kind }: { kind: LaneKind }) {
  const cfg = LANES[kind];
  const api = useMemo(() => laneApi(cfg), [cfg]);
  const [state, setState] = useState<LaneState | null>(null);
  const [view, setView] = useState<View>('launcher');

  // „Чуждестранни разходи" keeps nothing between visits (2026-11-16): opening
  // the page — a reload too — starts it empty (no file, no check, „Доставчик -
  // количество", the default codes),
  // and leaving it empties the tab's working set on the server as well. The
  // editors are views of this page, so they do not count as leaving.
  const fresh = cfg.kind === 'foreign';
  useEffect(() => {
    let alive = true;
    (fresh ? api.reset() : api.state())
      .then((s) => {
        if (alive) setState(s);
      })
      .catch(() => {
        /* the error dialog was shown */
      });
    return () => {
      alive = false;
      if (fresh)
        api.reset({ silent: true }).catch(() => {
          /* the page is gone; opening it again resets anyway */
        });
    };
  }, [api, fresh]);

  const backToLauncher = useCallback((s: LaneState | null) => {
    if (s) setState(s);
    setView('launcher');
  }, []);

  if (view === 'fix') return <FixEditor cfg={cfg} api={api} onClose={backToLauncher} />;
  if (view === 'ops') return <OpsEditor cfg={cfg} api={api} onClose={backToLauncher} />;
  return (
    <Launcher
      cfg={cfg}
      api={api}
      state={state}
      setState={setState}
      onOpenFix={() => setView('fix')}
      onOpenOps={() => setView('ops')}
    />
  );
}

function suggestName(cfg: LaneConfig, fileName: string | null): string {
  let base = fileName ?? '';
  const dot = base.lastIndexOf('.');
  if (dot > 0) base = base.slice(0, dot);
  if (!base.trim()) base = cfg.kind === 'sales' ? 'export' : 'purchases';
  if (cfg.kind === 'sales') return base + '.txt';
  return base + (cfg.kind === 'foreign' ? '_chuzhdi_pokupki.txt' : '_pokupki.txt');
}

function Launcher(props: {
  cfg: LaneConfig;
  api: ReturnType<typeof laneApi>;
  state: LaneState | null;
  setState: (s: LaneState) => void;
  onOpenFix: () => void;
  onOpenOps: () => void;
}) {
  const { cfg, api, state, setState } = props;
  const [dragOver, setDragOver] = useState(false);
  const dragDepth = useRef(0);
  const [split, setSplit] = useState<{ ok: FileOut; issues: FileOut } | null>(null);
  const [positions, setPositions] = useState<PositionsData | null>(null);

  const columns: GridColumn[] = state?.columns ?? NO_COLS;
  const docs: GridRow[] = state?.docs ?? NO_ROWS;
  const gv = useGridView(docs, columns);
  const widths = useMemo(() => autoWidths(columns, docs), [columns, docs]);
  const widthFor = useCallback((c: GridColumn) => widths[c.key], [widths]);

  const busyRef = useRef(false);
  const run = useCallback(async (fn: () => Promise<void>) => {
    if (busyRef.current) return;
    busyRef.current = true;
    try {
      await fn();
    } catch {
      /* the api layer already showed the error */
    } finally {
      busyRef.current = false;
    }
  }, []);

  // ===== file (btnBrowse_Click) =====
  const upload = (file: File | undefined) =>
    run(async () => {
      if (!file) return;
      setState(await api.upload(file));
    });

  const browse = async () => {
    const files = await pickFiles('.xlsx,.xls');
    void upload(files[0]);
  };

  // ===== toggles =====
  const setQuantities = (v: boolean) => run(async () => setState(await api.options({ quantities: v })));
  const setAccDate = (v: boolean) => run(async () => setState(await api.options({ accDate: v })));

  // „Чуждестранни разходи": the two choices under „Вид Доставчик" and the
  // payable's code of each — „Доставчик - количество" (PV) and „Доставчик
  // неколичествен - валута" (PN). 2026-11-16 as «Количество» / «Валутни
  // операции» under «Количествени сметки» (only the second had a code);
  // renamed, and the first given its code, 2026-12-03. The server puts the
  // first choice back with every new file.
  const foreign = cfg.kind === 'foreign';
  const serverMarker = state?.marker ?? 'PN';
  const serverQtyMarker = state?.quantityMarker ?? 'PV';
  const [marker, setMarker] = useState(serverMarker);
  const [qtyMarker, setQtyMarker] = useState(serverQtyMarker);
  useEffect(() => setMarker(serverMarker), [serverMarker]);
  useEffect(() => setQtyMarker(serverQtyMarker), [serverQtyMarker]);
  const setCurrency = (v: boolean) => run(async () => setState(await api.options({ currency: v })));
  // Kept on the server for the tab. Not through run(): leaving the box by
  // clicking a button must not swallow that click. Конвертирай sends the boxes'
  // values as well, so the file always carries what is shown.
  const commitMarkers = () => {
    const o: { marker?: string; quantityMarker?: string } = {};
    if (marker !== serverMarker) o.marker = marker;
    if (qtyMarker !== serverQtyMarker) o.quantityMarker = qtyMarker;
    if (o.marker === undefined && o.quantityMarker === undefined) return;
    api
      .options(o)
      .then(setState)
      .catch(() => {
        /* the api layer already showed the error */
      });
  };

  // ===== actions =====
  const test = () => run(async () => setState(await api.test()));

  const convert = () =>
    run(async () => {
      if (!state) return;
      const name = await ui.prompt({
        title: cfg.saveTitle,
        label: 'Име на файла (.txt, Windows-1251):',
        value: suggestName(cfg, state.fileName),
        ok: 'Запази',
      });
      if (name === null) return;
      const r = await api.convert(name, state.quantities, foreign ? marker : undefined, foreign ? qtyMarker : undefined);
      setState(r.state);
      if (r.file) {
        downloadFile(r.file);
        ui.toast('Файлът е записан: ' + r.file.fileName);
      }
    });

  const doSplit = () =>
    run(async () => {
      const r = await api.split();
      setState(r.state);
      if (r.ok && r.issues) setSplit({ ok: r.ok, issues: r.issues });
    });

  const subtotal = () =>
    run(async () => {
      const first = await api.subtotal(false);
      if (isConfirm(first)) {
        const yes = await ui.confirm({ title: first.title, text: first.message, yes: 'Да', no: 'Не' });
        if (!yes) return;
        const r = await api.subtotal(true);
        if (!isConfirm(r)) setState(r.state);
      } else {
        setState(first.state);
      }
    });

  const openPositions = (row: GridRow) =>
    run(async () => {
      if (!state) return;
      setPositions(await api.positions(state.seq, row.id));
    });

  const a = state?.actions;
  const counts = state?.counts;
  const tested = !!state?.tested;
  // the main switch: „Вид Доставчик" (with the codes' ⓘ) on the foreign lane
  const mainBox = (
    <label className="check">
      <input type="checkbox" checked={state?.quantities ?? true} onChange={(e) => void setQuantities(e.target.checked)} />
      {foreign ? 'Вид Доставчик' : 'Количествени сметки'}
    </label>
  );
  // a problem document's row in red; a № whose Greek letters became Latin in blue
  const issueRows = useCallback(
    (row: GridRow, col: GridColumn) => (isGreekCell(row, col) ? GREEK_TINT : row.x?.issues ? 'var(--danger-soft)' : undefined),
    [],
  );

  return (
    <div
      className="ws ail"
      onDragEnter={(e) => {
        if (!e.dataTransfer.types.includes('Files')) return;
        dragDepth.current++;
        setDragOver(true);
      }}
      onDragOver={(e) => {
        if (e.dataTransfer.types.includes('Files')) e.preventDefault();
      }}
      onDragLeave={() => {
        dragDepth.current = Math.max(0, dragDepth.current - 1);
        if (dragDepth.current === 0) setDragOver(false);
      }}
      onDrop={(e) => {
        e.preventDefault();
        dragDepth.current = 0;
        setDragOver(false);
        void upload(e.dataTransfer.files?.[0]);
      }}
    >
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: 'var(--mod-ai)' }} />
            {cfg.title}
            {cfg.badge && <span className={`badge ${cfg.badge.kind}`}>{cfg.badge.text}</span>}
          </h1>
          <div className="sub">{cfg.sub}</div>
        </div>
      </div>

      <div className="ail-body">
        <div className="ail-side">
          <section className="ail-card">
            <h3>
              <FileSpreadsheet /> Файл
            </h3>
            <div className={`ail-drop ${dragOver ? 'over' : ''} ${state?.fileName ? 'has' : ''}`}>
              <FileSpreadsheet className="ail-drop-ic" />
              <div className="ail-file">
                {state?.fileName ? (
                  <b title={state.fileName}>{state.fileName}</b>
                ) : (
                  <span className="muted">Няма избран файл</span>
                )}
                <small>Изберете или пуснете тук OCR експорта (.xlsx / .xls)</small>
              </div>
              <button className="btn" onClick={() => void browse()}>
                <FolderOpen /> Преглед…
              </button>
            </div>

            <div className="ail-opts">
              {foreign ? (
                <>
                  <div className="ail-optrow">
                    {mainBox}
                    {/* the code the payables get now: the picked choice's box, or PN with the switch off */}
                    <AccountCodesInfo current={!(state?.quantities ?? true) ? ['PN'] : state?.currency ? [marker] : [qtyMarker]} />
                  </div>
                  <div className="ail-hint">(изключено = количествата и сумите във валута остават празни, а Кт сметката е с код PN)</div>
                  <QuantityMode
                    enabled={state?.quantities ?? true}
                    currency={!!state?.currency}
                    qtyMarker={qtyMarker}
                    marker={marker}
                    onCurrency={(v) => void setCurrency(v)}
                    onQtyMarker={setQtyMarker}
                    onMarker={setMarker}
                    onCommit={commitMarkers}
                  />
                </>
              ) : (
                <>
                  {mainBox}
                  <div className="ail-hint">(изключено = количествата на сметките остават празни)</div>
                </>
              )}
              <label className="check">
                <input type="checkbox" checked={state?.accDate ?? false} onChange={(e) => void setAccDate(e.target.checked)} />
                Сч. дата = дата на документа
              </label>
              <div className="ail-hint">{cfg.accDateHint}</div>
            </div>
          </section>

          <section className="ail-card">
            <h3>
              <ListChecks /> Действия
            </h3>
            <div className="ail-actions">
              <button className="btn info ail-test" onClick={() => void test()} title="Прочита и проверява файла; отключва останалите действия">
                <ClipboardCheck /> Провери
              </button>
              <button
                className={`btn ${a?.fix ? 'warn' : ''}`}
                disabled={!a?.fix}
                onClick={props.onOpenFix}
                title="Преглед и поправка на документите с проблеми"
              >
                <Wrench /> Поправи проблемите
              </button>
              <button className="btn" disabled={!a?.split} onClick={() => void doSplit()} title="OK_… (редовните) и Issues_… (проблемните) — същият формат, за повторен импорт">
                <Scissors /> Раздели файла
              </button>
              <button className={`btn ${a?.convert ? 'primary' : ''}`} disabled={!a?.convert} onClick={() => void convert()} title="Файл за импорт в Счетоводство+ (BMScety V3.0, Windows-1251)">
                <FileDown /> Конвертирай
              </button>
              {a?.operationsVisible !== false && (
                <button className="btn" disabled={!a?.operations} onClick={props.onOpenOps} title="Имената на операциите в дневника (само името, не кода)">
                  <Tags /> Операции (имена)
                </button>
              )}
              {cfg.hasSubtotal && (
                <button
                  className={`btn ail-wide ${state?.subtotal?.enabled ? 'warn' : ''}`}
                  disabled={!state?.subtotal?.enabled}
                  onClick={() => void subtotal()}
                  title="к.9 = к.11…к.21 и к.10 = к.12+15+18 — основите в к.22 / к.23 / к.24 не влизат в тях"
                >
                  <Sigma /> {state?.subtotal?.caption ?? 'к.9 / к.10 без к.22–24'}
                </button>
              )}
            </div>
            <div className="ail-hint ail-gate">
              {tested ? (
                <>
                  <CheckCircle2 />{' '}
                  {foreign
                    ? 'Проверено. Нов файл или промяна на „Сч. дата“ или на избора при „Вид Доставчик“ изисква нова проверка.'
                    : 'Проверено. Нов файл или промяна на „Сч. дата“ изисква нова проверка.'}
                </>
              ) : (
                <>
                  <Info /> Действията се отключват след «Провери». Нов файл ги заключва отново.
                </>
              )}
            </div>
          </section>

          {cfg.kind === 'foreign' && (
            <Callout kind="info">
              Всеки документ е чужд контрагент: във файла влизат само статия 1 и 2 — бруто в евро (колона AI), без 4531, без дневник и без
              плащане в брой. ДДС-то се начислява с протокол („Счетоводство Плюс - Протоколи“).
              <br />
              Страницата не пази нищо: при излизане или презареждане файлът, проверката, изборът при „Вид Доставчик“ и кодовете се изчистват.
            </Callout>
          )}
        </div>

        <div className="ail-main">
          <section className="ail-card">
            <h3>
              <ClipboardCheck /> Резултат от проверката
            </h3>
            {counts && (
              <div className="ail-kpis">
                <div className="ail-kpi">
                  <b>{counts.docs}</b>
                  <span>Документи</span>
                </div>
                <div className={`ail-kpi ${counts.clean > 0 ? 'ok' : ''}`}>
                  <b>{counts.clean}</b>
                  <span>Редовни</span>
                </div>
                <div className={`ail-kpi ${counts.problem > 0 ? 'bad' : ''}`}>
                  <b>{counts.problem}</b>
                  <span>Проблемни</span>
                </div>
                {counts.cash !== undefined && (
                  <div className="ail-kpi">
                    <b>{counts.cash}</b>
                    <span>В брой</span>
                  </div>
                )}
                {counts.currency !== undefined && (
                  <div className="ail-kpi" title="Документи във валута, различна от евро">
                    <b>{counts.currency}</b>
                    <span>Във валута{counts.currencies ? ' · ' + counts.currencies : ''}</span>
                  </div>
                )}
              </div>
            )}
            <div className={`ail-status ${counts ? (counts.problem > 0 ? 'bad' : 'good') : ''}`}>{state?.status ?? ''}</div>
          </section>

          <section className="ail-card ail-gridcard">
            <h3>
              <FileSpreadsheet /> Документи
              {tested && docs.length > 0 && (
                <span className="ail-h3-note">
                  {gv.narrowed ? `${gv.viewRows.length} от ${docs.length}` : docs.length} · двоен клик = позиции на документа
                </span>
              )}
            </h3>
            <div className="ail-gridwrap">
              <DataGrid
                columns={columns}
                rows={gv.viewRows}
                allRows={docs}
                view={gv.view}
                onViewChange={gv.setView}
                readOnly
                rowSelect
                cellBackground={issueRows}
                cellExtraClass={greekClass}
                cellTitle={greekTitle}
                onRowDoubleClick={(r) => void openPositions(r)}
                storageKey={cfg.storage + '.docs'}
                widthFor={widthFor}
                emptyText={
                  tested ? 'Във файла няма документи.' : (
                    <span>
                      Изберете файл и натиснете <b>Провери</b> — документите се показват тук.
                    </span>
                  )
                }
              />
            </div>
          </section>
        </div>
      </div>

      <div className="statusbar">
        {state?.client ? (
          <span>
            Клиент: <b>{state.client.name || '—'}</b> · ЕИК: <b>{state.client.eik || '—'}</b>
          </span>
        ) : (
          <span className="muted">Клиентът се чете от файла (A1 / B1) — нищо не се записва в базата.</span>
        )}
        <span className="sep" />
        {tested && counts ? (
          counts.problem > 0 ? (
            <span className="st bad">
              <AlertTriangle /> Проблемни документи: {counts.problem}
            </span>
          ) : (
            <span className="st ok">
              <CheckCircle2 /> Няма открити проблеми
            </span>
          )
        ) : (
          <span className="muted">Непроверен файл</span>
        )}
        <div className="spacer" />
        <span className="muted">{cfg.hubTitle}</span>
      </div>

      {split && <SplitDialog ok={split.ok} issues={split.issues} onClose={() => setSplit(null)} />}
      {positions && <PositionsDialog data={positions} storageKey={cfg.storage + '.pos'} onClose={() => setPositions(null)} />}
    </div>
  );
}

// „Чуждестранни разходи": „Вид Доставчик" (2026-11-16 as «Количествени
// сметки»; renamed 2026-12-03 by the accountants) — what the quantity slots
// carry, and which code („Дефиниране на подсметка", the ⓘ) the payable (Кт)
// gets:
//   „Доставчик - количество (PV)" (formerly «Количество», the default): the
//     article quantities (col T) on the expense accounts, as on every lane, and
//     its code on every payable;
//   „Доставчик неколичествен - валута (PN)" (formerly «Валутни операции»): for
//     a document in a currency other than EUR its amount in that currency
//     (Σ col Z) on the payable, under its code; the rate is Счетоводство
//     Плюс's. Only the user switches it on, file by file.
// The box of the picked choice is shown; hovering it says what the code means.
function QuantityMode(props: {
  enabled: boolean;
  currency: boolean;
  qtyMarker: string;
  marker: string;
  onCurrency: (v: boolean) => void;
  onQtyMarker: (v: string) => void;
  onMarker: (v: string) => void;
  onCommit: () => void;
}) {
  const { enabled, currency } = props;
  return (
    <div className={`ail-qmode${enabled && currency ? ' cur' : ''}`} role="radiogroup" aria-label="Вид Доставчик">
      <label className={`check${enabled ? '' : ' disabled'}`}>
        <input type="radio" name="ail-qmode" checked={!currency} disabled={!enabled} onChange={() => props.onCurrency(false)} />
        Доставчик - количество (PV)
      </label>
      <div className="ail-hint">гледа колоната с количество на артикулите (кол. T) — количествата към разходните сметки</div>
      {enabled && !currency && (
        <label className="ail-marker">
          Код към Кт сметката
          <CodeBox value={props.qtyMarker} label="Код към Кт сметката при „Доставчик - количество“" onChange={props.onQtyMarker} onCommit={props.onCommit} />
          <span className="ail-hint">обикновено PV</span>
        </label>
      )}
      <label className={`check${enabled ? '' : ' disabled'}`}>
        <input type="radio" name="ail-qmode" checked={currency} disabled={!enabled} onChange={() => props.onCurrency(true)} />
        Доставчик неколичествен - валута (PN)
      </label>
      <div className="ail-hint">
        {'гледа колоната с оригиналната валута: документ във валута, различна от евро — сумата във валута (Σ кол. Z) към Кт сметката; курсът се изчислява в Счетоводство Плюс'}
      </div>
      {enabled && currency && (
        <label className="ail-marker">
          Код към Кт сметката
          <CodeBox value={props.marker} label="Код към Кт сметката при „Доставчик неколичествен - валута“" onChange={props.onMarker} onCommit={props.onCommit} />
          <span className="ail-hint">обикновено PN</span>
        </label>
      )}
    </div>
  );
}

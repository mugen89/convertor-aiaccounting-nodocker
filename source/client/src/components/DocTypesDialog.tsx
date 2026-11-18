import { useEffect, useMemo, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, Lock, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { Callout, Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { announceDocTypesSaved, docTypesApi, type DocType, type DocTypeCheck, type DocTypeProbe, type DocTypesList, type DocTypesView } from '@/lib/docTypes';

// „Номенклатура документи" — the account's document types and the checks
// that give a converter row its code (Domain/Sales/DocTypeNomenclature.cs).
// Opened from the top bar and from every Excel / TXT converter's settings.
// Edits a copy: „Запази" sends the whole list, „Отказ" drops it.

interface TypeRow {
  key: number;
  code: string;
  name: string;
  negative: boolean;
  core: boolean;
}

interface CheckRow {
  key: number;
  exact: boolean;
  text: string;
  /** the TypeRow it points to; -1 = not chosen yet */
  typeKey: number;
}

let nextKey = 1;

function rowsFrom(types: DocType[], checks: DocTypeCheck[], core: number[]) {
  const typeRows: TypeRow[] = types.map((t) => ({
    key: nextKey++,
    code: String(t.code),
    name: t.name,
    negative: t.negative,
    core: core.includes(t.code),
  }));
  const checkRows: CheckRow[] = checks.map((c) => ({
    key: nextKey++,
    exact: c.exact,
    text: c.text,
    typeKey: typeRows.find((t) => Number(t.code) === c.code)?.key ?? -1,
  }));
  return { typeRows, checkRows };
}

const CODE_RE = /^\d{1,4}$/;

function codeOf(t: TypeRow | undefined): number {
  return t && CODE_RE.test(t.code.trim()) ? Number(t.code.trim()) : 0;
}

export function DocTypesDialog({ onClose }: { onClose: () => void }) {
  const [view, setView] = useState<DocTypesView | null>(null);
  const [types, setTypes] = useState<TypeRow[]>([]);
  const [checks, setChecks] = useState<CheckRow[]>([]);
  const [matchCodes, setMatchCodes] = useState(true);
  const [matchNames, setMatchNames] = useState(true);
  const [baseline, setBaseline] = useState('');
  const [probeText, setProbeText] = useState('');
  const [probe, setProbe] = useState<DocTypeProbe | null>(null);
  const [focusKey, setFocusKey] = useState<number | null>(null);
  const focusRef = useRef<HTMLInputElement | null>(null);

  const load = (v: DocTypesView, fromDefaults = false) => {
    const src: DocTypesList = fromDefaults ? v.defaults : v;
    const r = rowsFrom(src.types, src.checks, v.core);
    setTypes(r.typeRows);
    setChecks(r.checkRows);
    setMatchCodes(src.matchCodes);
    setMatchNames(src.matchNames);
  };

  // one spelling of a list, for „changed?" and „the defaults?"
  const canon = (l: DocTypesList) =>
    JSON.stringify({
      types: [...l.types].sort((a, b) => a.code - b.code).map((t) => [t.code, t.name, t.negative]),
      checks: l.checks.map((c) => [c.exact, c.text, c.code]),
      matchCodes: l.matchCodes,
      matchNames: l.matchNames,
    });

  useEffect(() => {
    let alive = true;
    docTypesApi
      .get()
      .then((v) => {
        if (!alive) return;
        setView(v);
        load(v);
        setBaseline(canon(v));
      })
      .catch(() => onClose());
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // what „Запази" would send
  const dto = useMemo<DocTypesList>(() => {
    const byKey = new Map(types.map((t) => [t.key, t]));
    return {
      types: types.map((t) => ({ code: codeOf(t), name: t.name.trim(), negative: t.negative })),
      checks: [...checks.filter((c) => c.exact), ...checks.filter((c) => !c.exact)].map((c) => ({
        exact: c.exact,
        text: c.text.trim(),
        code: codeOf(byKey.get(c.typeKey)),
      })),
      matchCodes,
      matchNames,
    };
  }, [types, checks, matchCodes, matchNames]);

  const current = useMemo(() => canon(dto), [dto]);
  const dirty = !!view && current !== baseline;
  const isDefault = !!view && current === canon(view.defaults);

  // „Проба" — resolved by the server under the list as it is being edited
  useEffect(() => {
    if (!view || !probeText.trim()) {
      setProbe(null);
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => {
      docTypesApi
        .test(dto, probeText)
        .then((r) => alive && setProbe(r))
        .catch(() => alive && setProbe(null));
    }, 280);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [probeText, dto, view]);

  useEffect(() => {
    if (focusKey == null) return;
    focusRef.current?.focus();
    focusRef.current?.scrollIntoView({ block: 'nearest' });
    setFocusKey(null);
  }, [focusKey]);

  // ===== problems the inputs show at once (the server checks everything again) =====
  const codeCount = useMemo(() => {
    const m = new Map<number, number>();
    for (const t of types) {
      const c = codeOf(t);
      if (c > 0) m.set(c, (m.get(c) ?? 0) + 1);
    }
    return m;
  }, [types]);
  const badCode = (t: TypeRow) => {
    const c = codeOf(t);
    return c < 1 || c > 9999 || (codeCount.get(c) ?? 0) > 1;
  };
  const badName = (t: TypeRow) => !t.name.trim();
  const badCheck = (c: CheckRow) => !c.text.trim() || (!c.exact && c.text.trim().length < 2);

  const typeOptions = useMemo(
    () =>
      [...types]
        .filter((t) => codeOf(t) > 0)
        .sort((a, b) => codeOf(a) - codeOf(b))
        .map((t) => ({ key: t.key, label: codeOf(t) + ' · ' + (t.name.trim() || '(без наименование)') })),
    [types],
  );

  // ===== editing =====
  const setType = (key: number, patch: Partial<TypeRow>) => setTypes((all) => all.map((t) => (t.key === key ? { ...t, ...patch } : t)));
  const setCheck = (key: number, patch: Partial<CheckRow>) => setChecks((all) => all.map((c) => (c.key === key ? { ...c, ...patch } : c)));

  const addType = () => {
    const row: TypeRow = { key: nextKey++, code: '', name: '', negative: false, core: false };
    setTypes((all) => [...all, row]);
    setFocusKey(row.key);
  };

  const removeType = async (t: TypeRow) => {
    const used = checks.filter((c) => c.typeKey === t.key).length;
    if (used > 0) {
      const ok = await ui.confirm({
        title: 'Изтриване на вид документ',
        text: `Към „${t.code} · ${t.name}“ сочат ${used === 1 ? '1 проверка' : used + ' проверки'}. Да се изтрият ли заедно с вида?`,
        yes: 'Изтрий',
        no: 'Отказ',
        danger: true,
        defaultNo: true,
      });
      if (!ok) return;
    }
    setTypes((all) => all.filter((x) => x.key !== t.key));
    setChecks((all) => all.filter((c) => c.typeKey !== t.key));
  };

  // a new „съдържа" check goes FIRST: it is usually more precise than the
  // general ones below it, and the first match wins
  const addCheck = (exact: boolean) => {
    const row: CheckRow = { key: nextKey++, exact, text: '', typeKey: -1 };
    setChecks((all) => {
      if (exact) {
        const lastExact = all.map((c) => c.exact).lastIndexOf(true);
        const at = lastExact + 1;
        return [...all.slice(0, at), row, ...all.slice(at)];
      }
      const firstContains = all.findIndex((c) => !c.exact);
      const at = firstContains < 0 ? all.length : firstContains;
      return [...all.slice(0, at), row, ...all.slice(at)];
    });
    setFocusKey(row.key);
  };

  const moveCheck = (key: number, dir: -1 | 1) =>
    setChecks((all) => {
      const i = all.findIndex((c) => c.key === key);
      const j = i + dir;
      if (i < 0 || j < 0 || j >= all.length || all[j].exact !== all[i].exact) return all;
      const next = [...all];
      [next[i], next[j]] = [next[j], next[i]];
      return next;
    });

  const restoreDefaults = async () => {
    if (!view) return;
    const ok = await ui.confirm({
      title: 'Стандартна номенклатура',
      text: 'Списъкът и проверките се връщат към стандартните — добавените от Вас видове и проверки отпадат. Промяната се записва едва с „Запази“.',
      yes: 'Възстанови',
      no: 'Отказ',
      defaultNo: true,
    });
    if (ok) load(view, true);
  };

  const tryClose = async () => {
    if (dirty) {
      const ok = await ui.confirm({
        title: 'Номенклатура документи',
        text: 'Промените не са записани. Да се затвори ли без запис?',
        yes: 'Затвори',
        no: 'Остани',
        defaultNo: true,
      });
      if (!ok) return;
    }
    onClose();
  };

  const save = async () => {
    if (checks.some((c) => c.typeKey < 0 || !types.some((t) => t.key === c.typeKey))) {
      await ui.warn('Номенклатура документи', 'Изберете вид документ за всяка проверка (колоната „→ Вид“).');
      return;
    }
    try {
      await docTypesApi.save(dto);
    } catch {
      return; // the server's reason was shown; the edits stay
    }
    announceDocTypesSaved();
    ui.toast('Номенклатура документи — записана.');
    onClose();
  };

  const exact = checks.filter((c) => c.exact);
  const contains = checks.filter((c) => !c.exact);

  const checkRow = (c: CheckRow, i: number, list: CheckRow[]) => (
    <tr key={c.key}>
      <td className="dtn-idx">{c.exact ? '' : i + 1}</td>
      <td>
        <input
          ref={c.key === focusKey ? focusRef : undefined}
          className={`cell-input ${badCheck(c) ? 'bad' : ''}`}
          value={c.text}
          maxLength={80}
          placeholder={c.exact ? 'напр. КИ' : 'напр. кредит'}
          aria-label={c.exact ? 'Текстът е точно' : 'Текстът съдържа'}
          onChange={(e) => setCheck(c.key, { text: e.target.value })}
        />
      </td>
      <td>
        <select
          className={`select dtn-target ${c.typeKey < 0 ? 'bad' : ''}`}
          value={c.typeKey}
          aria-label="Вид документ"
          onChange={(e) => setCheck(c.key, { typeKey: Number(e.target.value) })}
        >
          {c.typeKey < 0 && <option value={-1}>— изберете вид —</option>}
          {typeOptions.map((o) => (
            <option key={o.key} value={o.key}>
              {o.label}
            </option>
          ))}
        </select>
      </td>
      <td className="dtn-acts">
        {!c.exact && (
          <>
            <button className="btn ghost icon sm" title="Нагоре — проверява се по-рано" disabled={i === 0} onClick={() => moveCheck(c.key, -1)}>
              <ArrowUp />
            </button>
            <button className="btn ghost icon sm" title="Надолу" disabled={i === list.length - 1} onClick={() => moveCheck(c.key, 1)}>
              <ArrowDown />
            </button>
          </>
        )}
        <button className="btn ghost icon sm" title="Изтрий проверката" onClick={() => setChecks((all) => all.filter((x) => x.key !== c.key))}>
          <Trash2 />
        </button>
      </td>
    </tr>
  );

  const dialog = (
    <Modal
      title="Номенклатура документи"
      sub="Видът документ и кодът му във файла за Счетоводство Плюс · общи за всички клиенти и конвертори от Excel и TXT"
      onClose={() => void tryClose()}
      width="min(1280px, 96vw)"
      height="90vh"
      className="dtn-modal"
      footer={
        <>
          <button className="btn" onClick={() => void restoreDefaults()} disabled={!view || isDefault}>
            <RotateCcw /> Възстанови стандартните
          </button>
          {view && (
            <span className={`badge ${isDefault ? 'ok' : 'info'}`} title={isDefault ? 'Списъкът съвпада със стандартния.' : 'Списъкът е променен спрямо стандартния.'}>
              {isDefault ? 'Стандартна' : 'Собствена'}
            </span>
          )}
          <div className="spacer" />
          {dirty && <span className="small muted">Има незаписани промени</span>}
          <button className="btn primary" onClick={() => void save()} disabled={!view}>
            Запази
          </button>
          <button className="btn" onClick={() => void tryClose()}>
            Отказ
          </button>
        </>
      }
    >
      {!view ? (
        <div className="small muted">Зареждане…</div>
      ) : (
        <div className="dtn">
          <Callout kind="info">
            Конверторите от Excel и TXT четат колоната „Тип документ“ и записват <b>кода</b> на вида документ във файла за Счетоводство Плюс. Редът на
            проверката: <b>1)</b> „Целият текст е точно“; <b>2)</b> кодът или наименованието на вид от списъка; <b>3)</b> „Текстът съдържа“ — отгоре надолу.
            Главни и малки букви не се различават. Текст без съвпадение остава без код („Тип док. OK“ не е отметнато). Страниците от „Обработка на файлове от AI Accounting“
            не ползват списъка — там кодът идва от файла.
          </Callout>

          <div className="dtn-panes">
            <section className="dtn-pane">
              <div className="dtn-head">
                <b>Видове документи</b>
                <span className="small muted">{types.length}</span>
                <div className="spacer" />
                <button className="btn sm" onClick={addType}>
                  <Plus /> Добави вид
                </button>
              </div>
              <div className="table-wrap dtn-table">
                <table className="simple">
                  <thead>
                    <tr>
                      <th className="num" style={{ width: 78 }}>
                        Код
                      </th>
                      <th>Наименование</th>
                      <th className="center" style={{ width: 96 }} title="Кредитно известие: сумите се записват със знак минус (приходи и протоколи)">
                        Отриц. суми
                      </th>
                      <th style={{ width: 40 }} />
                    </tr>
                  </thead>
                  <tbody>
                    {types.map((t) => (
                      <tr key={t.key}>
                        <td>
                          <input
                            ref={t.key === focusKey ? focusRef : undefined}
                            className={`cell-input num ${badCode(t) ? 'bad' : ''}`}
                            value={t.code}
                            disabled={t.core}
                            inputMode="numeric"
                            maxLength={4}
                            aria-label="Код"
                            title={t.core ? 'Основен вид — кодът не се променя' : 'Цяло число от 1 до 9999, без повторения'}
                            onChange={(e) => setType(t.key, { code: e.target.value.replace(/[^0-9]/g, '') })}
                          />
                        </td>
                        <td>
                          <input
                            className={`cell-input ${badName(t) ? 'bad' : ''}`}
                            value={t.name}
                            maxLength={120}
                            aria-label="Наименование"
                            onChange={(e) => setType(t.key, { name: e.target.value })}
                          />
                        </td>
                        <td className="center">
                          <input
                            type="checkbox"
                            className="dtn-check"
                            checked={t.negative}
                            disabled={t.core}
                            aria-label="Отрицателни суми"
                            title={t.core ? 'Основен вид — знакът не се променя' : 'Сумите на този вид се записват със знак минус'}
                            onChange={(e) => setType(t.key, { negative: e.target.checked })}
                          />
                        </td>
                        <td className="dtn-acts">
                          {t.core ? (
                            <span className="dtn-lock" title="Основен вид — не се изтрива">
                              <Lock />
                            </span>
                          ) : (
                            <button className="btn ghost icon sm" title="Изтрий вида" onClick={() => void removeType(t)}>
                              <Trash2 />
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>

            <section className="dtn-pane">
              <div className="dtn-head">
                <b>Проверки на текста</b>
                <span className="small muted">{checks.length}</span>
              </div>
              <div className="table-wrap dtn-table">
                <table className="simple dtn-checks">
                  <thead>
                    <tr>
                      <th style={{ width: 34 }} />
                      <th>Текст от колоната „Тип документ“</th>
                      <th style={{ width: '46%' }}>→ Вид</th>
                      <th style={{ width: 92 }} />
                    </tr>
                  </thead>
                  <tbody>
                    <tr className="dtn-group">
                      <td colSpan={4}>
                        <span>1 · Целият текст е точно</span>
                        <button className="btn sm" onClick={() => addCheck(true)}>
                          <Plus /> Добави
                        </button>
                      </td>
                    </tr>
                    {exact.length === 0 && (
                      <tr className="dtn-empty">
                        <td colSpan={4}>Няма.</td>
                      </tr>
                    )}
                    {exact.map((c, i) => checkRow(c, i, exact))}
                    <tr className="dtn-group fixed">
                      <td colSpan={4}>
                        <span>2 · Целият текст е код или наименование от списъка:</span>
                        <span className="dtn-switches">
                          <label className="check" title="„3“ или „03“ в колоната = вид с код 3">
                            <input type="checkbox" checked={matchCodes} onChange={(e) => setMatchCodes(e.target.checked)} /> кодът („3“, „03“)
                          </label>
                          <label className="check" title="„Фактура - касова отчетност“ = вид 11 — без значение главни/малки букви, интервали и тирета">
                            <input type="checkbox" checked={matchNames} onChange={(e) => setMatchNames(e.target.checked)} /> наименованието
                          </label>
                        </span>
                      </td>
                    </tr>
                    <tr className="dtn-group">
                      <td colSpan={4}>
                        <span>3 · Текстът съдържа — отгоре надолу, първото съвпадение решава</span>
                        <button className="btn sm" onClick={() => addCheck(false)}>
                          <Plus /> Добави
                        </button>
                      </td>
                    </tr>
                    {contains.length === 0 && (
                      <tr className="dtn-empty">
                        <td colSpan={4}>Няма.</td>
                      </tr>
                    )}
                    {contains.map((c, i) => checkRow(c, i, contains))}
                  </tbody>
                </table>
              </div>
              <div className="dtn-probe">
                <label htmlFor="dtn-probe">Проба:</label>
                <input
                  id="dtn-probe"
                  className="input"
                  value={probeText}
                  placeholder="Текст от файла, напр. „КИ касова отчетност“"
                  onChange={(e) => setProbeText(e.target.value)}
                />
                <div className="dtn-probe-out" aria-live="polite">
                  {!probeText.trim() ? (
                    <span className="muted">Какъв код получава текстът — по списъка, както е редактиран.</span>
                  ) : probe?.problem ? (
                    <span className="dtn-warn">{probe.problem}</span>
                  ) : probe?.found ? (
                    <span>
                      → <b>{probe.code}</b> · {probe.name}
                      {probe.negative ? <span className="badge warn">отрицателни суми</span> : null}
                      <span className="muted"> — {probe.how}</span>
                    </span>
                  ) : probe ? (
                    <span className="dtn-warn">Няма съвпадение — редът ще остане без код.</span>
                  ) : (
                    <span className="muted">…</span>
                  )}
                </div>
              </div>
            </section>
          </div>
        </div>
      )}
    </Modal>
  );

  // Rendered in place, never inside the top bar's <header> (it would hand the
  // dialog its light text): the confirmations of UiHost come later in the
  // page and must stay on top of it.
  return dialog;
}

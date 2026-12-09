import { useEffect, useState } from 'react';
import { Eye, Pencil, Plus, Trash2 } from 'lucide-react';
import { DateInput, TimeInput } from '@/components/DateInput';
import { Callout, Field, Modal } from '@/components/ui';
import { ui } from '@/lib/ui';
import { NewsBody } from '@/pages/News';
import { adminApi, fmtDateTime } from './types';

interface AdminNews {
  id: number;
  title: string;
  body: string;
  kind: string;
  kindLabel: string;
  audience: string;
  audienceLabel: string;
  publishAt: string;
  published: boolean;
  createdAt: string;
  updatedAt: string | null;
  author: string;
  /** accounts it reaches (not the admins) and how many of them read it */
  reach: number;
  read: number;
}

interface NewsList {
  kinds: { key: string; label: string }[];
  audiences: { key: string; label: string }[];
  items: AdminNews[];
}

// Администрация → Новини: what the accounts see on the bell and on /news —
// new functionality, changes in a conversion, maintenance. An item can be
// scheduled; „прочетена“ counts the accounts it reaches (admins aside).
export function NewsTab() {
  const [list, setList] = useState<NewsList | null>(null);
  const [editing, setEditing] = useState<AdminNews | 'new' | null>(null);

  useEffect(() => {
    void adminApi.get<NewsList>('/news').then(setList);
  }, []);

  if (!list) return <div className="admin-pad muted">Зареждане…</div>;

  const remove = async (n: AdminNews) => {
    const ok = await ui.confirm({
      title: 'Изтриване на новина',
      text: `Изтриване на „${n.title}“?\n\nИзчезва от страницата „Новини“ на всички акаунти. Това не може да се върне.`,
      yes: 'Изтрий',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await adminApi.del<{ list: NewsList }>('/news/' + n.id);
    setList(r.list);
    ui.toast('Новината е изтрита.');
  };

  return (
    <div className="admin-pad col" style={{ gap: 16, maxWidth: 1100 }}>
      <section className="admin-card">
        <header>
          <h3>Новини</h3>
          <button className="btn primary" onClick={() => setEditing('new')}>
            <Plus /> Нова новина
          </button>
        </header>
        <p className="small muted" style={{ margin: 0 }}>
          Новините виждат само акаунтите (с вход): камбанката горе вдясно показва колко са непрочетените и ги отваря веднъж след
          входа; прочетената изчезва от камбанката, а страницата „Новини“ пази всички. Акаунт, създаден след публикуването, вижда
          новината в историята, но не като нова.
        </p>
        {list.items.length === 0 ? (
          <div className="muted small">Още няма новини.</div>
        ) : (
          <table className="simple news-admin-table">
            <thead>
              <tr>
                <th style={{ width: 130 }}>Публикувана</th>
                <th>Заглавие</th>
                <th style={{ width: 190 }}>Вид</th>
                <th style={{ width: 190 }}>За кого</th>
                <th className="num" style={{ width: 110 }}>
                  Прочетена
                </th>
                <th style={{ width: 90 }} />
              </tr>
            </thead>
            <tbody>
              {list.items.map((n) => (
                <tr key={n.id}>
                  <td>
                    {fmtDateTime(n.publishAt)}
                    {!n.published && <div className="small warn-text">насрочена</div>}
                  </td>
                  <td>
                    <b>{n.title}</b>
                    <div className="small muted ellipsis" style={{ maxWidth: 420 }}>
                      {n.body.replace(/\s+/g, ' ')}
                    </div>
                  </td>
                  <td>
                    <span className={`news-kind k-${n.kind}`}>{n.kindLabel}</span>
                  </td>
                  <td className="small">{n.audienceLabel}</td>
                  <td className="num" title="Прочели / акаунти, до които стига (без администраторите)">
                    {n.published ? `${n.read} от ${n.reach}` : '—'}
                  </td>
                  <td>
                    <div className="row" style={{ gap: 4, justifyContent: 'flex-end' }}>
                      <button className="btn sm ghost" onClick={() => setEditing(n)} title="Промени">
                        <Pencil />
                      </button>
                      <button className="btn sm ghost" onClick={() => void remove(n)} title="Изтрий">
                        <Trash2 />
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      {editing && (
        <NewsDialog
          item={editing === 'new' ? null : editing}
          kinds={list.kinds}
          audiences={list.audiences}
          onClose={() => setEditing(null)}
          onSaved={(l) => {
            setList(l);
            setEditing(null);
          }}
        />
      )}
    </div>
  );
}

const pad = (n: number) => String(n).padStart(2, '0');
function localInput(iso: string | null): string {
  const d = iso ? new Date(iso) : new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function NewsDialog({
  item,
  kinds,
  audiences,
  onClose,
  onSaved,
}: {
  item: AdminNews | null;
  kinds: { key: string; label: string }[];
  audiences: { key: string; label: string }[];
  onClose: () => void;
  onSaved: (l: NewsList) => void;
}) {
  const [title, setTitle] = useState(item?.title ?? '');
  const [body, setBody] = useState(item?.body ?? '');
  const [kind, setKind] = useState(item?.kind ?? 'feature');
  const [audience, setAudience] = useState(item?.audience ?? 'all');
  // an existing item keeps its date (shown, changeable); a new one goes out now unless scheduled
  const [when, setWhen] = useState<'now' | 'at'>(item ? 'at' : 'now');
  const [at, setAt] = useState(localInput(item?.publishAt ?? null));
  const [preview, setPreview] = useState(false);

  const save = async () => {
    const payload = {
      title,
      body,
      kind,
      audience,
      // editing a published item keeps its date unless the admin picks another
      publishAt: when === 'now' ? '' : at,
    };
    const r = item ? await adminApi.put<{ list: NewsList }>('/news/' + item.id, payload) : await adminApi.post<{ list: NewsList }>('/news', payload);
    ui.toast(item ? 'Новината е променена.' : when === 'now' ? 'Новината е публикувана.' : 'Новината е насрочена.');
    onSaved(r.list);
  };

  const kindLabel = kinds.find((k) => k.key === kind)?.label ?? kind;

  return (
    <Modal
      title={item ? 'Промяна на новина' : 'Нова новина'}
      sub="Вижда се на камбанката и на страницата „Новини“ на акаунтите"
      onClose={onClose}
      width={760}
      footer={
        <>
          <button className="btn ghost" onClick={() => setPreview((p) => !p)}>
            <Eye /> {preview ? 'Редакция' : 'Преглед'}
          </button>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
          <button className="btn primary" onClick={() => void save()} disabled={!title.trim()}>
            {item ? 'Запиши' : when === 'now' ? 'Публикувай' : 'Насрочи'}
          </button>
        </>
      }
    >
      {preview ? (
        <article className="hub-section news-item fresh" style={{ margin: 0 }}>
          <header className="news-item-head">
            <span className={`news-kind k-${kind}`}>{kindLabel}</span>
            <span className="news-new">Ново</span>
          </header>
          <h2>{title || '(без заглавие)'}</h2>
          {body && <NewsBody text={body} />}
        </article>
      ) : (
        <div className="col" style={{ gap: 12 }}>
          <Field label="Заглавие">
            <input className="input" maxLength={150} value={title} onChange={(e) => setTitle(e.target.value)} autoFocus />
          </Field>
          <div className="form-grid">
            <Field label="Вид">
              <select className="select" value={kind} onChange={(e) => setKind(e.target.value)}>
                {kinds.map((k) => (
                  <option key={k.key} value={k.key}>
                    {k.label}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="За кого" hint="„С активен абонамент“ — акаунтите с активация днес">
              <select className="select" value={audience} onChange={(e) => setAudience(e.target.value)}>
                {audiences.map((a) => (
                  <option key={a.key} value={a.key}>
                    {a.label}
                  </option>
                ))}
              </select>
            </Field>
          </div>
          <Field label="Текст" hint="Обикновен текст: празен ред — нов абзац; адресите (https://…) стават връзки.">
            <textarea className="input news-textarea" maxLength={8000} value={body} onChange={(e) => setBody(e.target.value)} rows={10} />
          </Field>
          <div className="row wrap" style={{ gap: 14, alignItems: 'center' }}>
            {!item && (
              <label className="row" style={{ gap: 6 }}>
                <input type="radio" checked={when === 'now'} onChange={() => setWhen('now')} /> Публикувай веднага
              </label>
            )}
            <label className="row" style={{ gap: 6 }}>
              <input type="radio" checked={when === 'at'} onChange={() => setWhen('at')} /> {item ? 'Дата на публикуване' : 'Насрочи за'}
            </label>
            {/* at: yyyy-MM-ddTHH:mm — the day and the hour in two boxes (dd.mm.yyyy, 24 h) */}
            <span className="row" style={{ gap: 6 }}>
              <DateInput value={at.slice(0, 10)} onChange={(d) => d && setAt(d + at.slice(10))} disabled={when !== 'at'} ariaLabel="Дата на публикуване" />
              <TimeInput value={at.slice(11, 16)} onChange={(t) => setAt(at.slice(0, 11) + t)} disabled={when !== 'at'} style={{ width: 70 }} ariaLabel="Час на публикуване" />
            </span>
          </div>
          {item && item.published && (
            <Callout kind="info">
              Публикувана на {fmtDateTime(item.publishAt)} — прочели я {item.read} от {item.reach}. Промяната не я прави „нова“ отново.
            </Callout>
          )}
        </div>
      )}
    </Modal>
  );
}

import { Fragment, useEffect, useState, type ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { Bell } from 'lucide-react';
import { loadNews, markRead, newsDate, type NewsItem } from '@/lib/news';
import { SiteFooter } from '@/site/SiteFooter';

// /news — every message the admin published for this account, newest first.
// What is new stays marked „Ново“ while the page is open; it is read the
// moment it is shown here (it leaves the bell).
export default function NewsPage() {
  const [items, setItems] = useState<NewsItem[] | null>(null);
  const [fresh, setFresh] = useState<Set<number>>(new Set());
  const location = useLocation();

  useEffect(() => {
    let alive = true;
    void loadNews()
      .then((r) => {
        if (!alive) return;
        setItems(r.items);
        const ids = r.items.filter((n) => n.isNew).map((n) => n.id);
        setFresh(new Set(ids));
        if (ids.length) void markRead(ids).catch(() => undefined);
      })
      .catch(() => alive && setItems([]));
    return () => {
      alive = false;
    };
  }, []);

  // /news#n12 — the item opened from the bell
  useEffect(() => {
    if (!items || !location.hash) return;
    const el = document.getElementById(location.hash.slice(1));
    el?.scrollIntoView({ block: 'start', behavior: 'smooth' });
  }, [items, location.hash]);

  return (
    <div className="hub">
      <div className="hub-inner news-page">
        <header className="hub-head">
          <h1>Новини</h1>
          <p className="lead">Нови възможности, промени в конвертирането и поддръжка — какво трябва да знаете за Scheti.</p>
        </header>

        {items == null && <p className="muted">Зареждане…</p>}
        {items && items.length === 0 && (
          <section className="hub-section news-empty">
            <Bell />
            <p>Още няма новини. Когато има нещо ново, ще го видите тук и на камбанката горе вдясно.</p>
          </section>
        )}
        {items?.map((n) => (
          <article key={n.id} id={'n' + n.id} className={`hub-section news-item ${fresh.has(n.id) ? 'fresh' : ''} ${n.kind === 'important' ? 'important' : ''}`}>
            <header className="news-item-head">
              <span className={`news-kind k-${n.kind}`}>{n.kindLabel}</span>
              {fresh.has(n.id) && <span className="news-new">Ново</span>}
              <span className="news-date">
                {newsDate(n.publishedAt)}
                {n.updatedAt ? ' · обновена ' + newsDate(n.updatedAt) : ''}
              </span>
            </header>
            <h2>{n.title}</h2>
            {n.body && <NewsBody text={n.body} />}
          </article>
        ))}
      </div>
      <SiteFooter />
    </div>
  );
}

const URL_RX = /(https?:\/\/[^\s<>()]+[^\s<>().,;:!?"'])/g;

// Plain text from the admin: paragraphs by blank lines, line breaks kept,
// web addresses clickable — nothing else is interpreted.
export function NewsBody({ text }: { text: string }) {
  const paragraphs = text.split(/\n{2,}/);
  return (
    <div className="news-body">
      {paragraphs.map((p, i) => (
        <p key={i}>
          {p.split('\n').map((line, j) => (
            <Fragment key={j}>
              {j > 0 && <br />}
              {linkify(line)}
            </Fragment>
          ))}
        </p>
      ))}
    </div>
  );
}

function linkify(line: string): ReactNode[] {
  const out: ReactNode[] = [];
  let last = 0;
  for (const m of line.matchAll(URL_RX)) {
    const at = m.index ?? 0;
    if (at > last) out.push(line.slice(last, at));
    out.push(
      <a key={at} href={m[0]} target="_blank" rel="noreferrer">
        {m[0]}
      </a>,
    );
    last = at + m[0].length;
  }
  if (last < line.length) out.push(line.slice(last));
  return out;
}

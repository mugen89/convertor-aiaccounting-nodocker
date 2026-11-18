import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { Bell, CheckCheck } from 'lucide-react';
import type { Me } from '@/lib/auth';
import { loadUnread, markAllRead, markRead, newsDate, newsSnippet, type NewsItem } from '@/lib/news';

const POPPED_KEY = 'scheti.newsPopped.';
const POLL_MS = 5 * 60 * 1000;

// The bell in the top bar (signed in only): the number of unread „Новини“,
// the newest of them in a drop-down. It drops down by itself once per sign-in
// when something new is waiting; an item opened from here is read and leaves
// the bell (the page /news keeps the history).
export function NewsBell({ me }: { me: Me }) {
  const [open, setOpen] = useState(false);
  const [items, setItems] = useState<NewsItem[] | null>(null);
  const ref = useRef<HTMLDivElement>(null);
  const navigate = useNavigate();
  const location = useLocation();
  const unread = me.unreadNews ?? 0;
  const userId = me.user.id;

  const refresh = () =>
    loadUnread()
      .then((r) => setItems(r.latest))
      .catch(() => setItems([]));

  // once per sign-in (per browser tab session): show what is new
  useEffect(() => {
    if (unread <= 0 || location.pathname.startsWith('/news')) return;
    let popped = false;
    try {
      popped = sessionStorage.getItem(POPPED_KEY + userId) === '1';
      sessionStorage.setItem(POPPED_KEY + userId, '1');
    } catch {
      /* private window */
    }
    if (!popped) {
      setOpen(true);
      void refresh();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [userId]);

  // a new item published while the page stays open shows up within minutes
  useEffect(() => {
    const t = window.setInterval(() => void loadUnread().catch(() => undefined), POLL_MS);
    return () => window.clearInterval(t);
  }, [userId]);

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
    };
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', esc);
    return () => {
      window.removeEventListener('mousedown', close);
      window.removeEventListener('keydown', esc);
    };
  }, [open]);

  const toggle = () => {
    if (!open) void refresh();
    setOpen((o) => !o);
  };

  const openItem = async (n: NewsItem) => {
    setOpen(false);
    await markRead([n.id]).catch(() => undefined);
    navigate('/news#n' + n.id);
  };

  const readAll = async () => {
    await markAllRead().catch(() => undefined);
    setItems([]);
  };

  return (
    <div ref={ref} className="news-bell-wrap">
      <button
        className={`theme-btn news-bell ${open ? 'open' : ''}`}
        onClick={toggle}
        title={unread > 0 ? `Новини — ${unread} непрочетени` : 'Новини'}
        aria-label={unread > 0 ? `Новини, ${unread} непрочетени` : 'Новини'}
      >
        <Bell />
        {unread > 0 && <span className="news-badge">{unread > 9 ? '9+' : unread}</span>}
      </button>
      {open && (
        <div className="usermenu news-panel" role="dialog" aria-label="Новини">
          <div className="news-panel-head">
            <b>Новини</b>
            <Link to="/news" onClick={() => setOpen(false)}>
              Всички новини →
            </Link>
          </div>
          {items == null ? (
            <div className="news-panel-empty">Зареждане…</div>
          ) : items.length === 0 ? (
            <div className="news-panel-empty">Няма нови съобщения.</div>
          ) : (
            <>
              {items.map((n) => (
                <button key={n.id} className="news-panel-item" onClick={() => void openItem(n)}>
                  <span className={`news-kind k-${n.kind}`}>{n.kindLabel}</span>
                  <span className="news-panel-title">{n.title}</span>
                  {n.body && <span className="news-panel-snippet">{newsSnippet(n.body)}</span>}
                  <span className="news-panel-date">{newsDate(n.publishedAt)}</span>
                </button>
              ))}
              <button className="item news-panel-readall" onClick={() => void readAll()}>
                <CheckCheck /> Отбележи всички като прочетени
              </button>
            </>
          )}
        </div>
      )}
    </div>
  );
}

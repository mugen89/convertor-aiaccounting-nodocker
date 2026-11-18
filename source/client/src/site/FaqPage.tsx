import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { ChevronDown, Mail, Search } from 'lucide-react';
import { SUPPORT_EMAIL, supportMailto, useSiteInfo } from '@/lib/site';
import { FAQ, PRICE_QUESTION, priceAnswer } from './faq';
import { PageHead, SitePage } from './SiteFooter';

// „Въпроси и отговори“ — grouped, each answer folds open; a search box
// narrows the list. „Колко струва?" names the admin's price when one is set
// (Администрация → Разни → Цена).
export default function FaqPage() {
  const [q, setQ] = useState('');
  const [open, setOpen] = useState<Set<string>>(new Set());
  const price = useSiteInfo()?.price?.trim() ?? '';

  const groups = useMemo(() => {
    const all = price
      ? FAQ.map((g) => ({ ...g, items: g.items.map((i) => (i.q === PRICE_QUESTION ? { ...i, a: priceAnswer(price) } : i)) }))
      : FAQ;
    const needle = q.trim().toLowerCase();
    if (!needle) return all;
    return all.map((g) => ({ ...g, items: g.items.filter((i) => (i.q + ' ' + i.a).toLowerCase().includes(needle)) })).filter((g) => g.items.length > 0);
  }, [q, price]);

  const toggle = (id: string) =>
    setOpen((s) => {
      const n = new Set(s);
      if (n.has(id)) n.delete(id);
      else n.add(id);
      return n;
    });

  const searching = q.trim().length > 0;

  return (
    <SitePage narrow>
      <PageHead kicker="Помощ" title="Въпроси и отговори" lead="Най-честите въпроси за конверторите, акаунта и файловете за импорт." />
      <div className="search faq-search">
        <Search />
        <input className="input" placeholder="Търсене във въпросите…" value={q} onChange={(e) => setQ(e.target.value)} aria-label="Търсене във въпросите" />
      </div>
      {groups.length === 0 && (
        <p className="muted">
          Няма въпрос с този текст. Пишете ни на <a href={supportMailto('Scheti — въпрос')}>{SUPPORT_EMAIL}</a> — ще отговорим.
        </p>
      )}
      {groups.map((g) => (
        <section key={g.title} className="faq-group">
          <h2>{g.title}</h2>
          {g.items.map((item) => {
            const id = g.title + '|' + item.q;
            const isOpen = searching || open.has(id);
            return (
              <div key={id} className={'faq-item' + (isOpen ? ' open' : '')}>
                <button className="faq-q" onClick={() => toggle(id)} aria-expanded={isOpen}>
                  <span>{item.q}</span>
                  <ChevronDown />
                </button>
                {isOpen && (
                  <div className="faq-a">
                    <p>{item.a}</p>
                    {item.link &&
                      (item.link.to.startsWith('mailto:') ? (
                        <a href={item.link.to} className="faq-link">
                          {item.link.label} →
                        </a>
                      ) : (
                        <Link to={item.link.to} className="faq-link">
                          {item.link.label} →
                        </Link>
                      ))}
                  </div>
                )}
              </div>
            );
          })}
        </section>
      ))}
      <div className="site-cta">
        <div>
          <b>Не намерихте отговор?</b>
          <span>Пишете на поддръжката — {SUPPORT_EMAIL}. При проблем с файл приложете входния файл.</span>
        </div>
        <div className="row">
          <a href={supportMailto('Scheti — въпрос')} className="btn primary">
            <Mail /> Пишете на поддръжката
          </a>
        </div>
      </div>
    </SitePage>
  );
}

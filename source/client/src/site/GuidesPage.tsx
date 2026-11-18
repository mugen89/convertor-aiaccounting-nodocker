import type { CSSProperties } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ArrowRight, BookOpen, FileDown, FileUp, KeyRound, Lightbulb, LogIn, Mail, Unlock } from 'lucide-react';
import { useAuth } from '@/lib/auth';
import { supportMailto } from '@/lib/site';
import { MODULES } from '@/modules';
import { GUIDES, type Guide } from './guides';
import { loginHref } from './SiteHeader';
import { NotFoundPage } from './LegalPages';
import { PageHead, SitePage } from './SiteFooter';

function moduleOf(g: Guide) {
  return MODULES.find((m) => m.key === g.module);
}

function AccessBadge({ g }: { g: Guide }) {
  return g.needsAccount ? (
    <span className="badge">
      <KeyRound style={{ width: 12, height: 12 }} /> С акаунт
    </span>
  ) : (
    <span className="badge ok">
      <Unlock style={{ width: 12, height: 12 }} /> Без акаунт
    </span>
  );
}

// /guides — first steps, then one card per converter.
export function GuidesPage() {
  const isTool = (g: Guide) => moduleOf(g)?.group === 'tools';
  const ai = GUIDES.filter((g) => !g.needsAccount && !isTool(g));
  const tools = GUIDES.filter(isTool);
  const main = GUIDES.filter((g) => g.needsAccount && !isTool(g));

  return (
    <SitePage>
      <PageHead kicker="Помощ" title="Ръководства" lead="Стъпка по стъпка за всеки конвертор: какъв файл ви трябва, кои бутони да натиснете и какво получавате." />

      <section className="site-card start-guide">
        <h2>
          <BookOpen /> Първи стъпки
        </h2>
        <ol className="start-steps">
          <li>
            <b>Изберете конвертор от началната страница.</b> Вляво е разделът „Обработка на файлове от AI Accounting“ — работи без акаунт. Вдясно е импортът и
            осчетоводяването на документи от Excel и TXT, а отдолу — „Проверки“: за тях влезте в акаунта си (с абонамент или в пробния период).
          </li>
          <li>
            <b>Качете файла.</b> Всеки прозорец за файл приема и плъзгане от папката на компютъра.
          </li>
          <li>
            <b>Проверете.</b> Конверторът показва проблемите (липсващ ЕИК, несъвпадащ ДДС, непознат вид документ…) и ви дава да ги поправите, преди да
            генерирате файла.
          </li>
          <li>
            <b>Изтеглете файла и го импортирайте</b> в Счетоводство Плюс или Microinvest. При първо ползване опитайте в тестова фирма.
          </li>
        </ol>
        <p className="muted small">
          Всеки раздел на браузъра работи отделно — можете да конвертирате два файла едновременно в два раздела. С акаунт всеки генериран файл се пази
          в „Моите файлове“.
        </p>
      </section>

      <GuideGroup title="Обработка на файлове от AI Accounting" items={ai} />
      <GuideGroup title="Импорт и осчетоводяване от Excel и TXT" items={main} />
      <GuideGroup title="Проверки" items={tools} />

      <div className="site-cta">
        <div>
          <b>Нещо не е описано?</b>
          <span>Вижте въпросите и отговорите или ни пишете.</span>
        </div>
        <div className="row">
          <Link to="/faq" className="btn">
            Въпроси и отговори
          </Link>
          <Link to="/contact" className="btn primary">
            Контакти
          </Link>
        </div>
      </div>
    </SitePage>
  );
}

function GuideGroup({ title, items }: { title: string; items: Guide[] }) {
  if (items.length === 0) return null;
  return (
    <>
      <h2 className="section-title">{title}</h2>
      <div className="guide-grid">
        {items.map((g) => {
          const m = moduleOf(g);
          return (
            <Link key={g.slug} to={'/guides/' + g.slug} className="guide-card" style={{ '--mod': m?.color ?? 'var(--accent)' } as CSSProperties}>
              <span className="guide-card-head">
                <b>{g.title}</b>
                <AccessBadge g={g} />
              </span>
              <span className="d">{g.summary}</span>
              <span className="guide-more">
                Към ръководството <ArrowRight />
              </span>
            </Link>
          );
        })}
      </div>
    </>
  );
}

// /guides/:slug — one converter, step by step.
export function GuidePage() {
  const { slug } = useParams();
  const { me } = useAuth();
  const g = GUIDES.find((x) => x.slug === slug);
  if (!g) return <NotFoundPage />;
  const m = moduleOf(g);
  const open = m ? (g.needsAccount && !me ? loginHref(m.path) : m.path) : '/';

  return (
    <SitePage>
      <nav className="crumbs" aria-label="Път">
        <Link to="/guides">Ръководства</Link> <span>/</span> <span>{g.title}</span>
      </nav>
      <div className="guide-layout">
        <article className="guide" style={{ '--mod': m?.color ?? 'var(--accent)' } as CSSProperties}>
          <header className="page-head">
            <div className="page-kicker">
              Ръководство · <AccessBadge g={g} />
            </div>
            <h1>{g.title}</h1>
            <p className="lead">{g.summary}</p>
          </header>

          <div className="guide-io">
            <div>
              <h3>
                <FileUp /> Нужен файл
              </h3>
              <p>{g.input}</p>
            </div>
            <div>
              <h3>
                <FileDown /> Резултат
              </h3>
              <p>{g.output}</p>
            </div>
          </div>

          <h2>Стъпки</h2>
          <ol className="guide-steps">
            {g.steps.map((s, i) => (
              <li key={i}>
                <span className="num">{i + 1}</span>
                <div>
                  <b>{s.title}</b>
                  <p>{s.text}</p>
                </div>
              </li>
            ))}
          </ol>

          {g.tips && g.tips.length > 0 && (
            <>
              <h2>Съвети</h2>
              <ul className="guide-tips">
                {g.tips.map((t, i) => (
                  <li key={i}>
                    <Lightbulb />
                    <span>{t}</span>
                  </li>
                ))}
              </ul>
            </>
          )}

          {g.issues && g.issues.length > 0 && (
            <>
              <h2>Чести проблеми</h2>
              <dl className="guide-issues">
                {g.issues.map((x, i) => (
                  <div key={i}>
                    <dt>{x.q}</dt>
                    <dd>{x.a}</dd>
                  </div>
                ))}
              </dl>
            </>
          )}

          <div className="guide-actions">
            <Link to={open} className="btn primary lg">
              {g.needsAccount && !me ? <LogIn /> : <ArrowRight />}{' '}
              {g.needsAccount && !me ? (m?.group === 'tools' ? 'Вход и към проверката' : 'Вход и към конвертора') : m?.group === 'tools' ? 'Отвори' : 'Отвори конвертора'}
            </Link>
            <a href={supportMailto('Scheti — ' + g.title)} className="btn lg">
              <Mail /> Пишете на поддръжката
            </a>
          </div>
        </article>

        <aside className="guide-side">
          <h4>Други ръководства</h4>
          {GUIDES.filter((x) => x.slug !== g.slug).map((x) => (
            <Link key={x.slug} to={'/guides/' + x.slug}>
              {x.title}
            </Link>
          ))}
        </aside>
      </div>
    </SitePage>
  );
}

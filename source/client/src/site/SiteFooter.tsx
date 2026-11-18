import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Clock, Grid3x3, LifeBuoy, Mail, MapPin, Phone } from 'lucide-react';
import { SUPPORT_EMAIL, brandOwner, otherContactEmail, supportMailto, useSiteInfo } from '@/lib/site';

// The footer of the public pages (home, help, about, contact, legal, sign-in,
// account). The module workspaces fill the window and have none.
export function SiteFooter() {
  const info = useSiteInfo();
  const c = info?.contact;
  const year = new Date().getFullYear();
  const email = otherContactEmail(c);

  return (
    <footer className="site-footer">
      <div className="sf-inner">
        <div className="sf-brand">
          <Link to="/" className="sf-logo">
            <span className="mark">
              <Grid3x3 />
            </span>
            Scheti
          </Link>
          <p>Импорт в Счетоводство Плюс и Microinvest Делта Pro — от разпознати документи, Excel и TXT експорти.</p>
          {c?.company && (
            <p className="sf-company">
              {c.company}
              {c.eik ? ' · ЕИК ' + c.eik : ''}
            </p>
          )}
        </div>

        <nav className="sf-col" aria-label="Конвертори">
          <h4>От AI Accounting</h4>
          <Link to="/ai/sales">Приходи</Link>
          <Link to="/ai/purchases">Разходи</Link>
          <Link to="/ai/foreign-purchases">Чуждестранни разходи</Link>
          <Link to="/ai/protocols">Протоколи</Link>
          <Link to="/ai/microinvest">Microinvest Разходи</Link>
        </nav>

        <nav className="sf-col" aria-label="Помощ">
          <h4>Помощ</h4>
          <Link to="/guides">Ръководства</Link>
          <Link to="/faq">Въпроси и отговори</Link>
          <Link to="/contact">Контакти</Link>
        </nav>

        <nav className="sf-col" aria-label="Информация">
          <h4>Информация</h4>
          <Link to="/about">За нас</Link>
          <Link to="/terms">Общи условия</Link>
          <Link to="/privacy">Поверителност и бисквитки</Link>
        </nav>

        <div className="sf-col sf-contact">
          <h4>Връзка с нас</h4>
          <ContactLine icon={<LifeBuoy />}>
            <a href={supportMailto()}>{SUPPORT_EMAIL}</a>
          </ContactLine>
          {email && <ContactLine icon={<Mail />}><a href={'mailto:' + email}>{email}</a></ContactLine>}
          {c?.phone && <ContactLine icon={<Phone />}><a href={'tel:' + c.phone.replace(/[^\d+]/g, '')}>{c.phone}</a></ContactLine>}
          {c?.address && <ContactLine icon={<MapPin />}>{c.address}</ContactLine>}
          {c?.hours && <ContactLine icon={<Clock />}>{c.hours}</ContactLine>}
        </div>
      </div>
      <div className="sf-bottom">
        <span>
          © {year} {brandOwner(c)}. Всички права запазени.
        </span>
        <span className="sf-muted">Счетоводство Плюс и Microinvest са търговски марки на съответните им притежатели.</span>
      </div>
    </footer>
  );
}

function ContactLine({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <span className="sf-line">
      {icon}
      <span>{children}</span>
    </span>
  );
}

// A public page: the content column, then the footer, scrolling together.
export function SitePage({ children, className, narrow }: { children: ReactNode; className?: string; narrow?: boolean }) {
  return (
    <div className="hub site">
      <div className={'hub-inner site-inner' + (narrow ? ' narrow' : '') + (className ? ' ' + className : '')}>{children}</div>
      <SiteFooter />
    </div>
  );
}

// The heading block every public page opens with.
export function PageHead({ kicker, title, lead }: { kicker?: string; title: string; lead?: ReactNode }) {
  return (
    <header className="page-head">
      {kicker && <div className="page-kicker">{kicker}</div>}
      <h1>{title}</h1>
      {lead && <p className="lead">{lead}</p>}
    </header>
  );
}

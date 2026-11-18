import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Building2, Clock, KeyRound, LifeBuoy, Mail, MapPin, Phone, Wrench } from 'lucide-react';
import { SUPPORT_EMAIL, otherContactEmail, supportMailto, useSiteInfo } from '@/lib/site';
import { PageHead, SitePage } from './SiteFooter';

// „Контакти“: the support address — every question, access request and problem
// report goes there by e-mail (the site's own forms were removed on 2026-11-16)
// — and the details the admin keeps (only the filled-in ones show).
export function ContactPage() {
  const info = useSiteInfo();
  const c = info?.contact;
  const email = otherContactEmail(c);
  const any = !!(c && (c.company || email || c.phone || c.address || c.hours));

  return (
    <SitePage>
      <PageHead
        kicker="Контакти"
        title="Свържете се с нас"
        lead="Въпрос за конверторите, достъп до акаунт или нещо, което не работи както очаквате — пишете на поддръжката."
      />
      <div className="contact-grid">
        <section className="site-card support-card">
          <h2>
            <LifeBuoy /> Поддръжка
          </h2>
          <p className="support-line">
            Пишете ни на{' '}
            <a className="support-email" href={supportMailto()}>
              {SUPPORT_EMAIL}
            </a>
            . Отговаряме по имейл.
          </p>

          <h3>
            <Wrench /> Ако нещо не се конвертира
          </h3>
          <ul className="tips">
            <li>Приложете входния файл (Excel / TXT), с който се появява проблемът.</li>
            <li>Посочете конвертора и номера на документа или реда, който е грешен.</li>
            <li>Опишете какво очаквахте да видите във файла за импорт.</li>
            <li>Препишете съобщението на Счетоводство Плюс или Microinvest, ако импортът е отказан.</li>
          </ul>

          <h3>
            <KeyRound /> Акаунт и достъп
          </h3>
          <p>
            За активиране на достъпа, нова парола или изтриване на акаунта пишете от имейла, с който е регистриран акаунтът, и посочете
            потребителското име.
          </p>

          <div className="row">
            <a className="btn primary lg" href={supportMailto()}>
              <Mail /> Пишете на поддръжката
            </a>
          </div>
        </section>
        <aside className="contact-side">
          {any && (
            <section className="site-card">
              <h2>Данни за контакт</h2>
              <ul className="contact-list">
                {c!.company && (
                  <Detail icon={<Building2 />}>
                    {c!.company}
                    {c!.eik ? <span className="muted"> · ЕИК {c!.eik}</span> : null}
                  </Detail>
                )}
                {email && (
                  <Detail icon={<Mail />}>
                    <a href={'mailto:' + email}>{email}</a>
                  </Detail>
                )}
                {c!.phone && (
                  <Detail icon={<Phone />}>
                    <a href={'tel:' + c!.phone.replace(/[^\d+]/g, '')}>{c!.phone}</a>
                  </Detail>
                )}
                {c!.address && <Detail icon={<MapPin />}>{c!.address}</Detail>}
                {c!.hours && <Detail icon={<Clock />}>{c!.hours}</Detail>}
              </ul>
            </section>
          )}
          <section className="site-card">
            <h2>Преди да пишете</h2>
            <p>
              Отговорите на най-честите въпроси са във <Link to="/faq">Въпроси и отговори</Link>, а стъпките за всеки конвертор — в{' '}
              <Link to="/guides">Ръководства</Link>.
            </p>
          </section>
        </aside>
      </div>
    </SitePage>
  );
}

function Detail({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <li>
      {icon}
      <span>{children}</span>
    </li>
  );
}

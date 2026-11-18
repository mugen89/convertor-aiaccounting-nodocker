import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { CheckCircle2, Layers, Lock, MonitorSmartphone, ScanText, Table2 } from 'lucide-react';
import { useSiteInfo } from '@/lib/site';
import { PageHead, SitePage } from './SiteFooter';

// „За нас“. Only facts about the product; the company line appears once the
// admin has entered the details (Администрация → Настройки → „Сайт и контакти“).
export function AboutPage() {
  const info = useSiteInfo();
  const c = info?.contact;

  return (
    <SitePage>
      <PageHead
        kicker="За нас"
        title="Счетоводни данни — готови за импорт, без преписване"
        lead="Scheti превръща експортите, с които счетоводителите работят всеки ден, във файлове за директен импорт в Счетоводство Плюс и Microinvest Делта Pro."
      />

      <section className="about-intro site-card">
        <p>
          Документите на една фирма рядко идват в програмата, в която се осчетоводяват: фактурите се издават в един софтуер, разходите идват като
          сканирани документи, разпознати в AI Accounting, а протоколите за самоначисляване се правят ръчно. Scheti събира тези данни, проверява ги
          и ги записва във формата, който счетоводната програма приема — с правилните сметки, дневници, ДДС колони и кодировка.
        </p>
        <p>
          Scheti започна като desktop програма за счетоводни кантори. Уеб версията работи със същото конвертиращо ядро и дава същия файл — това се
          проверява байт по байт спрямо desktop програмата върху реални примерни файлове.
        </p>
        {c?.company && (
          <p className="muted">
            Услугата се предоставя от {c.company}
            {c.eik ? `, ЕИК ${c.eik}` : ''}
            {c.address ? `, ${c.address}` : ''}.
          </p>
        )}
      </section>

      <h2 className="section-title">Какво можете да конвертирате</h2>
      <div className="feature-grid">
        <Feature icon={<ScanText />} title="Обработка на файлове от AI Accounting">
          Разпознатите приходи, разходи, чуждестранни разходи и протоколи — във файл за импорт, а разходите и към Microinvest Делта Pro. Без
          акаунт.
        </Feature>
        <Feature icon={<Table2 />} title="Приходи и разходи">
          Excel и TXT експорти от фактуриращ софтуер — с плащания, ДДС дневник, ДДС № речник и масови промени в таблица като в Excel.
        </Feature>
        <Feature icon={<Layers />} title="Протоколи и чуждестранни документи">
          Протоколи за самоначисляване на ДДС по чл. 117 от ЗДДС и документи от чуждестранни доставчици — с ред в двата ДДС дневника.
        </Feature>
      </div>

      <h2 className="section-title">Как работим</h2>
      <div className="principles">
        <Principle title="Точност преди всичко">
          Всяка промяна в конвертирането се проверява срещу desktop програмата, а преди генериране конверторът показва резюме, дневниците и
          документите с проблеми.
        </Principle>
        <Principle title="Вашите данни са ваши">
          Всеки акаунт има отделно хранилище за клиентите, настройките и файловете си. Файловете, качени без акаунт, се изтриват
          автоматично.
        </Principle>
        <Principle title="Без инсталация">Работи в браузъра — на всеки компютър в офиса, без обновления и лицензни ключове.</Principle>
        <Principle title="Познат начин на работа">
          Таблица като в Excel: копиране и поставяне, филтри по колони, отмяна, клавишни комбинации.
        </Principle>
      </div>

      <div className="about-facts">
        <Fact icon={<Lock />} text="Отделни данни за всеки акаунт" />
        <Fact icon={<MonitorSmartphone />} text="Работи в браузъра" />
        <Fact icon={<CheckCircle2 />} text="Изход, проверен спрямо desktop програмата" />
      </div>

      <div className="site-cta">
        <div>
          <b>Искате да опитате?</b>
          <span>Разделът „Обработка на файлове от AI Accounting“ работи веднага; за импорта от Excel и TXT и за сравнението на дневници е нужен акаунт с абонамент.</span>
        </div>
        <div className="row">
          <Link to="/" className="btn">
            Към конверторите
          </Link>
          <Link to="/contact" className="btn primary">
            Свържете се с нас
          </Link>
        </div>
      </div>
    </SitePage>
  );
}

function Feature({ icon, title, children }: { icon: ReactNode; title: string; children: ReactNode }) {
  return (
    <div className="feature">
      <span className="feature-ic">{icon}</span>
      <h3>{title}</h3>
      <p>{children}</p>
    </div>
  );
}

function Principle({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="principle">
      <h3>{title}</h3>
      <p>{children}</p>
    </div>
  );
}

function Fact({ icon, text }: { icon: ReactNode; text: string }) {
  return (
    <div className="fact">
      {icon}
      <span>{text}</span>
    </div>
  );
}

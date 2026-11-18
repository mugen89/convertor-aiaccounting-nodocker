import { useEffect, useState, type CSSProperties, type ReactNode } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import {
  ArrowRightLeft,
  ChevronRight,
  ClipboardCheck,
  FileCheck2,
  FileInput,
  FileOutput,
  FileSpreadsheet,
  Globe2,
  ListChecks,
  Lock,
  ScanText,
  ShieldCheck,
  Stamp,
  Table2,
  Upload,
  Wrench,
} from 'lucide-react';
import { MODULES, type ModuleInfo } from '@/modules';
import { apiModuleOfPath, needsAccount, type Me } from '@/lib/auth';
import { SUPPORT_EMAIL, supportMailto } from '@/lib/site';
import { loginHref } from '@/site/SiteHeader';
import { SiteFooter } from '@/site/SiteFooter';

const ICONS: Record<string, JSX.Element> = {
  sales: <FileOutput />,
  purchases: <FileInput />,
  protocols: <Stamp />,
  foreign: <Globe2 />,
  'ai-sales': <ScanText />,
  'ai-purchases': <ScanText />,
  'ai-foreign-purchases': <ArrowRightLeft />,
  'ai-protocols': <Stamp />,
  'ai-microinvest': <FileSpreadsheet />,
  'diary-compare': <ListChecks />,
};

// One card layout for every module: icon, title, one line of description,
// the module's status, a chevron. Within a section all cards are as tall as
// the tallest, so icons, titles and chevrons line up.
function Card({ m, me }: { m: ModuleInfo; me: Me | null }) {
  // a visitor without an account: the converters open after sign-in
  const signIn = !me && needsAccount(apiModuleOfPath(m.path));
  return (
    <Link to={signIn ? loginHref(m.path) : m.path} className="hub-card" style={{ '--mod': m.color } as CSSProperties}>
      <span className="ic">{ICONS[m.key]}</span>
      <span className="tx">
        <b>{m.title}</b>
        <span className="d">{m.description}</span>
        {m.status && <span className={`badge hub-status ${m.status.kind === 'ok' ? 'ok' : 'warn'}`}>{m.status.text}</span>}
      </span>
      <ChevronRight className="chev" />
    </Link>
  );
}

function Section({
  kind,
  icon,
  title,
  desc,
  aside,
  note,
  className,
  children,
}: {
  kind: 'free' | 'paid' | 'tools';
  icon: JSX.Element;
  title: string;
  desc: string;
  aside?: ReactNode;
  note?: ReactNode;
  className?: string;
  children: ReactNode;
}) {
  return (
    <section className={`hub-section hub-sec-${kind}` + (className ? ' ' + className : '')} id={kind === 'free' ? 'free' : kind === 'paid' ? 'converters' : 'tools'}>
      <header className="hub-section-head">
        <span className="hub-section-ic">{icon}</span>
        <div className="grow">
          <h2>{title}</h2>
          <p className="desc">{desc}</p>
        </div>
        {aside}
      </header>
      {note && (
        <p className="hub-paid-note">
          <Lock />
          <span>{note}</span>
        </p>
      )}
      <div className="hub-cards">{children}</div>
    </section>
  );
}

/** Signed in with the converters paid for (activated) — the import section loses its yellow. */
function paidActive(me: Me | null): boolean {
  return !!me && (me.access.state === 'admin' || me.access.state === 'active');
}

function Support({ subject }: { subject: string }) {
  return <a href={supportMailto(subject)}>{SUPPORT_EMAIL}</a>;
}

// One quiet line instead of sign-in buttons: why the section is yellow and
// what to do. The top bar keeps the only Вход / Регистрация buttons.
function paidNote(me: Me | null): ReactNode {
  if (!me)
    return (
      <>
        Нужен е акаунт с активиран достъп — „Вход“ и „Регистрация“ са в горната лента. За достъп пишете на{' '}
        <Support subject="Scheti — достъп до импорта от Excel и TXT" />.
      </>
    );
  const a = me.access;
  switch (a.state) {
    case 'admin':
    case 'active':
      return null;
    case 'trial':
      return (
        <>
          {a.summary} — конверторите работят. За активиране след това пишете на <Support subject="Scheti — активиране на акаунт" />.
        </>
      );
    case 'scheduled':
      return (
        <>
          {a.summary}. За въпроси пишете на <Support subject="Scheti — активиране на акаунт" />.
        </>
      );
    default:
      return (
        <>
          {a.summary}. За активиране пишете на <Support subject="Scheti — активиране на акаунт" />.
        </>
      );
  }
}

function paidBadge(me: Me | null): ReactNode {
  if (!me) return <span className="badge hub-free">С акаунт</span>;
  const a = me.access;
  if (a.state === 'active' && a.activeTo) return <span className="badge ok hub-free">Активен до {a.activeTo.split('-').reverse().join('.')}</span>;
  if (a.state === 'trial') return <span className="badge hub-free">Пробен период</span>;
  if (a.state === 'admin' || a.state === 'active') return null;
  return <span className="badge hub-free">Само преглед</span>;
}

// „Проверки" — part of the paid access since 2026-11-18 (the owner: the diary
// comparison is tied to the paid account): the same quiet yellow as the import
// section, one line, a badge only while it is not open.
function toolsNote(me: Me | null): ReactNode {
  if (!me) return <>Част от абонамента, заедно с импорта от Excel и TXT — „Вход“ и „Регистрация“ са в горната лента.</>;
  switch (me.access.state) {
    case 'admin':
    case 'active':
      return null;
    case 'trial':
      return <>{me.access.summary} — сравнението работи.</>;
    default:
      return (
        <>
          Част от абонамента, заедно с импорта от Excel и TXT — само за преглед, докато акаунтът не е активиран. Пишете на{' '}
          <Support subject="Scheti — активиране на акаунт" />.
        </>
      );
  }
}

function toolsBadge(me: Me | null): ReactNode {
  if (!me) return <span className="badge hub-free">С акаунт</span>;
  const s = me.access.state;
  if (s === 'admin' || s === 'active') return null;
  if (s === 'trial') return <span className="badge hub-free">Пробен период</span>;
  return <span className="badge hub-free">Само преглед</span>;
}

// The yellow of the import section fades out (rather than vanishing) the first
// time this browser tab shows the home page signed in and activated after it
// showed it locked — e.g. right after signing in.
const PAID_SEEN_LOCKED = 'scheti.hub.paidLocked';

function readSeenLocked(): boolean {
  try {
    return sessionStorage.getItem(PAID_SEEN_LOCKED) === '1';
  } catch {
    return false;
  }
}

function writeSeenLocked(v: boolean) {
  try {
    if (v) sessionStorage.setItem(PAID_SEEN_LOCKED, '1');
    else sessionStorage.removeItem(PAID_SEEN_LOCKED);
  } catch {
    /* private window */
  }
}

function useLockedLook(locked: boolean): boolean {
  const [shown, setShown] = useState(() => locked || readSeenLocked());
  useEffect(() => {
    writeSeenLocked(locked);
    if (locked) {
      setShown(true);
      return;
    }
    // paint the yellow once, then let the CSS transition take it away
    let inner = 0;
    const outer = requestAnimationFrame(() => {
      inner = requestAnimationFrame(() => setShown(false));
    });
    return () => {
      cancelAnimationFrame(outer);
      cancelAnimationFrame(inner);
    };
  }, [locked]);
  return shown;
}

function Step({ n, icon, title, children }: { n: number; icon: ReactNode; title: string; children: ReactNode }) {
  return (
    <div className="how-step">
      <span className="how-ic">{icon}</span>
      <div>
        <b>
          {n}. {title}
        </b>
        <p>{children}</p>
      </div>
    </div>
  );
}

// The home page: three sections, one per kind of work —
//   „Обработка на файлове от AI Accounting“ (free, left), the import and booking of
//   documents from Excel / TXT (account, paid, right), „Проверки“ (below — paid
//   like the import since 2026-11-18, locked and fading the same way).
export function Hub({ me }: { me: Me | null }) {
  const location = useLocation();
  const navigate = useNavigate();
  const ai = MODULES.filter((m) => m.group === 'ai');
  const main = MODULES.filter((m) => m.group === 'main');
  const tools = MODULES.filter((m) => m.group === 'tools');
  const locked = useLockedLook(!paidActive(me));

  // links from before the sign-in page had its own address (/?link=invalid)
  useEffect(() => {
    if (new URLSearchParams(location.search).has('link')) navigate('/login' + location.search, { replace: true });
  }, [location.search, navigate]);

  return (
    <div className="hub">
      <div className="hub-inner">
        <header className="hub-head">
          <h1>Конвертори за импорт в Счетоводство Плюс и Microinvest</h1>
          <p className="lead">
            Разпознатите в AI Accounting документи и експортите от Excel и TXT — в готов файл за импорт, с правилните сметки, ДДС дневници и
            кодировка.
          </p>
        </header>

        <div className="hub-grid">
          <Section
            kind="free"
            icon={<ScanText />}
            title="Обработка на файлове от AI Accounting"
            desc="Експортът с разпознатите документи (OCR) става готов за импорт файл — в Счетоводство Плюс или в Microinvest Делта Pro."
            aside={<span className="badge ok hub-free">Без акаунт</span>}
          >
            {ai.map((m) => (
              <Card key={m.key} m={m} me={me} />
            ))}
          </Section>

          <Section
            kind="paid"
            className={locked ? 'locked' : undefined}
            icon={<Table2 />}
            title="Импорт и осчетоводяване на документи от Excel и TXT към Счетоводство Плюс"
            desc="Обработка в таблица и файл за импорт (BMScety V3.0, Windows-1251). Клиентите, настройките и речниците остават в акаунта."
            aside={paidBadge(me)}
            note={paidNote(me)}
          >
            {main.map((m) => (
              <Card key={m.key} m={m} me={me} />
            ))}
          </Section>

          {tools.length > 0 && (
            <Section
              kind="tools"
              className={locked ? 'locked' : undefined}
              icon={<ClipboardCheck />}
              title="Проверки"
              desc="Сравнение на обявеното от доставчиците в НАП с дневника за покупките от счетоводството — по периоди, документи и колони, с отчети в Excel."
              aside={toolsBadge(me)}
              note={toolsNote(me)}
            >
              {tools.map((m) => (
                <Card key={m.key} m={m} me={me} />
              ))}
            </Section>
          )}
        </div>

        {!me && (
          <>
            <section className="how">
              <h2 className="section-title">Как работи</h2>
              <div className="how-steps">
                <Step n={1} icon={<Upload />} title="Качете файла">
                  Файл от AI Accounting или Excel / TXT от фактуриращия софтуер — с плъзгане или от папката.
                </Step>
                <Step n={2} icon={<Wrench />} title="Проверете и поправете">
                  Конверторът показва документите с проблеми — липсващ ЕИК, несъвпадащ ДДС, непознат вид — и ви дава да ги поправите.
                </Step>
                <Step n={3} icon={<FileCheck2 />} title="Изтеглете файла за импорт">
                  Готов файл за Счетоводство Плюс или Microinvest, с дневниците за преглед преди импорта.
                </Step>
              </div>
            </section>
            <section className="trust">
              <div className="trust-item">
                <ShieldCheck />
                <div>
                  <b>Същият резултат като desktop програмата</b>
                  <span>Уеб версията ползва същото конвертиращо ядро; файловете се сравняват байт по байт.</span>
                </div>
              </div>
              <div className="trust-item">
                <Lock />
                <div>
                  <b>Вашите данни са само ваши</b>
                  <span>Всеки акаунт има отделно хранилище; качените без акаунт файлове се изтриват автоматично.</span>
                </div>
              </div>
              <div className="trust-item">
                <Table2 />
                <div>
                  <b>Работа като в Excel</b>
                  <span>Копиране и поставяне, филтри по колони, отмяна и клавишни комбинации.</span>
                </div>
              </div>
            </section>
          </>
        )}
      </div>
      <SiteFooter />
    </div>
  );
}

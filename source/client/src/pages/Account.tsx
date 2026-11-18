import { useEffect, useState, type FormEvent } from 'react';
import { CalendarClock, Database, IdCard, KeyRound, Mail, UserRound } from 'lucide-react';
import { Callout, pickFiles } from '@/components/ui';
import { renewalMailto } from '@/components/ReminderStrip';
import { moduleApi } from '@/lib/api';
import { auth, AuthError, useAuth, type Me, type Profile } from '@/lib/auth';
import { SUPPORT_EMAIL, useSiteInfo } from '@/lib/site';
import { ui } from '@/lib/ui';
import { SiteFooter } from '@/site/SiteFooter';

const accountApi = moduleApi('account');
const authApi = moduleApi('auth');

interface Summary {
  sales: number;
  purchases: number;
  protocols: number;
  foreign: number;
  templates: number;
  vat: number;
}

interface TableRow {
  name: string;
  rows: number;
  module: string;
  imported: boolean;
  note: string;
}

interface Inspected {
  fileName: string;
  size: number;
  tables: TableRow[];
  clients: number;
  purchaseClients: number;
  protocolClients: number;
  foreignClients: number;
}

const MODULE_ORDER = ['Приходи', 'Разходи', 'Протоколи', 'Чуждестранни документи', 'AI Протоколи', 'Лиценз'];

// „Моят акаунт": profile, password, what the account holds, and bringing the
// desktop program's database over.
export default function AccountPage() {
  const { me } = useAuth();
  const [summary, setSummary] = useState<Summary | null>(null);
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [next2, setNext2] = useState('');
  const [inspected, setInspected] = useState<Inspected | null>(null);
  const [imported, setImported] = useState<{ rows: number; tables: TableRow[]; warnings: string[] } | null>(null);

  useEffect(() => {
    void accountApi.get<Summary>('/summary').then(setSummary);
  }, []);

  if (!me) return null;

  const changePassword = async (e: FormEvent) => {
    e.preventDefault();
    if (next !== next2) {
      await ui.warn('Смяна на парола', 'Новите пароли не съвпадат.');
      return;
    }
    await authApi.post('/password', { current, next });
    setCurrent('');
    setNext('');
    setNext2('');
    ui.toast('Паролата е сменена. Другите отворени сесии са прекратени.');
    void auth.refresh();
  };

  const chooseDb = async () => {
    const files = await pickFiles('.db,.sqlite,.sqlite3,.db3', false, 'Изберете базата на desktop програмата (scheti.db)');
    if (!files.length) return;
    const fd = new FormData();
    fd.append('file', files[0], files[0].name);
    setImported(null);
    const r = await accountApi.post<Inspected>('/desktop-db/inspect', fd, { busy: 'Четене на базата…' });
    setInspected(r);
  };

  const runImport = async () => {
    if (!inspected) return;
    const ok = await ui.confirm({
      title: 'Импорт от desktop базата',
      text:
        'Клиентите и настройките в уеб акаунта ще бъдат ЗАМЕНЕНИ с тези от „' + inspected.fileName + '“ ' +
        '(за всеки модул, който присъства във файла).\n\nОтворените модули ще се презаредят. Продължаване?',
      yes: 'Импортирай',
      no: 'Отказ',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await accountApi.post<{ rows: number; tables: TableRow[]; warnings: string[]; summary: Summary }>('/desktop-db/import', {}, { busy: 'Пренасяне на данните…' });
    setImported(r);
    setSummary(r.summary);
    setInspected(null);
    ui.toast('Данните от desktop програмата са пренесени.');
  };

  const byModule = (tables: TableRow[]) =>
    MODULE_ORDER.map((m) => ({ module: m, tables: tables.filter((t) => t.module === m) })).filter((g) => g.tables.length > 0);

  const kb = (n: number) => (n < 1024 * 1024 ? Math.round(n / 1024) + ' KB' : (n / 1024 / 1024).toFixed(1) + ' MB');

  return (
    <div className="hub">
      <div className="hub-inner account">
        <header className="hub-head">
          <h1>Моят акаунт</h1>
          <p className="lead">Профил, парола и данните на акаунта — клиентите и настройките Ви се виждат само от Вас.</p>
        </header>

        <div className="account-grid">
          <section className="hub-section">
            <header className="hub-section-head">
              <span className="hub-section-ic">
                <UserRound />
              </span>
              <div>
                <h2>{me.user.username}</h2>
                <p className="desc">
                  {me.user.roleLabel}
                  {me.user.email ? ' · ' + me.user.email : ''}
                </p>
              </div>
            </header>
            <Callout kind={me.access.state === 'browse' || me.access.state === 'scheduled' ? 'warn' : me.access.state === 'trial' ? 'info' : 'ok'}>
              {me.access.summary}
              {(me.access.state === 'browse' || me.access.state === 'scheduled') && ' — за активиране се свържете с администратора.'}
            </Callout>
            {summary && (
              <table className="simple account-counts">
                <tbody>
                  <tr><td>Клиенти — приходи</td><td className="num">{summary.sales}</td></tr>
                  <tr><td>Клиенти — разходи</td><td className="num">{summary.purchases}</td></tr>
                  <tr><td>Клиенти — протоколи</td><td className="num">{summary.protocols}</td></tr>
                  <tr><td>Клиенти — чуждестранни документи</td><td className="num">{summary.foreign}</td></tr>
                  <tr><td>Шаблони за импорт</td><td className="num">{summary.templates}</td></tr>
                  <tr><td>Записи в ДДС № речниците</td><td className="num">{summary.vat}</td></tr>
                </tbody>
              </table>
            )}
          </section>

          <section className="hub-section">
            <header className="hub-section-head">
              <span className="hub-section-ic">
                <KeyRound />
              </span>
              <div>
                <h2>Парола</h2>
                <p className="desc">След смяната другите отворени сесии на акаунта се прекратяват.</p>
              </div>
            </header>
            <form className="col" style={{ gap: 10 }} onSubmit={(e) => void changePassword(e)}>
              {me.user.hasPassword && (
                <label className="auth-field">
                  <span>Текуща парола</span>
                  <input className="input" type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />
                </label>
              )}
              <label className="auth-field">
                <span>Нова парола (поне 8 знака)</span>
                <input className="input" type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />
              </label>
              <label className="auth-field">
                <span>Повторете новата парола</span>
                <input className="input" type="password" autoComplete="new-password" value={next2} onChange={(e) => setNext2(e.target.value)} />
              </label>
              <div className="row">
                <button className="btn primary" type="submit" disabled={!next || (me.user.hasPassword && !current)}>
                  Смени паролата
                </button>
              </div>
            </form>
          </section>
        </div>

        <div className="account-grid" style={{ marginTop: 22 }}>
          <SubscriptionBox me={me} />
          <ProfileBox me={me} />
        </div>

        <section className="hub-section" style={{ marginTop: 22 }}>
          <header className="hub-section-head">
            <span className="hub-section-ic">
              <Database />
            </span>
            <div>
              <h2>Пренасяне от desktop програмата</h2>
              <p className="desc">
                Качете файла <b>scheti.db</b> от папка <b>DB</b> в папката на desktop програмата (до .exe файла). Архивните копия
                са в <code>%AppData%SchetiSalesConvertorBackups</code>. Пренасят се всички клиенти на всички модули с плащанията,
                дневниците, сметките, ДДС № речниците, шаблоните за импорт, колоните, основанията, архивът на „Чуждестранни
                документи“ и настройките на AI Протоколи.
              </p>
            </div>
          </header>

          {!inspected && (
            <div className="row" style={{ gap: 10 }}>
              <button className="btn primary" onClick={() => void chooseDb()}>
                <Database /> Избери scheti.db…
              </button>
              <span className="small muted">Първо ще видите какво има във файла — нищо не се записва преди потвърждение.</span>
            </div>
          )}

          {inspected && (
            <div className="col" style={{ gap: 12 }}>
              <Callout kind="info">
                „{inspected.fileName}“ ({kb(inspected.size)}): клиенти — приходи {inspected.clients}, разходи {inspected.purchaseClients}, протоколи{' '}
                {inspected.protocolClients}, чуждестранни документи {inspected.foreignClients}.
              </Callout>
              <TablesView groups={byModule(inspected.tables)} />
              <div className="row" style={{ gap: 8 }}>
                <button className="btn danger-solid" onClick={() => void runImport()}>
                  Импортирай и замени данните в акаунта
                </button>
                <button className="btn" onClick={() => setInspected(null)}>
                  Отказ
                </button>
              </div>
            </div>
          )}

          {imported && (
            <div className="col" style={{ gap: 12, marginTop: 12 }}>
              <Callout kind="ok">Пренесени {imported.rows} реда. Отворете модулите — клиентите са вече там.</Callout>
              {imported.warnings.map((w) => (
                <Callout key={w} kind="warn">
                  {w}
                </Callout>
              ))}
              <TablesView groups={byModule(imported.tables)} />
            </div>
          )}
        </section>
      </div>
      <SiteFooter />
    </div>
  );
}

const dmy = (iso: string | null | undefined) => {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
  return m ? `${m[3]}.${m[2]}.${m[1]}` : '';
};

function daysUntil(iso: string): number {
  const end = new Date(iso.slice(0, 10) + 'T00:00:00');
  const t = new Date();
  const today = new Date(t.getFullYear(), t.getMonth(), t.getDate());
  return Math.round((end.getTime() - today.getTime()) / 86400000);
}

// „Абонамент": what the account has today, until when, the price, whom to
// write to. Payment happens outside the app (an invoice from the admin), so
// there is nothing to pay here.
function SubscriptionBox({ me }: { me: Me }) {
  const info = useSiteInfo();
  const a = me.access;
  const left = a.activeTo ? daysUntil(a.activeTo) : null;
  const running = !!a.activeFrom && (left == null || left >= 0) && daysUntil(a.activeFrom) <= 0;
  return (
    <section className="hub-section">
      <header className="hub-section-head">
        <span className="hub-section-ic">
          <CalendarClock />
        </span>
        <div>
          <h2>Абонамент</h2>
          <p className="desc">
            Импорт и осчетоводяване от Excel и TXT — „Приходи“, „Разходи“, „Протоколи“, „Чуждестранни документи“ — и сравнението на дневници.
          </p>
        </div>
      </header>
      {me.reminder && <Callout kind={me.reminder.kind === 'expired' ? 'warn' : 'info'}>{me.reminder.text}</Callout>}
      <table className="simple account-counts">
        <tbody>
          <tr>
            <td>Достъп днес</td>
            <td>{a.summary}</td>
          </tr>
          {a.isAdmin ? null : a.activeFrom ? (
            <tr>
              <td>Период</td>
              <td>
                {dmy(a.activeFrom)} – {a.activeTo ? dmy(a.activeTo) : 'безсрочно'}
                {running && left != null ? ` (още ${left} ${left === 1 ? 'ден' : 'дни'})` : ''}
              </td>
            </tr>
          ) : (
            <tr>
              <td>Период</td>
              <td>{a.state === 'trial' && a.trialEndsAt ? 'пробен период до ' + dmy(a.trialEndsAt) : 'няма активиран период'}</td>
            </tr>
          )}
          {info?.price && (
            <tr>
              <td>Цена</td>
              <td>{info.price}</td>
            </tr>
          )}
        </tbody>
      </table>
      {!a.isAdmin && (
        <div className="row wrap" style={{ gap: 10 }}>
          <a className="btn" href={renewalMailto(me)}>
            <Mail /> {a.activeFrom ? 'Подновяване — пишете ни' : 'Активиране — пишете ни'}
          </a>
          <span className="small muted">Плащането е по фактура — {SUPPORT_EMAIL}</span>
        </div>
      )}
    </section>
  );
}

// „Профил": the optional details — the admin sees them (invoices are issued
// outside the app, hence the company and its ЕИК).
function ProfileBox({ me }: { me: Me }) {
  const pick = (m: Me): Profile => ({
    firstName: m.user.firstName ?? '',
    lastName: m.user.lastName ?? '',
    phone: m.user.phone ?? '',
    company: m.user.company ?? '',
    eik: m.user.eik ?? '',
  });
  const [p, setP] = useState<Profile>(pick(me));
  const [saved, setSaved] = useState<Profile>(pick(me));
  const [busy, setBusy] = useState(false);
  const dirty = JSON.stringify(p) !== JSON.stringify(saved);
  const field = (k: keyof Profile) => (e: { target: { value: string } }) => setP({ ...p, [k]: e.target.value });

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      await auth.saveProfile(p);
      const fresh = auth.state.me ? pick(auth.state.me) : p;
      setP(fresh);
      setSaved(fresh);
      ui.toast('Профилът е записан.');
    } catch (err) {
      await ui.warn('Профил', err instanceof AuthError ? err.message : (err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="hub-section">
      <header className="hub-section-head">
        <span className="hub-section-ic">
          <IdCard />
        </span>
        <div>
          <h2>Профил</h2>
          <p className="desc">По избор — за контакт и за фактурата. Вижда ги само администраторът.</p>
        </div>
      </header>
      <form className="col" style={{ gap: 10 }} onSubmit={(e) => void save(e)}>
        <div className="auth-pair">
          <label className="auth-field">
            <span>Име</span>
            <input className="input" autoComplete="given-name" maxLength={60} value={p.firstName} onChange={field('firstName')} />
          </label>
          <label className="auth-field">
            <span>Фамилия</span>
            <input className="input" autoComplete="family-name" maxLength={60} value={p.lastName} onChange={field('lastName')} />
          </label>
        </div>
        <label className="auth-field">
          <span>Телефон</span>
          <input className="input" type="tel" autoComplete="tel" maxLength={30} value={p.phone} onChange={field('phone')} />
        </label>
        <div className="auth-pair">
          <label className="auth-field">
            <span>Фирма</span>
            <input className="input" autoComplete="organization" maxLength={120} value={p.company} onChange={field('company')} />
          </label>
          <label className="auth-field">
            <span>ЕИК</span>
            <input className="input" inputMode="numeric" maxLength={15} value={p.eik} onChange={field('eik')} />
          </label>
        </div>
        <div className="row">
          <button className="btn primary" type="submit" disabled={!dirty || busy}>
            Запиши профила
          </button>
        </div>
      </form>
    </section>
  );
}

function TablesView({ groups }: { groups: { module: string; tables: TableRow[] }[] }) {
  return (
    <div className="table-wrap" style={{ maxHeight: 360 }}>
      <table className="simple">
        <thead>
          <tr>
            <th>Модул</th>
            <th>Таблица</th>
            <th className="num">Редове</th>
            <th>Бележка</th>
          </tr>
        </thead>
        <tbody>
          {groups.flatMap((g) =>
            g.tables.map((t, i) => (
              <tr key={g.module + t.name} className={t.imported ? '' : 'muted-row'}>
                <td>{i === 0 ? g.module : ''}</td>
                <td className="mono">{t.name}</td>
                <td className="num">{t.rows}</td>
                <td className="small">{t.note}</td>
              </tr>
            )),
          )}
        </tbody>
      </table>
    </div>
  );
}

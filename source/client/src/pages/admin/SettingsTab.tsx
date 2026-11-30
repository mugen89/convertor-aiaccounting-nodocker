import { withBase } from '@/lib/basePath';
import { useEffect, useState } from 'react';
import { Copy, Globe, KeyRound, Mail, Save, Send } from 'lucide-react';
import { Callout, Field } from '@/components/ui';
import { SUPPORT_EMAIL, forgetSiteInfo, type SiteContact } from '@/lib/site';
import { ui } from '@/lib/ui';
import { adminApi } from './types';

interface Settings {
  trialDays: number;
  registrationEnabled: boolean;
  /** what a new account gets now (0 = the role rules) */
  newAccountMonths: number;
  newAccount: { enabled: boolean; months: number };
  files: { enabled: boolean; maxCount: number; maxMb: number };
  mail: { configured: boolean; host: string; port: number; from: string; security: string; login: boolean };
  apiKey: { configured: boolean; hint: string; createdAt: string };
  baseUrl: string;
}

// The admin's variables: who a new account is („Вътрешен режим“), trial length,
// open registration, the „Моите файлове" limits, e-mail, and the API key the
// AI Accounting platform uses to create its users — with the API described.
export function SettingsTab() {
  const [s, setS] = useState<Settings | null>(null);
  const [trialDays, setTrialDays] = useState('3');
  const [registration, setRegistration] = useState(true);
  const [internal, setInternal] = useState(true);
  const [months, setMonths] = useState('12');
  const [filesOn, setFilesOn] = useState(false);
  const [filesCount, setFilesCount] = useState('0');
  const [filesMb, setFilesMb] = useState('0');
  const [newKey, setNewKey] = useState<string | null>(null);
  const [testTo, setTestTo] = useState('');

  const take = (r: Settings) => {
    setS(r);
    setTrialDays(String(r.trialDays));
    setRegistration(r.registrationEnabled);
    setInternal(r.newAccount.enabled);
    setMonths(String(r.newAccount.months));
    setFilesOn(r.files.enabled);
    setFilesCount(String(r.files.maxCount));
    setFilesMb(String(r.files.maxMb));
  };

  useEffect(() => {
    void adminApi.get<Settings>('/settings').then(take);
  }, []);

  if (!s) return <div className="admin-pad muted">Зареждане…</div>;

  const save = async () => {
    const days = Number(trialDays);
    if (!Number.isInteger(days) || days < 0 || days > 365) {
      await ui.warn('Настройки', 'Пробният период трябва да е цяло число между 0 и 365 дни.');
      return;
    }
    const m = Number(months);
    if (!Number.isInteger(m) || m < 1 || m > 120) {
      await ui.warn('Настройки', 'Достъпът на новите акаунти трябва да е цяло число между 1 и 120 месеца.');
      return;
    }
    const fc = Number(filesCount);
    const fm = Number(filesMb);
    if (!Number.isInteger(fc) || fc < 0 || !Number.isInteger(fm) || fm < 0) {
      await ui.warn('Настройки', 'Лимитите на „Моите файлове“ са цели числа; 0 = без лимит.');
      return;
    }
    if (s.newAccount.enabled && !internal) {
      const ok = await ui.confirm({
        title: 'Изключване на вътрешния режим',
        text: `Новите акаунти вече НЯМА да получават пълен достъп автоматично: регистрацията създава „Безплатен потребител“ с ${days} ${days === 1 ? 'ден' : 'дни'} пробен период, след това — само преглед, докато не ги активирате.\n\nСъществуващите акаунти не се променят. Продължаване?`,
        yes: 'Изключи',
        defaultNo: true,
      });
      if (!ok) return;
    }
    const r = await adminApi.put<Settings>('/settings', {
      trialDays: days,
      registrationEnabled: registration,
      newAccountAccess: internal,
      newAccountMonths: m,
      filesLimitEnabled: filesOn,
      filesMaxCount: fc,
      filesMaxMb: fm,
    });
    take(r);
    ui.toast('Настройките са записани.');
  };

  const testMail = async () => {
    const r = await adminApi.post<{ to: string }>('/settings/test-mail', { to: testTo }, { busy: 'Изпращане…' });
    ui.toast('Изпратен пробен имейл до ' + r.to + '.');
  };

  const generate = async () => {
    if (s.apiKey.configured) {
      const ok = await ui.confirm({
        title: 'Нов API ключ',
        text: 'Текущият ключ (…' + s.apiKey.hint + ') спира да работи веднага. AI Accounting трябва да получи новия ключ. Продължаване?',
        yes: 'Генерирай нов',
        danger: true,
        defaultNo: true,
      });
      if (!ok) return;
    }
    const r = await adminApi.post<{ key: string; settings: Settings }>('/settings/api-key', {});
    setNewKey(r.key);
    setS(r.settings);
  };

  const revoke = async () => {
    const ok = await ui.confirm({
      title: 'Спиране на API ключа',
      text: 'AI Accounting вече няма да може да създава потребители и връзки за вход. Продължаване?',
      yes: 'Спри ключа',
      danger: true,
      defaultNo: true,
    });
    if (!ok) return;
    const r = await adminApi.del<Settings>('/settings/api-key');
    setS(r);
    setNewKey(null);
  };

  const copy = async (text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      ui.toast('Копирано.');
    } catch {
      await ui.info('Копиране', text);
    }
  };

  const base = s.baseUrl + '/api/integration/ai-accounting';
  const key = newKey ?? '<API ключ>';
  const example = `curl -X POST ${base}/users \\
  -H "X-Api-Key: ${key}" -H "Content-Type: application/json" \\
  -d '{"externalId":"12345","email":"ivan@firma.bg","name":"Фирма ООД"}'

curl -X POST ${base}/users/12345/login-link \\
  -H "X-Api-Key: ${key}" -H "Content-Type: application/json" \\
  -d '{"target":"/ai/sales"}'`;

  return (
    <div className="admin-pad col" style={{ gap: 16, maxWidth: 980 }}>
      <section className="admin-card">
        <header>
          <h3>Достъп на новите акаунти</h3>
          <span className={`badge ${s.newAccount.enabled ? 'warn' : 'ok'}`}>
            {s.newAccount.enabled ? `Вътрешен режим — ${s.newAccount.months} мес. пълен достъп` : 'Търговски режим — пробен период'}
          </span>
        </header>
        <label className={`mode-switch ${internal ? 'on' : ''}`}>
          <input type="checkbox" checked={internal} onChange={(e) => setInternal(e.target.checked)} />
          <span>
            <b>Вътрешен режим: всеки нов акаунт получава пълен достъп автоматично</b>
            <span className="small muted">
              За инсталацията на офиса — регистрацията и акаунтите от AI Accounting получават активация от деня на създаване. Изключете
              го за търговската инсталация: тогава новият акаунт е „Безплатен потребител“ с пробния период по-долу, а активирате го Вие
              („Активен от – до“), след като е платил.
            </span>
          </span>
        </label>
        <div className="row wrap" style={{ gap: 18, alignItems: 'flex-end' }}>
          <Field label="Пълен достъп при вътрешен режим (месеци)" hint="От деня на създаване на акаунта, включително.">
            <input className="input" type="number" min={1} max={120} value={months} onChange={(e) => setMonths(e.target.value)} style={{ width: 120 }} disabled={!internal} />
          </Field>
          <Field label="Пробен период на безплатните потребители (дни)" hint="Броят се от регистрацията (или от „Нов пробен период“). 0 = без пробен период.">
            <input className="input" type="number" min={0} max={365} value={trialDays} onChange={(e) => setTrialDays(e.target.value)} style={{ width: 120 }} />
          </Field>
          <label className="row" style={{ gap: 8, paddingBottom: 24 }}>
            <input type="checkbox" checked={registration} onChange={(e) => setRegistration(e.target.checked)} />
            <span>Свободна регистрация от страницата за вход</span>
          </label>
        </div>
        <div className="small muted">Нова инсталация започва в търговски режим, освен ако .env не казва друго (SCHETI_NEW_ACCOUNT_MONTHS).</div>
      </section>

      <section className="admin-card">
        <header>
          <h3>„Моите файлове“ — лимит на акаунт</h3>
          <span className={`badge ${s.files.enabled ? 'warn' : 'ok'}`}>{s.files.enabled ? 'Включен' : 'Изключен — без лимит'}</span>
        </header>
        <label className={`mode-switch ${filesOn ? 'on' : ''}`}>
          <input type="checkbox" checked={filesOn} onChange={(e) => setFilesOn(e.target.checked)} />
          <span>
            <b>Ограничавай „Моите файлове“</b>
            <span className="small muted">
              Изключено — никой акаунт няма лимит (и личните лимити от картата на потребителя не важат); числата по-долу се пазят за
              следващото включване.
            </span>
          </span>
        </label>
        <p className="small muted" style={{ margin: 0 }}>
          Колко генерирани файла пази всеки акаунт. При запълване най-старите файлове без отметка „Запазен“ се изтриват автоматично, за да
          има място за новия; запазените не се трият — ако само те запълнят лимита, новият файл не се пази (изтеглянето не е засегнато) и
          „Моите файлове“ казва това на потребителя. Отделен акаунт може да има свой лимит или да е без лимит (картата на потребителя).
        </p>
        <div className="row wrap" style={{ gap: 18, alignItems: 'flex-end' }}>
          <Field label="Най-много файлове" hint="0 = без лимит на броя">
            <input className="input" type="number" min={0} value={filesCount} onChange={(e) => setFilesCount(e.target.value)} style={{ width: 140 }} disabled={!filesOn} />
          </Field>
          <Field label="Най-много MB" hint="0 = без лимит на MB">
            <input className="input" type="number" min={0} value={filesMb} onChange={(e) => setFilesMb(e.target.value)} style={{ width: 140 }} disabled={!filesOn} />
          </Field>
        </div>
      </section>

      <div className="row">
        <button className="btn primary" onClick={() => void save()}>
          <Save /> Запиши настройките
        </button>
      </div>

      <section className="admin-card">
        <header>
          <Mail className="card-ic" />
          <h3>Имейли</h3>
          <span className={`badge ${s.mail.configured ? 'ok' : 'warn'}`}>{s.mail.configured ? 'Настроени' : 'Не са настроени'}</span>
        </header>
        {s.mail.configured ? (
          <>
            <p className="small muted" style={{ margin: 0 }}>
              Сървър <code>{s.mail.host}:{s.mail.port}</code> ({s.mail.security}
              {s.mail.login ? ', с потребител' : ''}), подател <code>{s.mail.from}</code>. „Забравена парола?“ изпраща връзката сам, а
              напомнянето преди изтичане отива и по имейл.
            </p>
            <div className="row wrap" style={{ gap: 8, alignItems: 'flex-end' }}>
              <Field label="Пробен имейл до" hint="Празно = Вашият имейл">
                <input className="input" type="email" value={testTo} onChange={(e) => setTestTo(e.target.value)} style={{ width: 260 }} />
              </Field>
              <div style={{ paddingBottom: 22 }}>
                <button className="btn" onClick={() => void testMail()}>
                  <Send /> Изпрати пробен имейл
                </button>
              </div>
            </div>
          </>
        ) : (
          <p className="small muted" style={{ margin: 0 }}>
            Без сървър за имейли „Забравена парола?“ записва заявка, която виждате в „Табло → Изисква внимание“, а връзката за нова парола
            изпращате Вие (картата на потребителя → „Връзка за нова парола“). Настройва се в .env на инсталацията: SCHETI_SMTP_HOST,
            SCHETI_SMTP_FROM, по избор SCHETI_SMTP_PORT, SCHETI_SMTP_USER, SCHETI_SMTP_PASSWORD — описано в docs/HANDOFF.md.
          </p>
        )}
      </section>

      <SiteContactCard />

      <section className="admin-card">
        <header>
          <h3>API за AI Accounting</h3>
        </header>
        <p className="small muted" style={{ margin: 0 }}>
          AI Accounting конверторите са свободни и без акаунт — платформата може просто да води потребителите си към{' '}
          <code>{s.baseUrl}/ai/sales</code>, <code>/ai/purchases</code>, <code>/ai/foreign-purchases</code>, <code>/ai/protocols</code> или{' '}
          <code>/ai/microinvest</code>. С API-то тя им създава и акаунти (роля „AI Accounting потребител“ — за „Моите файлове“ и запазени
          настройки) и им дава еднократни връзки за вход. Ключът се подава в заглавката <code>X-Api-Key</code> (или{' '}
          <code>Authorization: Bearer …</code>).
        </p>
        <div className="row wrap" style={{ gap: 10, marginTop: 10 }}>
          {s.apiKey.configured ? (
            <span className="badge ok">
              <KeyRound style={{ width: 13, height: 13 }} /> Активен ключ …{s.apiKey.hint} · създаден {s.apiKey.createdAt}
            </span>
          ) : (
            <span className="badge warn">Няма ключ — API-то е изключено</span>
          )}
          <button className="btn" onClick={() => void generate()}>
            <KeyRound /> {s.apiKey.configured ? 'Генерирай нов ключ' : 'Генерирай ключ'}
          </button>
          {s.apiKey.configured && (
            <button className="btn danger" onClick={() => void revoke()}>
              Спри ключа
            </button>
          )}
        </div>
        {newKey && (
          <Callout kind="warn">
            Новият ключ се показва <b>само сега</b> — копирайте го и го въведете в AI Accounting.
            <div className="row" style={{ gap: 8, marginTop: 8 }}>
              <code className="key-box">{newKey}</code>
              <button className="btn sm" onClick={() => void copy(newKey)}>
                <Copy /> Копирай
              </button>
            </div>
          </Callout>
        )}
        <table className="simple api-table" style={{ marginTop: 12 }}>
          <thead>
            <tr>
              <th style={{ width: 290 }}>Заявка</th>
              <th>Какво прави</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <td className="mono">POST /users</td>
              <td>
                Създава потребител (или обновява съществуващ със същия <code>externalId</code>). Полета: <code>externalId</code>*,{' '}
                <code>email</code>*, <code>username</code>, <code>password</code>, <code>name</code>.
              </td>
            </tr>
            <tr>
              <td className="mono">GET /users/&#123;externalId&#125;</td>
              <td>Данните и достъпът на потребителя.</td>
            </tr>
            <tr>
              <td className="mono">PATCH /users/&#123;externalId&#125;</td>
              <td>
                Смяна на <code>email</code>, <code>password</code> или <code>disabled</code> (true блокира и прекратява сесиите).
              </td>
            </tr>
            <tr>
              <td className="mono">POST /users/&#123;externalId&#125;/login-link</td>
              <td>
                Еднократна връзка за вход, валидна 10 минути; <code>target</code> е страницата след входа (напр. <code>/ai/sales</code>).
              </td>
            </tr>
          </tbody>
        </table>
        <div className="small muted" style={{ marginTop: 10 }}>
          Адрес: <code>{base}</code>
        </div>
        <pre className="code-block">{example}</pre>
        <div className="row">
          <button className="btn sm" onClick={() => void copy(example)}>
            <Copy /> Копирай примера
          </button>
        </div>
      </section>
    </div>
  );
}

const CONTACT_FIELDS: { key: keyof SiteContact; label: string; hint?: string; max: number }[] = [
  { key: 'company', label: 'Фирма (доставчик на услугата)', hint: 'Показва се във футъра, „За нас“, „Контакти“ и условията.', max: 120 },
  { key: 'eik', label: 'ЕИК', max: 20 },
  { key: 'email', label: 'Имейл за контакт', hint: `Показва се до адреса на поддръжката (${SUPPORT_EMAIL}), ако е различен.`, max: 120 },
  { key: 'phone', label: 'Телефон', max: 60 },
  { key: 'address', label: 'Адрес', max: 200 },
  { key: 'hours', label: 'Работно време', hint: 'напр. „Пон – пет, 9:00 – 17:30“', max: 120 },
];

// The public contact details: footer, „Контакти“, „За нас“ and the legal
// pages show the filled-in ones; an empty field is simply not shown.
function SiteContactCard() {
  const [c, setC] = useState<SiteContact | null>(null);
  const [saved, setSaved] = useState<SiteContact | null>(null);

  useEffect(() => {
    void adminApi.get<SiteContact>('/site').then((r) => {
      setC(r);
      setSaved(r);
    });
  }, []);

  if (!c) return null;
  const dirty = JSON.stringify(c) !== JSON.stringify(saved);

  const save = async () => {
    const r = await adminApi.put<SiteContact>('/site', c);
    setC(r);
    setSaved(r);
    forgetSiteInfo();
    ui.toast('Данните за контакт са записани.');
  };

  return (
    <section className="admin-card">
      <header>
        <h3>Сайт и контакти</h3>
        <a className="btn sm ghost" href={withBase('/contact')} target="_blank" rel="noreferrer" style={{ textDecoration: 'none' }}>
          <Globe /> Виж „Контакти“
        </a>
      </header>
      <p className="small muted" style={{ margin: 0 }}>
        Данните, които посетителите виждат на „Контакти“, във футъра и в условията. За въпроси, достъп и проблеми сайтът насочва към
        поддръжката — {SUPPORT_EMAIL}; формите за съобщения са премахнати.
      </p>
      <div className="form-grid">
        {CONTACT_FIELDS.map((f) => (
          <Field key={f.key} label={f.label} hint={f.hint}>
            <input className="input" value={c[f.key]} maxLength={f.max} onChange={(e) => setC({ ...c, [f.key]: e.target.value })} />
          </Field>
        ))}
      </div>
      <div className="row">
        <button className="btn primary" onClick={() => void save()} disabled={!dirty}>
          <Save /> Запиши
        </button>
      </div>
    </section>
  );
}

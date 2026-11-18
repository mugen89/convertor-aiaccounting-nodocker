import { useEffect, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { CheckCircle2, Grid3x3, KeyRound, LogIn, UserPlus } from 'lucide-react';
import { Callout } from '@/components/ui';
import { auth, AuthError, type Profile } from '@/lib/auth';
import { SUPPORT_EMAIL, supportMailto } from '@/lib/site';
import { SitePage } from '@/site/SiteFooter';

const NO_PROFILE: Profile = { firstName: '', lastName: '', phone: '', company: '', eik: '' };

// /login, /register and /forgot-password. Signing in unlocks the converters,
// „Моите файлове“ and „Моят акаунт“; the AI Accounting lanes need no account.
// `next` is the page to return to (App redirects there once the account is in).
export function LoginPage({ mode, next, reason }: { mode: 'login' | 'register' | 'forgot'; next: string; reason?: string }) {
  const navigate = useNavigate();
  const location = useLocation();
  const [cfg, setCfg] = useState<{ registrationEnabled: boolean; trialDays: number; newAccountMonths?: number } | null>(null);
  const [login, setLogin] = useState('');
  const [password, setPassword] = useState('');
  const [username, setUsername] = useState('');
  const [email, setEmail] = useState('');
  const [password2, setPassword2] = useState('');
  const [profile, setProfile] = useState<Profile>(NO_PROFILE);
  const [terms, setTerms] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  // „Забравена парола?“ — sent: with a mail server or through the admin
  const [forgotSent, setForgotSent] = useState<{ byEmail: boolean } | null>(null);
  // shown once: the store forgets it, this page keeps it while open
  const [why] = useState(reason);

  const params = new URLSearchParams(location.search);
  const link = params.get('link');
  const nextQuery = next && next !== '/' ? '?next=' + encodeURIComponent(next) : '';

  useEffect(() => {
    auth.config().then(setCfg).catch(() => setCfg({ registrationEnabled: false, trialDays: 0, newAccountMonths: 0 }));
    auth.clearReason();
  }, []);

  useEffect(() => setError(null), [mode]);

  const run = async (fn: () => Promise<void>) => {
    setError(null);
    setBusy(true);
    try {
      await fn();
    } catch (e) {
      setError(e instanceof AuthError ? e.message : (e as Error).message);
      setBusy(false);
    }
  };

  const submitLogin = (e: FormEvent) => {
    e.preventDefault();
    void run(() => auth.login(login.trim(), password));
  };

  const submitRegister = (e: FormEvent) => {
    e.preventDefault();
    if (password !== password2) {
      setError('Паролите не съвпадат.');
      return;
    }
    if (!terms) {
      setError('За да създадете акаунт, приемете Общите условия и Политиката за поверителност.');
      return;
    }
    void run(() => auth.register(username.trim(), email.trim(), password, true, profile));
  };

  const submitForgot = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      setForgotSent(await auth.forgot(login.trim()));
      setBusy(false);
    });
  };

  const canRegister = !!cfg?.registrationEnabled;
  const switchTo = (m: 'login' | 'register' | 'forgot') =>
    navigate((m === 'login' ? '/login' : m === 'register' ? '/register' : '/forgot-password') + (m === 'forgot' ? '' : nextQuery), { replace: true });
  const setP = (k: keyof Profile) => (e: { target: { value: string } }) => setProfile({ ...profile, [k]: e.target.value });

  return (
    <SitePage className="auth-site">
      <div className="auth-page">
        <div className="auth-brand">
          <div className="auth-mark">
            <Grid3x3 />
          </div>
          <h1>Scheti</h1>
          <p className="auth-tag">Конвертори за импорт в Счетоводство Плюс и Microinvest Делта Pro</p>
          <ul>
            <li>
              <CheckCircle2 /> Обработка на файлове от AI Accounting — без акаунт
            </li>
            <li>
              <CheckCircle2 /> С акаунт: импорт и осчетоводяване от Excel и TXT — Приходи, Разходи, Протоколи и Чуждестранни документи
            </li>
            <li>
              <CheckCircle2 /> С акаунт: сравнение на дневниците НАП ⇄ Счетоводство Плюс
            </li>
            <li>
              <CheckCircle2 /> Вашите клиенти, настройки и генерирани файлове — само във вашия акаунт
            </li>
            <li>
              <CheckCircle2 /> Таблица като в Excel — филтри, поставяне, отмяна
            </li>
          </ul>
        </div>

        <div className="auth-panel">
          {mode === 'forgot' ? (
            <form className="auth-card" onSubmit={submitForgot}>
              <h2>Забравена парола</h2>
              {forgotSent ? (
                <>
                  <Callout kind="ok">
                    {forgotSent.byEmail
                      ? 'Ако има акаунт с това име или имейл, на имейла му е изпратена връзка за нова парола (валидна 2 часа). Проверете и папка „Спам“.'
                      : 'Заявката е приета. Ако има акаунт с това име или имейл, администраторът ще изпрати връзка за нова парола на имейла от акаунта.'}
                  </Callout>
                  <p className="small muted" style={{ margin: 0 }}>
                    Нямате имейл в акаунта или не получавате нищо? Пишете на{' '}
                    <a href={supportMailto('Scheti — забравена парола')}>{SUPPORT_EMAIL}</a>.
                  </p>
                </>
              ) : (
                <>
                  <p className="small muted" style={{ margin: 0 }}>
                    Въведете потребителското име или имейла на акаунта. Ще получите връзка, от която да зададете нова парола.
                  </p>
                  <label className="auth-field">
                    <span>Потребителско име или имейл</span>
                    <input className="input" autoFocus autoComplete="username" value={login} onChange={(e) => setLogin(e.target.value)} />
                  </label>
                  {error && <Callout kind="danger">{error}</Callout>}
                  <button className="btn primary lg auth-submit" type="submit" disabled={busy || !login.trim()}>
                    <KeyRound /> {busy ? 'Изпращане…' : 'Изпрати връзка за нова парола'}
                  </button>
                </>
              )}
              <div className="auth-switch">
                <button type="button" className="linklike" onClick={() => switchTo('login')}>
                  ← Към входа
                </button>
              </div>
            </form>
          ) : mode === 'login' || !canRegister ? (
            <form className="auth-card" onSubmit={submitLogin}>
              <h2>Вход</h2>
              {mode === 'register' && cfg && !canRegister && (
                <Callout kind="info">
                  Регистрацията в момента е изключена. За акаунт пишете на <a href={supportMailto('Scheti — акаунт')}>{SUPPORT_EMAIL}</a>.
                </Callout>
              )}
              {why && <Callout kind="warn">{why}</Callout>}
              {link === 'invalid' && <Callout kind="warn">Връзката за вход е изтекла или вече е използвана. Поискайте нова от AI Accounting.</Callout>}
              {link === 'blocked' && (
                <Callout kind="danger">
                  Акаунтът е блокиран. Пишете на <a href={supportMailto('Scheti — блокиран акаунт')}>{SUPPORT_EMAIL}</a>.
                </Callout>
              )}
              {next && next !== '/' && !why && <Callout kind="info">Влезте в акаунта си, за да продължите.</Callout>}
              <label className="auth-field">
                <span>Потребителско име или имейл</span>
                <input className="input" autoFocus autoComplete="username" value={login} onChange={(e) => setLogin(e.target.value)} />
              </label>
              <label className="auth-field">
                <span>Парола</span>
                <input className="input" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
              </label>
              {error && <Callout kind="danger">{error}</Callout>}
              <button className="btn primary lg auth-submit" type="submit" disabled={busy || !login.trim() || !password}>
                <LogIn /> {busy ? 'Влизане…' : 'Вход'}
              </button>
              <div className="auth-switch">
                <button type="button" className="linklike" onClick={() => switchTo('forgot')}>
                  Забравена парола?
                </button>
              </div>
              {canRegister && (
                <div className="auth-switch">
                  Нямате акаунт?{' '}
                  <button type="button" className="linklike" onClick={() => switchTo('register')}>
                    Регистрирайте се
                  </button>
                </div>
              )}
            </form>
          ) : (
            <form className="auth-card" onSubmit={submitRegister}>
              <h2>Регистрация</h2>
              {cfg && (cfg.newAccountMonths ?? 0) > 0 && (
                <Callout kind="info">
                  Новият акаунт получава пълен достъп до всички конвертори за {cfg.newAccountMonths}{' '}
                  {cfg.newAccountMonths === 1 ? 'месец' : 'месеца'} от регистрацията.
                </Callout>
              )}
              {cfg && !(cfg.newAccountMonths ?? 0) && cfg.trialDays > 0 && (
                <Callout kind="info">
                  Новият акаунт има {cfg.trialDays} {cfg.trialDays === 1 ? 'ден' : 'дни'} пробен период с пълен достъп. След това конверторите
                  остават достъпни за преглед, докато акаунтът не бъде активиран.
                </Callout>
              )}
              <label className="auth-field">
                <span>Потребителско име</span>
                <input className="input" autoFocus autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} />
              </label>
              <label className="auth-field">
                <span>Имейл</span>
                <input className="input" type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} />
              </label>
              <label className="auth-field">
                <span>Парола (поне 8 знака)</span>
                <input className="input" type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
              </label>
              <label className="auth-field">
                <span>Повторете паролата</span>
                <input className="input" type="password" autoComplete="new-password" value={password2} onChange={(e) => setPassword2(e.target.value)} />
              </label>
              <fieldset className="auth-optional">
                <legend>По избор — за контакт и фактуриране</legend>
                <div className="auth-pair">
                  <label className="auth-field">
                    <span>Име</span>
                    <input className="input" autoComplete="given-name" maxLength={60} value={profile.firstName} onChange={setP('firstName')} />
                  </label>
                  <label className="auth-field">
                    <span>Фамилия</span>
                    <input className="input" autoComplete="family-name" maxLength={60} value={profile.lastName} onChange={setP('lastName')} />
                  </label>
                </div>
                <label className="auth-field">
                  <span>Телефон</span>
                  <input className="input" type="tel" autoComplete="tel" maxLength={30} value={profile.phone} onChange={setP('phone')} />
                </label>
                <div className="auth-pair">
                  <label className="auth-field">
                    <span>Фирма</span>
                    <input className="input" autoComplete="organization" maxLength={120} value={profile.company} onChange={setP('company')} />
                  </label>
                  <label className="auth-field">
                    <span>ЕИК</span>
                    <input className="input" inputMode="numeric" maxLength={15} value={profile.eik} onChange={setP('eik')} />
                  </label>
                </div>
              </fieldset>
              <label className="check consent">
                <input type="checkbox" checked={terms} onChange={(e) => setTerms(e.target.checked)} />
                <span>
                  Приемам <Link to="/terms">Общите условия</Link> и <Link to="/privacy">Политиката за поверителност</Link>.
                </span>
              </label>
              {error && <Callout kind="danger">{error}</Callout>}
              <button className="btn primary lg auth-submit" type="submit" disabled={busy || !username.trim() || !email.trim() || !password}>
                <UserPlus /> {busy ? 'Създаване…' : 'Създай акаунт'}
              </button>
              <div className="auth-switch">
                Вече имате акаунт?{' '}
                <button type="button" className="linklike" onClick={() => switchTo('login')}>
                  Вход
                </button>
              </div>
            </form>
          )}
        </div>
      </div>
    </SitePage>
  );
}

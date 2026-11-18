import { useEffect, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { Grid3x3, KeyRound } from 'lucide-react';
import { Callout } from '@/components/ui';
import { auth, AuthError } from '@/lib/auth';
import { SUPPORT_EMAIL, supportMailto } from '@/lib/site';
import { SitePage } from '@/site/SiteFooter';

// /reset-password?token=… — the page a password link opens: the admin's
// „Връзка за нова парола“, the e-mail from „Забравена парола?“, or the
// invitation of an account the admin created without a password. The link
// works once; setting the password signs this browser in as that account.
export default function ResetPasswordPage() {
  const location = useLocation();
  const navigate = useNavigate();
  const token = new URLSearchParams(location.search).get('token') ?? '';
  const [check, setCheck] = useState<{ valid: boolean; username?: string; purpose?: 'reset' | 'invite' } | null>(null);
  const [password, setPassword] = useState('');
  const [password2, setPassword2] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!token) {
      setCheck({ valid: false });
      return;
    }
    auth.resetCheck(token).then(setCheck).catch(() => setCheck({ valid: false }));
  }, [token]);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    if (password !== password2) {
      setError('Паролите не съвпадат.');
      return;
    }
    setBusy(true);
    try {
      await auth.reset(token, password);
      navigate('/', { replace: true });
    } catch (err) {
      setError(err instanceof AuthError ? err.message : (err as Error).message);
      setBusy(false);
    }
  };

  const invite = check?.purpose === 'invite';

  return (
    <SitePage className="auth-site">
      <div className="auth-page">
        <div className="auth-brand">
          <div className="auth-mark">
            <Grid3x3 />
          </div>
          <h1>Scheti</h1>
          <p className="auth-tag">Конвертори за импорт в Счетоводство Плюс и Microinvest Делта Pro</p>
        </div>
        <div className="auth-panel">
          <form className="auth-card" onSubmit={(e) => void submit(e)}>
            <h2>{invite ? 'Задайте парола' : 'Нова парола'}</h2>
            {check == null && <p className="muted small">Проверка на връзката…</p>}
            {check && !check.valid && (
              <>
                <Callout kind="warn">
                  Връзката е изтекла или вече е използвана. Поискайте нова от „Забравена парола?“ или от администратора.
                </Callout>
                <div className="auth-switch">
                  <Link to="/forgot-password">Забравена парола?</Link> · <Link to="/login">Вход</Link>
                </div>
                <p className="small muted" style={{ margin: 0 }}>
                  Въпроси: <a href={supportMailto('Scheti — нова парола')}>{SUPPORT_EMAIL}</a>
                </p>
              </>
            )}
            {check?.valid && (
              <>
                <Callout kind="info">
                  {invite ? 'Акаунт' : 'Нова парола за акаунта'} <b>{check.username}</b>
                  {invite ? ' — изберете парола; с нея и потребителското име (или имейла) влизате оттук нататък.' : '. Другите отворени сесии на акаунта ще бъдат прекратени.'}
                </Callout>
                <input type="text" autoComplete="username" value={check.username} readOnly hidden />
                <label className="auth-field">
                  <span>Нова парола (поне 8 знака)</span>
                  <input className="input" type="password" autoFocus autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
                </label>
                <label className="auth-field">
                  <span>Повторете паролата</span>
                  <input className="input" type="password" autoComplete="new-password" value={password2} onChange={(e) => setPassword2(e.target.value)} />
                </label>
                {error && <Callout kind="danger">{error}</Callout>}
                <button className="btn primary lg auth-submit" type="submit" disabled={busy || !password}>
                  <KeyRound /> {busy ? 'Записване…' : invite ? 'Задай паролата и влез' : 'Смени паролата и влез'}
                </button>
              </>
            )}
          </form>
        </div>
      </div>
    </SitePage>
  );
}

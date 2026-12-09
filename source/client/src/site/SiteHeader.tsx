import { useEffect, useRef, useState } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import {
  Bell,
  Check,
  Coins,
  Contrast,
  FileCog,
  FolderArchive,
  Grid3x3,
  LogIn,
  LogOut,
  Menu,
  Moon,
  Shield,
  Sun,
  SunMoon,
  UserCog,
  UserPlus,
  X,
} from 'lucide-react';
import { DocTypesDialog } from '@/components/DocTypesDialog';
import { NewsBell } from '@/components/NewsBell';
import { auth, type Me } from '@/lib/auth';
import { THEMES, applyTheme, currentTheme, saveTheme, type Theme } from '@/lib/theme';
import { useSiteInfo } from '@/lib/site';
import { ui } from '@/lib/ui';

const STATE_COLOR: Record<string, string> = {
  admin: '#6fcf97',
  active: '#6fcf97',
  trial: '#f2c94c',
  ai: '#56ccf2',
  scheduled: '#f2c94c',
  browse: '#eb8a5a',
  disabled: '#eb5a5a',
};

// The public pages of the site, in the order the navigation shows them.
export const SITE_LINKS: { to: string; label: string; end?: boolean }[] = [
  { to: '/', label: 'Начало', end: true },
  { to: '/guides', label: 'Ръководства' },
  { to: '/faq', label: 'Въпроси' },
  { to: '/about', label: 'За нас' },
  { to: '/contact', label: 'Контакти' },
];

/** The sign-in page, remembering where to come back to. */
export function loginHref(path: string, register = false): string {
  const base = register ? '/register' : '/login';
  if (!path || path === '/' || path.startsWith('/login') || path.startsWith('/register') || path.startsWith('/forgot-password') || path.startsWith('/reset-password'))
    return base;
  return base + '?next=' + encodeURIComponent(path);
}

// The top bar of every page: brand, the site's pages, the account's own pages,
// the theme and — for a visitor — Вход / Регистрация, the only sign-in buttons
// of the home page. Below 1180 px the links fold into a menu button.
export function SiteHeader({ me }: { me: Me | null }) {
  const location = useLocation();
  const info = useSiteInfo();
  const [menu, setMenu] = useState(false);
  // „Номенклатура документи" — an account's setting (the converters need one)
  const [docTypes, setDocTypes] = useState(false);
  const here = location.pathname + location.search;

  useEffect(() => {
    if (!me) setDocTypes(false);
  }, [me]);

  useEffect(() => setMenu(false), [location.pathname]);

  const links = (
    <>
      {SITE_LINKS.map((l) => (
        <NavLink key={l.to} to={l.to} end={l.end} className={({ isActive }) => (isActive ? 'active' : '')}>
          {l.label}
        </NavLink>
      ))}
      {me && (
        <NavLink to="/conversions" className={({ isActive }) => 'files-link' + (isActive ? ' active' : '')}>
          <FolderArchive style={{ width: 14, height: 14 }} />
          Моите файлове
        </NavLink>
      )}
      {me?.access.isAdmin && (
        <NavLink to="/admin" className={({ isActive }) => 'admin-link' + (isActive ? ' active' : '')}>
          <Shield style={{ width: 14, height: 14 }} />
          Администрация
        </NavLink>
      )}
    </>
  );

  return (
    <>
    <header className="topbar">
      <Link to="/" className="brand" aria-label="Scheti — начало">
        <span className="mark">
          <Grid3x3 />
        </span>
        Scheti <small>Конвертори за Счетоводство Плюс и Microinvest</small>
      </Link>
      <nav className="site-nav" aria-label="Основна навигация">
        {links}
      </nav>
      <div className="right">
        {me && <NewsBell me={me} />}
        {me && (
          <button
            className={`topbar-tool ${docTypes ? 'open' : ''}`}
            onClick={() => setDocTypes(true)}
            title="Номенклатура документи — видовете документи и кодовете им за конверторите от Excel и TXT"
            aria-label="Номенклатура документи"
          >
            <FileCog />
            <span className="topbar-tool-label">Номенклатура</span>
          </button>
        )}
        {me && (
          <NavLink
            to="/rates"
            className={({ isActive }) => 'topbar-tool' + (isActive ? ' open' : '')}
            title="Валутни курсове — курсовете на БНБ / ЕЦБ по дни и експорт в Excel"
            aria-label="Валутни курсове"
          >
            <Coins />
            <span className="topbar-tool-label">Курсове</span>
          </NavLink>
        )}
        <ThemeMenu signedIn={!!me} />
        {me ? (
          <UserMenu me={me} onDocTypes={() => setDocTypes(true)} />
        ) : (
          <div className="auth-btns">
            <Link to={loginHref(here)} className="btn sm topbar-btn">
              <LogIn /> Вход
            </Link>
            {info?.registrationEnabled && (
              <Link to={loginHref(here, true)} className="btn sm primary topbar-cta">
                <UserPlus /> Регистрация
              </Link>
            )}
          </div>
        )}
        <button className="theme-btn nav-toggle" onClick={() => setMenu((m) => !m)} aria-label="Меню" aria-expanded={menu} title="Меню">
          {menu ? <X /> : <Menu />}
        </button>
      </div>
      {menu && (
        <div className="mobile-nav" onClick={() => setMenu(false)}>
          {links}
          {!me && (
            <div className="mobile-auth">
              <Link to={loginHref(here)} className="btn">
                <LogIn /> Вход
              </Link>
              {info?.registrationEnabled && (
                <Link to={loginHref(here, true)} className="btn primary">
                  <UserPlus /> Регистрация
                </Link>
              )}
            </div>
          )}
        </div>
      )}
    </header>
    {docTypes && me && <DocTypesDialog onClose={() => setDocTypes(false)} />}
    </>
  );
}

const THEME_ICON: Record<Theme, typeof Sun> = { light: Sun, dark: Moon, 'contrast-light': SunMoon, 'contrast-dark': Contrast };

// Icon-only theme picker next to the account menu. Applied at once; saved on
// the account (a refused save puts the old one back) or, for a visitor
// without an account, kept in this browser.
function ThemeMenu({ signedIn }: { signedIn: boolean }) {
  const [open, setOpen] = useState(false);
  const [theme, setTheme] = useState<Theme>(currentTheme());
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
    };
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', esc);
    return () => {
      window.removeEventListener('mousedown', close);
      window.removeEventListener('keydown', esc);
    };
  }, [open]);

  // the account's theme arrives with the session
  useEffect(() => setTheme(currentTheme()), [signedIn]);

  const pick = async (t: Theme) => {
    setOpen(false);
    if (t === theme) return;
    const before = theme;
    applyTheme(t);
    setTheme(t);
    if (!signedIn) return;
    try {
      await saveTheme(t);
    } catch {
      applyTheme(before);
      setTheme(before);
      await ui.warn('Тема', 'Темата не беше записана. Опитайте отново.');
    }
  };

  const Icon = THEME_ICON[theme];
  return (
    <div ref={ref} className="theme-menu">
      <button className={`theme-btn ${open ? 'open' : ''}`} onClick={() => setOpen((o) => !o)} title="Тема" aria-label="Тема">
        <Icon />
      </button>
      {open && (
        <div className="usermenu theme-list">
          {THEMES.map((t) => {
            const I = THEME_ICON[t.key];
            return (
              <button key={t.key} className="item" onClick={() => void pick(t.key)}>
                <I /> {t.label}
                {t.key === theme && <Check className="theme-check" />}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}

function UserMenu({ me, onDocTypes }: { me: Me; onDocTypes: () => void }) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  const navigate = useNavigate();

  // Signing out lands on the home page, not on the sign-in page an account
  // page would otherwise send the visitor to.
  const logout = async () => {
    navigate('/', { replace: true });
    await auth.logout();
  };

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
    };
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', esc);
    return () => {
      window.removeEventListener('mousedown', close);
      window.removeEventListener('keydown', esc);
    };
  }, [open]);

  const s = me.access.state;
  const badge = s === 'admin' || s === 'active' ? 'ok' : s === 'ai' ? 'info' : 'warn';

  return (
    <div ref={ref}>
      <button className={`usermenu-btn ${open ? 'open' : ''}`} onClick={() => setOpen((o) => !o)} title={me.access.summary}>
        <span className="avatar">{me.user.username.slice(0, 1)}</span>
        <span className="usermenu-name">{me.user.username}</span>
        <span className="state-dot" style={{ background: STATE_COLOR[s] ?? '#9fb2bf' }} />
      </button>
      {open && (
        <div className="usermenu" onClick={() => setOpen(false)}>
          <div className="usermenu-head">
            <b>{me.user.username}</b>
            <span className="small">
              {me.user.roleLabel}
              {me.user.email ? ' · ' + me.user.email : ''}
            </span>
            <div>
              <span className={`badge ${badge}`}>{me.access.summary}</span>
            </div>
          </div>
          <Link to="/conversions">
            <FolderArchive /> Моите конвертирания
          </Link>
          <Link to="/account">
            <UserCog /> Моят акаунт и данни
          </Link>
          <Link to="/news">
            <Bell /> Новини{me.unreadNews > 0 ? ` (${me.unreadNews} нови)` : ''}
          </Link>
          <button className="item" onClick={onDocTypes}>
            <FileCog /> Номенклатура документи
          </button>
          <Link to="/rates">
            <Coins /> Валутни курсове
          </Link>
          {me.access.isAdmin && (
            <Link to="/admin">
              <Shield /> Администрация
            </Link>
          )}
          <button className="item" onClick={() => void logout()}>
            <LogOut /> Изход
          </button>
        </div>
      )}
    </div>
  );
}

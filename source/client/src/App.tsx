import { Suspense, lazy, useEffect, useState, type ReactNode } from 'react';
import { Route, Routes, Link, Navigate, useLocation } from 'react-router-dom';
import { Eye, Info, X } from 'lucide-react';
import { UiHost } from '@/components/ui';
import { ReminderStrip } from '@/components/ReminderStrip';
import { Hub } from '@/pages/Hub';
import { LoginPage } from '@/pages/Login';
import { apiModuleOfPath, auth, canUseModule, isOpenToVisitors, useAuth, type Me } from '@/lib/auth';
import { MODULES } from '@/modules';
import { SUPPORT_EMAIL, supportMailto } from '@/lib/site';
import { SiteHeader, loginHref } from '@/site/SiteHeader';

const SalesPage = lazy(() => import('@/modules/sales/SalesPage'));
const PurchasesPage = lazy(() => import('@/modules/purchases/PurchasesPage'));
const ProtocolsPage = lazy(() => import('@/modules/protocols/ProtocolsPage'));
const ForeignPage = lazy(() => import('@/modules/foreign/ForeignPage'));
const AiSalesPage = lazy(() => import('@/modules/ai/AiSalesPage'));
const AiPurchasesPage = lazy(() => import('@/modules/ai/AiPurchasesPage'));
const AiProtocolsPage = lazy(() => import('@/modules/ai/AiProtocolsPage'));
const MicroinvestPage = lazy(() => import('@/modules/ai/MicroinvestPage'));
const DiaryComparePage = lazy(() => import('@/modules/diary-compare/DiaryComparePage'));
const AccountPage = lazy(() => import('@/pages/Account'));
const ConversionsPage = lazy(() => import('@/pages/Conversions'));
const NewsPage = lazy(() => import('@/pages/News'));
const RatesPage = lazy(() => import('@/pages/Rates'));
const ResetPasswordPage = lazy(() => import('@/pages/ResetPassword'));
const AdminPage = lazy(() => import('@/pages/admin/AdminPage'));
const FaqPage = lazy(() => import('@/site/FaqPage'));
const AboutPage = lazy(() => import('@/site/AboutPage').then((m) => ({ default: m.AboutPage })));
const ContactPage = lazy(() => import('@/site/ContactPage').then((m) => ({ default: m.ContactPage })));
const GuidesPage = lazy(() => import('@/site/GuidesPage').then((m) => ({ default: m.GuidesPage })));
const GuidePage = lazy(() => import('@/site/GuidesPage').then((m) => ({ default: m.GuidePage })));
const TermsPage = lazy(() => import('@/site/LegalPages').then((m) => ({ default: m.TermsPage })));
const PrivacyPage = lazy(() => import('@/site/LegalPages').then((m) => ({ default: m.PrivacyPage })));
const NotFoundPage = lazy(() => import('@/site/LegalPages').then((m) => ({ default: m.NotFoundPage })));

// Nobody has to sign in: the home page, the help pages and the AI Accounting
// lanes are open to every visitor. Signing in unlocks the four converters, the
// diary comparison (since 2026-11-17), „Моите файлове“, „Моят акаунт“,
// „Номенклатура документи“ and (for admins) the admin panel.
export default function App() {
  const a = useAuth();

  useEffect(() => {
    void auth.refresh();
  }, []);

  if (a.status === 'loading')
    return (
      <div className="app">
        <div className="splash">Зареждане…</div>
        <UiHost />
      </div>
    );

  return <Shell me={a.me} reason={a.reason} />;
}

/** `next` from the query string — only a path inside this app. */
function safeNext(search: string): string {
  const n = new URLSearchParams(search).get('next') ?? '';
  if (
    !n.startsWith('/') || n.startsWith('//') || n.startsWith('/api') || n.startsWith('/login') || n.startsWith('/register') ||
    n.startsWith('/forgot-password') || n.startsWith('/reset-password')
  )
    return '/';
  return n.slice(0, 300);
}

// A page that needs an account: a visitor goes to the sign-in page, which
// brings them back here.
function RequireAccount({ me, children }: { me: Me | null; children: ReactNode }) {
  const location = useLocation();
  if (!me) return <Navigate to={loginHref(location.pathname + location.search)} replace />;
  return <>{children}</>;
}

function LoginRoute({ me, mode, reason }: { me: Me | null; mode: 'login' | 'register' | 'forgot'; reason?: string }) {
  const location = useLocation();
  const next = safeNext(location.search);
  if (me) return <Navigate to={mode === 'forgot' ? '/account' : next} replace />;
  return <LoginPage key={mode} mode={mode} next={next} reason={reason} />;
}

const STATIC_TITLES: Record<string, string> = {
  '/login': 'Вход',
  '/register': 'Регистрация',
  '/forgot-password': 'Забравена парола',
  '/reset-password': 'Нова парола',
  '/news': 'Новини',
  '/rates': 'Валутни курсове',
  '/guides': 'Ръководства',
  '/faq': 'Въпроси и отговори',
  '/about': 'За нас',
  '/contact': 'Контакти',
  '/terms': 'Общи условия',
  '/privacy': 'Поверителност и бисквитки',
  '/account': 'Моят акаунт',
  '/conversions': 'Моите файлове',
  '/admin': 'Администрация',
};

function usePageTitle(path: string) {
  useEffect(() => {
    let name = STATIC_TITLES[path];
    if (!name) {
      const m = MODULES.find((x) => x.path === path);
      if (m) name = m.title;
      else if (path.startsWith('/guides/')) name = 'Ръководство';
    }
    document.title = name ? `${name} — Scheti` : 'Scheti — конвертори за Счетоводство Плюс и Microinvest';
  }, [path]);
}

const GUEST_NOTE_KEY = 'scheti.guestNote';

function Shell({ me, reason }: { me: Me | null; reason?: string }) {
  const location = useLocation();
  const path = location.pathname;
  const apiModule = apiModuleOfPath(path);
  const browseOnly = me != null && apiModule != null && !canUseModule(me, apiModule);
  const guestOnAi = !me && isOpenToVisitors(apiModule);
  const onAuthPage =
    path.startsWith('/login') || path.startsWith('/register') || path.startsWith('/forgot-password') || path.startsWith('/reset-password');
  const [guestNote, setGuestNote] = useState(() => {
    try {
      return sessionStorage.getItem(GUEST_NOTE_KEY) !== '0';
    } catch {
      return true;
    }
  });
  usePageTitle(path);

  // one page, one scroll position: a new page starts at its top
  useEffect(() => {
    document.querySelector('.page .hub')?.scrollTo?.(0, 0);
  }, [path]);

  const hideGuestNote = () => {
    setGuestNote(false);
    try {
      sessionStorage.setItem(GUEST_NOTE_KEY, '0');
    } catch {
      /* private window */
    }
  };

  return (
    <div className="app">
      <SiteHeader me={me} />
      {reason && !onAuthPage && (
        <div className="access-strip info-strip">
          <Info /> {reason} <Link to={loginHref(path + location.search)}>Вход</Link>
          <button className="strip-close" onClick={() => auth.clearReason()} title="Затвори" aria-label="Затвори">
            <X />
          </button>
        </div>
      )}
      {browseOnly && (
        <div className="access-strip">
          <Eye /> Само преглед — {me!.access.summary}. Импортът, конвертирането и записът на настройки са изключени. За активиране пишете на{' '}
          <a href={supportMailto('Scheti — активиране на акаунт')}>{SUPPORT_EMAIL}</a>
        </div>
      )}
      {me?.reminder && !onAuthPage && <ReminderStrip me={me} hideExpired={browseOnly} />}
      {guestOnAi && guestNote && (
        <div className="access-strip info-strip">
          <Info /> Работите без акаунт: изтеглете готовия файл веднага — той не се пази в „Моите файлове“, а качените файлове се изтриват
          автоматично. <Link to={loginHref(path)}>Вход</Link>
          <button className="strip-close" onClick={hideGuestNote} title="Затвори" aria-label="Затвори">
            <X />
          </button>
        </div>
      )}
      <main className="page">
        <Suspense fallback={<div className="hub" />}>
          <Routes>
            <Route path="/" element={<Hub me={me} />} />
            <Route path="/login" element={<LoginRoute me={me} mode="login" reason={reason} />} />
            <Route path="/register" element={<LoginRoute me={me} mode="register" reason={reason} />} />
            <Route path="/forgot-password" element={<LoginRoute me={me} mode="forgot" />} />
            {/* a password link (admin, e-mail, invitation) — works signed in or not */}
            <Route path="/reset-password" element={<ResetPasswordPage />} />

            {/* AI Accounting — open to everyone */}
            <Route path="/ai/sales" element={<AiSalesPage />} />
            <Route path="/ai/purchases" element={<AiPurchasesPage foreign={false} />} />
            <Route path="/ai/foreign-purchases" element={<AiPurchasesPage foreign={true} />} />
            <Route path="/ai/protocols" element={<AiProtocolsPage />} />
            <Route path="/ai/microinvest" element={<MicroinvestPage />} />
            {/* the converters, the free tools and the account's pages — signed in */}
            <Route path="/diary-compare" element={<RequireAccount me={me}><DiaryComparePage /></RequireAccount>} />
            <Route path="/sales" element={<RequireAccount me={me}><SalesPage /></RequireAccount>} />
            <Route path="/purchases" element={<RequireAccount me={me}><PurchasesPage /></RequireAccount>} />
            <Route path="/protocols" element={<RequireAccount me={me}><ProtocolsPage /></RequireAccount>} />
            <Route path="/foreign" element={<RequireAccount me={me}><ForeignPage /></RequireAccount>} />
            <Route path="/account" element={<RequireAccount me={me}><AccountPage /></RequireAccount>} />
            <Route path="/conversions" element={<RequireAccount me={me}><ConversionsPage /></RequireAccount>} />
            <Route path="/news" element={<RequireAccount me={me}><NewsPage /></RequireAccount>} />
            <Route path="/rates" element={<RequireAccount me={me}><RatesPage /></RequireAccount>} />
            <Route
              path="/admin"
              element={<RequireAccount me={me}>{me?.access.isAdmin ? <AdminPage /> : <Navigate to="/" replace />}</RequireAccount>}
            />

            {/* the public pages */}
            <Route path="/guides" element={<GuidesPage />} />
            <Route path="/guides/:slug" element={<GuidePage />} />
            <Route path="/faq" element={<FaqPage />} />
            <Route path="/about" element={<AboutPage />} />
            <Route path="/contact" element={<ContactPage />} />
            {/* „Докладвай проблем“ was a form; problems now go to the support address on „Контакти“ */}
            <Route path="/report" element={<Navigate to="/contact" replace />} />
            <Route path="/terms" element={<TermsPage />} />
            <Route path="/privacy" element={<PrivacyPage />} />
            <Route path="*" element={<NotFoundPage />} />
          </Routes>
        </Suspense>
      </main>
      <UiHost />
    </div>
  );
}

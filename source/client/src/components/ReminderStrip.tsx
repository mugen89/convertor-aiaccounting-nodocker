import { useEffect, useState } from 'react';
import { CalendarClock, X } from 'lucide-react';
import type { Me } from '@/lib/auth';
import { SUPPORT_EMAIL, supportMailto, useSiteInfo } from '@/lib/site';

const pad = (n: number) => String(n).padStart(2, '0');
function today(): string {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** The text after the server's line: the price (if the admin set one) and whom to write to. */
export function renewalText(me: Me, price: string | undefined): string {
  const r = me.reminder;
  if (!r) return '';
  const p = price?.trim() ? ` Цена: ${price.trim()}.` : '';
  return r.kind === 'trial' ? `${p} За активиране пишете на` : `${p} За подновяване пишете на`;
}

export function renewalMailto(me: Me): string {
  return supportMailto(`Scheti — подновяване на абонамента (${me.user.username})`);
}

// One quiet line under the top bar when the account's access is about to end
// (server: Auth/Reminders.cs). Closing it hides it for the rest of the day; it
// comes back the next day until the admin moves „Активен до“.
export function ReminderStrip({ me, hideExpired }: { me: Me; hideExpired?: boolean }) {
  const info = useSiteInfo();
  const r = me.reminder;
  const key = r ? `scheti.reminder.${me.user.id}.${r.kind}.${r.endsOn}` : '';
  const [hiddenOn, setHiddenOn] = useState<string | null>(null);

  useEffect(() => {
    if (!key) return;
    try {
      setHiddenOn(localStorage.getItem(key));
    } catch {
      setHiddenOn(null);
    }
  }, [key]);

  if (!r || hiddenOn === today()) return null;
  // on a converter page the browse-only strip already says the access ended
  if (r.kind === 'expired' && hideExpired) return null;

  const close = () => {
    setHiddenOn(today());
    try {
      localStorage.setItem(key, today());
    } catch {
      /* private window */
    }
  };

  return (
    <div className={`access-strip reminder-strip ${r.kind === 'expired' ? '' : 'paid-strip'}`} role="status">
      <CalendarClock />
      <span>
        {r.text}
        {renewalText(me, info?.price)} <a href={renewalMailto(me)}>{SUPPORT_EMAIL}</a>.
      </span>
      <button className="strip-close" onClick={close} title="Скрий до утре" aria-label="Скрий до утре">
        <X />
      </button>
    </div>
  );
}

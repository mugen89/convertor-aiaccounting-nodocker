import { useEffect, useState } from 'react';
import { CalendarClock, Save, Send, Tag } from 'lucide-react';
import { Callout, Field } from '@/components/ui';
import { forgetSiteInfo } from '@/lib/site';
import { ui } from '@/lib/ui';
import { priceAnswer } from '@/site/faq';
import { adminApi } from './types';

interface Misc {
  price: string;
  reminderDays: number;
  reminderEmail: boolean;
  mail: { configured: boolean };
  supportEmail: string;
}

// Администрация → Разни: the service's small texts and switches — the price
// (FAQ „Колко струва?", the expiry reminder, „Моят акаунт") and the reminder
// before an activation ends. More will come here.
export function MiscTab() {
  const [m, setM] = useState<Misc | null>(null);
  const [price, setPrice] = useState('');
  const [days, setDays] = useState('7');
  const [email, setEmail] = useState(true);

  useEffect(() => {
    void adminApi.get<Misc>('/misc').then((r) => {
      setM(r);
      setPrice(r.price);
      setDays(String(r.reminderDays));
      setEmail(r.reminderEmail);
    });
  }, []);

  if (!m) return <div className="admin-pad muted">Зареждане…</div>;

  const dirty = price.trim() !== m.price || days !== String(m.reminderDays) || email !== m.reminderEmail;

  const save = async () => {
    const d = Number(days);
    if (!Number.isInteger(d) || d < 0 || d > 90) {
      await ui.warn('Разни', 'Напомнянето е цяло число дни между 0 (изключено) и 90.');
      return;
    }
    const r = await adminApi.put<Misc>('/misc', { price, reminderDays: d, reminderEmail: email });
    setM(r);
    setPrice(r.price);
    setDays(String(r.reminderDays));
    setEmail(r.reminderEmail);
    forgetSiteInfo();
    ui.toast('Записано.');
  };

  const d = Number(days) || 0;

  return (
    <div className="admin-pad col" style={{ gap: 16, maxWidth: 980 }}>
      <section className="admin-card">
        <header>
          <Tag className="card-ic" />
          <h3>Цена</h3>
        </header>
        <p className="small muted" style={{ margin: 0 }}>
          Текст, както искате да се чете — напр. „50 € на година“ или „от 50 € на година без ДДС“. Плащането става извън сайта (фактура),
          затова тук няма суми за изчисление. Показва се във „Въпроси и отговори“ („Колко струва?“), в напомнянето преди изтичане и в
          „Моят акаунт → Абонамент“. Празно = не се показва.
        </p>
        <Field label="Цена">
          <input className="input" maxLength={200} value={price} onChange={(e) => setPrice(e.target.value)} placeholder="напр. 50 € на година" />
        </Field>
        {price.trim() && (
          <Callout kind="info">
            <b>„Колко струва?“</b> ще отговаря: {priceAnswer(price)}
          </Callout>
        )}
      </section>

      <section className="admin-card">
        <header>
          <CalendarClock className="card-ic" />
          <h3>Напомняне преди изтичане</h3>
        </header>
        <p className="small muted" style={{ margin: 0 }}>
          Акаунт с крайна дата („Активен до“) вижда ред под горната лента толкова дни преди края — с цената и адреса за подновяване (
          {m.supportEmail}); след края — 30 дни „Абонаментът изтече“. Пробен период — в последния ден. 0 = без напомняния.
        </p>
        <div className="row wrap" style={{ gap: 18, alignItems: 'flex-end' }}>
          <Field label="Дни преди края">
            <input className="input" type="number" min={0} max={90} value={days} onChange={(e) => setDays(e.target.value)} style={{ width: 120 }} />
          </Field>
          <label className="row" style={{ gap: 8, paddingBottom: 10 }}>
            <input type="checkbox" checked={email} onChange={(e) => setEmail(e.target.checked)} disabled={d === 0} />
            <span>И по имейл (веднъж за всяка крайна дата)</span>
          </label>
        </div>
        {email && d > 0 && m.mail.configured && (
          <div className="row wrap" style={{ gap: 10, alignItems: 'center' }}>
            <button
              className="btn sm"
              disabled={dirty}
              title={dirty ? 'Първо запишете промените' : 'Изпраща веднага това, което получасовата проверка би изпратила'}
              onClick={async () => {
                const r = await adminApi.post<{ sent: number }>('/misc/send-reminders', {});
                ui.toast(r.sent > 0 ? `Изпратени напомняния: ${r.sent}.` : 'Няма акаунти, на които да се изпрати напомняне сега.');
              }}
            >
              <Send /> Изпрати дължимите напомняния сега
            </button>
            <span className="small muted">Всеки акаунт получава напомнянето веднъж за всяка крайна дата; проверката е на всеки 30 минути.</span>
          </div>
        )}
        {email && d > 0 && !m.mail.configured && (
          <Callout kind="warn">
            Изпращането на имейли не е настроено на тази инсталация — напомнянето е само в сайта. Настройва се от програмиста
            (SCHETI_SMTP_… в .env — docs/HANDOFF.md); после „Настройки и API → Имейли → Пробен имейл“.
          </Callout>
        )}
      </section>

      <div className="row">
        <button className="btn primary" onClick={() => void save()} disabled={!dirty}>
          <Save /> Запиши
        </button>
      </div>
    </div>
  );
}

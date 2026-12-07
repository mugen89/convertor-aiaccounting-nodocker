import { useCallback, useState } from 'react';
import { Tabs } from '@/components/ui';
import { Dashboard } from './Dashboard';
import { UsersTab } from './UsersTab';
import { ActivityTab, type ActivityFilter } from './ActivityTab';
import { SessionsTab } from './SessionsTab';
import { SettingsTab } from './SettingsTab';
import { NewsTab } from './NewsTab';
import { MiscTab } from './MiscTab';
import { RatesTab } from './RatesTab';

type Tab = 'dashboard' | 'users' | 'news' | 'activity' | 'sessions' | 'settings' | 'rates' | 'misc';

// Администрация — admins only (App routes everyone else away; the server
// refuses /api/admin to anyone else regardless). There is no inbox: the site
// sends people to the support address (lib/site.ts SUPPORT_EMAIL).
export default function AdminPage() {
  const [tab, setTab] = useState<Tab>('dashboard');
  const [openUser, setOpenUser] = useState<number | null>(null);
  const [activityPreset, setActivityPreset] = useState<ActivityFilter | null>(null);

  const showUser = useCallback((id: number) => {
    setOpenUser(id);
    setTab('users');
  }, []);
  const showActivity = useCallback((userId?: number) => {
    setActivityPreset({ userId });
    setTab('activity');
  }, []);
  const opened = useCallback(() => setOpenUser(null), []);

  return (
    <div className="ws admin">
      <div className="ws-head">
        <div className="ws-title grow">
          <h1>
            <span className="modchip" style={{ background: '#c2860e' }} />
            Администрация
          </h1>
          <div className="sub">Потребители и абонаменти, новини, активност, сесии, настройки и API за AI Accounting, валутни курсове</div>
        </div>
      </div>
      <div className="admin-tabs">
        <Tabs
          tabs={[
            { key: 'dashboard', label: 'Табло' },
            { key: 'users', label: 'Потребители' },
            { key: 'news', label: 'Новини' },
            { key: 'activity', label: 'Активност' },
            { key: 'sessions', label: 'Сесии' },
            { key: 'settings', label: 'Настройки и API' },
            { key: 'rates', label: 'Валутни курсове' },
            { key: 'misc', label: 'Разни' },
          ]}
          value={tab}
          onChange={setTab}
        />
      </div>
      <div className="admin-body">
        {tab === 'dashboard' && <Dashboard onOpenUser={showUser} onOpenActivity={showActivity} onOpenTab={setTab} />}
        {tab === 'users' && <UsersTab openId={openUser} onOpened={opened} onOpenActivity={(id) => showActivity(id)} />}
        {tab === 'news' && <NewsTab />}
        {tab === 'activity' && <ActivityTab key={JSON.stringify(activityPreset)} preset={activityPreset} />}
        {tab === 'sessions' && <SessionsTab />}
        {tab === 'settings' && <SettingsTab />}
        {tab === 'rates' && <RatesTab />}
        {tab === 'misc' && <MiscTab />}
      </div>
    </div>
  );
}

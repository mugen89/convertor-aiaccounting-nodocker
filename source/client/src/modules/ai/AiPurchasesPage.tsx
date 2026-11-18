import { LanePage } from './lanes/LanePage';

// „AI Accounting - Разходи/ Покупки" and, with `foreign`, „AI Accounting -
// Чуждестранни покупки" — the desktop's AiPurchaseHubForm(foreign). The key
// gives each mode its own page instance (both routes render this component).
export default function AiPurchasesPage({ foreign }: { foreign: boolean }) {
  return <LanePage key={foreign ? 'foreign' : 'ordinary'} kind={foreign ? 'foreign' : 'purchases'} />;
}

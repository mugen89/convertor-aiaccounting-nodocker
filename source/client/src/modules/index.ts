// The module registry — the hub's sections, page titles and the guides.
//
// The ai group is „Обработка на файлове от AI Accounting“ in the interface (2026-11-17; on 11-16 it was
// „Счетоводство Плюс“); its titles name the target — „Счетоводство Плюс - …“,
// „Microinvest Разходи“. Keys, paths and the API keep the ai names.
export interface ModuleInfo {
  key: string;
  path: string;
  title: string;
  short: string;
  description: string;
  color: string;
  /** main: import from Excel / TXT (account); ai: „Обработка на файлове от AI Accounting“ (no account); tools: free tools (any account) */
  group: 'main' | 'ai' | 'tools';
  nav: boolean;
  status?: { kind: 'ok' | 'warn'; text: string };
}

export const MODULES: ModuleInfo[] = [
  {
    key: 'sales',
    path: '/sales',
    title: 'Конвертор за импорт приходи',
    short: 'Приходи',
    description: 'Excel / TXT експорт от фактуриращ софтуер → файл за импорт на приходи.',
    color: 'var(--mod-sales)',
    group: 'main',
    nav: true,
  },
  {
    key: 'purchases',
    path: '/purchases',
    title: 'Конвертор за импорт разходи',
    short: 'Разходи',
    description: 'Входящи документи → файл за импорт на разходи, с ДДС третиране.',
    color: 'var(--mod-purchases)',
    group: 'main',
    nav: true,
    status: { kind: 'ok', text: '✓ Тествано — но проверявайте изхода' },
  },
  {
    key: 'protocols',
    path: '/protocols',
    title: 'Протоколи за самоначисляване на ДДС',
    short: 'Протоколи',
    description: 'Протоколи по чл.117 ЗДДС — ред в двата ДДС дневника, номерация и основания.',
    color: 'var(--mod-protocols)',
    group: 'main',
    nav: true,
    status: { kind: 'ok', text: '✓ Тествано — но проверявайте изхода' },
  },
  {
    key: 'foreign',
    path: '/foreign',
    title: 'Чуждестранни Документи',
    short: 'Чуждестранни',
    description: 'Един импорт → и файл разходи, и файл протоколи; признак „БГ контрагент" на ред.',
    color: 'var(--mod-foreign)',
    group: 'main',
    nav: true,
    status: { kind: 'warn', text: '⚠ Разходи + протоколи наедно — проверявайте изхода' },
  },
  {
    key: 'ai-sales',
    path: '/ai/sales',
    title: 'Счетоводство Плюс - Приходи',
    short: 'AI Приходи',
    description: 'OCR експорт на приходи → файл за импорт на приходи.',
    color: 'var(--mod-ai)',
    group: 'ai',
    nav: true,
  },
  {
    key: 'ai-purchases',
    path: '/ai/purchases',
    title: 'Счетоводство Плюс - Разходи',
    short: 'AI Разходи',
    description: 'OCR експорт на разходи → файл за импорт на разходи.',
    color: 'var(--mod-ai)',
    group: 'ai',
    nav: true,
  },
  {
    key: 'ai-foreign-purchases',
    path: '/ai/foreign-purchases',
    title: 'Счетоводство Плюс - Чуждестранни разходи',
    short: 'AI Чужд. разходи',
    description: 'Разходи от чужд доставчик.',
    color: 'var(--mod-ai)',
    group: 'ai',
    nav: false,
    status: { kind: 'warn', text: '⚠ В процес на тестване' },
  },
  {
    key: 'ai-protocols',
    path: '/ai/protocols',
    title: 'Счетоводство Плюс - Протоколи',
    short: 'AI Протоколи',
    description: 'OCR протоколи за самоначисляване → файл протоколи за импорт.',
    color: 'var(--mod-ai)',
    group: 'ai',
    nav: false,
    status: { kind: 'ok', text: '✓ Тествано — но проверявайте изхода' },
  },
  {
    key: 'ai-microinvest',
    path: '/ai/microinvest',
    title: 'Microinvest Разходи',
    short: 'Microinvest',
    description: 'OCR експорт на разходи → Excel (.xls) файл за Microinvest Делта Pro.',
    color: 'var(--mod-ai)',
    group: 'ai',
    nav: false,
    status: { kind: 'warn', text: '⚠ В процес на тестване' },
  },
  {
    key: 'diary-compare',
    path: '/diary-compare',
    title: 'Сравнение на дневници НАП ⇄ Счетоводство+',
    short: 'Сравнение на дневници',
    description: 'Справката на НАП за обявените от доставчиците продажби към фирмата (Excel) срещу дневника за покупките от Счетоводство+ (Excel или CSV) или Microinvest (Excel) — документ по документ, с обяснение какво да се коригира или изясни с доставчика.',
    color: 'var(--mod-diary)',
    group: 'tools',
    nav: false,
    status: { kind: 'ok', text: '✓ Тествано — но проверявайте резултатите' },
  },
];

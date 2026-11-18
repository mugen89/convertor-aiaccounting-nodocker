import { moduleApi } from '@/lib/api';

// One api object for the page and its dialogs (kept out of the page module so
// the dialogs do not import the page).
export const purchasesApi = moduleApi('purchases');

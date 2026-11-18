// „Номенклатура документи" — the account's list of document types (code,
// name, „отрицателни суми") and the text checks the Excel / TXT converters use
// to give a row its code. Server: Domain/Sales/DocTypeNomenclature.cs,
// /api/account/doc-types.
import { useEffect, useRef } from 'react';
import { moduleApi } from './api';

export interface DocType {
  code: number;
  name: string;
  negative: boolean;
}

export interface DocTypeCheck {
  exact: boolean;
  text: string;
  code: number;
}

/** What is saved: the types, the checks and rule 2's two switches. */
export interface DocTypesList {
  types: DocType[];
  checks: DocTypeCheck[];
  /** a text that is only a code („3", „03") gets that type */
  matchCodes: boolean;
  /** a text that is exactly a type's name gets that type */
  matchNames: boolean;
}

export interface DocTypesView extends DocTypesList {
  /** false = the account follows the defaults */
  custom: boolean;
  /** 1, 2, 3 — never deleted, never re-signed */
  core: number[];
  defaults: DocTypesList;
}

export interface DocTypeProbe {
  problem?: string;
  found?: boolean;
  code?: number;
  name?: string;
  negative?: boolean;
  how?: string;
}

const api = moduleApi('account');

export const docTypesApi = {
  get: () => api.get<DocTypesView>('/doc-types'),
  save: (list: DocTypesList) => api.put<DocTypesView>('/doc-types', list, { busy: 'Записване…' }),
  test: (list: DocTypesList, text: string) => api.post<DocTypeProbe>('/doc-types/test', { ...list, text }, { silent: true }),
};

// A converter page shows codes resolved through the list: when it is saved
// (from the top bar or from that page's own settings) the page reloads.
const SAVED = 'scheti:doc-types-saved';

export function announceDocTypesSaved() {
  window.dispatchEvent(new Event(SAVED));
}

export function useDocTypesSaved(onSaved: () => void) {
  const ref = useRef(onSaved);
  ref.current = onSaved;
  useEffect(() => {
    const h = () => ref.current();
    window.addEventListener(SAVED, h);
    return () => window.removeEventListener(SAVED, h);
  }, []);
}

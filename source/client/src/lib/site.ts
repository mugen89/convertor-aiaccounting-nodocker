// The public site's data: the contact details the admin keeps (Администрация →
// Настройки → „Сайт и контакти“) and the support address. Fetched once per page
// load and shared. There are no message forms: people write to the support
// address (the forms were removed on 2026-11-16).
import { withBase } from './basePath';
import { useEffect, useState } from 'react';

/** Where every question, access request and problem report goes (also on the server: Site/SiteEndpoints.cs). */
export const SUPPORT_EMAIL = 'support@bulmaroffice.com';

/** A mailto: link to the support address; the subject says where the visitor wrote from. */
export function supportMailto(subject = 'Scheti'): string {
  return 'mailto:' + SUPPORT_EMAIL + '?subject=' + encodeURIComponent(subject);
}

export interface SiteContact {
  company: string;
  eik: string;
  address: string;
  email: string;
  phone: string;
  hours: string;
}

export interface SiteInfo {
  contact: SiteContact;
  registrationEnabled: boolean;
  /** the admin's „Разни“ → Цена, e.g. „50 € на година“; "" = not shown */
  price: string;
}

const EMPTY: SiteInfo = {
  contact: { company: '', eik: '', address: '', email: '', phone: '', hours: '' },
  registrationEnabled: false,
  price: '',
};

let cached: Promise<SiteInfo> | null = null;

export function siteInfo(): Promise<SiteInfo> {
  if (!cached)
    cached = fetch(withBase('/api/site/info'))
      .then((r) => r.json())
      .then((j) => ({ ...EMPTY, ...(j?.data ?? {}) }) as SiteInfo)
      .catch(() => {
        cached = null; // try again on the next page
        return EMPTY;
      });
  return cached;
}

/** After the admin changed the details. */
export function forgetSiteInfo() {
  cached = null;
}

export function useSiteInfo(): SiteInfo | null {
  const [info, setInfo] = useState<SiteInfo | null>(null);
  useEffect(() => {
    let alive = true;
    void siteInfo().then((i) => alive && setInfo(i));
    return () => {
      alive = false;
    };
  }, []);
  return info;
}

/** The brand line under the footer: the company when the admin entered one. */
export function brandOwner(c: SiteContact | undefined): string {
  return c?.company?.trim() || 'Scheti';
}

/** The admin's contact e-mail, unless it is the support address shown anyway. */
export function otherContactEmail(c: SiteContact | undefined): string {
  const e = c?.email?.trim() ?? '';
  return e.toLowerCase() === SUPPORT_EMAIL.toLowerCase() ? '' : e;
}

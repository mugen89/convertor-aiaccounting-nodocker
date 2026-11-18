import { useEffect, useState } from 'react';
import { moduleApi } from '@/lib/api';
import { ui } from '@/lib/ui';
import type { GridColumn, GridRow } from '@/components/grid/types';

/**
 * True while a notice / confirmation / prompt is on screen. A dialog that is
 * open underneath drops its own Esc handler meanwhile — every Modal listens on
 * `window`, and the one registered first would otherwise close too.
 */
export function useUiPending(): boolean {
  const [pending, setPending] = useState(ui.queue.length > 0);
  useEffect(() => ui.subscribe(() => setPending(ui.queue.length > 0)), []);
  return pending;
}

export const aiProtocolsApi = moduleApi('ai-protocols');
export const AIPROT_CAPTION = 'Счетоводство Плюс - Протоколи'; // AI Accounting in the interface's words

export interface OperationRule {
  pokCells: string;
  prodCells: string;
  operationCode: string;
  nameSales: string;
  namePurchases: string;
}

/** The launcher's settings — what AiProtocolHubForm kept in its controls. */
export interface AiProtocolSettings {
  bulstat: string;
  v3: boolean;
  defaultDocCode: string;
  taxDebitAccount: string;
  taxCreditAccount: string;
  noCreditDebitAccount: string;
  operationRules: OperationRule[];
  folder: string;
  commentPrefix: string;
  commentWithInvoiceDate: boolean;
  accDateEqualsProtocolDate: boolean;
  /** yyyy-MM-dd — not stored; today on every open */
  fixedAccDate: string;
  grossUpNoCredit: boolean;
  sequentialNumbering: boolean;
  lastProtocolNo: string;
  numberByDate: boolean;
}

export interface AiProtocolWork {
  fileName: string | null;
  status: string;
  tested: boolean;
  canFix: boolean;
  canConvert: boolean;
  canLedger: boolean;
  client: { read: boolean; eik: string | null; name: string | null };
  counts: { rows: number; regular: number; issues: number; warnings: number; excluded: number } | null;
}

export interface AiProtocolOptions {
  pokCells: string[];
  prodCells: string[];
  nameMaxLength: number;
}

export interface ReviewInfo {
  text: string;
  bad: boolean;
}

export interface ReviewView {
  columns: GridColumn[];
  rows: GridRow[];
  info: ReviewInfo;
}

export interface OperationsUsage {
  used: Record<string, number> | null;
  noPok: string;
  pokCells: string[];
  prodCells: string[];
  nameMaxLength: number;
  codeMaxLength: number;
}

// AiProtocolHubForm.PadLastNo — digits only, the last 10, zero-padded.
export function padLastNo(raw: string): string {
  let d = (raw ?? '').replace(/\D/g, '');
  if (d.length === 0) return '';
  if (d.length > 10) d = d.slice(d.length - 10);
  return d.padStart(10, '0');
}

export function isoToBg(iso: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso || '');
  return m ? `${m[3]}.${m[2]}.${m[1]}` : iso;
}

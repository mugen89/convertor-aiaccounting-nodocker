import type { GridColumn, GridRow } from '@/components/grid/types';
import { moduleApi } from '@/lib/api';

export const protocolsApi = moduleApi('protocols');

export interface ProtocolSummary {
  rowCount: number;
  statusText: string;
  statusBad: boolean;
  emittable: number;
  canGenerate: boolean;
  included: number;
  droppedBg: number;
  accBefore: number;
  unclassified: number;
  unclassifiedAll: number;
  noNumber: number;
  missingEik: number;
  undoCount: number;
  undoNext: string | null;
  nextNo: string;
}

export interface ProtocolClientInfo {
  id: number;
  name: string;
  bulstat: string;
  folderText: string;
  lastNo: string;
  protocolDateFromDoc: boolean;
  skipBulgarian: boolean;
  outputVersion: 2 | 3;
  autoAdvance: boolean;
  suggestedFileName: string;
}

export interface ProtocolsState {
  clients: { id: number; name: string }[];
  activeClientId: number | null;
  client: ProtocolClientInfo | null;
  ui: { accountingDate: string; protocolDate: string; accountingFromDoc: boolean };
  markers: string[];
  creditCaptions: string[];
  vatRateCaptions: string[];
  templateName: string | null;
  columns: GridColumn[];
  rows: GridRow[];
  hasData: boolean;
  summary: ProtocolSummary;
}

export interface RowsReply {
  rows: GridRow[];
  message?: string | null;
  warn?: boolean;
  summary: ProtocolSummary;
}

export interface ConfirmReply {
  needsConfirm: true;
  title: string;
  message: string;
  flag?: string;
}

export interface Choice {
  value: string;
  text: string;
}

export interface Preset {
  seedId: number;
  marker: string;
  operationCode: string;
  ledgerNameSales: string;
  ledgerNamePurchases: string;
  salesDiaryKey: string;
  purchaseTreatmentId: number;
  r: number;
  g: number;
  b: number;
  verified: boolean;
}

export interface ProtocolSettings {
  id: number;
  name: string;
  bulstat: string;
  vatNumber: string;
  folderText: string;
  autoAdvance: boolean;
  outputVersion: 2 | 3;
  taxDebitAccount: string;
  taxCreditAccount: string;
  noCreditDebitAccount: string;
  commentPrefix: string;
  commentIncludeDate: boolean;
  vatRateText: string;
  presets: Preset[];
}

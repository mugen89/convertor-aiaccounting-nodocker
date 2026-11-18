import type { GridColumn, GridRow } from '@/components/grid/types';
import { moduleApi, type FilePayload } from '@/lib/api';

export const foreignApi = moduleApi('foreign');

export interface ForeignSummary {
  rowCount: number;
  purchaseCount: number;
  protocolCount: number;
  bulgarianCount: number;
  unclassifiedCount: number;
  invalidCount: number;
  status: string;
  warning: string;
  invalidText: string;
  missingEik: number;
  undoCount: number;
  undoNext: string | null;
}

export interface ForeignNumbering {
  lastNo: string;
  nextNo: string;
}

export interface ForeignState {
  clients: { id: number; name: string }[];
  activeClientId: number | null;
  client: null | {
    id: number;
    name: string;
    bulstat: string;
    vat: string;
    folderText: string;
    emitPurchases: boolean;
    emitProtocols: boolean;
    archiveOnGenerate: boolean;
  };
  setters: {
    payments: string[];
    treatments: string[];
    origins: string[];
    rates: string[];
    credits: string[];
    markers: string[];
    purchDate: string;
    protoDate: string;
  };
  numbering: ForeignNumbering;
  template: string | null;
  vatFromEikFallback: boolean;
  columns: GridColumn[];
  rows: GridRow[];
  hasData: boolean;
  strict: boolean;
  summary: ForeignSummary;
}

export interface RowsReply {
  rows: GridRow[];
  message?: string | null;
  warn?: boolean;
  summary: ForeignSummary;
  numbering?: ForeignNumbering;
  protoDate?: string;
}

export interface GeneratedFile extends FilePayload {
  kind: 'purchases' | 'protocols';
}

export interface GenerateReply {
  done: boolean;
  needsConfirm?: boolean;
  key?: string;
  title?: string;
  message?: string;
  files?: GeneratedFile[];
  report?: string;
  batchId?: number | null;
  state?: ForeignState;
}

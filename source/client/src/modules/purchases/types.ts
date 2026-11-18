import type { GridColumn, GridRow } from '@/components/grid/types';

export interface PurchasesSummary {
  rowCount: number;
  docCount: number;
  invalidCount: number;
  folderZero: boolean;
  missingEik: number;
  undoCount: number;
  undoNext: string | null;
}

export interface PurchasesState {
  clients: { id: number; name: string }[];
  activeClientId: number | null;
  client: null | {
    id: number;
    name: string;
    bulstat: string;
    folderText: string;
    treatmentLocked: boolean;
    foreignHeaderOnly: boolean;
    defaultTreatment: string | null;
  };
  paymentTypes: string[];
  treatments: { id: number; label: string }[];
  template: string | null;
  columnSettingsEnabled: boolean;
  vatTint: boolean;
  foreignTint: boolean;
  columns: GridColumn[];
  rows: GridRow[];
  hasData: boolean;
  imported: boolean;
  strict: boolean;
  suggestedFileName: string;
  summary: PurchasesSummary;
}

export interface RowsReply {
  rows: GridRow[];
  message?: string | null;
  warn?: boolean;
  summary: PurchasesSummary;
  folderText?: string;
}

/** A setter that has to ask first answers with the question instead of rows. */
export interface ConfirmReply {
  needsConfirm: true;
  title: string;
  message: string;
}

export interface Locks {
  eik: boolean;
  payment: boolean;
  treatment: boolean;
}

export interface ImportReply {
  result: { openMissingEik: boolean; parked: number; kept: number };
  state: PurchasesState;
}

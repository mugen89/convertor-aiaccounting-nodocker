import type { GridColumn, GridRow } from '@/components/grid/types';

export interface DiaryOption {
  id: number;
  key: string;
  isMain: boolean;
  color: string;
}

export interface SalesSummary {
  rowCount: number;
  invalidCount: number;
  folderZero: boolean;
  /** rows whose ДДС % is none of 20 / 9 / 0 (mixed-rate documents) */
  oddVatRate: number;
  missingEik: number;
  undoCount: number;
  undoNext: string | null;
}

export interface SalesState {
  clients: { id: number; name: string }[];
  activeClientId: number | null;
  client: null | {
    id: number;
    name: string;
    bulstat: string;
    folderText: string;
    diffBaseLocked: boolean;
    diffBaseDefault: boolean;
    has8a: boolean;
  };
  diaries: DiaryOption[];
  mainDiaryId: number | null;
  paymentTypes: string[];
  importSource: string | null;
  importSourceLabel: string | null;
  dynamicTemplate: string | null;
  columnSettingsEnabled: boolean;
  vatTint: boolean;
  columns: GridColumn[];
  rows: GridRow[];
  hasData: boolean;
  strictLocked: boolean;
  summary: SalesSummary;
}

export interface RowsReply {
  rows: GridRow[];
  message?: string | null;
  warn?: boolean;
  summary: SalesSummary;
  folderText?: string;
}

export interface ImportSourceInfo {
  key: string;
  label: string;
  group: 'main' | 'others' | 'csv';
  forced: boolean;
  multiFile: boolean;
  accept: string;
  sample: string | null;
}

export interface TemplateMapping {
  targetField: string;
  sourceHeader: string;
  sourceColumnIndex: number;
}

export interface ImportTemplate {
  id: number;
  name: string;
  titleRowIndex: number;
  dateOrder: string;
  mappings: TemplateMapping[];
}

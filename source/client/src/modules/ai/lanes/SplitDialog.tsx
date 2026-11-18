import { CheckCircle2, Download, FileWarning, FileCheck2 } from 'lucide-react';
import { Modal } from '@/components/ui';
import { downloadFile } from '@/lib/api';
import type { FileOut } from './laneApi';

// btnSplit_Click's „Готово" box. The desktop wrote the two halves next to the
// original; in the browser each half is a download (one button each, so the
// browser never blocks a second automatic download).
export function SplitDialog({ ok, issues, onClose }: { ok: FileOut; issues: FileOut; onClose: () => void }) {
  return (
    <Modal
      title="Готово"
      sub="Файлът е разделен на две части със същата структура — всяка може да се зареди отново."
      icon={<CheckCircle2 className="notice-icon info" />}
      onClose={onClose}
      width={600}
      footer={
        <>
          <div className="spacer" />
          <button className="btn" onClick={onClose}>
            Затвори
          </button>
        </>
      }
    >
      <div className="ail-splitfiles">
        <div className="ail-splitfile ok">
          <FileCheck2 />
          <div className="grow">
            <b>OK ({ok.docs ?? 0} документа)</b>
            <span title={ok.fileName}>{ok.fileName}</span>
            <small>Документите без проблеми — готови за конвертиране.</small>
          </div>
          <button className="btn primary" onClick={() => downloadFile(ok)}>
            <Download /> Изтегли
          </button>
        </div>
        <div className="ail-splitfile bad">
          <FileWarning />
          <div className="grow">
            <b>Issues ({issues.docs ?? 0} документа)</b>
            <span title={issues.fileName}>{issues.fileName}</span>
            <small>Проблемните документи — за поправка в източника.</small>
          </div>
          <button className="btn" onClick={() => downloadFile(issues)}>
            <Download /> Изтегли
          </button>
        </div>
      </div>
    </Modal>
  );
}

import { useEffect, useRef } from 'react';
import { CheckCircle2, FileDown } from 'lucide-react';
import { Modal } from '@/components/ui';
import { downloadFile } from '@/lib/api';
import type { GenerateReply } from './types';

// ForeignForm.ReportGenerated, plus the two files. The desktop wrote both into
// one folder; here they are downloaded — both start on their own, and each
// has its own button in case the browser held the second one back.
export function GenerateDialog({ result, onClose }: { result: GenerateReply; onClose: () => void }) {
  const files = result.files ?? [];
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    files.forEach((f, i) => setTimeout(() => downloadFile(f), i * 450));
  }, []);

  return (
    <Modal
      title="Генериране"
      icon={<CheckCircle2 className="notice-icon info" style={{ color: 'var(--ok)' }} />}
      onClose={onClose}
      width={600}
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" onClick={onClose}>
            OK
          </button>
        </>
      }
    >
      <div className="gen-report">{result.report}</div>
      <div className="gen-files">
        {files.map((f) => (
          <button key={f.kind} className="btn" onClick={() => downloadFile(f)} title="Изтегли отново">
            <FileDown /> {f.kind === 'purchases' ? 'Разходи' : 'Протоколи'} · {f.fileName}
          </button>
        ))}
        {files.length === 0 && <span className="muted small">Няма файлове за изтегляне.</span>}
      </div>
    </Modal>
  );
}

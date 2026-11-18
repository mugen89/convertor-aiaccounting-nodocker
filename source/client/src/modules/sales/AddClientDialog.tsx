import { useState } from 'react';
import { Field, Modal } from '@/components/ui';
import { salesApi } from './SalesPage';
import type { SalesState } from './types';

// AddClientForm — name + ЕИК (stored as plain digits; ДДС № = "BG" + digits).
export function AddClientDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (s: SalesState) => void }) {
  const [name, setName] = useState('');
  const [eik, setEik] = useState('');
  const save = async () => {
    try {
      const s = await salesApi.post<SalesState>('/clients', { name, eik });
      onCreated(s);
    } catch {
      /* stay */
    }
  };
  return (
    <Modal
      title="Нов клиент"
      onClose={onClose}
      width={440}
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void save()}>
            Запази
          </button>
          <button className="btn" onClick={onClose}>
            Отказ
          </button>
        </>
      }
    >
      <div className="col" style={{ gap: 12 }}>
        <Field label="Име:">
          <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && void save()} />
        </Field>
        <Field label="ЕИК:" hint="Само цифрите се пазят — „BG123456789“ и „123 456 789“ дават едно и също.">
          <input className="input mono" value={eik} onChange={(e) => setEik(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && void save()} />
        </Field>
      </div>
    </Modal>
  );
}

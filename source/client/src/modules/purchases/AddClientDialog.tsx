import { useState } from 'react';
import { Field, Modal } from '@/components/ui';
import { purchasesApi } from './api';
import type { PurchasesState } from './types';

// AddPurchaseClientForm — a purchases client is its own record, disjoint from
// the sales clients; the name is a working tag, the ЕИК becomes BULSTAT.
export function AddClientDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (s: PurchasesState) => void }) {
  const [name, setName] = useState('');
  const [eik, setEik] = useState('');
  const [folder, setFolder] = useState('0');

  const save = async () => {
    try {
      const s = await purchasesApi.post<PurchasesState>('/clients', { name, eik, folder });
      onCreated(s);
    } catch {
      /* the refusal was shown — stay open */
    }
  };
  const enter = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter') void save();
  };

  return (
    <Modal
      title="Нов клиент (Разходи)"
      onClose={onClose}
      width={460}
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
        <Field label="Име (етикет):">
          <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} onKeyDown={enter} />
        </Field>
        <Field label="ЕИК:" hint="Само цифрите се пазят — става BULSTAT на всеки генериран файл.">
          <input className="input mono" value={eik} onChange={(e) => setEik(e.target.value)} onKeyDown={enter} />
        </Field>
        <Field label="Папка:">
          <input className="input" style={{ width: 90 }} value={folder} onChange={(e) => setFolder(e.target.value.replace(/[^0-9.,]/g, ''))} onKeyDown={enter} />
        </Field>
        <div className="small muted">
          Клиентите за разходи са отделни от тези за приходи. Сметките и операциите се задават след това от „Настройки клиент“.
        </div>
      </div>
    </Modal>
  );
}

import { useState } from 'react';
import { Field, Modal } from '@/components/ui';
import { protocolsApi, type ProtocolsState } from './types';

// AddProtocolClientForm — a протоколи client of its own: name (a working tag),
// ЕИК (digits; it becomes the BULSTAT line of every file), ДДС №, папка and the
// numbering seed — the number already used in Счетоводство+.
export function AddProtocolClientDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (s: ProtocolsState) => void }) {
  const [name, setName] = useState('');
  const [eik, setEik] = useState('');
  const [vat, setVat] = useState('');
  const [folder, setFolder] = useState('');
  const [lastNo, setLastNo] = useState('');

  const save = async () => {
    try {
      const s = await protocolsApi.post<ProtocolsState>('/clients', { name, eik, vat, folder, lastNo }, { busy: 'Запис…' });
      onCreated(s);
    } catch {
      /* the refusal was shown — stay */
    }
  };

  const enter = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter') void save();
  };

  return (
    <Modal
      title="Нов клиент (Протоколи)"
      onClose={onClose}
      width={480}
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" onClick={() => void save()}>
            Създай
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
        <div className="row" style={{ gap: 12, alignItems: 'flex-start' }}>
          <Field label="ЕИК:" style={{ flex: 1 }}>
            <input className="input mono" value={eik} onChange={(e) => setEik(e.target.value)} onKeyDown={enter} />
          </Field>
          <Field label="ДДС №:" hint="Празно = BG + ЕИК." style={{ flex: 1 }}>
            <input className="input mono" value={vat} onChange={(e) => setVat(e.target.value)} onKeyDown={enter} />
          </Field>
        </div>
        <div className="row" style={{ gap: 12, alignItems: 'flex-start' }}>
          <Field label="Счетоводна папка:" style={{ width: 150 }}>
            <input className="input" value={folder} onChange={(e) => setFolder(e.target.value.replace(/[^0-9.,]/g, ''))} onKeyDown={enter} />
          </Field>
          <Field
            label="Последен № протокол:"
            hint="Номерът, който вече е използван в Счетоводство+. Номерът на протокола е винаги 10-цифрен — 100 дава първи протокол 0000000101."
            style={{ flex: 1 }}
          >
            <input className="input mono" value={lastNo} onChange={(e) => setLastNo(e.target.value)} onKeyDown={enter} />
          </Field>
        </div>
      </div>
    </Modal>
  );
}

import { useEffect, useState } from 'react';
import { Field, Modal } from '@/components/ui';
import { foreignApi, type ForeignState } from './types';

interface Source {
  id: number;
  name: string;
}

const NO_COPY = '— без копиране (празни настройки) —';

// AddForeignClientForm — name, ЕИК, папка, and the two „копирай настройките
// от…" pickers. A picker is empty and disabled when that module has never been
// opened: its tables do not exist and this dialog does not create them.
export function AddClientDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (s: ForeignState) => void }) {
  const [name, setName] = useState('');
  const [eik, setEik] = useState('');
  const [folder, setFolder] = useState('0');
  const [purchases, setPurchases] = useState<Source[]>([]);
  const [protocols, setProtocols] = useState<Source[]>([]);
  const [purchaseSource, setPurchaseSource] = useState<number | ''>('');
  const [protocolSource, setProtocolSource] = useState<number | ''>('');
  const [loaded, setLoaded] = useState(false);

  useEffect(() => {
    void foreignApi
      .get<{ purchases: Source[]; protocols: Source[] }>('/clients/copy-sources')
      .then((r) => {
        setPurchases(r.purchases);
        setProtocols(r.protocols);
      })
      .finally(() => setLoaded(true));
  }, []);

  const save = async () => {
    try {
      const s = await foreignApi.post<ForeignState>(
        '/clients',
        {
          name,
          eik,
          folder,
          purchaseSourceId: purchaseSource === '' ? null : purchaseSource,
          protocolSourceId: protocolSource === '' ? null : protocolSource,
        },
        { busy: 'Създаване на клиента…' },
      );
      onCreated(s);
    } catch {
      /* the message is shown — stay */
    }
  };

  const enter = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter') void save();
  };

  return (
    <Modal
      title="Нов клиент (Чуждестранни документи)"
      onClose={onClose}
      width={500}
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
        <div className="row" style={{ gap: 12, alignItems: 'flex-start' }}>
          <Field label="ЕИК:" style={{ flex: 1 }}>
            <input className="input mono" value={eik} onChange={(e) => setEik(e.target.value)} onKeyDown={enter} />
          </Field>
          <Field label="Папка:" style={{ width: 90 }}>
            <input className="input" value={folder} onChange={(e) => setFolder(e.target.value.replace(/[^0-9.,]/g, ''))} onKeyDown={enter} />
          </Field>
        </div>

        <fieldset className="fgroup">
          <legend>Копирай настройките от…</legend>
          <Field label="Разходи — начини на плащане, сметки, ДДС третирания:">
            <select
              className="select"
              disabled={!loaded || purchases.length === 0}
              value={purchaseSource}
              onChange={(e) => setPurchaseSource(e.target.value ? Number(e.target.value) : '')}
            >
              <option value="">{NO_COPY}</option>
              {purchases.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
            {loaded && purchases.length === 0 && (
              <div className="hint warn-text">Модулът „Разходи“ още не е използван — няма от какво да се копира.</div>
            )}
          </Field>
          <Field label="Протоколи — основания и маркери, данъчни сметки, операция:">
            <select
              className="select"
              disabled={!loaded || protocols.length === 0}
              value={protocolSource}
              onChange={(e) => setProtocolSource(e.target.value ? Number(e.target.value) : '')}
            >
              <option value="">{NO_COPY}</option>
              {protocols.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </select>
            {loaded && protocols.length === 0 && (
              <div className="hint warn-text">Модулът „Протоколи“ още не е използван — няма от какво да се копира.</div>
            )}
          </Field>
          <div className="muted small">Копие се прави еднократно — после настройките са напълно независими.</div>
        </fieldset>

        <div className="muted small">
          Клиентите на този модул са отделни от тези за приходи, разходи и протоколи. Всичко останало се задава след това от „Настройки“.
        </div>
      </div>
    </Modal>
  );
}

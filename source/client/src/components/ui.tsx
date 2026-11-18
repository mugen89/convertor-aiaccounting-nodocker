import { useEffect, useRef, useState, useSyncExternalStore, type ReactNode, type CSSProperties } from 'react';
import { AlertTriangle, FolderOpen, Info, XCircle, Lock, Unlock, Upload, X } from 'lucide-react';
import { ui } from '@/lib/ui';

// ===== Modal =====

// The open dialogs, in the order they opened. Escape closes only the last
// one: a dialog opened from another (Номенклатура документи from a
// converter's settings) or a confirmation on top of a dialog must not take
// the dialogs under it down with it.
const openModals: number[] = [];
let modalSeq = 0;

export function Modal(props: {
  title: ReactNode;
  sub?: ReactNode;
  icon?: ReactNode;
  onClose?: () => void;
  width?: number | string;
  height?: number | string;
  footer?: ReactNode;
  children: ReactNode;
  flush?: boolean;
  className?: string;
  closeOnBackdrop?: boolean;
}) {
  const { onClose } = props;
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  useEffect(() => {
    const id = ++modalSeq;
    openModals.push(id);
    const h = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || openModals[openModals.length - 1] !== id) return;
      const close = closeRef.current;
      if (!close) return;
      e.stopPropagation();
      close();
    };
    window.addEventListener('keydown', h);
    return () => {
      window.removeEventListener('keydown', h);
      const i = openModals.indexOf(id);
      if (i >= 0) openModals.splice(i, 1);
    };
  }, []);

  const style: CSSProperties = { width: props.width ?? 520 };
  if (props.height) style.height = props.height;

  return (
    <div
      className="modal-backdrop"
      onMouseDown={(e) => {
        if (props.closeOnBackdrop && e.target === e.currentTarget) onClose?.();
      }}
    >
      <div className={`modal ${props.className ?? ''}`} style={style} role="dialog" aria-modal="true">
        <div className="modal-head">
          {props.icon}
          <h2>
            {props.title}
            {props.sub ? <div className="sub">{props.sub}</div> : null}
          </h2>
          {onClose && (
            <button className="btn ghost icon sm" onClick={onClose} title="Затвори (Esc)">
              <X />
            </button>
          )}
        </div>
        <div className={`modal-body ${props.flush ? 'flush' : ''}`}>{props.children}</div>
        {props.footer && <div className="modal-foot">{props.footer}</div>}
      </div>
    </div>
  );
}

// ===== the host for notices / confirmations / prompts / busy / toasts =====

function useUi() {
  return useSyncExternalStore(
    (cb) => ui.subscribe(cb),
    () => ui,
    () => ui,
  );
}

function NoticeIcon({ level }: { level: string }) {
  if (level === 'error') return <XCircle className="notice-icon error" />;
  if (level === 'warning') return <AlertTriangle className="notice-icon warning" />;
  return <Info className="notice-icon info" />;
}

export function UiHost() {
  const [, force] = useState(0);
  useEffect(() => ui.subscribe(() => force((n) => n + 1)), []);
  const head = ui.queue[0];

  return (
    <>
      {head?.kind === 'notice' && (
        <Modal
          className="notice"
          title={head.notice.title || 'Съобщение'}
          icon={<NoticeIcon level={head.notice.level} />}
          onClose={() => ui.settle()}
          width={520}
          footer={
            <>
              <div className="spacer" />
              <AutoFocusButton className="btn primary" onClick={() => ui.settle()}>
                OK
              </AutoFocusButton>
            </>
          }
        >
          {head.notice.text}
        </Modal>
      )}
      {head?.kind === 'confirm' && <ConfirmView key={ui.queue.length} />}
      {head?.kind === 'prompt' && <PromptView key={'p' + ui.queue.length} />}
      {head?.kind === 'files' && <FilePickView key={'f' + ui.queue.length} />}
      {ui.busyCaptions.length > 0 && (
        <div className="busy-backdrop">
          <div className="busy-card">
            <div className="spinner" />
            {ui.busyCaptions[ui.busyCaptions.length - 1]}
          </div>
        </div>
      )}
      {ui.toastItems.length > 0 && (
        <div className="toasts">
          {ui.toastItems.map((t) => (
            <div key={t.id} className={`toast ${t.level === 'warn' ? 'warn' : ''}`}>
              {t.text}
            </div>
          ))}
        </div>
      )}
    </>
  );
}

function AutoFocusButton(props: React.ButtonHTMLAttributes<HTMLButtonElement>) {
  const ref = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    ref.current?.focus();
  }, []);
  return <button ref={ref} {...props} />;
}

function ConfirmView() {
  const head = ui.queue[0];
  if (!head || head.kind !== 'confirm') return null;
  const o = head.options;
  const yes = (
    <AutoFocusIf when={!o.defaultNo} className={`btn ${o.danger ? 'danger-solid' : 'primary'}`} onClick={() => ui.settle(true)}>
      {o.yes ?? 'Да'}
    </AutoFocusIf>
  );
  const no = (
    <AutoFocusIf when={!!o.defaultNo} className="btn" onClick={() => ui.settle(false)}>
      {o.no ?? 'Не'}
    </AutoFocusIf>
  );
  return (
    <Modal
      className="notice"
      title={o.title}
      icon={<NoticeIcon level={o.level ?? (o.danger ? 'warning' : 'info')} />}
      onClose={() => ui.settle(false)}
      width={540}
      footer={
        <>
          <div className="spacer" />
          {yes}
          {no}
        </>
      }
    >
      {o.text}
    </Modal>
  );
}

function AutoFocusIf({ when, ...rest }: { when: boolean } & React.ButtonHTMLAttributes<HTMLButtonElement>) {
  const ref = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (when) ref.current?.focus();
  }, [when]);
  return <button ref={ref} {...rest} />;
}

function PromptView() {
  const head = ui.queue[0];
  const o = head && head.kind === 'prompt' ? head.options : null;
  const [value, setValue] = useState(o?.value ?? '');
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => {
    ref.current?.focus();
    ref.current?.select();
  }, []);
  if (!o) return null;
  return (
    <Modal
      title={o.title}
      onClose={() => ui.settle(null)}
      width={420}
      footer={
        <>
          <div className="spacer" />
          <button className="btn primary" onClick={() => ui.settle(value)}>
            {o.ok ?? 'OK'}
          </button>
          <button className="btn" onClick={() => ui.settle(null)}>
            Отказ
          </button>
        </>
      }
    >
      <div className="field">
        <label>{o.label}</label>
        <input
          ref={ref}
          className="input"
          type={o.password ? 'password' : 'text'}
          value={value}
          maxLength={o.maxLength}
          onChange={(e) => setValue(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') ui.settle(value);
          }}
        />
      </div>
    </Modal>
  );
}

// ===== small controls =====

export function LockToggle(props: { locked: boolean; onChange: (locked: boolean) => void; label?: string; title?: string; sm?: boolean }) {
  return (
    <button
      type="button"
      className={`toggle ${props.locked ? 'lock-closed' : 'lock-open'} ${props.sm ? 'sm' : ''}`}
      onClick={() => props.onChange(!props.locked)}
      title={props.title ?? (props.locked ? 'Заключено — щракнете, за да отключите' : 'Отключено — щракнете, за да заключите')}
    >
      {props.locked ? <Lock /> : <Unlock />}
      {props.label}
    </button>
  );
}

export function Callout({ kind, children, icon }: { kind: 'info' | 'warn' | 'danger' | 'ok'; children: ReactNode; icon?: ReactNode }) {
  const ic = icon ?? (kind === 'warn' || kind === 'danger' ? <AlertTriangle /> : <Info />);
  return (
    <div className={`callout ${kind}`}>
      {ic}
      <div>{children}</div>
    </div>
  );
}

export function Field({ label, hint, children, style }: { label: ReactNode; hint?: ReactNode; children: ReactNode; style?: CSSProperties }) {
  return (
    <div className="field" style={style}>
      <label>{label}</label>
      {children}
      {hint && <div className="hint">{hint}</div>}
    </div>
  );
}

export function Tabs<T extends string>({ tabs, value, onChange }: { tabs: { key: T; label: ReactNode }[]; value: T; onChange: (k: T) => void }) {
  return (
    <div className="tabs">
      {tabs.map((t) => (
        <button key={t.key} className={t.key === value ? 'active' : ''} onClick={() => onChange(t.key)}>
          {t.label}
        </button>
      ))}
    </div>
  );
}

/** File picker as a button; returns the chosen files. */
// Every file the app asks for comes through here: a dialog with a drop zone
// (drag the file from Explorer) and "Избери от компютъра…" for the usual
// chooser. Resolves [] when cancelled.
export function pickFiles(accept: string, multiple = false, title?: string): Promise<File[]> {
  return ui.files({ accept, multiple, title });
}

function acceptedExtensions(accept: string): string[] {
  return accept
    .split(',')
    .map((x) => x.trim().toLowerCase())
    .filter((x) => x.startsWith('.'));
}

function FilePickView() {
  const head = ui.queue[0];
  const [over, setOver] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const depth = useRef(0);
  const zoneRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    zoneRef.current?.focus();
  }, []);
  if (!head || head.kind !== 'files') return null;
  const o = head.options;
  const exts = acceptedExtensions(o.accept);

  const take = (list: FileList | null) => {
    const files = list ? Array.from(list) : [];
    if (files.length === 0) return;
    if (!o.multiple && files.length > 1) {
      setError('Изберете един файл.');
      return;
    }
    const wrong = exts.length ? files.filter((f) => !exts.some((x) => f.name.toLowerCase().endsWith(x))) : [];
    if (wrong.length) {
      setError(`„${wrong[0].name}“ не е от позволените типове (${exts.join(', ')}).`);
      return;
    }
    ui.settle(files);
  };

  const browse = () => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = o.accept;
    input.multiple = !!o.multiple;
    input.style.display = 'none';
    input.onchange = () => {
      const list = input.files;
      input.remove();
      take(list);
    };
    document.body.appendChild(input);
    input.click();
  };

  return (
    <Modal
      title={o.title ?? (o.multiple ? 'Изберете файлове' : 'Изберете файл')}
      onClose={() => ui.settle([])}
      width={560}
      footer={
        <>
          <div className="spacer" />
          <button className="btn" onClick={() => ui.settle([])}>
            Отказ
          </button>
        </>
      }
    >
      <div
        ref={zoneRef}
        tabIndex={0}
        className={`filepick ${over ? 'over' : ''}`}
        onDragEnter={(e) => {
          e.preventDefault();
          depth.current++;
          setOver(true);
        }}
        onDragOver={(e) => {
          e.preventDefault();
          e.dataTransfer.dropEffect = 'copy';
        }}
        onDragLeave={() => {
          depth.current = Math.max(0, depth.current - 1);
          if (depth.current === 0) setOver(false);
        }}
        onDrop={(e) => {
          e.preventDefault();
          depth.current = 0;
          setOver(false);
          setError(null);
          take(e.dataTransfer.files);
        }}
        onKeyDown={(e) => {
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            browse();
          }
        }}
      >
        <Upload className="filepick-ic" />
        <div className="filepick-title">{o.multiple ? 'Пуснете файловете тук' : 'Пуснете файла тук'}</div>
        <div className="filepick-or">или</div>
        <button className="btn primary" data-browse onClick={browse}>
          <FolderOpen /> Избери от компютъра…
        </button>
        {exts.length > 0 && <div className="filepick-hint">Позволени: {exts.join(', ')}</div>}
      </div>
      {error && (
        <div className="callout danger" style={{ marginTop: 10 }}>
          {error}
        </div>
      )}
    </Modal>
  );
}

export function useUiStore() {
  return useUi();
}

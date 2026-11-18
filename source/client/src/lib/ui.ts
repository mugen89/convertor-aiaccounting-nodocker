// Modal UI services — the web counterparts of MessageBox.Show, the Yes/No
// confirmations (default No on destructive actions) and the small text
// prompts the desktop built on the fly. Callers await them like the desktop
// awaited a modal box; UiHost renders whatever is pending.

export interface Notice {
  level: 'info' | 'warning' | 'error';
  title: string;
  text: string;
}

export interface ConfirmOptions {
  title: string;
  text: string;
  yes?: string;
  no?: string;
  danger?: boolean;
  /** Default button — destructive confirmations default to "No", as on the desktop. */
  defaultNo?: boolean;
  level?: 'info' | 'warning' | 'error';
}

export interface PromptOptions {
  title: string;
  label: string;
  value?: string;
  password?: boolean;
  ok?: string;
  maxLength?: number;
}

export interface FilePickOptions {
  /** The <input accept> list, e.g. ".xls,.xlsx". */
  accept: string;
  multiple?: boolean;
  title?: string;
}

type Pending =
  | { kind: 'notice'; notice: Notice; resolve: () => void }
  | { kind: 'confirm'; options: ConfirmOptions; resolve: (v: boolean) => void }
  | { kind: 'prompt'; options: PromptOptions; resolve: (v: string | null) => void }
  | { kind: 'files'; options: FilePickOptions; resolve: (v: File[]) => void };

type Listener = () => void;

class UiStore {
  queue: Pending[] = [];
  busyCaptions: string[] = [];
  toastItems: { id: number; text: string; level: 'info' | 'ok' | 'warn' }[] = [];
  private listeners = new Set<Listener>();
  private toastSeq = 1;

  subscribe(l: Listener): () => void {
    this.listeners.add(l);
    return () => {
      this.listeners.delete(l);
    };
  }

  private emit() {
    for (const l of this.listeners) l();
  }

  notice(n: Notice): Promise<void> {
    return new Promise((resolve) => {
      this.queue = [...this.queue, { kind: 'notice', notice: n, resolve }];
      this.emit();
    });
  }

  info(title: string, text: string) {
    return this.notice({ level: 'info', title, text });
  }

  warn(title: string, text: string) {
    return this.notice({ level: 'warning', title, text });
  }

  confirm(options: ConfirmOptions): Promise<boolean> {
    return new Promise((resolve) => {
      this.queue = [...this.queue, { kind: 'confirm', options, resolve }];
      this.emit();
    });
  }

  prompt(options: PromptOptions): Promise<string | null> {
    return new Promise((resolve) => {
      this.queue = [...this.queue, { kind: 'prompt', options, resolve }];
      this.emit();
    });
  }

  /** The file chooser: a drop zone plus "browse"; [] when cancelled. */
  files(options: FilePickOptions): Promise<File[]> {
    return new Promise((resolve) => {
      this.queue = [...this.queue, { kind: 'files', options, resolve }];
      this.emit();
    });
  }

  /** Resolve the head of the queue. */
  settle(value?: unknown) {
    const head = this.queue[0];
    if (!head) return;
    this.queue = this.queue.slice(1);
    this.emit();
    if (head.kind === 'notice') head.resolve();
    else if (head.kind === 'confirm') head.resolve(Boolean(value));
    else if (head.kind === 'files') head.resolve((value as File[]) ?? []);
    else head.resolve((value as string | null) ?? null);
  }

  busy(caption: string): () => void {
    this.busyCaptions = [...this.busyCaptions, caption];
    this.emit();
    let done = false;
    return () => {
      if (done) return;
      done = true;
      const i = this.busyCaptions.indexOf(caption);
      if (i >= 0) this.busyCaptions = [...this.busyCaptions.slice(0, i), ...this.busyCaptions.slice(i + 1)];
      this.emit();
    };
  }

  toast(text: string, level: 'info' | 'ok' | 'warn' = 'ok') {
    const id = this.toastSeq++;
    this.toastItems = [...this.toastItems, { id, text, level }];
    this.emit();
    setTimeout(() => {
      this.toastItems = this.toastItems.filter((t) => t.id !== id);
      this.emit();
    }, 3600);
  }
}

export const ui = new UiStore();

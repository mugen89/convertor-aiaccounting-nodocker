// Numbers the way the standalone app prints them: .NET "N2" / "N0" with the
// bg-BG culture — a no-break space between thousands (every 3 digits, also for
// 4-digit numbers, unlike Intl's bg grouping), a decimal comma, "-" before a
// negative number. Fmt.Signed adds "+" to a positive one.

const GROUP = ' ';

function group(intPart: string): string {
  let out = '';
  for (let i = 0; i < intPart.length; i++) {
    if (i > 0 && (intPart.length - i) % 3 === 0) out += GROUP;
    out += intPart[i];
  }
  return out;
}

function fixed(v: number, decimals: number): string {
  const neg = v < 0;
  const s = Math.abs(v).toFixed(decimals);
  const [i, f] = s.split('.');
  const body = group(i) + (f !== undefined ? ',' + f : '');
  // "-0,00" would only come from a rounding of a tiny negative amount
  return neg && /[1-9]/.test(s) ? '-' + body : body;
}

/** Fmt.Money — "N2". */
export function money(v: number | null | undefined): string {
  return v === null || v === undefined ? '' : fixed(v, 2);
}

/** Fmt.Signed */
export function signed(v: number): string {
  return (v > 0 ? '+' : '') + fixed(v, 2);
}

/** Fmt.Count — "N0". */
export function count(v: number | null | undefined): string {
  return v === null || v === undefined ? '' : fixed(v, 0);
}

/** A tolerance as the NumericUpDown showed it: 2 decimals, decimal comma. */
export function tolerance(v: number): string {
  return v.toFixed(2).replace('.', ',');
}

export function parseTolerance(s: string): number | null {
  const t = s.trim().replace(/\s/g, '').replace(',', '.');
  if (t === '') return 0;
  const n = Number(t);
  return Number.isFinite(n) ? n : null;
}

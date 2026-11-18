import { useEffect, useMemo, useRef, useState } from 'react';

export interface DayPoint {
  day: string; // yyyy-MM-dd
  logins: number;
  imports: number;
  outputs: number;
  denied: number;
  users: number;
  /** visitors without an account (AI Accounting lanes) */
  guests?: number;
}

// Imports and generated files per day, stacked — the admin's "is the tool
// being used" picture. Two series (validated pair, see the dataviz checks):
// blue = imports, green = generated files. Hovering a day shows its numbers.
const SERIES = [
  { key: 'imports' as const, label: 'Импорти', color: '#1b67a8' },
  { key: 'outputs' as const, label: 'Генерирани файлове', color: '#2e9b6a' },
];

const H = 190;
const PAD_L = 34;
const PAD_R = 8;
const PAD_T = 10;
const PAD_B = 26;

export function ActivityChart({ days }: { days: DayPoint[] }) {
  const [hover, setHover] = useState<number | null>(null);
  const [showTable, setShowTable] = useState(false);
  // drawn at the container's real width, so axis text stays at its CSS size
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(760);
  useEffect(() => {
    const el = box.current;
    if (!el) return;
    const ro = new ResizeObserver(() => setWidth(Math.max(320, Math.round(el.clientWidth))));
    ro.observe(el);
    return () => ro.disconnect();
  }, [showTable]);
  const plotW = width - PAD_L - PAD_R;
  const plotH = H - PAD_T - PAD_B;

  const max = useMemo(() => Math.max(1, ...days.map((d) => d.imports + d.outputs)), [days]);
  const step = niceStep(max);
  const top = Math.ceil(max / step) * step;
  const ticks: number[] = [];
  for (let v = 0; v <= top; v += step) ticks.push(v);

  const slot = plotW / Math.max(1, days.length);
  const barW = Math.max(4, Math.min(18, slot - 4));
  const y = (v: number) => PAD_T + plotH - (v / top) * plotH;

  const label = (iso: string) => iso.slice(8, 10) + '.' + iso.slice(5, 7);
  const h = hover != null ? days[hover] : null;

  return (
    <div className="chart">
      <div className="chart-legend">
        {SERIES.map((s) => (
          <span key={s.key}>
            <i style={{ background: s.color }} /> {s.label}
          </span>
        ))}
        <button className="linklike chart-toggle" onClick={() => setShowTable((t) => !t)}>
          {showTable ? 'Покажи графиката' : 'Покажи като таблица'}
        </button>
      </div>

      {!showTable ? (
        <div className="chart-plot" ref={box}>
          <svg viewBox={`0 0 ${width} ${H}`} role="img" aria-label="Импорти и генерирани файлове по дни, последните 30 дни">
            {ticks.map((t) => (
              <g key={t}>
                <line x1={PAD_L} x2={width - PAD_R} y1={y(t)} y2={y(t)} className="chart-grid" />
                <text x={PAD_L - 6} y={y(t) + 3.5} className="chart-axis" textAnchor="end">
                  {t}
                </text>
              </g>
            ))}
            {days.map((d, i) => {
              const cx = PAD_L + slot * i + slot / 2;
              const x = cx - barW / 2;
              let base = y(0);
              const segs = SERIES.map((s) => {
                const v = d[s.key];
                const hgt = v > 0 ? Math.max(2, (v / top) * plotH) : 0;
                const seg = { s, v, y: base - hgt, h: hgt };
                base -= hgt;
                return seg;
              }).filter((g) => g.h > 0);
              return (
                <g key={d.day}>
                  {segs.map((g, j) => {
                    const last = j === segs.length - 1;
                    // 2px surface gap between stacked segments; 4px rounded top on the data end
                    const gap = j > 0 ? 2 : 0;
                    const hh = Math.max(1, g.h - gap);
                    return last ? (
                      <path key={g.s.key} d={roundedTop(x, g.y, barW, hh, Math.min(4, barW / 2, hh))} fill={g.s.color} />
                    ) : (
                      <rect key={g.s.key} x={x} y={g.y + gap} width={barW} height={hh} fill={g.s.color} />
                    );
                  })}
                  {(i % 5 === 0 || i === days.length - 1) && (
                    <text x={cx} y={H - 8} className="chart-axis" textAnchor="middle">
                      {label(d.day)}
                    </text>
                  )}
                  {/* hit target: the whole column, wider than the bar */}
                  <rect
                    x={PAD_L + slot * i}
                    y={PAD_T}
                    width={slot}
                    height={plotH}
                    fill={hover === i ? 'var(--row-hover)' : 'transparent'}
                    onMouseEnter={() => setHover(i)}
                    onMouseLeave={() => setHover(null)}
                  />
                </g>
              );
            })}
            <line x1={PAD_L} x2={width - PAD_R} y1={y(0)} y2={y(0)} className="chart-baseline" />
          </svg>
          {h && hover != null && (
            <div className="chart-tip" style={{ left: `${((PAD_L + slot * hover + slot / 2) / width) * 100}%` }}>
              <b>{label(h.day) + '.' + h.day.slice(0, 4)}</b>
              {SERIES.map((s) => (
                <div key={s.key}>
                  <i style={{ background: s.color }} /> {s.label}: <b>{h[s.key]}</b>
                </div>
              ))}
              <div className="muted">Входове: {h.logins} · потребители: {h.users}{h.denied ? ' · отказани: ' + h.denied : ''}</div>
            </div>
          )}
        </div>
      ) : (
        <div className="table-wrap" style={{ maxHeight: 240 }}>
          <table className="simple">
            <thead>
              <tr>
                <th>Ден</th>
                <th className="num">Импорти</th>
                <th className="num">Файлове</th>
                <th className="num">Входове</th>
                <th className="num">Отказани</th>
                <th className="num">Потребители</th>
              </tr>
            </thead>
            <tbody>
              {[...days].reverse().map((d) => (
                <tr key={d.day}>
                  <td>{label(d.day) + '.' + d.day.slice(0, 4)}</td>
                  <td className="num">{d.imports}</td>
                  <td className="num">{d.outputs}</td>
                  <td className="num">{d.logins}</td>
                  <td className="num">{d.denied}</td>
                  <td className="num">{d.users}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function niceStep(max: number): number {
  const raw = max / 4;
  const pow = Math.pow(10, Math.floor(Math.log10(Math.max(1, raw))));
  for (const m of [1, 2, 5, 10]) if (m * pow >= raw) return Math.max(1, m * pow);
  return 10 * pow;
}

function roundedTop(x: number, y: number, w: number, h: number, r: number): string {
  return `M${x},${y + h} L${x},${y + r} Q${x},${y} ${x + r},${y} L${x + w - r},${y} Q${x + w},${y} ${x + w},${y + r} L${x + w},${y + h} Z`;
}

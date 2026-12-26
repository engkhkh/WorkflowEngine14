// Prayer times (the "PrayTimes" astronomical algorithm): a port of the portal's prayer-times.ts, so every client shows the same minutes.
import spec from './data/muslim.json';

export const SPEC: any = spec;
export const PRAYERS: string[] = SPEC.prayers;
const R = Math.PI / 180;
const sin = (d: number) => Math.sin(d * R), cos = (d: number) => Math.cos(d * R), tan = (d: number) => Math.tan(d * R);
const arcsin = (x: number) => (x >= -1 && x <= 1 ? Math.asin(x) / R : NaN);
const arccos = (x: number) => (x >= -1 && x <= 1 ? Math.acos(x) / R : NaN);
const arctan2 = (y: number, x: number) => Math.atan2(y, x) / R;
const arccot = (x: number) => Math.atan(1 / x) / R;
const fixAngle = (a: number) => a - 360 * Math.floor(a / 360);
const fixHour = (a: number) => (Number.isNaN(a) ? NaN : a - 24 * Math.floor(a / 24));

export interface Place { lat: number; lng: number; elevation?: number }
export interface Opts { method?: string; hanafi?: boolean; highLat?: string; adjust?: Record<string, number> }

export const method = (id?: string) => SPEC.methods.find((m: any) => m.id === id) ?? SPEC.methods[0];
export const defaultMethod = (cc?: string) => SPEC.defaultMethod[(cc ?? '').toUpperCase()] ?? 'mwl';
export const defaultHanafi = (cc?: string) => SPEC.hanafi.includes((cc ?? '').toUpperCase());

const julian = (y: number, m: number, d: number) => {
  if (m <= 2) { y -= 1; m += 12; }
  const a = Math.floor(y / 100), b = 2 - a + Math.floor(a / 4);
  return Math.floor(365.25 * (y + 4716)) + Math.floor(30.6001 * (m + 1)) + d + b - 1524.5;
};
const sun = (jd: number): [number, number] => {
  const dd = jd - 2451545.0, g = fixAngle(357.529 + 0.98560028 * dd), q = fixAngle(280.459 + 0.98564736 * dd);
  const L = fixAngle(q + 1.915 * sin(g) + 0.020 * sin(2 * g)), e = 23.439 - 0.00000036 * dd;
  const ra = arctan2(cos(e) * sin(L), cos(L)) / 15;
  return [arcsin(sin(e) * sin(L)), q / 15 - fixHour(ra)];
};

/** Local hour of day (fractional) for each prayer, for the given civil date; tz = UTC offset in hours. */
export function computeHours(year: number, month: number, day: number, place: Place, tz: number, o: Opts): Record<string, number> {
  const m = method(o.method), lat = place.lat, lng = place.lng, elev = place.elevation ?? 0;
  const jd = julian(year, month, day) - lng / (15 * 24);
  const midDay = (t: number) => fixHour(12 - sun(jd + t)[1]);
  const angleTime = (angle: number, t: number, ccw: boolean, la = lat) => {
    const decl = sun(jd + t)[0];
    const v = (-sin(angle) - sin(decl) * sin(la)) / (cos(decl) * cos(la));
    return midDay(t) + (arccos(v) / 15) * (ccw ? -1 : 1);
  };
  const asrTime = (factor: number, t: number) => { const decl = sun(jd + t)[0]; return angleTime(-arccot(factor + tan(Math.abs(lat - decl))), t, false); };
  const riseSet = 0.0347 * Math.sqrt(Math.max(0, elev)) + 0.833;
  const raw = (la: number) => {
    const mg = m.maghrib, ish = m.isha;
    return {
      fajr: angleTime(m.fajr, 5 / 24, true, la), sunrise: angleTime(riseSet, 6 / 24, true, la), dhuhr: midDay(12 / 24),
      asr: asrTime(o.hanafi ? 2 : 1, 13 / 24), sunset: angleTime(riseSet, 18 / 24, false, la),
      maghrib: typeof mg === 'number' ? angleTime(mg, 18 / 24, false, la) : NaN, isha: typeof ish === 'number' ? angleTime(ish, 18 / 24, false, la) : NaN,
    };
  };
  let t = raw(lat);
  if (Number.isNaN(t.sunrise) || Number.isNaN(t.sunset)) {
    const c = raw((lat >= 0 ? 1 : -1) * 48.6);
    c.dhuhr = t.dhuhr; c.asr = Number.isNaN(t.asr) ? c.asr : t.asr; t = c;
  }
  const mg = m.maghrib, ish = m.isha;
  const maghrib = typeof mg === 'object' && mg ? t.sunset + mg.min / 60 : typeof mg === 'number' ? t.maghrib : t.sunset;
  let fajr = t.fajr;
  let isha = typeof ish === 'object' && ish ? maghrib + ish.min / 60 : t.isha;
  if (Math.abs(lat) > 48) {
    const night = fixHour(t.sunrise - t.sunset), hl = o.highLat || 'angle';
    const portion = (a: number) => (hl === 'middle' ? night / 2 : hl === 'seventh' ? night / 7 : (a / 60) * night);
    const fl = portion(m.fajr);
    if (Number.isNaN(fajr) || fixHour(t.sunrise - fajr) > fl) fajr = t.sunrise - fl;
    if (typeof ish === 'number') { const il = portion(ish); if (Number.isNaN(isha) || fixHour(isha - t.sunset) > il) isha = t.sunset + il; }
  }
  const shift = tz - lng / 15;
  const out: Record<string, number> = { fajr, sunrise: t.sunrise, dhuhr: t.dhuhr, asr: t.asr, maghrib, isha };
  const out2: Record<string, number> = {};
  PRAYERS.forEach(p => { out2[p] = out[p] + shift + ((o.adjust ?? {})[p] ?? 0) / 60; });
  return out2;
}

/** UTC offset (hours) of an IANA zone at an instant. */
export function tzOffsetHours(tzName: string, atMs: number): number {
  try {
    const parts = new Intl.DateTimeFormat('en-US', { timeZone: tzName, hourCycle: 'h23', year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', second: 'numeric' }).formatToParts(new Date(atMs));
    const g = (k: string) => Number(parts.find(p => p.type === k)?.value);
    const asUtc = Date.UTC(g('year'), g('month') - 1, g('day'), g('hour'), g('minute'), g('second'));
    return Math.round((asUtc - Math.floor(atMs / 1000) * 1000) / 60000) / 60;
  } catch { return 0; }
}

export function civilDate(atMs: number, tzName: string): [number, number, number] {
  const off = tzOffsetHours(tzName, atMs), d = new Date(atMs + off * 3600000);
  return [d.getUTCFullYear(), d.getUTCMonth() + 1, d.getUTCDate()];
}

export function prayerDay(y: number, m: number, d: number, place: Place, tzName: string, o: Opts) {
  const noon = Date.UTC(y, m - 1, d, 12);
  const tz = tzOffsetHours(tzName, noon - tzOffsetHours(tzName, noon) * 3600000);
  const hours = computeHours(y, m, d, place, tz, o);
  const base = Date.UTC(y, m - 1, d);
  const at: Record<string, number | null> = {};
  PRAYERS.forEach(p => { at[p] = Number.isNaN(hours[p]) ? null : base + Math.round((hours[p] - tz) * 3600) * 1000; });
  return { tz, at, hours };
}

export function nextPrayer(nowMs: number, place: Place, tzName: string, o: Opts): [string, number] {
  const [y, m, d] = civilDate(nowMs, tzName);
  for (let k = 0; k < 3; k++) {
    const dt = new Date(Date.UTC(y, m - 1, d + k));
    const t = prayerDay(dt.getUTCFullYear(), dt.getUTCMonth() + 1, dt.getUTCDate(), place, tzName, o);
    for (const p of PRAYERS) { const a = t.at[p]; if (a && a > nowMs) return [p, a]; }
  }
  return ['fajr', nowMs];
}

/** Qibla bearing (degrees from north) and distance to the Kaaba (km). */
export function qibla(lat: number, lng: number): [number, number] {
  const kl = 21.422487, kg = 39.826206, dl = (kg - lng) * R;
  const y = Math.sin(dl), x = Math.cos(lat * R) * Math.tan(kl * R) - Math.sin(lat * R) * Math.cos(dl);
  const a = Math.sin((kl - lat) * R / 2) ** 2 + Math.cos(lat * R) * Math.cos(kl * R) * Math.sin(dl / 2) ** 2;
  return [(Math.atan2(y, x) / R + 360) % 360, 12742 * Math.asin(Math.sqrt(a))];
}

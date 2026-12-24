/* Alaga demo: helpers shared by every screen. Everything here is made up; nothing is sent anywhere. */
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const nl = s => esc(s).replace(/\n/g, '<br>');
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const WEEK = [1, 2, 3, 4, 5];

/* Dates are 'YYYY-MM-DD'; a moment is minutes counted from 1970 in the centre's own local time. */
const du = s => {
  const [y, m, d] = s.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d));
};
const isoOf = d => d.toISOString().slice(0, 10);
const addDays = (s, n) => {
  const d = du(s);
  d.setUTCDate(d.getUTCDate() + n);
  return isoOf(d);
};
const addMonths = (s, n) => {
  const d = du(s),
    day = d.getUTCDate();
  d.setUTCDate(1);
  d.setUTCMonth(d.getUTCMonth() + n);
  const last = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 0)).getUTCDate();
  d.setUTCDate(Math.min(day, last));
  return isoOf(d);
};
const dow = s => du(s).getUTCDay();
/* Alberta's general holidays, from before the days the demo shows until well after them. PublicDemoTests compares them
   with the app's (src/Alaga.Web/Safety/AlbertaWorkingDays.cs). */
const HOLIDAYS = [
  ...['2026-09-07', '2026-10-12', '2026-11-11', '2026-12-25'],
  ...['2027-01-01', '2027-02-15', '2027-03-26', '2027-05-24', '2027-07-01', '2027-09-06', '2027-10-11', '2027-11-11', '2027-12-25'],
];
const isOpen = s => dow(s) > 0 && dow(s) < 6 && !HOLIDAYS.includes(s);
const openDay = (s, dir) => {
  let d = addDays(s, dir);
  while (!isOpen(d)) d = addDays(d, dir);
  return d;
};
const monday = s => addDays(s, -((dow(s) + 6) % 7));
const monthOf = s => s.slice(0, 7);
const monthEnd = ym => addDays(addMonths(ym + '-01', 1), -1);
const daysBetween = (a, b) => Math.round((du(b) - du(a)) / 864e5);
const stamp = (day, mins) => du(day) / 6e4 + mins;
const dayOf = at => isoOf(new Date(Math.floor(at / 1440) * 864e5));
const minsOf = at => ((at % 1440) + 1440) % 1440;
const D = {
  // the words the app uses for dates
  day: s => `${DAYS[dow(s)]}, ${MONTHS[du(s).getUTCMonth()]} ${du(s).getUTCDate()}`,
  dayYear: s => `${D.day(s)}, ${du(s).getUTCFullYear()}`,
  date: s => `${MONTHS[du(s).getUTCMonth()]} ${du(s).getUTCDate()}, ${du(s).getUTCFullYear()}`,
  short: s => `${MONTHS[du(s).getUTCMonth()].slice(0, 3)} ${du(s).getUTCDate()}`,
  shortYear: s => `${D.short(s)}, ${du(s).getUTCFullYear()}`,
  month: ym => `${MONTHS[+ym.slice(5, 7) - 1]} ${ym.slice(0, 4)}`,
  time: m => {
    m = ((Math.round(m) % 1440) + 1440) % 1440;
    const h = Math.floor(m / 60),
      mm = String(m % 60).padStart(2, '0');
    return `${h % 12 || 12}:${mm} ${h < 12 ? 'AM' : 'PM'}`;
  },
  at: a => `${D.date(dayOf(a))} at ${D.time(minsOf(a))}`,
  brief: a => `${D.short(dayOf(a))}, ${D.time(minsOf(a))}`,
};
const hhmm = m => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
const toMins = s => {
  const p = String(s || '').split(':');
  return p.length > 1 ? +p[0] * 60 + +p[1] : NaN;
};
const span = mins => {
  const h = Math.floor(mins / 60),
    m = Math.round(mins % 60);
  return h && m ? `${h} h ${m} min` : h ? `${h} h` : `${m} min`;
};
const money = n =>
  (n < 0 ? '-' : '') +
  '$' +
  Math.abs(n)
    .toFixed(2)
    .replace(/\B(?=(\d{3})+(?!\d))/g, ',');
const n1 = (n, one, many) => `${n} ${n === 1 ? one : (many ?? one + 's')}`;
const listOf = a => (a.length < 2 ? a.join('') : a.slice(0, -1).join(', ') + ' and ' + a[a.length - 1]);
const cap = s => (s ? s[0].toUpperCase() + s.slice(1) : s);
const initials = name =>
  name
    .split(/\s+/)
    .map(w => w[0])
    .filter((_, i, a) => i === 0 || i === a.length - 1)
    .join('')
    .toUpperCase();
const firstName = name => name.split(' ')[0];
const ordinal = n => n + (n % 100 >= 11 && n % 100 <= 13 ? 'th' : { 1: 'st', 2: 'nd', 3: 'rd' }[n % 10] || 'th');
/* The same made-up small differences every time, so a page doesn't change when it is drawn again. */
const wobble = (...keys) => {
  let h = 2166136261;
  for (const c of keys.join('|')) {
    h ^= c.charCodeAt(0);
    h = Math.imul(h, 16777619);
  }
  return ((h >>> 0) % 1000) / 1000;
};

const PATHS = {
  alert: '<path d="M12 3.5 22 20.5H2L12 3.5Z"/><path d="M12 10v4.5M12 17.6v.1"/>',
  stop: '<circle cx="12" cy="12" r="9"/><path d="m5.8 5.8 12.4 12.4"/>',
  mail: '<rect x="3" y="5" width="18" height="14" rx="2.5"/><path d="m4 7.5 8 6 8-6"/>',
  heart: '<path d="M12 20s-7.5-4.6-9-9.3C2 7.3 4.3 4.5 7.3 4.500c2 0 3.7 1.1 4.7 2.8 1-1.7 2.7-2.8 4.7-2.8 3 0 5.3 2.8 4.3 6.200C19.5 15.4 12 20 12 20Z"/>',
  lock: '<rect x="5" y="10.5" width="14" height="10" rx="2.5"/><path d="M8 10.500V7.500a4 4 0 0 1 8 0v3"/>',
  clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5.300l3.5 2"/>',
  play: '<path d="M8 5.500v13l11-6.5-11-6.500Z" fill="currentColor"/>',
  pause: '<path d="M8.5 5.500v13M15.5 5.500v13" stroke-width="3"/>',
  back: '<path d="M14.5 5.5 8 12l6.5 6.5"/>',
  next: '<path d="M9.5 5.5 16 12l-6.5 6.5"/>',
  down: '<path d="m5.5 9 6.5 6.500L18.5 9"/>',
  check: '<path d="m5 12.5 4.5 4.500L19 7.5"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
  redo: '<path d="M19.5 12a7.5 7.5 0 1 1-2.3-5.4"/><path d="M19.8 3.800v4.400h-4.4"/>',
  camera: '<rect x="3" y="7" width="18" height="12.5" rx="2.5"/><path d="M8.5 7l1.3-2.500h4.400L15.5 7"/><circle cx="12" cy="13" r="3.3"/>',
  laptop: '<rect x="4.5" y="5" width="15" height="10.5" rx="1.8"/><path d="M2.5 19h19"/>',
  tablet: '<rect x="3" y="5" width="18" height="14" rx="2.5"/><path d="M12 16.500v.1"/>',
  phone: '<rect x="7" y="2.5" width="10" height="19" rx="2.5"/><path d="M12 18.500v.1"/>',
  home: '<path d="M4 11.5 12 4.500l8 7V20H4v-8.500Z"/>',
  moon: '<path d="M19.5 14.500A8 8 0 0 1 9.5 4.500a8 8 0 1 0 10 10Z"/>',
  pill: '<rect x="3" y="8.5" width="18" height="7" rx="3.5"/><path d="M12 8.500v7"/>',
  note: '<path d="M6 3.500h8.500L19 8v12.500H6V3.500Z"/><path d="M9 12h7M9 15.500h7"/>',
  phonecall:
    '<path d="M5 4.500h3.500l1.8 4.5-2.3 1.500a12 12 0 0 0 5.5 5.500l1.5-2.3 4.5 1.800V19a1.5 1.5 0 0 1-1.5 1.500A15.5 15.5 0 0 1 3.5 6 1.5 1.5 0 0 1 5 4.500Z"/>',
  split: '<rect x="3" y="5" width="8" height="14" rx="1.8"/><rect x="14" y="7" width="7" height="12" rx="1.8"/>',
  arrow: '<path d="M5 12h13.500M13 6.500l5.5 5.5-5.5 5.5"/>',
  spark: '<path d="M12 4v4M12 16v4M4 12h4M16 12h4M6.5 6.5 9 9M15 15l2.5 2.500M17.5 6.5 15 9M9 15l-2.5 2.5"/>',
};
const icon = (name, size = 20, label) =>
  `<svg class="ic" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" ${label ? `role="img" aria-label="${esc(label)}"` : 'aria-hidden="true"'}>${PATHS[name]}</svg>`;

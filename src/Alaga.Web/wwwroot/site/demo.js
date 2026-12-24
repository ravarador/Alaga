/* Written by site/build.py from site/demo: change it there. */
(() => {
'use strict';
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
const isOpen = s => dow(s) > 0 && dow(s) < 6 && !P.holidays.includes(s);
const openDay = (s, dir) => {
  let d = addDays(s, dir);
  while (!isOpen(d)) d = addDays(d, dir);
  return d;
};
const firstOpen = s => (isOpen(s) ? s : openDay(s, 1));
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
  monthDay: s => `${MONTHS[du(s).getUTCMonth()]} ${du(s).getUTCDate()}`,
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

/* The demo can show two made-up organisations, one for each province whose rules Alaga knows: alberta.js and ontario.js
   say who is there, what their day is like and which rules they go by. P is the one on the screen. Every screen reads it,
   so what only one of them has is asked of it. */
const PLACES = {};
let P;
const inOntario = () => P.id === 'ontario';

/* What both kitchens serve, and both classrooms write down. */
const LUNCHES = [
  'Beef barley soup and a bun',
  'Pasta with lentil sauce',
  'Chicken and vegetable stew',
  'Bean and cheese quesadillas',
  'Vegetable pizza with fruit',
];
const BREAKFASTS = ['Oatmeal with berries', 'Scrambled eggs and toast', 'Yogurt with peaches', 'Banana pancakes', 'Toast with jam'];
const SNACKS = [
  ['Apple slices', 'Cheese and crackers'],
  ['Orange wedges', 'Hummus and pita'],
  ['Carrot sticks and dip', 'Banana bread'],
  ['Pear slices', 'Rice cakes and fruit'],
  ['Blueberry muffins', 'Cucumber and dip'],
];
const EATEN = ['None', 'A little', 'Half', 'Most', 'All'];
const MEALS = ['Breakfast', 'Morning snack', 'Lunch', 'Afternoon snack', 'Dinner'];
const OPENS = 420,
  CLOSES = 1080;

/* The centre in Calgary: who is there, what its day is like, and Alberta's rules. Nobody here is real: phone numbers are
   555 numbers, emails end in example.com. */
const ALTA_REG = 'Alta. Reg. 143/2008, Schedule 1';
const ALTA_GROUPS = {
  // Alberta's age groups: Alta. Reg. 143/2008, Schedule 1, ss. 27 to 27.1
  inf: { name: 'Infants 12 to under 19 months', n: 4, rest: 8, max: 8, of: 3, from: 12, to: 19, care: 'Daycare' },
  tod: { name: '19 months to under 3 years', n: 6, rest: 12, max: 12, of: 3, from: 19, to: 36, care: 'Daycare' },
  pre: { name: '3 to under 4 years', n: 8, rest: 16, max: 16, of: 3, from: 36, to: 48, care: 'Daycare' },
  kin: { name: '4 years and older', n: 10, rest: 20, max: 20, of: 3, from: 48, to: 84, care: 'Daycare' },
  osc: { name: 'Out-of-school care', n: 15, rest: 0, max: 30, of: 4, from: 48, to: 156, care: 'Out-of-school care' },
};
/* Alberta's general holidays, from before the days the demo shows until well after them. PublicDemoTests compares them
   with the app's (src/Alaga.Web/Safety/AlbertaWorkingDays.cs). */
const ALTA_HOLIDAYS = [
  ...['2026-09-07', '2026-10-12', '2026-11-11', '2026-12-25'],
  ...['2027-01-01', '2027-02-15', '2027-03-26', '2027-05-24', '2027-07-01', '2027-09-06', '2027-10-11', '2027-11-11', '2027-12-25'],
];
const ALTA_CENTRES = {
  cal: { id: 'cal', name: 'Prairie Sky Calgary', address: '100 Example Street SW, Calgary', phone: '403-555-0190' },
  air: { id: 'air', name: 'Prairie Sky Airdrie', address: '22 Sample Avenue NE, Airdrie', phone: '403-555-0290' },
  coc: { id: 'coc', name: 'Prairie Sky Cochrane', address: '8 Placeholder Way, Cochrane', phone: '403-555-0390' },
};
const ALTA_ROOMS = [
  // id, centre, name, group, capacity, rest start and minutes, sleep check minutes
  ['bears', 'cal', 'Bears', 'pre', 16, [780, 90], 0],
  ['cubs', 'cal', 'Cubs', 'inf', 8, null, 15],
  ['foxes', 'cal', 'Foxes', 'tod', 12, [750, 120], 0],
  ['club', 'cal', 'Homework Club', 'osc', 15, null, 0],
  ['owls', 'cal', 'Owls', 'kin', 20, null, 0],
  ['herons', 'air', 'Herons', 'tod', 12, [750, 120], 0],
  ['moose', 'air', 'Moose Den', 'pre', 16, [780, 90], 0],
  ['otters', 'air', 'Otters', 'inf', 8, null, 15],
  ['eagles', 'coc', 'Eagles', 'kin', 20, null, 0],
  ['kestrels', 'coc', 'Kestrels', 'pre', 16, [780, 90], 0],
  ['sparrows', 'coc', 'Sparrows', 'tod', 12, [750, 120], 0],
];
/* n, first, last, age in months, room, arrives, leaves, mother, emergency contact, relationship */
const ALTA_KIDS = `1|Wren|Halliday|14|cubs|8:05|16:20|Nora Halliday|Paul Halliday|Grandfather
2|Idris|Farah|15|cubs|8:15|16:00|Amina Farah|Yusuf Farah|Uncle
3|Juniper|Cole|17|cubs|8:45|16:15|Dana Cole|Megan Cole|Aunt
4|Poppy|Lindgren|22|foxes|8:00|16:30|Sara Lindgren|Ingrid Lindgren|Grandmother
5|Mateus|Oliveira|24|foxes|7:10|15:20|Paula Oliveira|Rui Oliveira|Uncle
6|Anika|Bhatt|25|foxes|7:40|16:10|Ritu Bhatt|Sanjay Bhatt|Grandfather
7|Theo|Blackwood|27|foxes|8:15|17:00|Hazel Blackwood|Joan Ferris|Aunt
8|Saoirse|Quinn|29|foxes|7:25|16:00|Maeve Quinn|Declan Quinn|Grandfather
9|Kofi|Asante|31|foxes|8:30|17:20|Efua Asante|Kwame Asante|Uncle
10|Elsie|Novak|33|foxes|9:10|17:10|Hana Novak|Jan Novak|Grandfather
11|Rowan|Fletcher|38|bears|8:10|16:15|Kate Fletcher|Tom Fletcher|Uncle
12|Layla|Hassan|40|bears|8:20|16:10|Mona Hassan|Karim Hassan|Uncle
13|Diego|Ramos|42|bears|8:30|15:30|Lucia Ramos|Pablo Ramos|Grandfather
14|Nina|Volkov|44|bears|8:05|16:20|Irina Volkov|Anton Volkov|Grandfather
15|Jasper|Lavoie|45|bears|8:40|16:00|Renee Lavoie|Marc Lavoie|Uncle
16|Mei|Tanaka|50|owls|8:40|16:45|Yuki Tanaka|Kenta Tanaka|Grandfather
17|Oscar|Grant|53|owls|8:40|16:50|Leah Grant|Peter Grant|Grandfather
18|Fatima|Siddiqui|55|owls|9:00|16:40|Sana Siddiqui||
19|Hugo|Bergeron|57|owls|8:50|16:30|Claire Bergeron|Luc Bergeron|Grandfather
20|Ruby|McAllister|60|owls|9:05|16:50|Jean McAllister|Iris McAllister|Grandmother
21|Aiden|Murray|75|club|15:15|17:20|Beth Murray|Colin Murray|Uncle
22|Zainab|Osman|84|club|15:20|17:30|Hodan Osman|Ali Osman|Uncle
23|Lukas|Weber|92|club|15:20|17:00|Anna Weber|Jonas Weber|Uncle
24|Chiara|Conti|101|club|15:25|17:40|Elisa Conti|Marco Conti|Grandfather
25|Dylan|Price|112|club|15:25|17:45|Carys Price|Gareth Price|Uncle
31|Noor|Rahimi|13|otters|8:10|15:55|Laleh Rahimi|Darius Rahimi|Uncle
32|Felix|Tremblay|16|otters|8:25|16:05|Josie Tremblay|Alain Tremblay|Grandfather
33|Isla|Kowalski|18|otters|8:40|16:20|Ewa Kowalski|Piotr Kowalski|Uncle
34|Samuel|Boateng|21|herons|7:45|16:10|Abena Boateng|Yaw Boateng|Uncle
35|Pippa|Larkin|26|herons|8:05|16:45|Fern Larkin|Neil Larkin|Grandfather
36|Aarav|Menon|29|herons|8:15|17:05|Divya Menon|Suresh Menon|Grandfather
37|Chloe|Dubois|33|herons|8:30|15:50|Nadine Dubois|Lise Dubois|Grandmother
38|Gus|Halvorsen|35|herons|8:50|16:40|Kari Halvorsen|Nils Halvorsen|Uncle
39|Finn|Gallagher|37|moose|8:10|16:00|Orla Gallagher|Sean Gallagher|Uncle
40|Zoya|Petrov|41|moose|8:20|16:10|Vera Petrov|Oleg Petrov|Grandfather
41|Levi|Stein|44|moose|8:25|15:45|Miriam Stein|Saul Stein|Grandfather
42|Amelia|Reyes|46|moose|8:35|16:15|Pilar Reyes|Hector Reyes|Uncle
43|Tomas|Horvat|47|moose|8:45|16:20|Ivana Horvat|Luka Horvat|Uncle
44|Harriet|Bloom|40|moose|9:00|15:50|Wendy Bloom|Alan Bloom|Grandfather
51|Ivy|Carlsen|22|sparrows|7:50|16:00|Britt Carlsen|Leif Carlsen|Grandfather
52|Jonah|Adler|27|sparrows|8:05|16:20|Tamar Adler|Ezra Adler|Uncle
53|Maya|Kaur|31|sparrows|8:20|16:50|Simran Kaur|Jaspreet Kaur|Aunt
54|Reuben|Fisk|34|sparrows|8:35|15:40|Nell Fisk|Walter Fisk|Grandfather
55|Eli|Marchetti|39|kestrels|8:15|16:05|Gia Marchetti|Paolo Marchetti|Uncle
56|Sadie|Norrington|43|kestrels|8:25|16:15|Paige Norrington|Roy Norrington|Grandfather
57|Nico|Varga|46|kestrels|8:30|15:45|Ilona Varga|Bela Varga|Grandfather
58|Bram|Dekker|41|kestrels|8:55|16:10|Anke Dekker|Joost Dekker|Uncle
59|Bea|Lindqvist|50|eagles|8:35|16:10|Maj Lindqvist|Olle Lindqvist|Grandfather
60|Omar|Haddad|54|eagles|8:40|16:20|Rania Haddad|Sami Haddad|Uncle
61|Violet|Sorensen|58|eagles|8:45|15:55|Inge Sorensen|Erik Sorensen|Uncle
62|Kai|Nakamura|60|eagles|8:50|16:15|Emi Nakamura|Ryo Nakamura|Grandfather
63|Wyatt|Brandt|52|eagles|9:00|16:00|Lotte Brandt|Dieter Brandt|Grandfather`;
/* id, centre, name, kind, level, PIN, room, starts, ends, certificate, hired (months ago), wage */
const ALTA_STAFF = `priya|cal|Priya Nair|supervisor|3|2580||9:30|18:00|DEMO-AB-3001|16|33.50
caleb|cal|Caleb Ross|employee|3|1357|foxes|7:00|15:30|DEMO-AB-3002|13|27.25
tala|cal|Tala Cruz|employee|2|2468|cubs|8:00|16:30|DEMO-AB-3003|19|23.75
joy|cal|Joy Adeyemi|employee|2|7531|bears|8:00|16:30|DEMO-AB-3004|10|
hannah|cal|Hannah Weiss|employee|1|3690|foxes|9:00|17:30|DEMO-AB-3005|35|20.50
mehdi|cal|Mehdi Karimi|employee|1|1470|owls|8:30|17:00|DEMO-AB-3006|23|20.50
ben|cal|Ben Tran|employee|2|8642|club|7:00|9:00|DEMO-AB-3007|11|22.75
sophie|cal|Sophie Lam|employee|0|9517|cubs|8:30|16:30||0|18.00
elena|cal|Elena Popov|other|0||||||12|
grace|air|Grace Okafor|supervisor|3|4826||9:00|17:30|DEMO-AB-4001|28|33.00
daniel|air|Daniel Cho|employee|2|3957|otters|7:30|16:30|DEMO-AB-4002|14|23.00
rosa|air|Rosa Medina|employee|3|6284|herons|7:30|16:00|DEMO-AB-4003|22|26.00
peter|air|Peter Novotny|employee|1|7193|herons|9:00|17:30|DEMO-AB-4004|9|20.25
lily|air|Lily Chen|employee|2|8375|moose|8:00|16:30|DEMO-AB-4005|17|23.50
marion|coc|Marion Tessier|supervisor|3|5162||9:00|17:30|DEMO-AB-5001|30|33.00
ahmed|coc|Ahmed Youssef|employee|3|2749|sparrows|7:30|16:00|DEMO-AB-5002|20|25.75
wanda|coc|Wanda Pryce|employee|1|9438|sparrows|9:00|17:30|DEMO-AB-5003|8|20.25
brigid|coc|Brigid Doyle|employee|2|1684|kestrels|8:00|16:30|DEMO-AB-5004|12|22.75
samira|coc|Samira Khan|employee|2|6527|eagles|8:00|16:30|DEMO-AB-5005|18|23.25`;
const LEVELS = { 1: 'Level 1 early childhood educator', 2: 'Level 2 early childhood educator', 3: 'Level 3 early childhood educator' };
const PAY_TEXT = "Send an e-transfer to pay@prairiesky.example with your child's name, or bring a cheque to the office.";
const certified = m => m.level > 0;
/* S. 27(6): the supervisor counts only while the program's licensed capacity needs fewer than 7 full-time staff. */
const altaSupervisorCounts = c =>
  roomsOf(c)
    .filter(r => r.group !== 'osc')
    .reduce((t, r) => t + Math.ceil(r.cap / ALTA_GROUPS[r.group].n), 0) < 7;
const mayBeAlone = m => addMonths(m.since, 6) < S.day || (!!cred(m, 'check') && (m.kind !== 'employee' || certified(m)));
const isResting = (k, r) => {
  if (openNap(k)) return true;
  const from = r.rest ? r.rest[0] : null;
  return from != null && S.now >= from && S.entries[k].some(e => e.kind === 'Nap' && e.end != null && e.end >= from) ? false : null;
};
const altaGroupOfAge = m => ['inf', 'tod', 'pre', 'kin'].find(g => m < ALTA_GROUPS[g].to) || 'kin';

PLACES.alberta = {
  id: 'alberta',
  name: 'Alberta',
  org: 'Prairie Sky Childcare (demo)',
  main: 'cal',
  room: 'foxes', // the classroom tablet's
  who: 'caleb', // the educator who holds it
  kid: 'k4', // the child whose parent has the phone
  phones: '403-555-',
  centres: ALTA_CENTRES,
  groups: ALTA_GROUPS,
  rooms: ALTA_ROOMS,
  kids: ALTA_KIDS.split('\n').map(r => r.split('|')),
  staff: ALTA_STAFF.split('\n').map(r => r.split('|')),
  holidays: ALTA_HOLIDAYS,
  /* The demo goes by Alberta's rules as they were in December 2026. On March 1, 2027 the rules for reporting incidents
     change (src/Alaga.Web/Safety/ReportableIncidents.cs), and on April 1 the limits on parent fees
     (src/Alaga.Data/Rules/AlbertaFeeRules.cs). Until the new ones are in the demo, its day is never later than this. */
  lastDay: '2027-02-26',
  billing: true,
  without: ['occurrence', 'analysis', 'hazard'], // pages that are only the other province's

  /* ---------- the words that are Alberta's ---------- */
  kinds: { supervisor: 'Program supervisor', employee: 'Employee', other: 'Other staff, such as a cook' },
  newVersion: 'Publishing a changed document makes a new version, and families sign again.',
  goals: ['Well-being', 'Play and playfulness', 'Communication and literacies', 'Diversity and social responsibility'],
  goalWords: { shows: 'Flight goals it shows (optional)', supports: 'Flight goals it supports (optional)', needed: '' },
  portfolio: first => `What the educators saw ${first} do. Some show goals of "Flight: Alberta's Early Learning and Care Framework".`,
  policies: ['Child guidance', 'Emergencies', 'Screening staff and volunteers', 'Staff who are 16 or 17'],
  creds: { cert: 'Early childhood educator certificate', aid: 'First aid certificate', check: 'Criminal record check with a vulnerable sector search' },
  credShort: { cert: 'Level 1 certificate', aid: 'First aid', check: 'Record check' },
  documents: ['Parent handbook', 'Program plan', 'Emergency plan'],
  pages: {}, // sample pages of a kind of document, where they aren't the handbook's
  careKinds: [
    ['Daycare', '<b>Daycare</b><span class="sub">4 or more hours in a row each day, for children who haven\'t started Grade 1.</span>'],
    ['Out-of-school care', '<b>Out-of-school care</b><span class="sub">Before and after school, at lunch and when schools are closed.</span>'],
  ],
  emergencyRecords: true, // on the classroom tablet too
  zone: 'Alberta time',
  // Alberta has no day by which an immunization record is to be renewed (src/Alaga.Web/Children/Immunizations.cs)
  immunization: k => (k.immun.got ? `Record received ${D.date(k.immun.got)}` : 'No record received yet'),

  /* ---------- the people you can be ---------- */
  people: {
    // `at` lists the centres they work with.
    director: {
      name: 'Priya Nair',
      role: 'Director',
      email: 'priya.nair@example.com',
      at: ['cal'],
      device: 'browser',
      where: 'Prairie Sky Calgary',
      what: 'Runs one centre from the office.',
    },
    educator: {
      name: 'Caleb Ross',
      role: 'Educator',
      email: 'caleb.ross@example.com',
      at: ['cal'],
      device: 'tablet',
      where: 'Foxes room',
      what: 'Works on the classroom tablet.',
    },
    parent: {
      name: 'Sara Lindgren',
      role: 'Parent',
      email: 'sara.lindgren@example.com',
      at: ['cal'],
      device: 'phone',
      where: "Poppy's mother",
      what: "Follows Poppy's day by phone.",
    },
    owner: {
      name: 'Marisol Keane',
      role: 'Owner',
      email: 'marisol.keane@example.com',
      at: ['cal', 'air', 'coc'],
      device: 'browser',
      where: 'All 3 centres',
      what: 'Sees every centre side by side.',
    },
    regional: {
      name: 'Devon Achterberg',
      role: 'Regional manager',
      email: 'devon.achterberg@example.com',
      at: ['air', 'cal'],
      device: 'browser',
      where: '2 of the 3 centres',
      what: 'Looks after Airdrie and Calgary.',
    },
    billing: {
      name: 'Owen Baptiste',
      role: 'Billing admin',
      email: 'owen.baptiste@example.com',
      at: ['cal', 'air', 'coc'],
      device: 'browser',
      where: 'All 3 centres',
      what: 'Sees invoices, never child profiles.',
    },
    family: {
      name: 'Tessa Moreau',
      role: 'New family',
      email: 'tessa.moreau@example.com',
      at: ['cal'],
      device: 'phone',
      where: 'Looking for a place',
      what: 'Asks for a place, then gets an offer.',
    },
  },
  about: {
    director:
      "Priya runs Prairie Sky Calgary, so the rules you see are Alberta's. She sees every page for her own centre: who is here, ratios, staff, safety, families and money.",
    educator:
      'Caleb works in the Foxes room. The tablet stays in the classroom, and each person unlocks it with their own PIN. In a browser he sees only Rooms, Children, Observations and Planner.',
    parent: "Sara is Poppy's mother. She sees Poppy only: the day as it happens, messages, documents, invoices and emails.",
    owner:
      'Marisol owns the organisation. She sees all three centres side by side, and can open every page of each one. Change the centre at the top of a page.',
    regional: 'Devon looks after two of the three centres. Same pages as a director, for both centres, without billing or the organisation page.',
    billing: "Owen sends the invoices for all three centres. He never sees children's profiles, photos, messages or health notes.",
    family:
      "Tessa isn't a customer yet and has no account. She fills in the centre's inquiry form, and everything after that reaches her by email. In the app she chooses a password once she accepts a place; the demo skips that.",
    together: "Priya's office, Caleb's tablet and Sara's phone share one day. Change something on one and watch the others.",
  },
  /* What the new family types: the child, and the second person on the enrollment forms. */
  asks: {
    first: 'Milo',
    last: 'Moreau',
    months: 20,
    notes: 'Milo naps once a day, after lunch.',
    second: 'Louis Moreau',
    rel: 'Grandfather',
    phones: ['403-555-0477', '403-555-0478'],
  },
  /* The day off in "Things to try": who asks for it, and who can take the shift. */
  gap: { away: 'mehdi', note: 'Moving house', spare: 'sophie', from: 'cubs', to: 'owls', s: '08:30', e: '17:00' },
  tasks: () => [
    TASKS.lunch(),
    TASKS.ratio('hannah', 'In Foxes, sign Hannah out while seven children are up.'),
    TASKS.pickup('k7', 'Then release him to his mother, Hazel.'),
    TASKS.message(),
    TASKS.incident(),
    TASKS.place(),
    TASKS.money(),
    TASKS.dayoff("That leaves Owls with nobody. Take Sophie's Friday shift out of Cubs."),
    TASKS.menu("A lunch Anika can't have", 'walnuts'),
  ],

  /* ---------- the day ---------- */
  afterSchool: ['club'],
  days: { k13: [2, 4] }, // Diego comes on Tuesdays and Thursdays
  mornings: { k21: [435, 505], k22: [435, 505] }, // before school too
  second: { ben: [885, 1080, 'club'] }, // back for the afternoon
  early: { staff: 'priya', week: 7, day: 4, until: 900 }, // leaves early next Thursday
  forgot: 'mehdi', // to clock out, two weeks ago
  pickups: { k8: 'e', k10: 'e', k14: 'e', k19: 'e', k34: 'e', k57: 'e' }, // fetched by the emergency contact
  breaks: [
    [755, 'hannah', null],
    [785, 'hannah', 'bears'],
    [785, 'joy', null],
    [815, 'joy', 'bears'],
    [815, 'hannah', 'foxes'],
  ],
  times: { cubs: { lunch: 705, activity: 645 }, foxes: { lunch: 710 }, bears: { lunch: 720 } },
  away: ['k15'], // all of last month, so the claim has no hours for him
  noPhotos: ['k10'],
  noEmail: ['Renee Lavoie', 'Hodan Osman', 'Jean McAllister', 'Vera Petrov', 'Nell Fisk'],
  badLunch: 'Pasta with walnut pesto',
  overs: { cal: [2, 3], air: [4, 1] }, // quarter hours over ratio this month, once so many days have passed
  activities: {
    foxes: [
      'Ice and scoops at the water table',
      'Rolling cars down cardboard ramps',
      'Looking for birds in the yard',
      'Finger painting with two colours',
      'Dancing with scarves',
    ],
    cubs: ['Tummy time by the window', 'Banging pots and wooden spoons', 'Stroller walk around the block', 'Soft blocks and baskets', 'Songs with bells'],
    bears: ['Shadow drawings', 'Planting bean seeds', 'Baking buns with Elena', 'Building a post office', 'Story stones'],
    owls: [
      'Measuring the hallway in footsteps',
      'Making a map of the yard',
      'Sorting leaves by shape',
      'Writing name tags for the coat hooks',
      'Puppet show practice',
    ],
    club: ['Board games and homework help', 'Chess ladder', 'Soccer in the yard', 'Comic strip workshop', 'Baking with Elena'],
  },
  activityText: {
    'Ice and scoops at the water table': 'Bring the frozen blocks out after snack; towels are under the sink.',
    'Shadow drawings': "Trace each other's shadow by the window, then again after lunch.",
    'Baking buns with Elena': 'Everyone kneads their own.',
    'Finger painting with two colours': 'Two colours only, so they see the third one appear.',
  },
  papers(m, { day, id, paper }) {
    // what is on file about someone on the staff
    const back = n => addDays(day, -n),
      aid = { hannah: 20, mehdi: -10 }[m.id] ?? 200 + ((m.name.length * 37) % 500),
      check = { hannah: 25 }[m.id] ?? 240 + ((m.name.length * 53) % 600),
      fresh = m.id === 'sophie';
    if (m.level) m.creds.push({ id: id('c'), type: 'cert', on: addDays(m.since, -130), ends: null, no: paper });
    if (!fresh)
      m.creds.push({ id: id('c'), type: 'aid', on: addMonths(back(-aid), -36), ends: back(-aid), no: `DEMO-FA-${4000 + m.creds.length + m.name.length * 7}` });
    m.creds.push({
      id: id('c'),
      type: 'check',
      on: fresh ? addDays(m.since, -12) : addMonths(back(-check), -36),
      ends: fresh ? addMonths(addDays(m.since, -12), 36) : back(-check),
      no: `DEMO-RC-${4000 + m.name.length * 11}`,
    });
    const met = addMonths(day, -3);
    this.policies.forEach((p, i) => {
      if (!fresh) m.trained[p] = met;
      else if (i < 2) m.trained[p] = m.since;
    });
    m.stands = ['caleb', 'rosa', 'ahmed'].includes(m.id);
  },
  /* What is particular to this morning. S is the day being made. */
  fill(S, { day, id, at, back, last, next, ob, wait, log, person }) {
    const K = S.kids;
    K.k6.health.push({
      id: id('h'),
      kind: 'Allergy',
      what: 'Tree nuts',
      severe: true,
      todo: 'Anaphylactic. EpiPen in the red bag by the Foxes door; call 911, then her mother.',
    });
    K.k17.health.push({
      id: id('h'),
      kind: 'Medical condition',
      what: 'Asthma',
      severe: false,
      todo: 'Blue inhaler in his cubby, two puffs if he is wheezing.',
    });
    K.k41.health.push({ id: id('h'), kind: 'Allergy', what: 'Milk', severe: false, todo: 'Oat milk with his name on it, in the kitchen fridge.' });
    K.k60.health.push({ id: id('h'), kind: 'Dietary need', what: 'Halal', severe: false, todo: 'The kitchen sends a separate plate when there is meat.' });
    K.k7.contacts.push({
      id: 'k7f',
      name: 'Marcus Blackwood',
      rel: 'Father',
      phone: '',
      email: '',
      guardian: false,
      emergency: false,
      pickup: 'never',
      note: `Court order of ${D.date(addMonths(day, -7))} (demo). Copy in the office file. Call the director if he arrives.`,
    });
    K.k25.alone = { from: 1050, note: 'Lives across the street; his mother watches from her door.' };
    K.k21.school = 'Ben walks him to the school next door';
    K.k22.school = 'Ben walks her to the school next door';

    ob(1, ['k4'], 'Filled and emptied the same bucket at the sand table over and over, laughing each time it tipped.', [1], 'Caleb Ross');
    ob(2, ['k4', 'k7'], 'Pointed at the birds on the fence and said "more bird" until we all looked.', [1, 2], 'Hannah Weiss');
    ob(5, ['k4'], 'Took longer than usual to settle for her nap. Rubbing her back helped.', [0], 'Caleb Ross', false);
    ob(3, ['k9'], 'Counted the ramps out loud, then moved one so his car would reach the rug.', [1], 'Hannah Weiss');
    ob(4, ['k14'], 'Asked what each letter on the bean label said, then copied two of them.', [2], 'Joy Adeyemi');
    ob(2, ['k14', 'k11'], 'Made room at the table for Rowan and showed him how to hold the watering can.', [0, 3], 'Joy Adeyemi');
    ob(1, ['k19'], 'Drew a map of the yard with the gate, the tree and a cross for the treasure.', [2, 1], 'Mehdi Karimi');
    ob(3, ['k2'], 'Pulled himself up at the window and waved at the mail carrier.', [0], 'Tala Cruz');

    const past = back(6);
    S.inc.push({
      id: id('i'),
      kid: 'k9',
      at: at(past, 645),
      where: 'The yard',
      what: 'Slipped on the bottom step of the slide and bumped his knee.',
      injury: 'A small bruise on the right knee.',
      aid: 'Cold pack for ten minutes.',
      told: 'Priya Nair',
      by: 'Hannah Weiss',
      logged: at(past, 660),
      signed: { name: 'Efua Asante', at: at(past, 1041) },
    });
    S.left.push({ kid: 'k9', day: openDay(addDays(day, -14), 1), in: 510 });
    S.auths.push({
      id: id('a'),
      kid: 'k12',
      name: 'Amoxicillin',
      amount: '5 mL',
      times: [720],
      from: back(2),
      to: addDays(day, 5),
      note: 'With food.',
      by: 'Mona Hassan',
      on: at(back(2), 500),
    });
    const cold = [10, 11, 0, 1, 2, 3].includes(du(day).getUTCMonth());
    S.ann.push({
      id: id('n'),
      centre: 'cal',
      to: 'all',
      title: 'Outside every day',
      text: cold
        ? "We go out in the cold too, for shorter times. Please send a hat, mitts and snow pants with your child's name on them."
        : "We are outside most of the day now. Please send a sun hat and a water bottle with your child's name on them.",
      at: at(back(3), 545),
      by: 'Priya Nair',
      emails: 22,
    });
    const book = `Parent handbook ${+day.slice(0, 4) + (day.slice(5, 7) > '06' ? 1 : 0)}`;
    const doc = { id: id('d'), centre: 'cal', kind: 'Parent handbook', title: book, ver: 1, at: at(back(8), 600), by: 'Priya Nair', what: '', signed: {} };
    Object.values(K)
      .filter(k => k.centre === 'cal' && !['k4', 'k15', 'k18', 'k20', 'k22', 'k9', 'k24'].includes(k.id))
      .forEach((k, i) => {
        doc.signed[k.id] = { name: k.contacts[0].name, at: at(back(7 - (i % 6)), 1000 + ((i * 17) % 200)) };
      });
    S.docs.push(doc);

    wait('Ezra', 'Whitfield', 9, 4, 'Lena Whitfield', 'Parental leave ends then.', 12, { care: 'Daycare' });
    wait('Kenji', 'Tanaka', 37, 2, 'Yuki Tanaka', "Mei's younger brother.", 5, { care: 'Daycare', priority: 'Sibling at the centre' });
    wait('Noemi', 'Castellan', 20, 1, 'Ines Castellan', 'Three days a week would work too.', 9, { care: 'Daycare' });
    wait('Olive', 'Carmichael', 74, 1, 'Grant Carmichael', 'Grade 1, before and after school.', 20, { care: 'Out-of-school care' });
    S.policy.cal =
      "Brothers and sisters of children already here come first, then children of our staff, then everyone in the order they asked. We offer a place by email. If you don't answer by the date in the email, we offer it to the next family.";
    S.policy.air = S.policy.coc = 'Everyone in the order they asked.';

    altaMoney(S, { day, id, at });
    altaSafety(S, { day, id, at, last });

    person('Grace Okafor', 'grace.okafor@example.com', 'Director', 'Prairie Sky Airdrie');
    person('Marion Tessier', 'marion.tessier@example.com', 'Director', 'Prairie Sky Cochrane');
    for (const k of ['k5', 'k6', 'k9', 'k14', 'k16']) person(K[k].contacts[0].name, K[k].contacts[0].email, 'Parent', 'Prairie Sky Calgary');
    const prev = monthOf(addMonths(monthOf(day) + '-01', -1));
    log(back(3), 545, 'Priya Nair', 'Announcement sent: Outside every day', ['To: every family at Prairie Sky Calgary']);
    log(back(2), 500, 'Mona Hassan', 'Medication authorized for Layla Hassan: Amoxicillin', ['Amount: 5 mL', 'Times: 12:00 PM']);
    log(back(2), 910, 'Hannah Weiss', 'Observation logged: Poppy Lindgren, Theo Blackwood');
    log(back(2), 960, 'Owen Baptiste', 'Monthly claim marked as sent: ' + D.month(prev), ['Confirmation: DEMO-CLAIM-311'], 'air');
    log(last, 895, 'Caleb Ross', 'Observation logged: Poppy Lindgren');
    log(last, 935, 'Mehdi Karimi', 'Time off asked for', [`Day: ${D.day(S.off[0].from)}`, 'Note: Moving house']);
    log(last, 980, 'Priya Nair', 'Incident to report started: Intruder at the centre');
    log(last, 1005, 'Priya Nair', 'Incident to report: reported in the licensing portal', ['Confirmation: DEMO-INC-2077']);
    log(last, 1050, 'Alaga', 'Daily reports sent: 25 children', ['Scheduled for 5:30 PM']);
  },
  /* What people do by themselves today, besides coming and going. */
  today(add) {
    add(485, 'message', {
      kid: 'k4',
      from: 'Sara Lindgren',
      text: 'Poppy slept badly last night, so she may be tired early. Could she nap a bit sooner today?',
    });
    add(571, 'message', { kid: 'k6', from: 'Ritu Bhatt', text: "Anika's new EpiPen is in her bag. The old one runs out this month." });
    add(577, 'reply', { kid: 'k6', by: 'Hannah Weiss', text: 'Thank you. The new one is in the red bag by the door now, and the old one is in her backpack.' });
    add(641, 'photo', { kids: ['k4', 'k7'], img: 'yard', text: 'Looking for birds in the yard', by: 'Caleb Ross' });
    add(655, 'photo', { kids: ['k14', 'k11'], img: 'blocks', text: 'The tallest tower this week', by: 'Joy Adeyemi' });
    add(721, 'dose', { auth: 'k12', by: 'Joy Adeyemi' });
  },

  /* ---------- the ratio guard: Alta. Reg. 143/2008, Schedule 1, ss. 25 to 30.1 ---------- */
  counts: (m, r) => m.kind === 'employee' || (m.kind === 'supervisor' && (r.group === 'osc' || altaSupervisorCounts(r.centre))),
  roomNow(rid) {
    const r = room(rid),
      kids = kidsIn(rid),
      adults = staffIn(rid),
      msgs = [],
      children = n1(kids.length, 'child', 'children');
    const src = r.group === 'osc' ? `${ALTA_REG}, s. 27.1.` : `${ALTA_REG}, s. 27(1).`;
    let gid = r.group;
    if (r.group !== 'osc' && kids.length) {
      // s. 27(3): the group most of the children are in sets the ratio
      const by = {};
      for (const k of kids) {
        const g = altaGroupOfAge(ageMonths(k.dob, S.day));
        by[g] = (by[g] || 0) + 1;
      }
      const order = ['inf', 'tod', 'pre', 'kin'].filter(g => by[g]),
        most = order.find(g => by[g] * 2 > kids.length);
      gid = most || order[0];
      if (gid !== r.group)
        msgs.push({
          text: most
            ? `${r.name} follows the ratio for ${ALTA_GROUPS[gid].name.toLowerCase()}: ${by[gid]} of its ${kids.length} children are that age.`
            : `${r.name} follows the ratio for ${ALTA_GROUPS[gid].name.toLowerCase()}, the youngest here: no age group has more than half of the children.`,
          src: `${ALTA_REG}, s. 27(3).`,
        });
      if (by.inf && order.length > 1 && S.now >= 510 && S.now < 990 && allKids(r.centre).filter(k => ageMonths(k.dob, S.day) < 19).length >= 3)
        msgs.push({
          bad: true,
          text: `${r.name} has ${n1(by.inf, 'infant')} in a group of mixed ages. From 8:30 AM to 4:30 PM, a centre with 3 or more infants keeps each infant age group on its own, unless it has an exemption.`,
          src: `${ALTA_REG}, s. 27(4).`,
        });
    }
    if (r.group === 'osc') {
      const y = kids.filter(k => ageMonths(k.dob, S.day) < 48).length;
      if (y)
        msgs.push({
          bad: true,
          text: `${r.name} has ${n1(y, 'child', 'children')} under 4 years. Out-of-school care is for children that age and older.`,
          src: `${ALTA_REG}, s. 1.`,
        });
    }
    const g = ALTA_GROUPS[gid],
      counting = adults.filter(m => P.counts(m, r)).length;
    const inRest = !!r.rest && S.now >= r.rest[0] && S.now < r.rest[0] + r.rest[1],
      state = kids.map(k => isResting(k.id, r));
    let rest = false,
      until = null;
    if (g.rest) {
      if (inRest && state.every(x => x !== false)) {
        rest = true;
        until = r.rest[0] + r.rest[1];
      } else if (kids.length && state.every(x => x === true)) rest = true;
    }
    const per = rest ? g.rest : g.n,
      needed = Math.ceil(kids.length / per);
    if (counting < needed) {
      msgs.unshift({
        bad: true,
        text: rest
          ? `${r.name} needs ${needed} staff for ${children}, even at the rest ratio of 1:${g.rest}; ${counting} signed in.`
          : `${r.name} needs ${needed} staff for ${children}; ${counting} signed in.`,
        src: rest ? `${ALTA_REG}, s. 27(2).` : src,
      });
      const up = state.filter(x => x === false).length;
      if (!rest && inRest && up)
        msgs.push({
          text: up === 1 ? "The rest ratio doesn't apply while 1 child is up." : `The rest ratio doesn't apply while ${up} children are up.`,
          src: `${ALTA_REG}, s. 27(2).`,
        });
    }
    if (kids.length > g.max) msgs.push({ bad: true, text: `${r.name} has ${children}; ${g.name.toLowerCase()} may have at most ${g.max}.`, src });
    if (adults.some(m => m.kind === 'supervisor' && !P.counts(m, r)))
      msgs.push({
        text: 'The supervisor counts toward the ratio only while children are being dropped off or picked up, or when another staff member is unexpectedly absent.',
        src: `${ALTA_REG}, s. 27(6) and (7).`,
      });
    if (kids.length && adults.length && adults.every(m => !mayBeAlone(m)))
      msgs.push({
        text: `${adults[0].name} may not be alone with the children yet: another staff member has to supervise this room too.`,
        src: `${ALTA_REG}, ss. 25 and 29(2).`,
      });
    const over = msgs.some(m => m.bad),
      limit = !over && (counting < Math.ceil((kids.length + 1) / per) || kids.length + 1 > g.max);
    const spare = Math.min(g.max, counting * g.n) - kids.length;
    const line = rest
      ? until
        ? `${g.name}: rest ratio 1:${g.rest} until ${D.time(until)}, groups of up to ${g.max}`
        : `${g.name}: rest ratio 1:${g.rest} while every child is asleep, groups of up to ${g.max}`
      : `${g.name}: ratio 1:${g.n}, groups of up to ${g.max}`;
    const short = over
      ? 'Over ratio'
      : !kids.length && !adults.length
        ? 'Nobody here now'
        : spare > 0
          ? `Within ratio, room for ${spare} more`
          : rest
            ? 'Within the rest ratio'
            : 'At the limit';
    return {
      r,
      kids,
      adults,
      counting,
      needed,
      msgs,
      over,
      limit,
      line,
      short,
      full: Math.min(1, kids.length / Math.max(1, Math.min(g.max, Math.max(1, counting) * per))),
      empty: !kids.length && !adults.length,
    };
  },
  premises(c) {
    // ss. 25(3), 26 and 28(1): who has to be there whatever the rooms say
    const n = roomsOf(c).reduce((t, r) => t + kidsIn(r.id).length, 0),
      here = onDuty(c),
      out = [];
    if (!n) return out;
    if ((n >= 7 && here.length < 2) || !here.length) {
      const need = n >= 7 ? 2 : 1;
      out.push({
        bad: true,
        text: `The centre needs at least ${n1(need, 'adult staff member')} on duty for ${n1(n, 'child', 'children')}; ${here.length === 1 ? '1 is' : here.length + ' are'} here.`,
        src: `${ALTA_REG}, s. 28(1).`,
      });
    }
    if (!here.some(m => m.kind === 'supervisor' || m.stands))
      out.push({
        bad: true,
        text: 'Neither the program supervisor nor anyone designated to take their place is on duty.',
        src: `${ALTA_REG}, s. 26(1) to (4).`,
      });
    if (!here.some(m => hasAid(m)))
      out.push({ bad: true, text: 'No staff member with a valid first aid certificate on file is on duty.', src: `${ALTA_REG}, s. 25(3).` });
    return out;
  },

  mayRest: g => g.rest > 0,
  restMax: 240, // minutes
  restHint:
    'During the rest period the room may run at its rest ratio, while the children are lying down. The classroom tablet goes back to the full ratio once a nap ends.',
  napHint: 'While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one.',
  ratio: g => `1:${g.n}`,
  qualify: g => `1 of ${g.of} staff`,
  roomRules: d =>
    fold(
      d,
      'rules',
      "Alberta's rules for each age group",
      table(
        ['Age group', 'Ratio', 'While resting', 'Largest group', 'From the regulation'],
        Object.values(ALTA_GROUPS).map(g =>
          tr([g.name, `1:${g.n}`, g.rest ? `1:${g.rest}` : 'No rest ratio', g.max, g.rest ? 'ss. 27(1), 27(2), 30(a)' : 'ss. 27.1, 30.1(a)']),
        ),
      ) + `<p class="muted">${ALTA_REG}.</p>`,
    ),

  /* ---------- the schedule's check ---------- */
  staffNeeded: (r, n) => Math.ceil(n / ALTA_GROUPS[r.group].n),
  hourFine: (r, kids, staff) => staff >= P.staffNeeded(r, kids.length),
  adultsNeeded: byRoom => {
    const n = Object.values(byRoom).reduce((a, b) => a + b, 0);
    return n >= 7 ? 2 : n ? 1 : 0;
  },
  roomProblem(r, hours) {
    const kids = Math.max(...hours.map(x => x.kids));
    return `${r.name} needs ${P.staffNeeded(r, kids)} staff for up to ${n1(kids, 'child', 'children')}, and has ${Math.min(...hours.map(x => x.staff))} scheduled. ${ALTA_REG}, ${r.group === 'osc' ? 's. 27.1' : 's. 27(1)'}.`;
  },
  premisesProblem(hours, byRoom) {
    const { t, staff } = hours[0].first;
    return `The centre needs at least ${n1(P.adultsNeeded(byRoom(t)), 'adult staff member')} on duty; ${staff === 1 ? '1 is' : `${staff} are`} scheduled at ${D.time(t)}. ${ALTA_REG}, s. 28(1).`;
  },
  /* Who else has to be on shift: a row for each rule, and what to say when nobody is. */
  duty(rooms, d, { cell, on, kidsAt, all }) {
    const osc = m => m.room && room(m.room).group === 'osc',
      day = m => m.room && room(m.room).group !== 'osc',
      row = (name, wanted, has, ok, text) => ({ name, cells: cell(q => (wanted(q) ? 1 : 0), has, ok), text });
    return [
      row(
        'Daycare: Level 2 or higher',
        q => q >= 510 && q < 990 && rooms.some(r => r.group !== 'osc' && kidsAt(r.id, q)),
        q => on(q, (m, x) => m.level >= 2 && day(x)),
        (a, b, q) => !a || b >= Math.ceil(on(q, (m, x) => day(x)) / 3),
        `Fewer than one in three of the daycare staff on shift is at Level 2 or higher. ${ALTA_REG}, s. 30(a).`,
      ),
      ...(rooms.some(r => r.group === 'osc')
        ? [
            row(
              'Out-of-school care: Level 2 or higher',
              q => rooms.some(r => r.group === 'osc' && kidsAt(r.id, q)),
              q => on(q, (m, x) => m.level >= 2 && osc(x)),
              (a, b, q) => !a || b >= Math.ceil(on(q, (m, x) => osc(x)) / 4),
              `Fewer than one in four of the out-of-school care staff on shift is at Level 2 or higher. ${ALTA_REG}, s. 30.1(a).`,
            ),
          ]
        : []),
      row(
        'Supervisor, or someone in their place',
        all,
        q => on(q, m => m.kind === 'supervisor' || m.stands),
        (a, b) => !a || b > 0,
        `Neither the program supervisor nor anyone designated to take their place is on duty. ${ALTA_REG}, s. 26(1) to (4).`,
      ),
      row(
        'First aid',
        all,
        q => on(q, m => hasAid(m, d)),
        (a, b) => !a || b > 0,
        `Nobody on shift has a valid first aid certificate on file. ${ALTA_REG}, s. 25(3).`,
      ),
    ];
  },
  scheduleNote: `Rooms show the most children expected in the hour, then the fewest staff scheduled who count toward the ratio (${ALTA_REG}, ss. 27 to 28). The last rows show how many on shift meet each rule. A break isn't placed in the day, so plan cover for it.`,

  /* ---------- staff records ---------- */
  credStates(m) {
    const t = S.day,
      soon = addDays(t, 30),
      out = [],
      add = (type, alert, text, ends = null) => out.push({ type, alert, text, ends, latest: cred(m, type) });
    if (m.kind === 'other') add('cert', '', 'Not needed for their kind of staff.');
    else if (!m.level) {
      const due = addMonths(m.since, 6);
      add(
        'cert',
        due < soon ? 'soon' : '',
        `Not certified yet. Level 1 is due by ${D.date(due)}, six months after the first day. Until they have it, they may not be alone with children (${ALTA_REG}, ss. 29(2) and 30.2(2)).`,
        due,
      );
    } else add('cert', '', `Level ${m.level}, with no expiry date.`);
    const a = cred(m, 'aid'),
      educators = staffOf(m.centre).filter(x => x.level),
      have = educators.filter(x => hasAid(x)).length,
      short = have < Math.ceil(educators.length / 2);
    if (!a) add('aid', '', `None on file. Not everyone needs one: at least one in two educators does (${ALTA_REG}, s. 25(1)(b)).`);
    else if (a.ends < t)
      add(
        'aid',
        short ? 'over' : '',
        `Expired ${D.date(a.ends)}, so it no longer counts toward the one in two educators who need one (${ALTA_REG}, s. 25(1)(b)).`,
        a.ends,
      );
    else add('aid', a.ends <= soon ? 'soon' : '', a.ends <= soon ? `Expires ${D.date(a.ends)}.` : `Valid until ${D.date(a.ends)}.`, a.ends);
    const c = cred(m, 'check');
    if (!c) add('check', 'missing', 'None on file.');
    else
      add(
        'check',
        c.ends < t ? 'over' : c.ends <= soon ? 'soon' : '',
        c.ends < t
          ? `A new check was due by ${D.date(c.ends)}.`
          : c.ends <= soon
            ? `A new check is due by ${D.date(c.ends)}.`
            : `Good until ${D.date(c.ends)}.`,
        c.ends,
      );
    return out;
  },
  qualified: m => (m.level ? LEVELS[m.level] : 'Not certified'),
  staffing(list) {
    const ed = list.filter(m => m.level),
      have = ed.filter(m => hasAid(m)).length,
      need = Math.ceil(ed.length / 2);
    return `<p>${n1(list.length, 'current staff member')}: ${[3, 2, 1]
      .map(l => [l, ed.filter(m => m.level === l).length])
      .filter(x => x[1])
      .map(([l, n]) => `${n} at Level ${l}`)
      .join(', ')}.</p>
  <p class="${have >= need ? '' : 'badt'}">First aid: valid certificates on file for ${have} of ${ed.length} educators; at least ${need} needed <span class="src">(${ALTA_REG}, s. 25(1)(b))</span>.</p>`;
  },
  credForm: () => ({
    dated: 'Dated',
    on: 'Certified on',
    ends: 'Expires on',
    lasts: 36,
    no: 'Certificate number',
    when: 'Enter the day they were certified.',
    until: 'Enter when it expires.',
  }),
  toTrain: () => P.policies,
  trainingIsAsked: () => false, // the licensing handbook asks for no record of it
  trainingAsks: () => '',

  /* ---------- the waitlist: by the age group the child will be in on the day they'd start ---------- */
  waits: ['inf0', 'inf', 'tod', 'pre', 'kin', 'osc'],
  groupOf: (w, months) => (w.care === 'Out-of-school care' ? 'osc' : altaGroupOfAge(months)),
  waitGroup: (w, months) => (w.care !== 'Out-of-school care' && months < 12 ? 'inf0' : P.groupOf(w, months)),
  waitTitle: g =>
    g === 'osc'
      ? 'Out-of-school care'
      : `Daycare: ${g === 'inf0' ? 'infants under 12 months' : ALTA_GROUPS[g].name.charAt(0).toLowerCase() + ALTA_GROUPS[g].name.slice(1)}`,

  /* ---------- the inspection page ---------- */
  found: c => [FOUND.incidents(c), FOUND.staff(c), FOUND.sleep(c), FOUND.left(c), FOUND.records(c), FOUND.reports(c)],

  /* ---------- the safety page ---------- */
  safety: [rollCalls, emergencyRecords, incidentsToReport, drills],
  drillsDue(c) {
    const ym = monthOf(S.day),
      fire = drillThisMonth(c);
    return [
      fire
        ? { tone: 'okt', text: `Fire drill: held ${D.at(fire.at)}.` }
        : { tone: 'warnt', text: `Fire drill: none yet in ${D.month(ym)}; due by ${D.monthDay(monthEnd(ym))}.` },
    ];
  },
};

/* The province's highest fees, and what else a centre may charge for. */
const PRICES = {
  full: { name: 'Full time: 100 hours a month or more', max: 326.25 },
  part: { name: 'Part time: 50 to 99 hours a month', max: 230 },
  under: { name: 'Under 50 hours a month' },
  before: { name: 'Before and after school', for: 'Out-of-school care' },
  after: { name: 'After school', for: 'Out-of-school care' },
  lunch: { name: 'Hot lunch', for: 'Meals or snacks', unit: 'a month' },
  trip: { name: 'Field trip', for: 'Field trips', unit: 'each time' },
};
/* What the families owe and paid, and what the province was asked for. */
function altaMoney(S, { day, id, at }) {
  const K = S.kids;
  for (const c of Object.keys(ALTA_CENTRES)) {
    S.fees[c] = { full: 326.25, part: 230, under: 150, before: 430, after: 345, lunch: 45, trip: 18.5 };
    S.payText[c] = `${PAY_TEXT}\n${ALTA_CENTRES[c].name}, ${ALTA_CENTRES[c].address}. Questions: ${ALTA_CENTRES[c].phone}`;
    S.claims[c] = {};
  }
  for (const k of Object.values(K))
    S.bill[k.id] = {
      lunch: ['k4', 'k7', 'k9', 'k11', 'k14', 'k16', 'k17', 'k36', 'k42', 'k53', 'k61'].includes(k.id),
      fee: k.room === 'club' ? { k21: 'before', k22: 'before', k23: 'after', k24: 'after' }[k.id] || null : null,
      custom: null,
      subsidy: null,
    };
  S.bill.k12.custom = { price: 300, why: "Staff discount: her mother keeps the centre's books" };
  S.bill.k22.subsidy = { amount: 300, ref: 'DEMO-CS-1042' };
  const ym = monthOf(day),
    prev = monthOf(addMonths(ym + '-01', -1)),
    prev2 = monthOf(addMonths(ym + '-01', -2)),
    nextM = monthOf(addMonths(ym + '-01', 1));
  const trip = (kid, name, d, invoiced) =>
    S.charges.push({
      id: id('g'),
      centre: K[kid].centre,
      kid,
      kind: 'Field trip',
      text: `${name}, ${D.date(d)}`,
      amount: 18.5,
      day: d,
      inv: invoiced,
      by: 'Priya Nair',
      ok: K[kid].contacts[0].name,
    });
  for (const kid of ['k16', 'k17', 'k19']) trip(kid, 'Science centre', firstOpen(prev + '-12'), 'later');
  for (const kid of ['k11', 'k14']) trip(kid, 'Puppet theatre', firstOpen(nextM + '-12'), null);
  const kidsBy = Object.values(K).sort((a, b) => (a.centre === b.centre ? a.contacts[0].name.localeCompare(b.contacts[0].name) : a.centre < b.centre ? 1 : -1));
  for (const m of [prev, ym])
    for (const k of kidsBy) {
      const lines = feeLines(S, k, m);
      if (!lines) continue;
      if (m === ym) for (const g of S.charges.filter(g => g.kid === k.id && g.inv === 'later')) lines.push({ text: `Field trip: ${g.text}`, amt: g.amount });
      const total = lines.reduce((t, l) => t + l.amt, 0),
        before = monthOf(addMonths(m + '-01', -1));
      const inv = {
        id: id('v'),
        no: S.invNo++,
        centre: k.centre,
        kid: k.id,
        payer: k.contacts[0].name,
        month: m,
        lines,
        total,
        at: at(before + '-24', 610),
        due: m + '-01',
        emailed: !!k.contacts[0].email,
      };
      S.inv.push(inv);
      for (const g of S.charges) if (g.kid === k.id && g.inv === 'later' && m === ym) g.inv = inv.id;
      let paid = total;
      if (m === ym) paid = { k11: 200, k24: 0, k22: total + 10, k41: 0 }[k.id] ?? total;
      if (paid) {
        const cheque = wobble(k.id, m) > 0.82;
        S.pays.push({
          id: id('y'),
          centre: k.centre,
          payer: k.contacts[0].name,
          kid: k.id,
          amount: paid,
          day: addDays(m + '-01', -1 - Math.floor(wobble(m, k.id) * 4)),
          how: cheque ? 'Cheque' : 'E-transfer',
          ref: cheque ? `DEMO-${1100 + +k.id.slice(1) * 3}` : '',
          by: 'Owen Baptiste',
        });
      }
    }
  S.claims.air[prev] = { on: addDays(day, -2), no: 'DEMO-CLAIM-311' };
  S.claims.coc[prev] = { on: addDays(day, -1), no: 'DEMO-CLAIM-312' };
  for (const c of Object.keys(ALTA_CENTRES)) S.claims[c][prev2] = { on: prev + '-14', no: `DEMO-CLAIM-${{ cal: 280, air: 281, coc: 282 }[c]}` };
}

/* Drills, and the incidents reported to the province. */
const ALTA_BOOK = 'Child care licensing handbook (September 2025), Part 3';
const ALTA_STEPS = {
  tell: ['Tell the parents of each child involved, right away', ALTA_BOOK],
  report: ["Report it right away in the Child Care Licensing Portal. If you can't, phone Childcare Connect", `${ALTA_REG}, s. 7(2)`],
  written: ['Send the full written incident report within two working days', ALTA_BOOK],
  plan: ['Start a safety plan right away, and record whether your licensing officer asks for it', 'alberta.ca, Report an incident'],
};
function altaSafety(S, { day, id, at, last }) {
  const ym = monthOf(day),
    leads = { cal: 'Priya Nair', air: 'Grace Okafor', coc: 'Marion Tessier' },
    drill = (c, d, secs, kids, staff) =>
      S.drills.push({ id: id('l'), centre: c, kind: 'Fire drill', at: at(d, 620), secs, kids, staff, note: '', by: leads[c] });
  for (let i = 6; i >= 1; i--)
    for (const c of Object.keys(ALTA_CENTRES))
      drill(c, firstOpen(monthOf(addMonths(ym + '-01', -i)) + '-10'), 185 + i * 5, c === 'cal' ? 19 : 12, c === 'cal' ? 7 : 5);
  if (+day.slice(8) > 12) for (const c of ['air', 'coc']) drill(c, firstOpen(ym + '-08'), 190, 12, 5);
  const step = (key, doneAt, note = '') => {
    const [text, src] = ALTA_STEPS[key];
    return { id: id('t'), key, text, src, at: doneAt, note, by: doneAt ? 'Priya Nair' : '' };
  };
  const hurt = firstOpen(addDays(day, -72)),
    sent = at(addDays(hurt, dow(hurt) === 5 ? 3 : 1), 580);
  S.occ.push({
    id: id('q'),
    centre: 'cal',
    kind: 'Intruder at the centre',
    critical: true,
    at: at(last, 965),
    aware: at(last, 965),
    reported: at(last, 1005),
    written: null,
    due: openDay(openDay(last, 1), 1),
    what: "Someone we don't know came in behind a parent and walked as far as the coat hooks. They left when Priya Nair asked who they were there for.",
    did: 'The front door was locked, everyone was counted, and parents at pickup were told. Nobody was hurt.',
    plan: null,
    steps: [step('tell', at(last, 990)), step('report', at(last, 1005), 'DEMO-INC-2077'), step('written', null), step('plan', null)],
  });
  S.occ.push({
    id: id('q'),
    centre: 'cal',
    kind: 'Accident or injury that needed emergency care or a night in hospital',
    critical: false,
    at: at(hurt, 635),
    aware: at(hurt, 635),
    reported: at(hurt, 670),
    written: sent,
    due: openDay(openDay(hurt, 1), 1),
    what: 'A child fell from the climber and hurt a wrist. The family took them to emergency; the wrist was sprained.',
    did: 'Cold pack and a sling. The family was called at once and came within fifteen minutes.',
    plan: null,
    steps: [step('tell', at(hurt, 640)), step('report', at(hurt, 670), 'DEMO-INC-1893'), step('written', sent)],
  });
}

/* The centre in Toronto: who is there, what its day is like, and Ontario's rules. Nobody here is real: phone numbers are
   555 numbers, emails end in example.com. */
const ONT_REG = 'O. Reg. 137/15';
/* Ontario's age groups, in months: O. Reg. 137/15, s. 8 and Schedule 1. `staff` for `n` children, `rest` children for each
   staff member while the ratio is reduced (0 where it never is), at most `max` in a group. PublicDemoTests compares them with
   the app's (src/Alaga.Data/Rules/OntarioRules.cs), which says where each was read and what is still UNVERIFIED. */
const ONT_GROUPS = {
  inf: { name: 'Infant', a: 'an infant group', who: 'infants', from: 0, to: 18, staff: 3, n: 10, rest: 0, max: 10, of: '1 of 3', naps: false },
  tod: { name: 'Toddler', a: 'a toddler group', who: 'toddlers', from: 18, to: 30, staff: 1, n: 5, rest: 8, max: 15, of: '1 of 3', naps: true },
  pre: { name: 'Preschool', a: 'a preschool group', who: 'preschool children', from: 30, to: 72, staff: 1, n: 8, rest: 12, max: 24, of: '2 of 3', naps: true },
  kin: {
    name: 'Kindergarten',
    a: 'a kindergarten group',
    who: 'kindergarten children',
    from: 44,
    to: 84,
    staff: 1,
    n: 13,
    rest: 20,
    max: 26,
    of: '1 of 2',
    naps: false,
  },
  sch: {
    name: 'Primary/junior school age',
    a: 'a primary/junior school age group',
    who: 'school-age children',
    from: 68,
    to: 156,
    staff: 1,
    n: 15,
    rest: 23,
    max: 30,
    of: '1 of 2',
    naps: false,
  },
};
/* The public holidays the centres close for, a weekend's on the next weekday that isn't one. PublicDemoTests compares them
   with the app's (src/Alaga.Web/CentreCalendars/HolidayList.cs). */
const ONT_HOLIDAYS = [
  ...['2026-09-07', '2026-10-12', '2026-12-25', '2026-12-28'],
  ...['2027-01-01', '2027-02-15', '2027-03-26', '2027-05-24', '2027-07-01', '2027-09-06', '2027-10-11', '2027-12-27', '2027-12-28'],
];
/* When Ontario asks for training on every policy, missing child drills, and families told of hazards: O. Reg. 197/26. */
const ONT_2027 = '2027-01-01';
const ONT_CENTRES = {
  mst: { id: 'mst', name: 'Sunrise Main Street', address: '25 Example Street, Toronto', phone: '416-555-0190' },
  lak: { id: 'lak', name: 'Sunrise Lakeshore', address: '8 Sample Road, Toronto', phone: '416-555-0290' },
  hil: { id: 'hil', name: 'Sunrise Hillside', address: '140 Placeholder Avenue, Toronto', phone: '416-555-0390' },
};
const ONT_ROOMS = [
  // id, centre, name, group, capacity, rest start and minutes, sleep check minutes
  ['bees', 'mst', 'Busy Bees', 'tod', 15, [750, 120], 15],
  ['kinder', 'mst', 'Kinder Club', 'kin', 26, null, 0],
  ['explorers', 'mst', 'Little Explorers', 'pre', 24, [780, 90], 0],
  ['tiny', 'mst', 'Tiny Steps', 'inf', 10, null, 15],
  ['ducklings', 'lak', 'Ducklings', 'tod', 15, [750, 120], 15],
  ['harbour', 'lak', 'Harbour Club', 'sch', 30, null, 0],
  ['sunflowers', 'lak', 'Sunflowers', 'pre', 16, [780, 90], 0],
  ['acorns', 'hil', 'Acorns', 'tod', 10, [750, 120], 15],
  ['chickadees', 'hil', 'Chickadees', 'inf', 10, null, 15],
  ['maples', 'hil', 'Maples', 'pre', 16, [780, 90], 0],
];
/* n, first, last, age in months, room, arrives, leaves, mother, emergency contact, relationship */
const ONT_KIDS = `1|Isla|Campbell|9|tiny|8:05|16:20|Fiona Campbell|Rory Campbell|Uncle
2|Arjun|Patel|12|tiny|8:15|16:00|Nisha Patel|Ramesh Patel|Grandfather
3|Lily|Nguyen|7|tiny|8:45|16:15|Thuy Nguyen|Minh Nguyen|Uncle
4|Owen|Kowalski|14|tiny|8:30|15:50|Dorota Kowalski|Adam Kowalski|Uncle
11|Maya|Santos|22|bees|8:00|16:30|Ana Santos|Lucia Ferreira|Grandmother
12|Leo|Okafor|26|bees|7:10|15:20|Adaeze Okafor|Ngozi Okafor|Grandmother
13|Aria|Chen|20|bees|7:40|16:10|Wen Chen|Bo Chen|Uncle
14|Olivia|Martin|24|bees|8:15|17:00|Rachel Martin|Greg Martin|Grandfather
15|Kai|Nakamura|21|bees|7:25|15:10|Naomi Nakamura|Kenji Nakamura|Grandfather
16|Sofia|Rossi|27|bees|9:05|17:20|Giulia Rossi|Marco Rossi|Uncle
17|Amir|Haddad|29|bees|9:00|15:25|Nadia Haddad|Samir Haddad|Uncle
18|Chloe|Gagnon|25|bees|9:10|17:10|Camille Gagnon|Luc Gagnon|Grandfather
21|Noah|Tremblay|40|explorers|8:10|16:15|Sylvie Tremblay|Paul Tremblay|Grandfather
22|Zara|Ahmed|48|explorers|8:20|16:10|Saima Ahmed|Bilal Ahmed|Uncle
23|Ethan|Singh|36|explorers|8:30|15:30|Harpreet Singh|Gurpreet Singh|Uncle
24|Beatriz|Moura|44|explorers|8:05|16:20|Clara Moura|Tiago Moura|Uncle
25|Hamza|Qureshi|52|explorers|8:40|16:00|Hina Qureshi|Asad Qureshi|Uncle
26|Freya|Dalgaard|46|explorers|8:25|15:50|Astrid Dalgaard|Nils Dalgaard|Grandfather
27|Isaac|Owusu|57|explorers|8:50|16:25|Akosua Owusu|Yaw Owusu|Uncle
31|Malik|Adeoti|64|kinder|15:15|17:20|Bisi Adeoti|Tunde Adeoti|Uncle
32|Sienna|Marchand|58|kinder|15:20|17:30|Lise Marchand|Guy Marchand|Grandfather
33|Davi|Carvalho|71|kinder|15:20|17:00|Livia Carvalho|Rui Carvalho|Uncle
34|Yuna|Baek|62|kinder|15:25|17:40|Jiwon Baek|Minho Baek|Uncle
35|Eloise|Pham|67|kinder|15:25|17:45|Linh Pham|Tuan Pham|Grandfather
36|Micah|Stone|55|kinder|15:20|17:10|Abby Stone|Ron Stone|Grandfather
41|Hana|Kim|44|sunflowers|8:10|16:05|Sora Kim|Daniel Kim|Uncle
42|Lucas|Silva|50|sunflowers|8:20|16:15|Marta Silva|Jorge Silva|Grandfather
43|Priyanka|Raman|41|sunflowers|8:30|15:45|Deepa Raman|Vijay Raman|Uncle
44|Elliot|Barnes|47|sunflowers|8:35|16:10|Joan Barnes|Peter Barnes|Grandfather
45|Mina|Sato|38|sunflowers|8:45|16:20|Rie Sato|Ken Sato|Uncle
46|Jonas|Meyer|53|sunflowers|8:55|15:50|Heike Meyer|Franz Meyer|Grandfather
47|Sadia|Karim|20|ducklings|7:50|16:00|Farhana Karim|Imran Karim|Uncle
48|Otis|Bell|23|ducklings|8:05|16:20|Tara Bell|Walter Bell|Grandfather
49|Lena|Fischer|26|ducklings|8:20|16:50|Ute Fischer|Karl Fischer|Grandfather
51|Mateo|Vargas|28|ducklings|8:35|15:40|Elena Vargas|Ramon Vargas|Grandfather
52|Ayla|Demir|21|ducklings|8:45|16:10|Selin Demir|Emre Demir|Uncle
53|Nolan|Hughes|80|harbour|15:20|17:15|Erin Hughes|Dale Hughes|Grandfather
54|Ife|Balogun|96|harbour|15:20|17:30|Tola Balogun|Segun Balogun|Uncle
55|Clara|Jansen|88|harbour|15:25|17:05|Mieke Jansen|Pieter Jansen|Grandfather
56|Samir|Nasser|110|harbour|15:25|17:40|Rima Nasser|Fadi Nasser|Uncle
61|Mia|Dubois|22|acorns|7:50|16:00|Josee Dubois|Alain Dubois|Grandfather
62|Anton|Ilic|25|acorns|8:05|16:20|Vesna Ilic|Goran Ilic|Uncle
63|Esme|Fowler|27|acorns|8:20|16:45|Holly Fowler|Roger Fowler|Grandfather
64|Bilal|Rashid|19|acorns|8:35|15:40|Amal Rashid|Tariq Rashid|Uncle
65|Juno|Albrecht|9|chickadees|8:10|15:55|Silke Albrecht|Horst Albrecht|Grandfather
66|Dev|Malhotra|13|chickadees|8:25|16:05|Anjali Malhotra|Rohan Malhotra|Uncle
67|Nia|Thompson|16|chickadees|8:40|16:20|Kerry Thompson|Lloyd Thompson|Grandfather
68|Oskar|Lindholm|34|maples|8:15|16:05|Britta Lindholm|Sven Lindholm|Grandfather
69|Imogen|Clancy|40|maples|8:25|16:15|Nora Clancy|Pat Clancy|Grandfather
70|Yusuf|Aydin|45|maples|8:30|15:45|Leyla Aydin|Kemal Aydin|Grandfather
71|Cora|Whitman|52|maples|8:55|16:10|Jill Whitman|Ned Whitman|Uncle`;
/* id, centre, name, kind, registered early childhood educator (1) or not, PIN, room, starts, ends, registration, hired (months ago) */
const ONT_STAFF = `grace|mst|Grace Mensah|supervisor|1|2580||9:30|18:00|DEMO-10001|26
liam|mst|Liam Fraser|employee|1|1357|bees|7:00|15:30|DEMO-10002|14
keisha|mst|Keisha Rowe|employee|1|9513|bees|9:00|17:30|DEMO-10004|21
amara|mst|Amara Osei|employee|1|2468|tiny|8:00|16:30|DEMO-10003|19
jordan|mst|Jordan Lee|employee|0|3690|tiny|8:30|16:30||7
imani|mst|Imani Clarke|employee|1|7531|explorers|8:00|16:30|DEMO-10005|17
marek|mst|Marek Nowicki|employee|0|6284|explorers|9:30|18:00||9
dominic|mst|Dominic Reid|employee|1|8642|kinder|7:00|9:00|DEMO-10006|16
sam|mst|Sam Rivera|student|0|1470|explorers|8:30|12:30||0
rosa|mst|Rosa Bianchi|other|0||||||27
helene|lak|Helene Roy|supervisor|1|4826||9:00|17:30|DEMO-20001|28
farid|lak|Farid Nouri|employee|1|3957|ducklings|7:30|16:00|DEMO-20002|14
kelly|lak|Kelly Burke|employee|0|7193|ducklings|9:00|17:30||9
sunita|lak|Sunita Joshi|employee|1|8375|sunflowers|8:00|16:30|DEMO-20003|17
andre|lak|Andre Pereira|employee|1|6249|harbour|14:30|18:00|DEMO-20004|22
omar|hil|Omar Siddique|supervisor|1|5162||9:00|17:30|DEMO-30001|30
tess|hil|Tess Moran|employee|1|2749|acorns|7:30|16:00|DEMO-30002|20
paulo|hil|Paulo Ribeiro|employee|0|9438|acorns|9:00|17:30||8
yasmin|hil|Yasmin Farouk|employee|1|1684|chickadees|8:00|16:30|DEMO-30003|15
noel|hil|Noel Gauthier|employee|1|6527|maples|8:00|16:30|DEMO-30004|18`;

/* ---------- the ratio guard (src/Alaga.Ratios/RatioGuard.cs) ---------- */
/* S. 8(4): the ratio is reduced in the rest period, for toddler and preschool groups, and for the first 90 minutes after a
   centre opens and the last 60 before it closes. When the one it is in now ends, or null. */
const ontWindow = (r, g, t) => {
  if (g.naps && r.rest && t >= r.rest[0] && t < r.rest[0] + r.rest[1]) return r.rest[0] + r.rest[1];
  if (t < OPENS + 90) return OPENS + 90;
  return t >= CLOSES - 60 && t < CLOSES ? CLOSES : null;
};
/* How a room with these children, and this many staff who count, stands at a minute of the day. */
function ontGuard(r, kids, counting, t) {
  const own = ONT_GROUPS[r.group],
    ages = kids.map(k => ageMonths(k.dob, S.day)),
    young = ages.filter(m => m < own.from).length,
    children = n1(kids.length, 'child', 'children'),
    msgs = [];
  let g = own;
  if (young) {
    const youngest = Math.min(...ages);
    g = Object.values(ONT_GROUPS)
      .filter(x => youngest >= x.from && youngest < x.to)
      .pop();
    msgs.push({
      bad: true,
      text: `${r.name} has ${n1(young, 'child', 'children')} younger than ${own.a}. ${cap(own.a)} may include younger children only with the Ministry director's approval; until then ${g.name.toLowerCase()} rules apply to the whole room.`,
      src: `${ONT_REG}, s. 7(2) and s. 8(2) and (3).`,
    });
  }
  const window = ontWindow(r, g, t),
    until = g.rest ? window : null,
    [staff, n] = until ? [1, g.rest] : [g.staff, g.n],
    needs = x => Math.ceil((x * staff) / n),
    needed = needs(kids.length);
  if (counting < needed) {
    msgs.push({
      bad: true,
      text: `${r.name} needs ${needed} staff for ${children}${until ? `, even at the reduced ratio of 1:${g.rest}` : ''}; ${counting} signed in.`,
      src: until ? `${ONT_REG}, s. 8(1) and (4).` : `${ONT_REG}, s. 8(1) and Schedule 1.`,
    });
    if (window && !g.rest) msgs.push({ text: `${cap(g.a)} never runs at a reduced ratio.`, src: `${ONT_REG}, s. 8(1) and (4).` });
  }
  if (kids.length > g.max)
    msgs.push({ bad: true, text: `${r.name} has ${children}; ${g.a} may have at most ${g.max}.`, src: `${ONT_REG}, s. 8(1) and Schedule 1.` });
  return { g, until, needed, needs, most: Math.min(g.max, r.cap, Math.floor((Math.max(1, counting) * n) / staff)), msgs };
}
/* S. 8(6): two adults in the building from 6 children who aren't in an infant group, or from 4 infants. */
const ontAdults = byRoom => {
  let infants = 0,
    others = 0;
  for (const [id, n] of Object.entries(byRoom))
    if (room(id).group === 'inf') infants += n;
    else others += n;
  return Math.max(others >= 6 ? 2 : others && 1, infants >= 4 ? 2 : infants && 1);
};
const ontGroupOf = months => Object.keys(ONT_GROUPS).find(g => months < ONT_GROUPS[g].to) || 'sch';

/* The ages, in months, of the visits in Ontario's routine immunization schedule: the day the next record is due
   (src/Alaga.Web/Children/Immunizations.cs). */
const ONT_VISITS = [2, 4, 6, 12, 18, 48];
const ontNextVisit = (dob, on) => ONT_VISITS.map(m => addMonths(dob, m)).find(d => d > on) || null;

PLACES.ontario = {
  id: 'ontario',
  name: 'Ontario',
  org: 'Sunrise Childcare (demo)',
  main: 'mst',
  room: 'bees', // the classroom tablet's
  who: 'liam', // the educator who holds it
  kid: 'k11', // the child whose parent has the phone
  phones: '416-555-',
  centres: ONT_CENTRES,
  groups: ONT_GROUPS,
  rooms: ONT_ROOMS,
  kids: ONT_KIDS.split('\n').map(r => r.split('|')),
  staff: ONT_STAFF.split('\n').map(r => r.split('|')),
  holidays: ONT_HOLIDAYS,
  // The list of holidays reaches six months further. What changes on January 1, 2027 is in the demo, and starts that day.
  lastDay: '2027-06-30',
  billing: false, // Alaga doesn't make invoices for Ontario's centres yet
  without: ['sheet', 'occ', 'invoices', 'invoice', 'payments', 'childfees', 'charges', 'prices', 'claim'],

  /* ---------- the words that are Ontario's ---------- */
  kinds: {
    supervisor: 'Supervisor',
    employee: 'Employee',
    student: 'Student or volunteer (not an employee)',
    other: 'Other staff, such as a cook',
  },
  goals: ['Belonging', 'Well-being', 'Engagement', 'Expression'],
  goalWords: {
    shows: 'Foundations it shows',
    supports: 'Foundations it supports (optional)',
    needed: 'Choose at least one foundation it shows.',
  },
  portfolio: first =>
    `What the centre's educators saw ${first} do, and how it shows the four foundations of Ontario's "How does learning happen?": belonging, well-being, engagement and expression.`,
  /* Each policy and procedure the regulation has a centre keep: src/Alaga.Web/Staff/TrainingRules.cs */
  policies: [
    'Supervising children',
    'When a child goes missing',
    'Safe arrival and dismissal',
    'Severe allergies (anaphylaxis)',
    'Giving medication',
    'Sleep supervision',
    'Playground safety',
    'Serious occurrences',
    'Fire safety and evacuation',
    'Emergencies',
    'Program statement and prohibited practices',
    'Volunteers and students',
    "Parents' issues and concerns",
    'Police record checks',
    'Staff training and development',
    'Checking that policies are followed',
    'Waiting list',
  ],
  creds: {
    cert: 'College of Early Childhood Educators registration',
    aid: 'Standard first aid with infant and child CPR',
    check: 'Vulnerable sector check',
    decl: 'Offence declaration',
  },
  credShort: { cert: 'RECE registration', aid: 'First aid', check: 'Vulnerable sector check', decl: 'Offence declaration' },
  documents: ['Parent handbook', 'Program statement'],
  pages: {
    'Program statement': [
      [
        'How children learn here',
        'Children learn through play, with other children and with adults who listen to them. We follow "How does learning happen?", Ontario\'s guide for the early years.',
      ],
      [
        'Belonging and well-being',
        'Each room keeps the same educators through the year. Children go outside every day, rest when they need to and eat together.',
      ],
      ['Families', 'You see what your child did the same day. Tell us what your child loves at home, and we bring it into the room.'],
      ['What we never do', 'We never shame a child, leave a child alone as a punishment, or use food, sleep or the washroom as a reward or a punishment.'],
    ],
  },
  careKinds: [],
  emergencyRecords: false,
  zone: 'Eastern time',
  policyHint: `Ontario requires a written policy that explains how you decide the order of offers from your waitlist, and lets families see their child's place while keeping everyone's details private (${ONT_REG}, s. 75.1(2)). `,
  newVersion: 'Publishing a changed handbook or program statement makes a new version, and families sign again.',
  menuHint: `Ontario asks for the menus of this week and the next on the wall, with each substitution noted on every copy (${ONT_REG}, s. 43(1)).`,
  hoursHint: 'Reduced ratios at arrival and departure follow them',
  drillLog: `Records of fire drills and of fire alarm and equipment tests are to be kept at least 12 months (${ONT_REG}, s. 68(1)(e)). Alaga keeps them all, and they can't be changed: correct a mistake with a note on a new record.`,
  immunization(k) {
    // S. 35: src/Alaga.Web/Children/Immunizations.cs
    const { got, due, exempt, school } = k.immun;
    if (school) return "Attends school, so s. 35(1) doesn't apply.";
    if (!got)
      return k.start > S.day
        ? `No immunization record or exemption yet: needed before the first day, ${D.date(k.start)}.`
        : `No immunization record or exemption on file. ${ONT_REG}, s. 35 asks for one before a child starts.`;
    if (exempt) return `Medical exemption: the Statement of Medical Exemption was received ${D.date(got)}.`;
    if (!due) return `Immunization record received ${D.date(got)}. No update due before school.`;
    if (due <= S.day) return `Updated immunization record overdue since ${D.date(due)}: ask the family for it. Last record received ${D.date(got)}.`;
    if (daysBetween(S.day, due) <= 30) return `Updated immunization record due ${D.date(due)}. Last record received ${D.date(got)}.`;
    return `Immunization record received ${D.date(got)}. Updated record due ${D.date(due)}.`;
  },

  /* ---------- the people you can be ---------- */
  people: {
    // `at` lists the centres they work with.
    director: {
      name: 'Grace Mensah',
      role: 'Director',
      email: 'grace.mensah@example.com',
      at: ['mst'],
      device: 'browser',
      where: 'Sunrise Main Street',
      what: 'Runs one centre from the office.',
    },
    educator: {
      name: 'Liam Fraser',
      role: 'Educator',
      email: 'liam.fraser@example.com',
      at: ['mst'],
      device: 'tablet',
      where: 'Busy Bees room',
      what: 'Works on the classroom tablet.',
    },
    parent: {
      name: 'Ana Santos',
      role: 'Parent',
      email: 'ana.santos@example.com',
      at: ['mst'],
      device: 'phone',
      where: "Maya's mother",
      what: "Follows Maya's day by phone.",
    },
    owner: {
      name: 'Colette Adair',
      role: 'Owner',
      email: 'colette.adair@example.com',
      at: ['mst', 'lak', 'hil'],
      device: 'browser',
      where: 'All 3 centres',
      what: 'Sees every centre side by side.',
    },
    regional: {
      name: 'Tobias Renner',
      role: 'Regional manager',
      email: 'tobias.renner@example.com',
      at: ['lak', 'mst'],
      device: 'browser',
      where: '2 of the 3 centres',
      what: 'Looks after Lakeshore and Main Street.',
    },
    family: {
      name: 'Meera Rao',
      role: 'New family',
      email: 'meera.rao@example.com',
      at: ['mst'],
      device: 'phone',
      where: 'Looking for a place',
      what: 'Asks for a place, then gets an offer.',
    },
  },
  about: {
    director:
      "Grace runs Sunrise Main Street, so the rules you see are Ontario's. She sees every page for her own centre: who is here, ratios, staff, safety and families.",
    educator:
      'Liam works in the Busy Bees room. The tablet stays in the classroom, and each person unlocks it with their own PIN. In a browser he sees only Rooms, Children, Observations and Planner.',
    parent: "Ana is Maya's mother. She sees Maya only: the day as it happens, messages, documents and emails.",
    owner:
      'Colette owns the organisation. She sees all three centres side by side, and can open every page of each one. Change the centre at the top of a page.',
    regional: 'Tobias looks after two of the three centres. Same pages as a director, for both centres, without billing or the organisation page.',
    family:
      "Meera isn't a customer yet and has no account. She fills in the centre's inquiry form, and everything after that reaches her by email. In the app she chooses a password once she accepts a place; the demo skips that.",
    together: "Grace's office, Liam's tablet and Ana's phone share one day. Change something on one and watch the others.",
  },
  asks: {
    first: 'Kiran',
    last: 'Rao',
    months: 20,
    notes: 'Kiran naps once a day, after lunch.',
    second: 'Sunil Rao',
    rel: 'Grandfather',
    phones: ['416-555-0477', '416-555-0478'],
  },
  gap: { away: 'jordan', note: 'Moving day', spare: 'marek', from: 'explorers', to: 'tiny', s: '08:30', e: '16:30' },
  tasks: () => [
    TASKS.lunch(),
    TASKS.ratio('keisha', 'In Busy Bees, sign Keisha out. Any time but the rest period, 12:30 to 2:30 PM, when the ratio is lower.'),
    TASKS.pickup('k14', 'Then release her to her mother, Rachel.'),
    TASKS.message(),
    TASKS.incident(),
    TASKS.place(),
    TASKS.occurrence(
      'The public health unit declared an outbreak of a stomach illness in one of our preschool rooms, after three children were ill in two days.',
    ),
    TASKS.hazard(),
    TASKS.dayoff("That leaves Tiny Steps one short. Take Marek's Friday shift out of Little Explorers."),
    TASKS.menu("A lunch Maya can't have", 'peanuts'),
  ],

  /* ---------- the day ---------- */
  afterSchool: ['kinder', 'harbour'],
  days: { k27: [1, 3, 5] }, // Isaac comes on Mondays, Wednesdays and Fridays
  mornings: { k31: [435, 505], k33: [445, 505], k36: [440, 505] }, // before school too
  second: { dominic: [885, 1080, 'kinder'] }, // back for the afternoon
  early: { staff: 'keisha', week: 7, day: 4, until: 900 }, // leaves early next Thursday
  forgot: 'marek', // to clock out, two weeks ago
  pickups: { k11: 'e', k12: 'e', k22: 'e', k46: 'e', k63: 'e' }, // fetched by the emergency contact
  breaks: [
    [720, 'marek', 'tiny'],
    [720, 'amara', null],
    [750, 'amara', 'tiny'],
    [750, 'jordan', null],
    [765, 'keisha', null],
    [780, 'jordan', 'tiny'],
    [780, 'marek', 'explorers'],
    [785, 'imani', null],
    [795, 'keisha', 'bees'],
    [815, 'imani', 'explorers'],
  ],
  times: { tiny: { lunch: 700, activity: 645 }, bees: { lunch: 710 }, explorers: { lunch: 717 } },
  away: [],
  noPhotos: ['k12'],
  noEmail: ['Thuy Nguyen', 'Astrid Dalgaard', 'Abby Stone', 'Selin Demir', 'Jill Whitman'],
  badLunch: 'Rice noodles with peanut sauce',
  overs: { mst: [2, 3], lak: [4, 1] }, // quarter hours over ratio this month, once so many days have passed
  activities: {
    bees: ['Water table', 'Painting with sponges', 'Building a block road', 'Music circle', 'Story walk'],
    tiny: ['Baskets of soft things to touch', 'Songs with shakers', 'Mirror play on the mat', 'Stacking cups', 'Stroller walk to the park'],
    explorers: ['Marble ramps', 'Planting beans in jars', 'Baking scones with Rosa', 'Building a ferry from boxes', 'Drawing maps of the playground'],
    kinder: ['Board games', 'Clay animals', 'Obstacle course in the gym', 'Paper airplanes', 'Comic strips'],
  },
  activityText: {
    'Building a block road': 'For the toy cars, with ramps.',
    'Music circle': 'Shakers and the hello song; each child picks a verse.',
    'Story walk': 'Around the block, stopping at each page of the story.',
    'Building a ferry from boxes': 'The big boxes are in the hallway. Everyone makes a ticket first.',
  },
  papers(m, { day, id, paper }) {
    // what is on file about someone on the staff
    const back = n => addDays(day, -n),
      n = m.name.length,
      file = (type, on, no, ends = null) => {
        const own = id('c');
        m.creds.push({ id: own, type, on, ends, no: no.replace('#', own.slice(1)) });
      },
      registered = back(40 + ((n * 23) % 280)),
      check = addDays(m.since, -12),
      aid = { liam: 20, jordan: -10 }[m.id] ?? 150 + ((n * 37) % 600);
    if (m.level) file('cert', registered, paper, addMonths(registered, 12));
    if (m.kind === 'supervisor' || m.kind === 'employee') file('aid', addMonths(back(-aid), -36), 'FA-DEMO-#', back(-aid));
    file('check', check, 'VSC-DEMO-#');
    // A declaration each year after the check. Keisha's next one is due soon.
    let signed = null;
    for (let d = addMonths(check, 12); d <= day; d = addMonths(d, 12)) signed = d;
    if (m.id === 'keisha') signed = back(356);
    if (signed) file('decl', signed, '');
    if (m.kind === 'student') return;
    const [supervising, missing, ...older] = this.policies;
    for (const p of older) if (m.id !== 'jordan' || !/allergies|medication/.test(p)) m.trained[p] = back(m.id === 'jordan' ? 60 : 75);
    m.trained['Playground safety'] = back(45);
    // The two policies that are new in 2027 are taught at a staff meeting that January. Jordan missed it.
    const met = '2027-01-13';
    if (day > met && m.id !== 'jordan') m.trained[supervising] = m.trained[missing] = met;
  },
  /* What is particular to this morning. S is the day being made. */
  fill(S, { day, id, at, back, last, ob, wait, log, person }) {
    const K = S.kids;
    K.k11.health.push({
      id: id('h'),
      kind: 'Allergy',
      what: 'Peanuts',
      severe: true,
      todo: 'Two EpiPen Jr in the red bag on the Busy Bees coat hook. Give one, call 911, then her mother.',
    });
    K.k21.health.push({
      id: id('h'),
      kind: 'Medical condition',
      what: 'Asthma',
      severe: false,
      todo: 'Blue inhaler and spacer in his cubby, two puffs if he is wheezing.',
    });
    K.k48.health.push({ id: id('h'), kind: 'Allergy', what: 'Penicillin', severe: false, todo: 'Tell anyone who treats him.' });
    K.k61.health.push({ id: id('h'), kind: 'Dietary need', what: 'Vegetarian', severe: false, todo: 'The kitchen sends a plate with her name on it.' });
    K.k14.contacts.push({
      id: 'k14f',
      name: 'Victor Martin',
      rel: 'Father',
      phone: '',
      email: '',
      guardian: false,
      emergency: false,
      pickup: 'never',
      note: `Court order of ${D.date(addMonths(day, -5))} (demo). Copy in the office file. Call the director if he arrives.`,
    });
    for (const k of ['k31', 'k33', 'k36']) K[k].school = 'Dominic walks him to the school across the street';
    for (const k of Object.values(K)) {
      // the record was there before the first day, and was renewed after each visit since
      if (this.afterSchool.includes(k.room)) k.immun = { school: true };
      else {
        let got = addDays(k.start, -3),
          due = ontNextVisit(k.dob, got);
        while (due && due <= day) {
          got = addDays(due, 6) < day ? addDays(due, 6) : day;
          due = ontNextVisit(k.dob, got);
        }
        k.immun = { got, due };
      }
    }
    K.k15.immun = { got: addDays(day, -200), due: addDays(day, -10) };
    K.k16.immun = { got: K.k16.start, exempt: true };

    ob(2, ['k11', 'k13'], 'Built a tower of six blocks with Aria and counted them out loud together.', [0, 2], 'Liam Fraser');
    ob(4, ['k11'], 'Was upset at drop-off and settled with her blanket and a story after about ten minutes.', [1], 'Keisha Rowe', false);
    ob(9, ['k11'], 'Poured water between two cups at the water table, slowly, without spilling.', [1, 2], 'Liam Fraser');
    ob(28, ['k11'], 'Waved and said "bye-bye" to each friend at pickup.', [0, 3], 'Keisha Rowe');
    ob(1, ['k12'], 'Climbed the low steps and slid down on his own, then went again.', [1], 'Liam Fraser', false);
    ob(5, ['k14', 'k18'], 'Pretended to cook soup for the educators and served it in bowls.', [3, 0], 'Keisha Rowe');
    ob(3, ['k21'], 'Lined up the marbles by size and told us which one was the biggest.', [2, 3], 'Imani Clarke');
    ob(2, ['k22', 'k24'], 'Took turns being the captain of the box ferry, and wrote tickets for everyone.', [0, 3], 'Imani Clarke');
    ob(6, ['k1'], 'Reached for the mirror, saw herself and laughed.', [3], 'Amara Osei');

    const fell = back(3),
      bumped = back(9);
    S.inc.push(
      {
        id: id('i'),
        kid: 'k13',
        at: at(fell, 645),
        where: 'The playground',
        what: 'Tripped on the edge of the sandbox.',
        injury: 'A small scrape on the left knee.',
        aid: 'Cleaned with water, and a bandage.',
        told: 'Grace Mensah',
        by: 'Keisha Rowe',
        logged: at(fell, 656),
        signed: null,
      },
      {
        id: id('i'),
        kid: 'k21',
        at: at(bumped, 632),
        where: 'Little Explorers',
        what: 'Bumped his forehead on a shelf while picking up a marble.',
        injury: 'A small red mark above the left eyebrow.',
        aid: 'Cold pack for ten minutes.',
        told: 'Grace Mensah',
        by: 'Imani Clarke',
        logged: at(bumped, 645),
        signed: { name: 'Sylvie Tremblay', at: at(bumped, 978) },
      },
    );
    S.left.push({ kid: 'k25', day: openDay(addDays(day, -14), 1), in: 520 });
    S.gaps.push({ kid: 'k1', text: `${D.date(back(3))}: no check for 40 minutes, from 1:00 PM to 1:40 PM. Tiny Steps checks every 15 minutes.` });
    S.auths.push({
      id: id('a'),
      kid: 'k24',
      name: 'Amoxicillin',
      amount: '4 mL',
      times: [720],
      from: back(2),
      to: addDays(day, 5),
      note: 'With food.',
      by: 'Clara Moura',
      on: at(back(2), 492),
    });
    const cold = [10, 11, 0, 1, 2, 3].includes(du(day).getUTCMonth());
    S.ann.push(
      {
        id: id('n'),
        centre: 'mst',
        to: 'explorers',
        title: 'A stomach illness in Little Explorers',
        text: 'Three children in Little Explorers were ill this week, and public health has declared an outbreak. Please keep your child home if they are ill, and until 48 hours after it stops. The room is cleaned twice a day and stays apart from the others.',
        at: at(day, 415),
        by: 'Grace Mensah',
        emails: 6,
      },
      {
        id: id('n'),
        centre: 'mst',
        to: 'all',
        title: cold ? 'Boots at the door' : 'Sun hats and water',
        text: cold
          ? "Boots stay at the door now. Please leave a pair of indoor shoes with your child's name on them in the cubby."
          : "We are outside most of the day now. Please send a sun hat and a water bottle with your child's name on them.",
        at: at(back(3), 552),
        by: 'Grace Mensah',
        emails: 22,
      },
    );
    const signs = (kind, title, on, not) => {
      const doc = { id: id('d'), centre: 'mst', kind, title, ver: 1, at: at(back(on), 600), by: 'Grace Mensah', what: '', signed: {} };
      Object.values(K)
        .filter(k => k.centre === 'mst' && !not.includes(k.id))
        .forEach((k, i) => {
          doc.signed[k.id] = { name: k.contacts[0].name, at: at(back(on - 1 - (i % 6)), 1000 + ((i * 17) % 200)) };
        });
      S.docs.push(doc);
    };
    const year = +day.slice(0, 4) + (day.slice(5, 7) > '06' ? 1 : 0);
    signs('Parent handbook', `Parent handbook ${year}`, 8, ['k11', 'k15', 'k32']);
    signs('Program statement', `Program statement ${year}`, 20, ['k32']);

    wait('Mila', 'Kowalczyk', 4, 3, 'Ewa Kowalczyk', 'Parental leave ends then.', 34);
    wait('Theo', 'Haddad', 15, 4, 'Nadia Haddad', "Amir's younger brother.", 6, { priority: 'Sibling at the centre', days: [1, 2, 3] });
    wait('Elena', 'Petrova', 38, 2, 'Irina Petrova', '', 19);
    wait('Tomas', 'Duarte', 20, 1, 'Ines Duarte', 'Three days a week would work too.', 11);
    S.policy.mst =
      "Brothers and sisters of children already at Sunrise Main Street, and children of our staff, are offered a place first. Everyone else is offered a place in the order they asked, as a place opens in their child's age group. There is no fee to join or stay on the waitlist. Use the link in your email to see your child's place at any time.";
    S.policy.lak = S.policy.hil = 'Everyone in the order they asked. There is no fee to join or stay on the waitlist.';

    // The outbreak keeps three children home today, on the days they come.
    for (const k of ['k23', 'k25', 'k26']) if (S.att[k].st === 'due') Object.assign(S.att[k], { st: 'absent', why: 'Stomach illness' });
    ontSafety(S, { day, id, at, last });

    person('Helene Roy', 'helene.roy@example.com', 'Director', 'Sunrise Lakeshore');
    person('Omar Siddique', 'omar.siddique@example.com', 'Director', 'Sunrise Hillside');
    for (const k of ['k12', 'k13', 'k14', 'k21', 'k22']) person(K[k].contacts[0].name, K[k].contacts[0].email, 'Parent', 'Sunrise Main Street');
    log(back(3), 552, 'Grace Mensah', `Announcement sent: ${S.ann[1].title}`, ['To: every family at Sunrise Main Street']);
    log(back(3), 656, 'Keisha Rowe', 'Incident report: Aria Chen', ['What happened: Tripped on the edge of the sandbox.']);
    log(back(2), 492, 'Clara Moura', 'Medication authorized for Beatriz Moura: Amoxicillin', ['Amount: 4 mL', 'Times: 12:00 PM']);
    log(back(2), 905, 'Liam Fraser', 'Observation logged: Maya Santos, Aria Chen');
    log(last, 890, 'Liam Fraser', 'Observation logged: Leo Okafor');
    log(last, 941, 'Jordan Lee', 'Time off asked for', [`Day: ${D.day(S.off[0].from)}`, 'Note: Moving day']);
    const came = Object.values(K).filter(k => k.centre === 'mst' && k.week[dow(last)]).length - 3; // three were ill
    log(last, 1050, 'Alaga', `Daily reports sent: ${came} children`, ['Scheduled for 5:30 PM']);
    log(day, 415, 'Grace Mensah', 'Announcement sent: A stomach illness in Little Explorers', ['To: the families in Little Explorers']);
    log(day, 417, 'Grace Mensah', 'Serious occurrence started: Category 5: Unplanned disruption of service (Outbreak)');
  },
  /* What people do by themselves today, besides coming and going. */
  today(add) {
    add(485, 'message', {
      kid: 'k11',
      from: 'Ana Santos',
      text: 'My mother is picking Maya up today, at about 4:30. Is there anything we should bring back tomorrow?',
    });
    add(566, 'message', { kid: 'k17', from: 'Nadia Haddad', text: 'Amir has new indoor shoes. They have a red star on the heel.' });
    add(573, 'reply', { kid: 'k17', by: 'Keisha Rowe', text: 'Found them, thank you. They are in his cubby with his name on them.' });
    add(641, 'photo', { kids: ['k11', 'k13'], img: 'blocks', text: 'The tallest tower this week', by: 'Liam Fraser' });
    add(655, 'photo', { kids: ['k22', 'k24'], img: 'paint', text: 'A sail for the box ferry', by: 'Imani Clarke' });
    add(722, 'dose', { auth: 'k24', by: 'Imani Clarke' });
  },

  /* ---------- the rules, as each room and the building stand now ---------- */
  /* The supervisor never counts in the demo: each centre is licensed for so many children that it needs 7 or more full-time
     staff (s. 8(5)). A student who isn't an employee never counts either (s. 11). */
  counts: m => m.kind === 'employee',
  roomNow(rid) {
    const r = room(rid),
      kids = kidsIn(rid),
      adults = staffIn(rid),
      counting = adults.filter(m => P.counts(m)).length,
      { g, until, needed, needs, most, msgs } = ontGuard(r, kids, counting, S.now),
      students = adults.filter(m => m.kind === 'student').length;
    if (adults.some(m => m.kind === 'supervisor')) msgs.push({ text: "The supervisor doesn't count toward the ratio right now.", src: `${ONT_REG}, s. 8(5).` });
    if (students)
      msgs.push({
        text:
          students === 1
            ? "1 student who isn't an employee doesn't count toward the ratio."
            : `${students} students who aren't employees don't count toward the ratio.`,
        src: `${ONT_REG}, s. 11.`,
      });
    if (kids.length && students && students === adults.length)
      msgs.push({ bad: true, text: "Children are left with only a volunteer or a student who isn't an employee.", src: `${ONT_REG}, s. 11(1).` });
    const over = msgs.some(m => m.bad),
      empty = !kids.length && !adults.length,
      limit = !over && (counting < needs(kids.length + 1) || kids.length + 1 > g.max),
      spare = most - kids.length;
    return {
      r,
      kids,
      adults,
      counting,
      needed,
      msgs,
      over,
      limit,
      line: until
        ? `Reduced ${g.name.toLowerCase()} ratio 1:${g.rest} until ${D.time(until)}, groups of up to ${g.max}`
        : `${g.name} ratio ${g.staff}:${g.n}, groups of up to ${g.max}`,
      short: over
        ? 'Over ratio'
        : empty
          ? 'Nobody here now'
          : limit
            ? 'At the limit'
            : `Within ratio, ${spare > 0 ? `room for ${spare} more` : 'no room for another child'}`,
      full: Math.min(1, kids.length / Math.max(1, most)),
      empty,
    };
  },
  premises(c) {
    // s. 8(6): everyone in the building is one of the adults, the cook and the student too
    const byRoom = Object.fromEntries(roomsOf(c).map(r => [r.id, kidsIn(r.id).length])),
      kids = Object.values(byRoom).reduce((a, b) => a + b, 0),
      need = ontAdults(byRoom),
      here = onDuty(c).length;
    return here >= need ? [] : [{ bad: true, text: P.tooFew(need, kids, `${here === 1 ? '1 is' : `${here} are`} here`), src: `${ONT_REG}, s. 8(6).` }];
  },
  tooFew: (need, kids, here) => `The centre needs at least ${n1(need, 'adult')} on the premises for ${n1(kids, 'child', 'children')}; ${here}.`,

  mayRest: g => g.naps,
  restMax: 120, // minutes
  restHint: 'During the rest period, a toddler or preschool room may run at a reduced ratio.',
  napHint: `While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one. Ontario requires checks of each sleeping child in infant and toddler groups, as often as your sleep policy says (${ONT_REG}, s. 33.1).`,
  ratio: g => `${g.staff}:${g.n}`,
  qualify: g => `${g.of} staff`,
  roomRules: () => '',

  /* ---------- the schedule's check ---------- */
  hourFine: (r, kids, staff, t) => !ontGuard(r, kids, staff, t).msgs.some(m => m.bad),
  adultsNeeded: ontAdults,
  roomProblem(r, [{ first }], kidsAt) {
    const { text, src } = ontGuard(r, kidsAt(first.t), first.staff, first.t).msgs.find(m => m.bad);
    return `At ${D.time(first.t)}: ${text.replace(' signed in.', ' scheduled.')} ${src}`;
  },
  premisesProblem([{ first }], byRoom) {
    const here = first.staff === 1 ? '1 is' : `${first.staff} are`;
    return `At ${D.time(first.t)}: ${P.tooFew(ontAdults(byRoom(first.t)), first.kids, `${here} scheduled`)} ${ONT_REG}, s. 8(6).`;
  },
  duty: () => [],
  scheduleNote: `Each hour shows the most children expected from their usual weeks, and the fewest staff scheduled who count toward the ratio (${ONT_REG}, s. 8 and Schedule 1). A break isn't placed in the day, so plan cover for it.`,

  /* ---------- staff records: src/Alaga.Web/Staff/StaffCredentials.cs ---------- */
  credStates(m) {
    const t = S.day,
      out = [],
      add = (type, text, alert = '', ends = null) => out.push({ type, alert, text, ends, latest: cred(m, type) }),
      dated = (type, due, over, soon, fine) =>
        add(type, due < t ? over : due <= addDays(t, 30) ? soon : fine, due < t ? 'over' : due <= addDays(t, 30) ? 'soon' : '', due),
      reg = cred(m, 'cert'),
      aid = cred(m, 'aid'),
      check = cred(m, 'check'),
      signed = cred(m, 'decl');
    if (reg) {
      const on = D.date(reg.ends);
      dated(
        'cert',
        reg.ends,
        `Renewal was due ${on}: check the College's public register before counting them as qualified.`,
        `Renewal due ${on}.`,
        `Registered; renewal due ${on}.`,
      );
    } else add('cert', 'Not needed: not recorded as a registered early childhood educator.');
    if (m.kind === 'supervisor' || m.kind === 'employee') {
      const on = D.date(aid.ends);
      dated('aid', aid.ends, `Expired ${on}: ${ONT_REG}, s. 58(2) asks for a valid certification.`, `Expires ${on}.`, `Valid until ${on}.`);
    } else add('aid', aid ? `Valid until ${D.date(aid.ends)}; not needed for their kind of staff.` : 'Not needed for their kind of staff (s. 58(2)).');
    // s. 62: a new check every five years, and a declaration each year in between, no later than 15 days after the anniversary
    const renew = addMonths(check.on, 60),
      by = D.date(renew),
      counts = signed && signed.on >= check.on,
      since = counts ? signed.on : check.on,
      next = addDays(addMonths(since, 12), 15),
      on = D.date(next);
    dated(
      'check',
      renew,
      `A new check was due by ${by} (${ONT_REG}, s. 62(1)(a)).`,
      `A new check is due by ${by}.`,
      `Dated ${D.date(check.on)}; a new check is due by ${by}.`,
    );
    if (next >= renew) add('decl', `Not needed before the new check, due by ${by}: none is needed in a year with a check (s. 62(1)(b)).`);
    else
      dated(
        'decl',
        next,
        `A declaration was due by ${on} (${ONT_REG}, s. 62(2)).`,
        `A declaration is due by ${on}.`,
        `${counts ? 'Last declaration' : 'Check'} ${D.date(since)}; the next declaration is due by ${on}.`,
      );
    return out;
  },
  qualified: m => (m.level ? 'Registered early childhood educator (RECE)' : 'Not qualified'),
  staffing: list => `<p>${list.length} current staff, ${list.filter(m => m.level).length} qualified.</p>`,
  credLabelsVary: true,
  certExpires: true,
  credForm: type =>
    ({
      cert: {
        dated: 'Registered or renewed on',
        on: 'Registered or renewed on',
        ends: 'Renewal due',
        lasts: 12,
        no: 'College registration number',
        when: 'Enter the day: registered or renewed on.',
        until: 'Enter the day the registration is due for renewal, as the College shows it.',
      },
      aid: {
        dated: 'Certified on',
        on: 'Certified on',
        ends: 'Expires on',
        lasts: 36,
        no: 'Certificate number',
        when: 'Enter the day: certified on.',
        until: 'Enter the day the certificate expires, as printed on it.',
      },
      check: { dated: 'Date of the check', on: 'Date of the check', no: 'Check number', when: 'Enter the day: date of the check.' },
      decl: { dated: 'Signed on', on: 'Signed on', no: 'Reference', when: 'Enter the day: signed on.' },
    })[type],
  toTrain: m => (m.kind === 'student' ? [] : P.policies),
  trainingIsAsked: () => S.day >= ONT_2027,
  trainingAsks: () =>
    `<p>${P.trainingIsAsked() ? 'Ontario' : 'From January 1, 2027, Ontario'} asks that your staff be trained on every policy and procedure the regulation has you keep (${ONT_REG}, s. 58(1.1)). It doesn't say how often, so your own training policy sets that.</p>`,

  /* ---------- the waitlist: by the age group the child will be in on the day they'd start ---------- */
  waits: Object.keys(ONT_GROUPS),
  groupOf: (w, months) => ontGroupOf(months),
  waitGroup: (w, months) => ontGroupOf(months),
  waitTitle: g => ONT_GROUPS[g].name,

  /* ---------- the inspection page ---------- */
  found: c => [
    FOUND.incidents(c),
    FOUND.staff(c),
    ...(P.trainingIsAsked() ? [FOUND.training(c)] : []),
    FOUND.sleep(c, ` (${ONT_REG}, s. 33.1)`),
    FOUND.left(c),
    FOUND.immunization(c),
    FOUND.documents(c),
    FOUND.occurrences(c),
  ],

  /* ---------- the safety page ---------- */
  safety: [rollCalls, seriousOccurrences, yearlyAnalysis, drills, hazards],
  drillsDue(c) {
    // s. 68(2): a fire drill every month. S. 68.2(3): a missing child drill every three months, from 2027.
    const ym = monthOf(S.day),
      end = monthEnd(ym),
      held = drillThisMonth(c),
      missed = drillsMissed(c),
      say = (text, tone, src) => ({ text, tone, src }),
      fire = `${ONT_REG}, s. 68(2)`,
      missing = `${ONT_REG}, s. 68.2(3), from January 1, 2027`,
      out = [
        held
          ? say(`Fire drill: done this month, ${D.monthDay(dayOf(held.at))}.`, 'okt', fire)
          : say(`Fire drill: none yet in ${D.month(ym)}; due by ${D.monthDay(end)}.`, daysBetween(S.day, end) <= 7 ? 'warnt' : '', fire),
      ];
    if (missed.length) out.push(say(`None recorded in: ${missed.map(D.month).join(', ')}.`, 'badt', fire));
    if (S.day < ONT_2027) return [...out, say('Missing child drills are required from January 1, 2027, at least once every 3 months.', '', missing)];
    const lastOne = S.drills
        .filter(x => x.centre === c && x.kind === 'Missing child drill' && dayOf(x.at) >= ONT_2027)
        .map(x => dayOf(x.at))
        .sort()
        .pop(),
      due = lastOne ? addMonths(lastOne, 3) : '2027-03-31';
    return [
      ...out,
      say(
        `Missing child drill: due by ${D.date(due)} (${lastOne ? `last on ${D.date(lastOne)}` : 'none recorded yet'}).`,
        daysBetween(S.day, due) <= 14 ? 'warnt' : lastOne ? 'okt' : '',
        missing,
      ),
    ];
  },
};

/* The drills held, the serious occurrences and the hazards. */
function ontSafety(S, { day, id, at, last }) {
  const ym = monthOf(day),
    leads = { mst: 'Grace Mensah', lak: 'Helene Roy', hil: 'Omar Siddique' },
    drill = (c, kind, on, secs, note = '') =>
      S.drills.push({
        id: id('l'),
        centre: c,
        kind,
        at: on,
        secs,
        kids: secs ? { mst: 14, lak: 11, hil: 10 }[c] : null,
        staff: secs ? 5 : null,
        note,
        by: leads[c],
      });
  for (const c of Object.keys(ONT_CENTRES)) {
    // a fire drill every month; Main Street missed the last one
    for (let i = 6; i >= (c === 'mst' ? 2 : 1); i--) drill(c, 'Fire drill', at(firstOpen(monthOf(addMonths(ym + '-01', -i)) + '-10'), 615), 150 + i * 7);
    if (c !== 'mst' && +day.slice(8) > 12) drill(c, 'Fire drill', at(firstOpen(ym + '-08'), 615), 158);
    drill(
      c,
      'Fire alarm system test',
      at(firstOpen(monthOf(addMonths(ym + '-01', -2)) + '-03'), 960),
      null,
      'Yearly inspection by the alarm company; all devices sounded.',
    );
    if (day > '2027-02-10') drill(c, 'Missing child drill', at(openDay(addDays(day, -25), -1), 640), 264, 'The child was "found" in the coat room.');
  }

  const occurrence = (kind, sub, happened, aware, what, did, steps, notice) => {
    const o = {
      id: id('q'),
      centre: 'mst',
      cat: kind,
      sub,
      at: happened,
      aware,
      what,
      did,
      by: 'Grace Mensah',
      started: aware + 17,
      steps: {},
      notices: notice ? [{ summary: notice[0], action: notice[1], by: 'Grace Mensah', at: notice[2] }] : [],
      updates: [],
    };
    for (const [key, when, ref = ''] of steps) o.steps[key] = { at: when, ref, note: '', by: 'Grace Mensah' };
    S.occ.unshift(o);
  };
  // Both happened on a day whose next day the centre was open too.
  const openPair = d => (isOpen(d) && isOpen(addDays(d, 1)) ? d : openPair(addDays(d, 1))),
    flood = at(openPair(addDays(day, -118)), 460),
    gate = at(openPair(addDays(day, -47)), 620),
    dayAfter = (when, mins) => at(addDays(dayOf(when), 1), mins);
  occurrence(
    5,
    'Flood',
    flood,
    flood,
    'Before opening, a pipe burst in the Tiny Steps washroom and water covered the floor. The infants were cared for in Little Explorers until their families came.',
    'The water was turned off, the room closed for the day, and the plumber called; families of the infants were phoned to pick up early.',
    [
      ['tell', flood + 60],
      ['report', dayAfter(flood, 580), 'DEMO-SO-0977'],
      ['post', dayAfter(flood, 760)],
    ],
    [
      'A pipe burst in the infant room before opening. The room was closed for the day and the infants were cared for in another room until picked up.',
      'The water was turned off, the room closed for the day, and the plumber called; families of the infants were phoned to pick up early.',
      dayAfter(flood, 700),
    ],
  );
  occurrence(
    4,
    'Missing, child found',
    gate,
    gate,
    "During outdoor play, Leo Okafor walked through the north gate, which hadn't latched, and was found on the sidewalk by the fence within two minutes.",
    'Leo was brought inside and checked over; his parents were called; a staff member kept the gate closed for the rest of the day.',
    [
      ['tell', gate + 60],
      ['report', gate + 180, 'DEMO-SO-1042'],
      ['post', dayAfter(gate, 495)],
    ],
    [
      'A toddler left the outdoor play space through a gate that had not latched and was found next to the fence within two minutes, unhurt.',
      'The child was brought inside and checked over; the parents were called; a staff member kept the gate closed for the rest of the day.', // names nobody
      gate + 300,
    ],
  );
  // The one that is still open: the ministry is to have the report within 24 hours of the supervisor becoming aware.
  occurrence(
    5,
    'Outbreak',
    at(last, 1015),
    at(day, 400),
    'The public health unit emailed at the end of the day: after three children in Little Explorers were ill in two days, it has declared an outbreak of a stomach illness. The email was read this morning.',
    'Little Explorers stays apart from the other rooms. Its toys, tables and door handles are cleaned twice a day, and everyone washes their hands at the door.',
    [['tell', at(day, 415)]],
  );

  const hazard = (where, what, did, found, common, removed) =>
    S.hazards.push({
      id: id('y'),
      centre: 'mst',
      where,
      what,
      did,
      found: dayOf(found),
      common,
      by: 'Grace Mensah',
      at: found,
      told: null,
      removed: null,
      next: [],
      ...removed,
    });
  hazard(
    'Outdoor play space, north gate',
    "The gate's latch doesn't always close on its own.",
    'A staff member stays at the gate during outdoor play until a self-closing latch is fitted; the latch is ordered.',
    gate + 75,
    false,
  );
  const shut = at(firstOpen(addDays(day, -30)), 545);
  hazard('Kitchen', 'Cleaning products were in the unlocked cupboard under the sink.', 'Moved to the locked cabinet.', shut, true, {
    removed: dayOf(shut),
    next: [{ what: 'Removed', at: shut + 50, by: 'Grace Mensah', note: 'Everything is in the locked cabinet; staff reminded at the team meeting.' }],
  });
}

/* What the emails to a family say, in the app's own words. Each names what writes it in src/Alaga.Web: when that
   changes, change it here too. In a body, LINK stands where the app's email has its link. */
const LINK = Symbol('link');
const ours = () => S.centres[P.main].name;
const sentAt = at => `Sent at ${D.time(minsOf(at))} on ${D.day(dayOf(at))}.`;
const MAIL = {
  // Reports/ReportSending.cs
  report: (day, entries) => ({
    subject: `${theirs()}'s daily report for ${D.day(day)}`,
    body: [
      `Here is ${theirs()}'s day at ${ours()} on ${D.dayYear(day)}.`,
      entries.map(e => `${D.time(e.t)}: ${e.text}`).join('\n'),
      'You can also read it in Alaga:',
    ],
    link: day === S.day ? { text: `Open ${theirs()}'s page`, to: 'child' } : { text: 'Open the report', to: 'report', id: day },
  }),
  // Reports/SupplyAlertSending.cs
  supply: (alert, at) => ({
    subject: `Supply alert for ${theirs()}`,
    body: [`${ours()} asks you to bring something for ${theirs()}:`, alert, `${sentAt(at)}\nYou can also see it in Alaga:`],
    link: { text: `Open ${theirs()}'s page`, to: 'child' },
  }),
  // Incidents/IncidentService.cs
  incident: i => ({
    subject: `Incident report for ${theirs()}: please read and sign`,
    body: [
      `${ours()} logged an incident involving ${theirs()} at ${D.time(minsOf(i.at))} on ${D.day(dayOf(i.at))}.`,
      [`Where: ${i.where}`, `What happened: ${i.what}`, `Injury: ${i.injury || 'None'}`, ...(i.aid ? [`First aid given: ${i.aid}`] : [])].join('\n'),
      'Please read the report and sign it in Alaga:',
    ],
    link: { text: 'Read the report', to: 'incident', id: i.id },
  }),
  // Messages/MessageService.cs
  message: m => ({
    subject: `New message from ${ours()} about ${theirs()}`,
    body: [`${m.name} at ${ours()} wrote about ${theirs()}:`, m.text, `${sentAt(m.at)}\nTo answer, open the conversation in Alaga:`],
    link: { text: 'Open the messages', to: 'messages' },
  }),
  // Announcements/AnnouncementSending.cs
  announcement: a => ({
    subject: `${ours()}: ${a.title}`,
    body: [
      `${a.by} at ${ours()} sent this to ${a.to === 'all' ? 'every family at the centre' : `the families in ${room(a.to).name}`}:`,
      a.title,
      a.text,
      `${sentAt(a.at)}\nYou can also see it in Alaga:`,
    ],
    link: { text: 'Open Alaga', to: 'home' },
  }),
  // Photos/PhotoEmailSending.cs
  photos: n => ({
    subject: n === 1 ? `A new photo of ${theirs()}` : `${n} new photos of ${theirs()}`,
    body: [
      `${ours()} shared ${n === 1 ? 'a new photo' : `${n} new photos`} of ${theirs()}.`,
      'You get this email at most once an hour. To stop it, open Emails and notifications from My children in Alaga.',
      `See ${n === 1 ? 'it' : 'them'} on ${theirs()}'s page in Alaga:`,
    ],
    link: { text: `Open ${theirs()}'s page`, to: 'child' },
  }),
  // Billing/InvoiceEmails.cs
  invoice: v => ({
    subject: `Invoice ${v.no} from ${ours()}: ${money(v.total)} by ${MONTHS[du(v.due).getUTCMonth()]} ${du(v.due).getUTCDate()}`,
    body: [
      `Here is invoice ${v.no} from ${ours()} for ${D.month(v.month)}.`,
      [kid(v.kid).name, ...v.lines.map(l => `${l.text}: ${money(l.amt)}`)].join('\n'),
      `To pay: ${money(v.total)} by ${D.date(v.due)}.`,
      S.payText[v.centre],
      'All your invoices and what you paid are in Alaga:',
    ],
    link: { text: 'Open the invoice', to: 'invoice', id: v.id },
  }),
  // Enrollment/InquiryService.cs
  inquiry: w => ({
    subject: `Your inquiry to ${ours()}`,
    body: [
      `${ours()} has your inquiry about a place for your child. The centre will contact you.`,
      "Your child is now on the centre's waitlist, at no cost. See their place on it here:",
      LINK,
      "Keep this link to yourself: anyone with it sees your child's place.",
      "If you didn't send it, you can ignore this email.",
    ],
    link: { text: `See ${w.first}'s place`, to: 'place', id: w.id },
  }),
  // Enrollment/Offers.cs
  offer: (w, o) => ({
    subject: `A place for ${w.first} at ${ours()}`,
    body: [
      `${ours()} is offering ${w.first} a place in ${room(o.room).name} from ${D.date(o.start)}, ${daysWords(o.days)}.`,
      `Please accept or decline by the end of ${D.date(o.answer)}:`,
      LINK,
      "If you don't answer by then, the offer lapses.",
    ],
    link: { text: 'See the offer and answer', to: 'offer', id: o.id },
  }),
  // Enrollment/EnrollmentForms.cs. The app has the family choose a password first; the demo has none to choose.
  forms: (w, f) => ({
    subject: `Next: ${w.first}'s enrollment forms for ${ours()}`,
    body: [
      `Thank you for accepting the place at ${ours()}. Open the link below to choose a password for your Alaga account, then fill in and sign ${w.first}'s enrollment forms. The link works for 7 days.`,
      LINK,
    ],
    aside: 'In this demo there is no password to choose: the link opens the forms.',
    link: { text: 'Open the forms', to: 'forms', id: f.id },
  }),
};

/* A fresh day: everything that was already on file this morning, and what will happen by itself as the clock moves. What
   only one of the two places has, its own file adds: `fill` to the morning, `today` to the day. */
function newState(day) {
  const S = {
    day,
    now: OPENS,
    evi: 0,
    seq: 1000,
    centres: JSON.parse(JSON.stringify(P.centres)),
    rooms: {},
    kids: {},
    staff: {},
    att: {},
    on: {},
    clock: {},
    feed: [],
    entries: {},
    photos: [],
    obs: [],
    inc: [],
    auths: [],
    given: [],
    left: [],
    gaps: [],
    msgs: {},
    ann: [],
    docs: [],
    wait: [],
    offers: [],
    forms: [],
    policy: {},
    plan: [],
    menus: {},
    menuPub: {},
    shifts: [],
    off: [],
    fees: {},
    bill: {},
    charges: [],
    inv: [],
    pays: [],
    claims: {},
    payText: {},
    invNo: 1,
    drills: [],
    occ: [],
    hazards: [],
    analyses: {},
    rolls: [],
    tabs: [],
    tries: {},
    people: [],
    audit: [],
    mail: { parent: [], family: [] },
    sendAt: {},
    sent: {},
    unseen: {},
    steps: {},
    prefs: { report: true, reply: true, announce: true, photo: true },
  };
  const id = p => p + S.seq++;
  const at = (d, m) => stamp(d, m);
  const last = openDay(day, -1),
    next = openDay(day, 1);
  const back = n => {
    let d = day;
    for (let i = 0; i < n; i++) d = openDay(d, -1);
    return d;
  };
  const nn = n => String(n).padStart(2, '0');
  const codes = Object.keys(P.centres); // a phone number's first two digits after the 555 say whose it is: families', then staff's

  for (const [rid, centre, name, group, capacity, rest, check] of P.rooms)
    S.rooms[rid] = { id: rid, centre, name, group, cap: capacity, rest: rest && [...rest], check };

  for (const [n, first, lastName, age, room, arr, lv, mother, emerg, rel] of P.kids) {
    const kid = 'k' + n,
      centre = S.rooms[room].centre,
      phone = x => P.phones + nn(codes.indexOf(centre) + 1) + nn(x),
      months = +age,
      week = {};
    for (const w of P.days[kid] || WEEK) week[w] = [...(P.mornings[kid] ? [[...P.mornings[kid]]] : []), [toMins(arr), toMins(lv)]];
    const started = addMonths(day, -Math.max(1, Math.min(months - 11, 3 + ((+n * 5) % 10))));
    const contacts = [
      {
        id: kid + 'm',
        name: mother,
        rel: 'Mother',
        phone: phone(+n),
        email: P.noEmail.includes(mother) ? '' : mother.toLowerCase().replace(/ /g, '.') + '@example.com',
        guardian: true,
        emergency: false,
        pickup: 'yes',
      },
    ];
    if (emerg)
      contacts.push({
        id: kid + 'e',
        name: emerg,
        rel,
        phone: phone(+n < 50 ? +n + 50 : +n + 20),
        email: '',
        guardian: false,
        emergency: true,
        pickup: 'yes',
      });
    S.kids[kid] = {
      id: kid,
      first,
      last: lastName,
      name: `${first} ${lastName}`,
      centre,
      room,
      dob: addDays(addMonths(day, -months), -((+n * 7) % 24)),
      start: started,
      week,
      contacts,
      health: [],
      consent: { ok: !P.noPhotos.includes(kid), by: mother, on: started },
      immun: { got: started },
      alone: null,
    };
    S.entries[kid] = [];
    S.msgs[kid] = [];
  }

  for (const [sid, centre, name, kind, level, pin, room, s, e, paper, months, wage] of P.staff) {
    const m = {
      id: sid,
      centre,
      name,
      kind,
      level: +level,
      pin,
      room: room || null,
      shift: s ? [toMins(s), toMins(e)] : null,
      since: +months ? addDays(addMonths(day, -months), -(months % 9)) : addDays(day, -21),
      wage: wage ? +wage : null,
      creds: [],
      trained: {},
      stands: false, // in the supervisor's place when the supervisor is away
      phone: P.phones + nn(codes.indexOf(centre) + 4) + nn(10 + name.length * 3),
    };
    P.papers(m, { day, id, paper });
    S.staff[sid] = m;
    S.on[sid] = null;
    S.clock[sid] = { in: null, out: null };
  }

  /* Shifts from last week to the week after next. One of more than five hours has 30 minutes of unpaid break. */
  for (const wk of [-7, 0, 7, 14])
    for (const w of WEEK) {
      const d = addDays(monday(day), wk + w - 1);
      if (!isOpen(d)) continue;
      const shift = (m, room, s, e) => S.shifts.push({ id: id('s'), staff: m.id, day: d, room, s, e, brk: e - s > 300 ? 30 : 0 });
      for (const m of Object.values(S.staff)) {
        if (!m.shift) continue;
        const early = P.early.staff === m.id && P.early.week === wk && P.early.day === w;
        shift(m, m.room, m.shift[0], early ? P.early.until : m.shift[1]);
        if (P.second[m.id]) shift(m, P.second[m.id][2], P.second[m.id][0], P.second[m.id][1]);
      }
    }
  let friday = addDays(monday(day), 11);
  if (!isOpen(friday)) friday = addDays(friday, 7);
  S.off.push({ id: id('o'), staff: P.gap.away, from: friday, to: friday, note: P.gap.note, state: 'asked' });

  /* Who is expected today. */
  for (const k of Object.values(S.kids))
    S.att[k.id] = { st: k.week[dow(day)] ? 'due' : 'off', room: k.room, since: null, in: null, out: null, to: null, why: '' };

  /* Menus, activities, and when the daily reports go out. */
  for (const c of codes) {
    S.menus[c] = {};
    S.menuPub[c] = { [monthOf(day)]: true };
    S.sendAt[c] = 1050;
    for (const wk of [-7, 0, 7])
      for (const w of WEEK) {
        const d = addDays(monday(day), wk + w - 1);
        if (isOpen(d)) S.menus[c][d] = menuOf(d);
      }
  }
  S.menus[P.main][next] = menuOf(next);
  S.menus[P.main][next][2] = P.badLunch;
  for (const wk of [0, 7])
    for (const [room, names] of Object.entries(P.activities))
      names.forEach((title, i) => {
        const d = addDays(monday(day), wk + i);
        if ((wk && i % 2) || !isOpen(d)) return;
        const g = [P.goals[(i + title.length) % 4]];
        if (title.length % 3 === 0) g.push(P.goals[(i + title.length + 1) % 4]);
        S.plan.push({ id: id('p'), room, day: d, title, text: P.activityText[title] || '', goals: g });
      });

  /* The classroom tablets, and the people who can sign in. */
  for (const c of codes)
    P.rooms
      .filter(r => r[1] === c)
      .map(r => r[2])
      .sort()
      .forEach((name, i) => S.tabs.push({ id: id('j'), centre: c, name: `${name} tablet`, on: back(30 + i) }));
  const person = (name, email, role, where, status = 'Active') => S.people.push({ id: id('u'), name, email, role, where, status });
  for (const [key, p] of Object.entries(P.people))
    if (key !== 'family') person(p.name, p.email, p.role, p.at.length === codes.length ? 'Whole organisation' : p.at.map(c => P.centres[c].name).join(', '));

  const ob = (n, kids, text, goals, by, shared = true) =>
    S.obs.push({ id: id('b'), day: back(n), kids, text, goals: goals.map(g => P.goals[g]), by, shared, photo: null });
  const wait = (first, lastName, months, starts, parent, notes, ago, { care = null, priority = 'None', days = WEEK } = {}) =>
    S.wait.push({
      id: id('w'),
      centre: P.main,
      first,
      last: lastName,
      dob: addMonths(day, -months),
      want: openDay(addMonths(day, starts), 1),
      days: [...days],
      parent,
      email: parent.toLowerCase().replace(' ', '.') + '@example.com',
      phone: '',
      notes,
      at: at(addDays(day, -ago), 1180),
      priority,
      care,
      closed: null,
    });
  const log = (d, m, who, what, lines = [], centre = P.main) => S.audit.unshift({ id: id('z'), at: at(d, m), who, what, lines, centre });
  P.fill(S, { day, id, at, back, last, next, ob, wait, log, person });
  return S;
}

/* One month of care for a child, as invoice lines; null while the family's fee isn't chosen. */
function feeLines(S, k, ym) {
  const f = S.fees[k.centre],
    b = S.bill[k.id],
    lines = [],
    hours = usualHours(k);
  if (k.room && P.groups[S.rooms[k.room].group].care === 'Out-of-school care') {
    if (!b.fee) return null;
    lines.push({ text: b.fee === 'before' ? 'Before and after school' : 'After school', amt: f[b.fee] });
  } else {
    const kind = hours >= 100 ? 'full' : hours >= 50 ? 'part' : 'under';
    lines.push({
      text: { full: 'Full time: 100 hours a month or more', part: 'Part time: 50 to 99 hours a month', under: 'Under 50 hours a month' }[kind],
      amt: b.custom ? b.custom.price : f[kind],
    });
  }
  if (b.lunch) lines.push({ text: 'Hot lunch', amt: f.lunch });
  if (b.subsidy) lines.push({ text: 'Paid by the province: Child Care Subsidy', amt: -b.subsidy.amount });
  return lines;
}
/* Usual hours a month: the usual week, times 52 weeks over 12 months, as the app counts them for the province's fee groups. */
const usualHours = k =>
  Math.round(
    (Object.values(k.week)
      .flat()
      .reduce((t, [a, l]) => t + l - a, 0) /
      60) *
      4 *
      100,
  ) / 100;

/* What happens by itself today, in order. The visitor can do any of it first; then it is skipped. */
function dayEvents(day, S) {
  const ev = [],
    add = (t, k, o) => ev.push({ t, k, ...o }),
    w = dow(day),
    team = Object.values(S.staff);
  const sh = (id, s, e, room) => {
    add(s, 'clockin', { s: id });
    if (room) add(s, 'staffin', { s: id, room });
    add(e, 'clockout', { s: id });
  };
  for (const m of team) if (m.shift) sh(m.id, m.shift[0], m.shift[1], m.room);
  for (const [id, [s, e, room]] of Object.entries(P.second)) sh(id, s, e, room);
  for (const [t, id, room] of P.breaks) add(t, room ? 'staffin' : 'staffout', { s: id, room });
  /* Where someone is at a minute of the day: in the room of their shift, or where a break has sent them. */
  const roomAt = (m, t) => {
    const works = x => x && t >= x[0] && t < x[1] - 10,
      again = P.second[m.id];
    if (!works(m.shift)) return works(again) ? again[2] : null;
    const sent = P.breaks.filter(([at, id]) => id === m.id && at <= t).pop();
    return sent ? sent[2] : m.room;
  };
  /* Who writes something down in a room: whoever is there then, and doesn't go home in the next ten minutes. */
  const by = (room, t) => team.find(m => roomAt(m, t) === room).name;
  const menu = S.menus[P.main][day] || menuOf(day);
  for (const r of P.kids) {
    const kid = 'k' + r[0],
      n = +r[0],
      months = +r[3],
      room = r[4],
      a = toMins(r[5]),
      l = toMins(r[6]),
      j = (n * 7) % 9,
      times = P.times[room] || {};
    if (!S.kids[kid].week[w]) continue;
    if (P.mornings[kid]) {
      add(P.mornings[kid][0] + (j % 4), 'arrive', { kid });
      add(P.mornings[kid][1], 'school', { kid });
    }
    add(a, 'arrive', { kid });
    if (S.kids[kid].alone) add(l, 'alone', { kid });
    else add(l, 'leave', { kid, to: kid + (P.pickups[kid] || 'm') });
    const note = (t, o) => {
      if (t > a && t < l) add(t, 'entry', { kid, e: { ...o, by: by(room, t) } });
    };
    const ate = x => EATEN[2 + Math.floor(wobble(day, kid, x) * 3)];
    if (a > 900) {
      // comes after school
      note(935, { kind: 'Meal', meal: 'Afternoon snack', food: menu[3], ate: 'All' });
      continue;
    }
    const eats = (t, meal, i, x) =>
      note(
        t,
        months < 12
          ? { kind: 'Drink', ml: 120 + 30 * Math.floor(wobble(day, kid, x) * 4), what: 'formula' }
          : { kind: 'Meal', meal, food: menu[i], ate: ate(x) },
      );
    if (a < 520) eats(525 + (j % 5), 'Breakfast', 0, 'b');
    eats(590 + (j % 4), 'Morning snack', 1, 's');
    if (months < 30) note(565 + j * 2, { kind: 'Diaper', result: 'wet' });
    if (P.activities[room]) note(times.activity ?? 632, { kind: 'Activity', text: P.activities[room][w - 1] });
    eats(times.lunch ?? 722, 'Lunch', 2, 'l');
    if (months < 36) note(735 + j, { kind: 'Diaper', result: n % 3 ? 'wet' : 'bowel movement' });
    if (months < 45) {
      const { rest, check } = S.rooms[room],
        s0 = (rest ? rest[0] : 750) + 6 + j,
        s1 = s0 + 74 + j * 2;
      add(s0, 'nap', { kid, by: by(room, s0) });
      add(s1, 'wake', { kid });
      if (check) for (let t = s0 + check - 1; t < s1; t += check - 1) add(t, 'check', { kid, by: by(room, t), pos: n % 2 ? 'on their back' : 'on their side' });
    }
    eats(900 + (j % 5), 'Afternoon snack', 3, 'a');
    if (n % 2 === 0 || n === 7) note(925 + j, { kind: 'Mood', mood: ['happy', 'happy', 'calm', 'tired'][n % 4] });
  }
  P.today(add);
  return ev.map((e, i) => ({ ...e, i })).sort((x, y) => x.t - y.t || x.i - y.i);
}

/* The simulated day: what people do, and what follows from it. Every screen reads and changes this one S. The rules are
   the province's own, in alberta.js and ontario.js. */
let S,
  EV = [];
const nid = p => p + S.seq++;
const nowAt = () => stamp(S.day, S.now);
const kid = id => S.kids[id],
  room = id => S.rooms[id],
  staff = id => S.staff[id];
const allKids = c =>
  Object.values(S.kids)
    .filter(k => !c || k.centre === c)
    .sort((a, b) => a.name.localeCompare(b.name));
const roomsOf = c =>
  Object.values(S.rooms)
    .filter(r => r.centre === c)
    .sort((a, b) => a.name.localeCompare(b.name));
const staffOf = c =>
  Object.values(S.staff)
    .filter(m => m.centre === c && !m.gone)
    .sort((a, b) => a.name.localeCompare(b.name));
/* The child whose parent has the phone. */
const theirs = () => kid(P.kid).first;
const mother = k => k.contacts.find(c => c.guardian) || k.contacts[0];
const ageMonths = (dob, on) => {
  const a = du(dob),
    b = du(on);
  return (b.getUTCFullYear() - a.getUTCFullYear()) * 12 + b.getUTCMonth() - a.getUTCMonth() - (b.getUTCDate() < a.getUTCDate() ? 1 : 0);
};
const ageText = (dob, on) => {
  const m = ageMonths(dob, on);
  if (m < 24) return n1(m, 'month');
  const y = Math.floor(m / 12),
    r = m % 12;
  return n1(y, 'year') + (r ? ' ' + n1(r, 'month') : '');
};
const audit = (who, what, lines = [], centre = P.main) => {
  S.audit.unshift({ id: nid('z'), at: nowAt(), who, what, lines: lines.filter(Boolean), centre });
  if (S.audit.length > 400) S.audit.length = 400;
};
const feed = (centre, text) => {
  S.feed.unshift({ at: S.now, text, centre });
  if (S.feed.length > 300) S.feed.length = 300;
};
/* Puts an email in someone's inbox. With a time of its own it is an earlier one, which nobody is told about now. */
const mailTo = (who, mail, at, read = false) => {
  S.mail[who].unshift({ id: nid('e'), at: at ?? nowAt(), read, ...mail });
  if (at == null && typeof onNudge === 'function') onNudge(who, 'mail', mail.subject);
};
const nudge = (who, what) => {
  if (typeof onNudge === 'function') onNudge(who, 'app', what);
};

/* ---------- time ---------- */
const EVENTS = {
  clockin: e => {
    const c = S.clock[e.s];
    if (c.in == null || c.out != null) {
      if (c.in != null) (c.was ||= []).push([c.in, c.out]);
      c.in = S.now;
      c.out = null;
    }
  },
  clockout: e => {
    if (S.on[e.s]) A.staffOut(e.s, null, true);
    const c = S.clock[e.s];
    if (c.in != null && c.out == null) c.out = S.now;
  },
  staffin: e => {
    if (S.clock[e.s].in != null && S.clock[e.s].out == null && S.on[e.s] !== e.room && !S.held?.[e.s]) A.staffIn(e.s, e.room, null);
  },
  staffout: e => {
    if (S.on[e.s] && !S.held?.[e.s]) A.staffOut(e.s, null);
  },
  arrive: e => {
    const a = S.att[e.kid];
    if (a.st === 'due' || a.st === 'school') A.checkIn(e.kid, kid(e.kid).room, null);
  },
  school: e => {
    if (S.att[e.kid].st === 'in') A.checkOut(e.kid, { how: 'school' }, null);
  },
  leave: e => {
    if (S.att[e.kid].st === 'in') A.checkOut(e.kid, { how: 'pickup', to: e.to }, null);
  },
  alone: e => {
    if (S.att[e.kid].st === 'in') A.checkOut(e.kid, { how: 'alone' }, null);
  },
  entry: e => {
    if (S.att[e.kid].st !== 'in') return;
    if (e.e.kind === 'Meal' && S.entries[e.kid].some(x => x.kind === 'Meal' && x.meal === e.e.meal)) return;
    if (e.e.kind === 'Mood' && S.entries[e.kid].some(x => x.kind === 'Mood' && x.mine)) return;
    S.entries[e.kid].push({ id: nid('r'), t: S.now, ...e.e });
  },
  nap: e => {
    if (S.att[e.kid].st === 'in' && !openNap(e.kid)) S.entries[e.kid].push({ id: nid('r'), t: S.now, kind: 'Nap', end: null, checks: [], by: e.by });
  },
  wake: e => {
    const n = openNap(e.kid);
    if (n) n.end = S.now;
  },
  check: e => {
    const n = openNap(e.kid);
    if (n) n.checks.push({ t: S.now, pos: e.pos, by: e.by });
  },
  message: e => {
    S.msgs[e.kid].push({ id: nid('m'), at: nowAt(), from: 'family', name: e.from, text: e.text, seen: false });
  },
  reply: e => {
    S.msgs[e.kid].forEach(m => {
      if (m.from === 'family') m.seen = true;
    });
    S.msgs[e.kid].push({ id: nid('m'), at: nowAt(), from: 'staff', name: e.by, text: e.text, seen: true });
  },
  photo: e => {
    if (e.kids.every(k => S.att[k].st === 'in')) A.photo({ kids: e.kids, img: e.img, text: e.text, by: e.by }, true);
  },
  dose: e => {
    const a = S.auths.find(x => x.kid === e.auth);
    if (a && S.att[a.kid].st === 'in' && !S.given.some(g => g.auth === a.id)) A.give(a.id, S.now, '', e.by, true);
  },
};
function advance(to) {
  to = Math.min(CLOSES, Math.max(S.now, to));
  while (S.evi < EV.length && EV[S.evi].t <= to) {
    const e = EV[S.evi++];
    tick(e.t);
    S.now = Math.max(S.now, e.t);
    EVENTS[e.k](e);
  }
  tick(to);
  S.now = to;
}
/* What was set for a time that has now come: daily reports, announcements, and the email about new photos. */
function tick(to) {
  const set = [
    ...Object.entries(S.sendAt)
      .filter(([, t]) => t != null && t > S.now)
      .map(([c, t]) => [t, () => A.sendReports(c, null, true)]),
    ...S.ann
      .filter(a => a.wait != null)
      .map(a => [
        a.wait,
        () => {
          a.wait = null;
          A.deliver(a);
        },
      ]),
  ];
  for (const [t, something] of set.filter(([t]) => t <= to).sort((a, b) => a[0] - b[0])) {
    S.now = Math.max(S.now, t);
    something();
  }
  tellOfPhotos(to);
}
/* As the app does (Photos/PhotoEmailSending.cs): five minutes after a photo, so that a few go in one email, and at most
   one email an hour. */
function tellOfPhotos(to) {
  for (;;) {
    const untold = S.photos.filter(p => p.day === S.day && p.kids.includes(P.kid) && !p.told);
    const t = Math.max(Math.min(...untold.map(p => p.t)) + 5, (S.toldOfPhotos ?? -60) + 60);
    if (!untold.length || t > to) return;
    const now = untold.filter(p => p.t + 5 <= t);
    now.forEach(p => {
      p.told = true;
    });
    S.toldOfPhotos = t;
    if (S.prefs.photo) mailTo('parent', MAIL.photos(now.length), stamp(S.day, t));
  }
}
function startDay(day, at) {
  S = newState(day);
  EV = dayEvents(day, S);
  earlierMail();
  quiet++;
  advance(at);
  quiet--;
  S.unseen = {};
}
/* What is in the parent's inbox when the day starts. */
function earlierMail() {
  const invoice = S.inv.find(v => v.kid === P.kid && v.month === monthOf(S.day)),
    announcement = S.ann.find(a => a.centre === P.main && a.wait == null && (a.to === 'all' || a.to === kid(P.kid).room)),
    [last] = pastDays(P.kid, 1);
  if (invoice) mailTo('parent', MAIL.invoice(invoice), invoice.at, true);
  mailTo('parent', MAIL.announcement(announcement), announcement.at, true);
  mailTo('parent', MAIL.report(last, pastReport(P.kid, last)), stamp(last, 1050), true);
  S.mail.parent.sort((a, b) => b.at - a.at);
}
let quiet = 0;
const nextEvent = () => EV[S.evi];

/* ---------- who is where ---------- */
const kidsIn = rid =>
  Object.values(S.kids)
    .filter(k => S.att[k.id].st === 'in' && S.att[k.id].room === rid)
    .sort((a, b) => a.name.localeCompare(b.name));
const staffIn = rid =>
  Object.values(S.staff)
    .filter(m => S.on[m.id] === rid)
    .sort((a, b) => a.name.localeCompare(b.name));
const cred = (m, type) => m.creds.filter(c => c.type === type).sort((a, b) => (a.on < b.on ? 1 : -1))[0];
const hasAid = (m, on = S.day) => {
  const c = cred(m, 'aid');
  return !!c && c.ends >= on;
};
const openNap = k => S.entries[k].find(e => e.kind === 'Nap' && e.end == null);
const onDuty = c => Object.values(S.staff).filter(m => m.centre === c && (S.on[m.id] || (S.clock[m.id].in != null && S.clock[m.id].out == null)));
/* The ratio guard: how a room stands right now, and what else has to be so while children are at the centre. */
const roomNow = rid => P.roomNow(rid);
const premises = c => P.premises(c);
function dayCounts(c) {
  const list = allKids(c)
      .map(k => S.att[k.id])
      .filter(a => a.st !== 'off'),
    n = s => list.filter(a => a.st === s).length;
  const parts = [
    n('due') + n('school') ? `${n('due') + n('school')} due later` : '',
    n('absent') ? `${n('absent')} absent` : '',
    n('out') ? `${n('out')} gone home` : '',
  ].filter(Boolean);
  return { in: n('in'), total: list.length, rest: parts.join(', '), entries: allKids(c).reduce((t, k) => t + S.entries[k.id].length, 0) };
}

/* ---------- words ---------- */
function entryWords(e) {
  switch (e.kind) {
    case 'Meal':
      return `${e.meal}${e.food ? ': ' + e.food : ''}. Ate ${e.ate.toLowerCase()}.`;
    case 'Drink':
      return `Drank ${e.ml} ml${e.what ? ' of ' + e.what : ''}.`;
    case 'Nap':
      return e.end == null ? `Asleep since ${D.time(e.t)}.` : `Napped ${D.time(e.t)} to ${D.time(e.end)} (${span(e.end - e.t)}).`;
    case 'Diaper':
      return `Diaper: ${e.result}.`;
    case 'Toilet':
      return `Toilet: ${e.result}.`;
    case 'Mood':
      return `Mood: ${e.mood}.`;
    case 'Activity':
      return `Activity: ${e.text}`;
    case 'Health':
      return `${e.temp ? `Temperature ${(+e.temp).toFixed(1)} °C. ` : ''}${e.text || ''}`.trim();
    case 'Supply alert':
      return `Please bring ${e.text}.`;
    default:
      return e.text;
  }
}
const sleepLate = k => {
  const r = room(S.att[k].room || kid(k).room),
    n = openNap(k);
  if (!n || !r.check) return null;
  const lastT = n.checks.length ? n.checks[n.checks.length - 1].t : n.t;
  return { due: lastT + r.check, late: S.now > lastT + r.check, last: n.checks[n.checks.length - 1] };
};
function timeline(k) {
  // what the family sees of today, newest first
  const a = S.att[k],
    out = S.entries[k].map(e => ({ t: e.t, text: entryWords(e), e }));
  for (const [t, text] of a.log || []) out.push({ t, text });
  for (const p of S.photos) if (p.kids.includes(k) && p.day === S.day) out.push({ t: p.t, text: p.text || 'Photo', photo: p });
  for (const g of S.given)
    if (g.kid === k) {
      const u = S.auths.find(x => x.id === g.auth);
      out.push({ t: g.t, text: `Medication given: ${u.name}, ${u.amount}.` });
    }
  return out.sort((x, y) => y.t - x.t);
}
const menuOf = day => {
  const n = dow(day) + (Math.floor(daysBetween('2020-01-06', monday(day)) / 7) % 5);
  return [BREAKFASTS[n % 5], SNACKS[(n + 2) % 5][0], LUNCHES[(n + 1) % 5], SNACKS[(n + 2) % 5][1], ''];
}; // the kitchen's five-day turn
function pastReport(k, day) {
  // an earlier day's report, made up the same way every time
  const c = kid(k),
    w = x => wobble(k, day, x),
    menu = menuOf(day),
    s0 = 754 + Math.floor(w('n') * 14),
    s1 = s0 + 68 + Math.floor(w('m') * 34);
  const out = [{ t: 591 + Math.floor(w('s') * 6), text: `Morning snack: ${menu[1]}. Ate ${EATEN[2 + Math.floor(w('s2') * 3)].toLowerCase()}.` }];
  if (c.week[dow(day)][0][0] < 520) out.push({ t: 526, text: `Breakfast: ${menu[0]}. Ate ${EATEN[2 + Math.floor(w('b') * 3)].toLowerCase()}.` });
  const acts = P.activities[c.room];
  if (acts) out.push({ t: 632, text: `Activity: ${acts[(dow(day) + Math.floor(w('x') * 5)) % 5]}` });
  out.push({ t: 710, text: `Lunch: ${menu[2]}. Ate ${EATEN[1 + Math.floor(w('l') * 4)].toLowerCase()}.` });
  if (ageMonths(c.dob, day) < 45) out.push({ t: s0, text: `Napped ${D.time(s0)} to ${D.time(s1)} (${span(s1 - s0)}).` });
  out.push(
    { t: 901 + Math.floor(w('p') * 5), text: `Afternoon snack: ${menu[3]}. Ate ${EATEN[2 + Math.floor(w('p2') * 3)].toLowerCase()}.` },
    { t: 926 + Math.floor(w('o') * 9), text: `Mood: ${['happy', 'happy', 'calm', 'tired', 'happy'][Math.floor(w('mo') * 5)]}.` },
  );
  return out.sort((a, b) => a.t - b.t);
}
const pastDays = (k, n = 24) => {
  const c = kid(k),
    out = [];
  let d = S.day;
  for (let i = 0; i < 60 && out.length < n; i++) {
    d = openDay(d, -1);
    if (d < c.start) break;
    if (c.week[dow(d)] && wobble(k, d, 'away') > 0.06) out.push(d);
  }
  return out;
};
const NUTS = /\b(walnut|almond|cashew|pecan|pistachio|hazelnut|nut)s?\b/i;
const WORDS_FOR = {
  'tree nuts': NUTS,
  milk: /\b(milk|cheese|cream|yogurt|butter)\b/i,
  peanuts: /\bpeanuts?\b/i,
  eggs: /\b(egg|eggs|quiche)\b/i,
  halal: /\b(ham|pork|bacon)\b/i,
};
const reOf = what =>
  WORDS_FOR[what.toLowerCase()] ||
  new RegExp(
    '\\b' +
      what
        .trim()
        .replace(/s$/i, '')
        .replace(/[.*+?^${}()|[\]\\]/g, '\\$&') +
      's?\\b',
    'i',
  );
function menuConflicts(c, ym) {
  const out = [];
  for (const [d, meals] of Object.entries(S.menus[c]).sort())
    if (monthOf(d) === ym)
      meals.forEach((m, i) => {
        if (m)
          for (const k of allKids(c))
            for (const h of k.health) if (h.kind !== 'Medical condition' && reOf(h.what).test(m)) out.push({ d, meal: MEALS[i], text: m, k, h });
      });
  return out;
}

/* ---------- schedule ---------- */
const offWork = (sid, d) => S.off.some(o => o.staff === sid && o.state === 'yes' && o.from <= d && o.to >= d);
const shiftsOn = (c, d) => S.shifts.filter(x => x.day === d && staff(x.staff)?.centre === c && !offWork(x.staff, d));
function scheduleCheck(c, week) {
  const hours = [];
  for (let h = OPENS; h < CLOSES; h += 60) hours.push(h);
  return WEEK.map(w => {
    const d = addDays(week, w - 1),
      shifts = shiftsOn(c, d),
      kidsUsual = isOpen(d) ? allKids(c).filter(k => k.week[w] && k.start <= d) : [],
      rooms = roomsOf(c),
      problems = [];
    const cell = (kf, sf, ok) =>
      hours.map(h => {
        let mx = 0,
          mn = 99,
          first = null; // the first quarter of an hour that breaks the rule
        for (let q = h; q < h + 60; q += 15) {
          const a = kf(q),
            b = sf(q);
          mx = Math.max(mx, a);
          mn = Math.min(mn, b);
          if (!ok(a, b, q)) first ||= { t: q, kids: a, staff: b };
        }
        return { h, kids: mx, staff: mn, bad: !!first, first };
      });
    const here = (k, q) => k.week[w].some(([a, l]) => q + 14 >= a && q < l),
      expected = (rid, q) => kidsUsual.filter(k => k.room === rid && here(k, q)),
      kidsAt = (rid, q) => expected(rid, q).length,
      on = (q, f) => shifts.filter(x => x.s <= q && x.e >= q + 15 && f(staff(x.staff), x)).length;
    const byRoom = q => Object.fromEntries(rooms.map(r => [r.id, kidsAt(r.id, q)])),
      all = q => rooms.reduce((t, r) => t + kidsAt(r.id, q), 0);
    const rows = rooms.map(r => ({
      r,
      cells: cell(
        q => kidsAt(r.id, q),
        q => on(q, (m, x) => x.room === r.id && P.counts(m, r)),
        (a, b, q) => P.hourFine(r, expected(r.id, q), b, q),
      ),
    }));
    const total = {
      cells: cell(
        all,
        q => on(q, () => true),
        (a, b, q) => b >= P.adultsNeeded(byRoom(q)),
      ),
    };
    const duty = P.duty(rooms, d, { cell, on, kidsAt, all });
    const run = (cells, text) => {
      // join hours that touch into one line
      let s = null;
      for (let i = 0; i <= cells.length; i++) {
        const bad = cells[i]?.bad;
        if (bad && s == null) s = i;
        if (!bad && s != null) {
          problems.push({ from: cells[s].h, to: cells[i - 1].h + 60, text: text(cells.slice(s, i)) });
          s = null;
        }
      }
    };
    for (const { r, cells } of rows) run(cells, some => P.roomProblem(r, some, q => expected(r.id, q)));
    run(total.cells, some => P.premisesProblem(some, byRoom));
    for (const { cells, text } of duty) run(cells, () => text);
    return { d, rows, total, duty, problems };
  });
}

/* ---------- money ---------- */
const owedBy = kidId =>
  Math.round(
    (S.inv.filter(v => v.kid === kidId).reduce((t, v) => t + v.total, 0) - S.pays.filter(p => p.kid === kidId).reduce((t, p) => t + p.amount, 0)) * 100,
  ) / 100;
const invoiceState = v => {
  let left = S.pays.filter(p => p.kid === v.kid).reduce((t, p) => t + p.amount, 0);
  for (const x of S.inv.filter(i => i.kid === v.kid).sort((a, b) => a.no - b.no)) {
    const pay = Math.min(left, x.total);
    left -= pay;
    if (x.id === v.id) return pay >= x.total - 0.001 ? 'Paid' : pay > 0 ? `${money(x.total - pay)} still to pay` : 'Not paid yet';
  }
  return '';
};
const nextMonth = () => monthOf(addMonths(monthOf(S.day) + '-01', 1));
function toSend(c, ym) {
  // invoices not made yet for a month, as they would be now
  return allKids(c)
    .filter(k => !S.inv.some(v => v.kid === k.id && v.month === ym) && k.start <= ym + '-31' && !k.newFrom)
    .map(k => {
      const lines = feeLines(S, k, ym);
      if (!lines) return { k, lines: null };
      if (ym >= nextMonth())
        for (const g of S.charges.filter(g => g.kid === k.id && !g.inv))
          lines.push({ text: `${g.kind}${g.text ? ': ' + g.text : ''}`, amt: g.amount, charge: g.id });
      return { k, payer: mother(k), lines, total: lines.reduce((t, l) => t + l.amt, 0) };
    })
    .sort((a, b) => (a.payer?.name || '').localeCompare(b.payer?.name || ''));
}
/* A usual day's work in minutes, without the unpaid break. */
const paidMins = m => {
  const [s, e] = m.shift,
    again = P.second[m.id];
  return e - s - (e - s > 300 ? 30 : 0) + (again ? again[1] - again[0] : 0);
};
const lastMonth = () => monthOf(addMonths(monthOf(S.day) + '-01', -1));
const claimDue = ym => addDays(monthEnd(ym), 60);
function claimRows(c, ym) {
  const days = [];
  for (let d = ym + '-01'; monthOf(d) === ym; d = addDays(d, 1)) if (isOpen(d)) days.push(d);
  const kids = allKids(c)
    .filter(k => k.start < monthEnd(ym) && !k.newFrom)
    .map(k => {
      const here = P.away.includes(k.id) ? [] : days.filter(d => k.week[dow(d)] && wobble(k.id, d, 'claim') > 0.05);
      const h = here.reduce((t, d) => t + k.week[dow(d)].reduce((x, [a, l]) => x + l - a, 0) - 12 + wobble(d, k.id) * 18, 0) / 60;
      return { k, usual: usualHours(k), n: here.length, h: Math.round(h * 100) / 100 };
    });
  const people = staffOf(c)
    .filter(m => m.level && m.since < monthEnd(ym))
    .map(m => {
      const h = Math.round((days.filter(d => wobble(m.id, d) > 0.03).reduce((t, d) => t + paidMins(m) - 5 + wobble(d, m.id) * 12, 0) / 60) * 100) / 100;
      return { m, h: m.kind === 'supervisor' ? 0 : h, admin: m.kind === 'supervisor' ? h : 0 };
    });
  return { kids, people };
}
function centreNumbers(c) {
  const rooms = roomsOf(c),
    places = rooms.reduce((t, r) => t + r.cap, 0),
    kids = allKids(c).length,
    ym = monthOf(S.day);
  let days = 0;
  for (let d = ym + '-01'; d < S.day; d = addDays(d, 1)) if (isOpen(d)) days++;
  const quarters = Math.round((days * 44 + Math.max(0, Math.floor((S.now - OPENS) / 15))) * rooms.length * 0.78),
    over = (S.overQ?.[c] || 0) + (P.overs[c] && days > P.overs[c][0] ? P.overs[c][1] : 0);
  const owed = allKids(c)
      .map(k => owedBy(k.id))
      .filter(x => x > 0)
      .reduce((a, b) => a + b, 0),
    found = P.found(c),
    checks = found.find(x => x.key === 'staff').lines.length;
  return {
    kids,
    places,
    pct: Math.round((kids / places) * 100),
    quarters,
    over,
    checks,
    follow: found.reduce((t, x) => t + x.lines.length, 0) - checks,
    owed,
  };
}

/* ---------- staff records, and drills ---------- */
const credAlerts = m =>
  P.credStates(m)
    .filter(x => x.alert)
    .map(x => `${P.credShort[x.type]}: ${x.alert === 'soon' ? 'due ' + D.date(x.ends) : x.alert === 'over' ? 'overdue' : 'missing'}`);
const toTrain = m => P.toTrain(m).filter(p => !m.trained[p]);
const drillThisMonth = (c, kind = 'Fire drill') => S.drills.find(d => d.centre === c && d.kind === kind && monthOf(dayOf(d.at)) === monthOf(S.day));

/* ---------- what people do ---------- */
const by0 = by => by || 'Alaga';
const logDay = (k, text) => {
  (S.att[k].log ||= []).push([S.now, text]);
};
const A = {
  checkIn(k, rid, by) {
    const a = S.att[k];
    if (a.st === 'in') return;
    Object.assign(a, { st: 'in', room: rid, since: S.now, in: a.in ?? S.now, out: null, to: null, why: '' });
    (a.spans ||= []).push([S.now, null]);
    logDay(k, 'Checked in.');
    feed(kid(k).centre, `${kid(k).name} checked in to ${room(rid).name}`);
    if (by) audit(by, `Checked in: ${kid(k).name}`, [`Room: ${room(rid).name}`], kid(k).centre);
  },
  checkOut(k, o, by) {
    const a = S.att[k],
      n = openNap(k),
      c = kid(k),
      who = o.to && c.contacts.find(x => x.id === o.to);
    if (a.st !== 'in') return;
    if (n) n.end = S.now;
    if (who?.pickup === 'never') return 'blocked';
    a.st = o.how === 'school' ? 'school' : 'out';
    a.out = S.now;
    a.to = o.how === 'school' ? 'school' : o.how === 'alone' ? 'on their own' : who?.name || '';
    if (a.spans?.length) a.spans[a.spans.length - 1][1] = S.now;
    logDay(k, o.how === 'school' ? 'Left for school.' : o.how === 'alone' ? 'Left on their own.' : 'Checked out.');
    feed(c.centre, o.how === 'school' ? `${c.name} left for school` : o.how === 'alone' ? `${c.name} left on their own` : `${c.name} checked out`);
    if (by)
      audit(
        by,
        `Checked out: ${c.name}`,
        [o.how === 'pickup' ? `Released to: ${a.to}` : o.how === 'school' ? 'Left for school' : 'Left on their own'],
        c.centre,
      );
    if (by && k === P.kid) nudge('parent', `${theirs()} was checked out at ${D.time(S.now)}`);
  },
  absent(k, why, by) {
    const a = S.att[k];
    if (a.st === 'in') return;
    a.st = 'absent';
    a.why = why || '';
    feed(kid(k).centre, `${kid(k).name} marked absent`);
    audit(by, `Marked absent: ${kid(k).name}`, [why && `Reason: ${why}`], kid(k).centre);
  },
  move(k, rid, by) {
    const a = S.att[k],
      from = room(a.room).name;
    if (a.st !== 'in' || a.room === rid) return;
    a.room = rid;
    a.since = S.now;
    feed(kid(k).centre, `${kid(k).name} moved to ${room(rid).name}`);
    audit(by, `Moved: ${kid(k).name}`, [`From: ${from}`, `To: ${room(rid).name}`], kid(k).centre);
  },
  staffIn(m, rid, by) {
    S.on[m] = rid;
    const c = S.clock[m];
    if (c.in == null || c.out != null) {
      if (by) EVENTS.clockin({ s: m });
    }
    if (by) (S.held ||= {})[m] = 0;
    feed(staff(m).centre, `${staff(m).name} signed in to ${room(rid).name}`);
    if (by) audit(by, `Signed in to ${room(rid).name}: ${staff(m).name}`, [], staff(m).centre);
  },
  staffOut(m, by, silent) {
    const from = S.on[m];
    if (!from) return;
    S.on[m] = null;
    if (by) {
      (S.held ||= {})[m] = 1;
      audit(by, `Signed out of ${room(from).name}: ${staff(m).name}`, [], staff(m).centre);
    }
    feed(staff(m).centre, `${staff(m).name} signed out`);
    if (by && roomNow(from).over) nudge('director', `${room(from).name} is over ratio`);
  },
  clock(m) {
    const c = S.clock[m];
    if (c.in == null || c.out != null) {
      EVENTS.clockin({ s: m });
      audit(staff(m).name, 'Clocked in', [], staff(m).centre);
    } else {
      EVENTS.clockout({ s: m });
      audit(staff(m).name, 'Clocked out', [], staff(m).centre);
    }
  },
  entry(k, e, by) {
    const x = { id: nid('r'), t: S.now, ...e, by, mine: 1 };
    if (e.kind === 'Nap') x.checks ||= [];
    S.entries[k].push(x);
    S.entries[k].sort((a, b) => a.t - b.t);
    audit(by, `Daily report: ${kid(k).name}`, [entryWords(x)], kid(k).centre);
    if (k === P.kid) {
      if (e.kind === 'Supply alert') mailTo('parent', MAIL.supply(entryWords(x), nowAt()));
      else nudge('parent', entryWords(x));
    }
    return x;
  },
  changeEntry(k, eid, e, by) {
    const x = S.entries[k].find(y => y.id === eid);
    if (!x) return;
    const was = entryWords(x);
    Object.assign(x, e);
    audit(by, `Daily report changed: ${kid(k).name}`, [`Was: ${was}`, `Now: ${entryWords(x)}`], kid(k).centre);
    if (k === P.kid) nudge('parent', entryWords(x));
  },
  removeEntry(k, eid, by) {
    const x = S.entries[k].find(y => y.id === eid);
    if (!x) return;
    S.entries[k] = S.entries[k].filter(y => y.id !== eid);
    audit(by, `Daily report entry removed: ${kid(k).name}`, [`Was: ${entryWords(x)}`], kid(k).centre);
  },
  wake(k, by) {
    const n = openNap(k);
    if (n) {
      n.end = S.now;
      n.mine = 1;
      audit(by, `Nap ended: ${kid(k).name}`, [entryWords(n)], kid(k).centre);
      if (k === P.kid) nudge('parent', entryWords(n));
    }
  },
  sleepCheck(k, pos, by) {
    const n = openNap(k);
    if (n) n.checks.push({ t: S.now, pos, by });
  },
  photo(p, auto) {
    const x = { id: nid('f'), day: S.day, t: S.now, likes: [], notes: [], ...p };
    S.photos.unshift(x);
    if (!auto) audit(p.by, `Photo shared: ${listOf(p.kids.map(k => kid(k).name))}`, [p.text && `Caption: ${p.text}`], kid(p.kids[0]).centre);
    if (p.kids.includes(P.kid) && !quiet) nudge('parent', `A new photo of ${theirs()}`);
    return x;
  },
  like(pid, who) {
    const p = S.photos.find(x => x.id === pid),
      i = p.likes.indexOf(who);
    if (i < 0) p.likes.push(who);
    else p.likes.splice(i, 1);
  },
  photoNote(pid, who, text) {
    S.photos.find(x => x.id === pid).notes.push({ who, text, t: S.now });
  },
  observe(o, by) {
    const x = { id: nid('b'), day: S.day, by, photo: null, ...o };
    S.obs.unshift(x);
    audit(
      by,
      `Observation logged: ${listOf(o.kids.map(k => kid(k).name))}`,
      [o.text, o.shared ? 'Shared with the family' : 'Not shared with the family'],
      kid(o.kids[0]).centre,
    );
    if (o.shared && o.kids.includes(P.kid)) nudge('parent', `New in ${theirs()}'s portfolio`);
    return x;
  },
  shareObs(oid, by) {
    const o = S.obs.find(x => x.id === oid);
    o.shared = !o.shared;
    audit(by, o.shared ? 'Observation shared with the family' : 'Observation no longer shared', [o.text], kid(o.kids[0]).centre);
    if (o.shared && o.kids.includes(P.kid)) nudge('parent', `New in ${theirs()}'s portfolio`);
  },
  incident(i, by) {
    const x = { id: nid('i'), logged: nowAt(), signed: null, by, ...i };
    S.inc.unshift(x);
    audit(by, `Incident report: ${kid(i.kid).name}`, [`What happened: ${i.what}`], kid(i.kid).centre);
    if (i.kid === P.kid) mailTo('parent', MAIL.incident(x));
    nudge('director', `Incident report for ${kid(i.kid).first}`);
    return x;
  },
  signIncident(iid, name) {
    const i = S.inc.find(x => x.id === iid);
    i.signed = { name, at: nowAt() };
    audit(name, `Incident report signed: ${kid(i.kid).name}`, [], kid(i.kid).centre);
    nudge('director', `${name} signed ${kid(i.kid).first}'s incident report`);
  },
  authorize(a) {
    const x = { id: nid('a'), on: nowAt(), ...a };
    S.auths.push(x);
    audit(
      a.by,
      `Medication authorized for ${kid(a.kid).name}: ${a.name}`,
      [`Amount: ${a.amount}`, `Times: ${a.times.map(D.time).join(', ')}`],
      kid(a.kid).centre,
    );
    nudge('educator', `Medication for ${kid(a.kid).first}`);
    return x;
  },
  give(aid, t, note, by, auto) {
    const a = S.auths.find(x => x.id === aid);
    S.given.push({ id: nid('x'), auth: aid, kid: a.kid, t, note, by });
    if (!auto) audit(by, `Medication given: ${kid(a.kid).name}`, [`${a.name}, ${a.amount}, at ${D.time(t)}`, note && `Note: ${note}`], kid(a.kid).centre);
    if (a.kid === P.kid) nudge('parent', `${a.name} was given at ${D.time(t)}`);
  },
  message(k, from, name, text) {
    S.msgs[k].forEach(m => {
      if (m.from !== from) m.seen = true;
    });
    const m = { id: nid('m'), at: nowAt(), from, name, text, seen: false };
    S.msgs[k].push(m);
    audit(name, `Message about ${kid(k).name}`, [], kid(k).centre);
    if (from === 'staff' && k === P.kid) {
      if (S.prefs.reply) mailTo('parent', MAIL.message(m));
      else nudge('parent', `A reply about ${theirs()}`);
    }
    if (from === 'family') {
      nudge('educator', `${name} wrote about ${kid(k).first}`);
      nudge('director', `${name} wrote about ${kid(k).first}`);
    }
  },
  announce(o, by) {
    const a = { id: nid('n'), by, at: nowAt(), emails: 0, wait: null, ...o };
    S.ann.unshift(a);
    if (a.wait == null) A.deliver(a);
    else audit(by, `Announcement scheduled: ${a.title}`, [`For: ${D.time(a.wait)} today`], a.centre);
    return a;
  },
  deliver(a) {
    const kids = allKids(a.centre).filter(k => a.to === 'all' || k.room === a.to);
    a.at = nowAt();
    a.families = kids.length;
    a.emails = kids.filter(k => mother(k).email).length;
    audit(
      a.by,
      `Announcement sent: ${a.title}`,
      [`To: ${a.to === 'all' ? `every family at ${S.centres[a.centre].name}` : `the families in ${room(a.to).name}`}`],
      a.centre,
    );
    if (kids.some(k => k.id === P.kid)) {
      if (S.prefs.announce) mailTo('parent', MAIL.announcement(a));
      else nudge('parent', a.title);
    }
  },
  sendReports(c, only, auto, by) {
    let n = 0;
    for (const k of allKids(c)) {
      if (only && k.id !== only) continue;
      if (!S.entries[k.id].length || (auto && S.sent[k.id])) continue;
      S.sent[k.id] = { at: S.now, auto: !!auto };
      n++;
      if (k.id === P.kid && S.prefs.report)
        mailTo(
          'parent',
          MAIL.report(
            S.day,
            S.entries[k.id].map(e => ({ t: e.t, text: entryWords(e) })),
          ),
        );
    }
    if (n)
      audit(
        auto ? 'Alaga' : by,
        only ? `Daily report sent: ${kid(only).name}` : `Daily reports sent: ${n1(n, 'child', 'children')}`,
        [auto && `Scheduled for ${D.time(S.sendAt[c])}`],
        c,
      );
    return n;
  },
  publishDoc(o, by) {
    const d = { id: nid('d'), at: nowAt(), by, ver: 1, signed: {}, ...o };
    const old = S.docs.find(x => x.centre === o.centre && x.kind === o.kind);
    if (old) {
      d.ver = old.ver + 1;
      S.docs = S.docs.filter(x => x !== old);
    }
    S.docs.unshift(d);
    audit(by, `Document published: ${d.title}`, [`Version ${d.ver}`, d.what && `What changed: ${d.what}`], o.centre);
    if (o.centre === P.main) nudge('parent', `${d.title}, to read and sign`);
    return d;
  },
  signDoc(did, k, name) {
    S.docs.find(d => d.id === did).signed[k] = { name, at: nowAt() };
    audit(name, `Document signed: ${S.docs.find(d => d.id === did).title}`, [`For: ${kid(k).name}`], kid(k).centre);
    nudge('director', `${name} signed the ${S.docs.find(d => d.id === did).kind.toLowerCase()}`);
  },
  inquire(o) {
    const w = { id: nid('w'), centre: P.main, priority: 'None', closed: null, at: nowAt(), mine: 1, ...o };
    S.wait.push(w);
    audit(o.parent, `Inquiry received: ${o.first} ${o.last}`, [`Wants to start: ${D.date(o.want)}`]);
    mailTo('family', MAIL.inquiry(w));
    nudge('director', `${o.parent} asked about a place`);
    return w;
  },
  closeWait(wid, why, by) {
    const w = S.wait.find(x => x.id === wid);
    w.closed = { why, by, at: nowAt() };
    audit(by, `Taken off the waitlist: ${w.first} ${w.last}`, [`Why: ${why}`]);
  },
  reopenWait(wid, by) {
    const w = S.wait.find(x => x.id === wid);
    w.closed = null;
    audit(by, `Put back on the waitlist: ${w.first} ${w.last}`);
  },
  offer(wid, o, by) {
    const w = S.wait.find(x => x.id === wid),
      f = { id: nid('q'), wait: wid, state: 'open', at: nowAt(), ...o };
    S.offers.push(f);
    audit(by, `Place offered: ${w.first} ${w.last}`, [`Room: ${room(o.room).name}`, `First day: ${D.date(o.start)}`, `Answer by: ${D.date(o.answer)}`]);
    if (w.mine) mailTo('family', MAIL.offer(w, f));
    return f;
  },
  withdraw(fid, by) {
    const f = S.offers.find(x => x.id === fid),
      w = S.wait.find(x => x.id === f.wait);
    f.state = 'withdrawn';
    audit(by, `Offer withdrawn: ${w.first} ${w.last}`);
  },
  answer(fid, how) {
    const f = S.offers.find(x => x.id === fid),
      w = S.wait.find(x => x.id === f.wait);
    f.state = how;
    audit(w.parent, `Offer ${how === 'accepted' ? 'accepted' : 'declined'}: ${w.first} ${w.last}`);
    if (how === 'accepted') {
      w.closed = { why: 'Took a place here', by: w.parent, at: nowAt() };
      const m = { id: nid('m'), offer: fid, wait: wid(w), room: f.room, start: f.start, days: f.days, signed: null };
      S.forms.push(m);
      mailTo('family', MAIL.forms(w, m));
    }
    if (how === 'left') w.closed = { why: 'The family declined and left the waitlist', by: w.parent, at: nowAt() };
    nudge('director', `${w.parent} ${how === 'accepted' ? 'accepted' : 'declined'} the place`);
  },
  signForms(mid, data, name) {
    const m = S.forms.find(x => x.id === mid),
      w = S.wait.find(x => x.id === m.wait);
    m.signed = { name, at: nowAt() };
    m.data = data;
    audit(name, `Enrollment forms signed: ${w.first} ${w.last}`);
    nudge('director', `${name} signed ${w.first}'s enrollment forms`);
  },
  sendInvoices(c, ym, ids, due, by) {
    const list = toSend(c, ym).filter(x => x.lines && ids.includes(x.k.id));
    let emails = 0;
    for (const x of list) {
      const v = {
        id: nid('v'),
        no: S.invNo++,
        centre: c,
        kid: x.k.id,
        payer: x.payer.name,
        month: ym,
        lines: x.lines.map(({ text, amt }) => ({ text, amt })),
        total: x.total,
        at: nowAt(),
        due,
        emailed: !!x.payer.email,
      };
      S.inv.push(v);
      if (v.emailed) emails++;
      for (const l of x.lines) if (l.charge) S.charges.find(g => g.id === l.charge).inv = v.id;
      if (x.k.id === P.kid) mailTo('parent', MAIL.invoice(v));
    }
    if (list.length)
      audit(by, `${n1(list.length, 'invoice')} sent for ${D.month(ym)}`, [`In all: ${money(list.reduce((t, x) => t + x.total, 0))}`, `Emails: ${emails}`], c);
    return { n: list.length, emails };
  },
  pay(o, by) {
    const p = { id: nid('y'), by, ...o };
    S.pays.push(p);
    audit(by, `Payment recorded: ${o.payer}`, [money(o.amount), `Day: ${D.date(o.day)}`, `How: ${o.how}`, o.ref && `Reference: ${o.ref}`], o.centre);
    if (o.kid === P.kid) nudge('parent', 'A payment was recorded');
  },
  unpay(pid, by) {
    const p = S.pays.find(x => x.id === pid);
    S.pays = S.pays.filter(x => x !== p);
    audit(by, `Payment removed: ${p.payer}`, [money(p.amount)], p.centre);
  },
  charge(list, o, by) {
    for (const k of list) S.charges.unshift({ id: nid('g'), centre: kid(k).centre, kid: k, inv: null, by, ok: mother(kid(k)).name, ...o });
    audit(by, `${o.amount < 0 ? 'Credit' : 'Charge'} added: ${o.kind}`, [`For: ${listOf(list.map(k => kid(k).name))}`, money(o.amount)], kid(list[0]).centre);
  },
  uncharge(gid, by) {
    const g = S.charges.find(x => x.id === gid);
    S.charges = S.charges.filter(x => x !== g);
    audit(by, `Charge removed: ${g.kind}`, [`For: ${kid(g.kid).name}`], g.centre);
  },
  price(c, key, amount, by) {
    const was = S.fees[c][key];
    S.fees[c][key] = amount;
    audit(by, `Price changed: ${PRICES[key].name}`, [`Was: ${money(was)}`, `Now: ${money(amount)}`], c);
  },
  claim(c, ym, on, no, by) {
    S.claims[c][ym] = { on, no };
    audit(by, `Monthly claim marked as sent: ${D.month(ym)}`, [no && `Confirmation: ${no}`], c);
  },
  decideOff(oid, yes, by) {
    const o = S.off.find(x => x.id === oid);
    o.state = yes ? 'yes' : 'no';
    o.decided = by;
    audit(
      by,
      `Time off ${yes ? 'approved' : 'declined'}: ${staff(o.staff).name}`,
      [`Day: ${o.from === o.to ? D.day(o.from) : `${D.day(o.from)} to ${D.day(o.to)}`}`],
      staff(o.staff).centre,
    );
    if (o.staff === P.who) nudge('educator', `Your time off was ${yes ? 'approved' : 'declined'}`);
  },
  askOff(m, from, to, note) {
    S.off.push({ id: nid('o'), staff: m, from, to, note, state: 'asked' });
    audit(
      staff(m).name,
      'Time off asked for',
      [`Day: ${from === to ? D.day(from) : `${D.day(from)} to ${D.day(to)}`}`, note && `Note: ${note}`],
      staff(m).centre,
    );
    nudge('director', `${staff(m).name} asked for time off`);
  },
  addShift(o, by) {
    S.shifts.push({ id: nid('s'), ...o });
    audit(
      by,
      `Shift added: ${staff(o.staff).name}`,
      [`${D.day(o.day)}, ${D.time(o.s)} to ${D.time(o.e)}`, `Room: ${o.room ? room(o.room).name : 'no room'}`],
      staff(o.staff).centre,
    );
  },
  dropShift(sid, by) {
    const x = S.shifts.find(y => y.id === sid);
    S.shifts = S.shifts.filter(y => y !== x);
    audit(by, `Shift removed: ${staff(x.staff).name}`, [`${D.day(x.day)}, ${D.time(x.s)} to ${D.time(x.e)}`], staff(x.staff).centre);
  },
  credential(m, c, by) {
    staff(m).creds.push({ id: nid('c'), ...c });
    if (c.type === 'cert' && c.level) staff(m).level = c.level;
    audit(
      by,
      `Credential recorded: ${staff(m).name}`,
      [
        P.creds[c.type],
        `${P.credForm(c.type).on}: ${D.date(c.on)}`,
        c.ends && `${c.type === 'cert' ? 'Renewal due' : 'Expires'}: ${D.date(c.ends)}`,
        c.no && `Number: ${c.no}`,
      ],
      staff(m).centre,
    );
  },
  train(list, policies, on, by, c) {
    for (const m of list) for (const p of policies) staff(m).trained[p] = on;
    audit(by, 'Training recorded', [`Who: ${listOf(list.map(m => staff(m).name))}`, `About: ${policies.join(', ')}`], c);
  },
  health(k, h, by) {
    kid(k).health.push({ id: nid('h'), ...h });
    audit(by, `Health alert added: ${kid(k).name}`, [`${h.kind}: ${h.what}${h.severe ? ' (severe)' : ''}`], kid(k).centre);
    nudge('educator', `New health alert for ${kid(k).first}`);
    if (k === P.kid) nudge('parent', `${theirs()}'s health record changed`);
  },
  unhealth(k, hid, by) {
    const c = kid(k),
      h = c.health.find(x => x.id === hid);
    c.health = c.health.filter(x => x !== h);
    audit(by, `Health alert removed: ${c.name}`, [`${h.kind}: ${h.what}`], c.centre);
  },
  consent(k, ok, by) {
    const c = kid(k);
    c.consent = { ok, by: mother(c).name, on: S.day };
    audit(by, `Photo consent recorded: ${c.name}`, [ok ? 'May be shared with the families of the children in them' : 'Not shared'], c.centre);
  },
  contact(k, c, by) {
    kid(k).contacts.push({ id: nid('y'), ...c });
    audit(by, `Contact added: ${kid(k).name}`, [`${c.name} (${c.rel})`], kid(k).centre);
  },
  uncontact(k, cid, by) {
    const c = kid(k),
      x = c.contacts.find(y => y.id === cid);
    c.contacts = c.contacts.filter(y => y !== x);
    audit(by, `Contact removed: ${c.name}`, [x.name], c.centre);
  },
  roomChange(rid, o, by) {
    const r = room(rid),
      was = `${r.cap} places, ${r.rest ? `rest ${D.time(r.rest[0])} to ${D.time(r.rest[0] + r.rest[1])}` : 'no rest period'}`;
    Object.assign(r, o);
    audit(
      by,
      `Room changed: ${r.name}`,
      [`Was: ${was}`, `Now: ${r.cap} places, ${r.rest ? `rest ${D.time(r.rest[0])} to ${D.time(r.rest[0] + r.rest[1])}` : 'no rest period'}`],
      r.centre,
    );
  },
  plan(o, by) {
    S.plan.push({ id: nid('p'), ...o });
    audit(by, `Activity planned: ${o.title}`, [`${room(o.room).name}, ${D.day(o.day)}`], room(o.room).centre);
  },
  unplan(pid, by) {
    const p = S.plan.find(x => x.id === pid);
    S.plan = S.plan.filter(x => x !== p);
    audit(by, `Activity taken off the plan: ${p.title}`, [], room(p.room).centre);
  },
  menu(c, days, by) {
    Object.assign(S.menus[c], days);
    audit(by, `Menu saved: week of ${D.day(Object.keys(days)[0])}`, [], c);
  },
  publishMenu(c, ym, by) {
    S.menuPub[c][ym] = true;
    audit(by, `Menu published to families: ${D.month(ym)}`, [], c);
    if (c === P.main) nudge('parent', `The menu for ${D.month(ym)} is up`);
  },
  roll(c, why, by) {
    const people = roomsOf(c).flatMap(r => [
      ...kidsIn(r.id).map(k => ({ id: k.id, name: k.name, room: r.name })),
      ...staffIn(r.id).map(m => ({ id: m.id, name: m.name, room: r.name, staff: 1 })),
    ]);
    const inRoom = new Set(people.map(p => p.id));
    for (const m of onDuty(c)) if (!inRoom.has(m.id)) people.push({ id: m.id, name: m.name, room: 'No room', staff: 1 });
    const x = { id: nid('q'), centre: c, why, by, at: nowAt(), people, end: null };
    S.rolls.unshift(x);
    audit(by, `Emergency roll call started: ${why}`, [`${people.length} people to account for`], c);
    return x;
  },
  account(rid, pid, by) {
    S.rolls.find(x => x.id === rid).people.find(p => p.id === pid).ok = { at: S.now, by };
  },
  endRoll(rid, by) {
    const x = S.rolls.find(y => y.id === rid);
    x.end = { at: nowAt(), by };
    audit(by, `Emergency roll call ended: ${x.why}`, [`${x.people.filter(p => p.ok).length} of ${x.people.length} accounted for`], x.centre);
  },
  drill(o, by) {
    S.drills.push({ id: nid('l'), by, ...o });
    audit(by, `${o.kind} recorded`, [D.at(o.at)], o.centre);
  },
  pin(m, pin, by) {
    staff(m).pin = pin;
    delete S.tries[m];
    audit(by, pin ? `Tablet PIN set: ${staff(m).name}` : `Tablet PIN removed: ${staff(m).name}`, [], staff(m).centre);
  },
  invite(o, by) {
    S.people.push({ id: nid('u'), status: 'Invited', ...o });
    audit(by, `Invitation sent: ${o.name}`, [`Role: ${o.role}`, `Where: ${o.where}`]);
  },
  rename(c, name, by) {
    const was = S.centres[c].name;
    S.centres[c].name = name;
    S.people.forEach(u => {
      u.where = u.where.replace(was, name);
    });
    audit(by, 'Centre renamed', [`Was: ${was}`, `Now: ${name}`], c);
  },
  setSend(c, t, by) {
    S.sendAt[c] = t;
    audit(by, t == null ? 'Daily reports: sent only by hand' : `Daily reports: sent at ${D.time(t)}`, [], c);
  },
  policy(c, text, by) {
    S.policy[c] = text;
    audit(by, 'Waitlist policy changed', [], c);
  },
};
const wid = w => w.id;
/* The waitlist: by the age group the child will be in on the day they'd start, then priority, then who asked first. */
function waitGroups(c) {
  const g = {};
  for (const w of S.wait.filter(x => x.centre === c && !x.closed)) (g[P.waitGroup(w, ageMonths(w.dob, w.want))] ||= []).push(w);
  return P.waits
    .filter(k => g[k])
    .map(k => ({ key: k, title: P.waitTitle(k), list: g[k].sort((a, b) => (a.priority === 'None') - (b.priority === 'None') || a.at - b.at) }));
}
const placeOf = w => {
  for (const g of waitGroups(w.centre)) {
    const i = g.list.indexOf(w);
    if (i >= 0) return { n: i + 1, of: g.list.length, group: g.title };
  }
  return null;
};
const latestOffer = w => S.offers.filter(o => o.wait === w.id).pop();
const taken = rid => Object.values(S.kids).filter(k => k.room === rid).length + S.forms.filter(f => f.room === rid).length;
const daysWords = days => {
  const n = days.map(d => DAYS[d]);
  return days.length === 5 ? 'Monday to Friday' : listOf(n);
};
const usualWords = k => {
  const by = {};
  for (const [d, sp] of Object.entries(k.week)) {
    const t = sp.map(([a, l]) => `${D.time(a)} to ${D.time(l)}`).join(' and ');
    (by[t] ||= []).push(+d);
  }
  return Object.entries(by)
    .map(([t, d]) => `${daysWords(d)}, ${t}.`)
    .join(' ');
};

/* Small pieces every screen uses: avatars, forms that keep what you typed, tables, notices. */
const TONE = { director: 'teal', educator: 'blue', parent: 'rose', owner: 'plum', regional: 'moss', billing: 'clay', family: 'sky' };
const MARK =
  '<svg class="mark" viewBox="0 0 32 32" width="28" height="28" aria-hidden="true"><rect width="32" height="32" rx="9" fill="#0f766e"/><path d="M22.600 19.800a7.600 7.600 0 1 1 .3-7.100" fill="none" stroke="#fff" stroke-width="3.400" stroke-linecap="round"/><circle cx="16" cy="16.200" r="2.500" fill="#fff"/></svg>'.replace(
    /(\.\d)00/g,
    '$1',
  );
const avatar = (name, size = '', tone = '') => `<span class="av ${size} ${tone}" aria-hidden="true">${esc(initials(name))}</span>`;
let devs = {};
const newDev = p => ({ p, route: { page: START[p] }, drafts: {}, open: {}, errs: {}, note: null, centre: P.main, ui: {} });
const START = { director: 'attendance', educator: 'tablet', parent: 'child', owner: 'centres', regional: 'centres', billing: 'billing', family: 'inquiry' };
const dev = p => (devs[p] ||= newDev(p));
const me = d => P.people[d.p].name;

/* Buttons and links that act: data-a names the action, data-* its details. */
const at$ = o =>
  Object.entries(o || {})
    .map(([k, v]) => (v == null || v === false ? '' : ` data-${k}="${esc(v)}"`))
    .join('');
const btn = (label, a, o = {}, cls = '') => `<button type="button" class="btn ${cls}" data-a="${a}"${at$(o)}>${label}</button>`;
const link = (label, page, o = {}, cls = '') => `<button type="button" class="lnk ${cls}" data-a="go" data-page="${page}"${at$(o)}>${label}</button>`;
const back = (label, page, o = {}) =>
  `<p class="crumb"><button type="button" class="lnk" data-a="go" data-page="${page}"${at$(o)}>${icon('back', 16)}${esc(label)}</button></p>`;
/* A page whose incident, invoice or roll call is gone, as after a reload: what was made in the day goes with it. */
const gone = (label, page) => `${back(label, page)}<p class="muted">This isn't here any more: the day has started again since.</p>`;

/* A form remembers what was typed while the page around it is drawn again. */
function form(d, name, o, body, submit, extra = '') {
  const key = [name, ...Object.values(o || {})].join('.'),
    draft = d.drafts[key] || {};
  const v = (n, dflt = '') => draft[n] ?? dflt;
  const wrap = (label, inner, hint) => `<label class="f"><span class="fl">${label}</span>${inner}${hint ? `<span class="hint">${hint}</span>` : ''}</label>`;
  const x = {
    v,
    text: (n, label, dflt = '', o2 = {}) =>
      wrap(
        label,
        `<input name="${n}" type="${o2.type || 'text'}" value="${esc(v(n, dflt))}"${o2.max ? ` maxlength="${o2.max}"` : ' maxlength="160"'}${o2.ph ? ` placeholder="${esc(o2.ph)}"` : ''}${o2.min ? ` min="${o2.min}"` : ''}${o2.step ? ` step="${o2.step}"` : ''}${o2.mode ? ` inputmode="${o2.mode}"` : ''} autocomplete="off">`,
        o2.hint,
      ),
    area: (n, label, dflt = '', rows = 3, hint = '') =>
      wrap(label, `<textarea name="${n}" rows="${rows}" maxlength="1000">${esc(v(n, dflt))}</textarea>`, hint),
    select: (n, label, opts, dflt = '', o2 = {}) => {
      const cur = String(v(n, dflt));
      return wrap(
        label,
        `<select name="${n}"${o2.live ? ' data-live="1"' : ''}>${opts
          .map(op => {
            const [val, txt] = Array.isArray(op) ? op : [op, op];
            return `<option value="${esc(val)}"${String(val) === cur ? ' selected' : ''}>${esc(txt)}</option>`;
          })
          .join('')}</select>`,
        o2.hint,
      );
    },
    check: (n, label, dflt = false) =>
      `<label class="ck"><input type="checkbox" name="${n}" value="1"${(draft[n] ?? (dflt ? ['1'] : [])).length ? ' checked' : ''}><span>${label}</span></label>`,
    checks: (n, legend, opts, dflt = []) => {
      const cur = draft[n] ?? dflt;
      return `<fieldset class="set"><legend>${legend}</legend><div class="cks">${opts
        .map(op => {
          const [val, txt] = Array.isArray(op) ? op : [op, op];
          return `<label class="ck"><input type="checkbox" name="${n}" value="${esc(val)}"${cur.includes(String(val)) ? ' checked' : ''} data-many="1"><span>${esc(txt)}</span></label>`;
        })
        .join('')}</div></fieldset>`;
    },
    radios: (n, legend, opts, dflt = '', o2 = {}) => {
      const cur = v(n, dflt);
      return `<fieldset class="set"><legend>${legend}</legend><div class="cks ${o2.cls || ''}">${opts
        .map(op => {
          const [val, txt] = Array.isArray(op) ? op : [op, esc(op)];
          return `<label class="ck"><input type="radio" name="${n}" value="${esc(val)}"${String(val) === String(cur) ? ' checked' : ''}${o2.live ? ' data-live="1"' : ''}><span>${txt}</span></label>`;
        })
        .join('')}</div></fieldset>`;
    },
  };
  const err = d.errs[key];
  return `<form class="form" data-f="${name}" data-fk="${esc(key)}"${at$(o)} novalidate>${body(x)}${err ? `<p class="err" role="alert">${esc(err)}</p>` : ''}<div class="acts"><button type="submit" class="btn main">${submit}</button>${extra}</div></form>`;
}
const notice = d => (d.note ? `<p class="note ${d.note.bad ? 'bad' : ''}" role="status">${esc(d.note.text)}</p>` : '');
const box = (kind, inner, role = '') => `<div class="box ${kind}"${role ? ` role="${role}"` : ''}>${inner}</div>`;
const table = (head, rows, cls = '') =>
  `<div class="tw"><table class="tb ${cls}"><thead><tr>${head.map(h => `<th scope="col">${h}</th>`).join('')}</tr></thead><tbody>${rows.join('')}</tbody></table></div>`;
const tr = (cells, cls = '') => `<tr class="${cls}">${cells.map((c, i) => (i ? `<td>${c}</td>` : `<th scope="row">${c}</th>`)).join('')}</tr>`;
const fold = (d, key, summary, inner, open = false) =>
  `<details class="fold" data-o="${esc(key)}"${(d.open[key] ?? open) ? ' open' : ''}><summary>${summary}</summary>${inner}</details>`;
const dl = rows =>
  `<dl class="dl">${rows
    .filter(Boolean)
    .map(([k, v]) => `<div><dt>${k}</dt><dd>${v}</dd></div>`)
    .join('')}</dl>`;
const chip = (text, tone = '') => `<span class="chip ${tone}">${text}</span>`;
const tel = p => (p ? `<span class="tel">${esc(p)}</span>` : 'No phone number on file');
const mailText = m => esc(m).replace('@', '<wbr>@');
const empty = text => `<p class="muted">${text}</p>`;

/* Flags beside a child's name. */
const healthFlags = k => k.health.map(h => chip(`${h.severe ? icon('alert', 14) + 'Severe: ' : ''}${esc(h.what)}`, h.severe ? 'bad' : 'warn')).join('');
const pickupFlags = k =>
  k.contacts
    .filter(c => c.pickup === 'never')
    .map(c => chip(`${icon('stop', 14)}May not pick up: ${esc(c.name)}`, 'bad'))
    .join('');
const photoFlag = k => (k.consent.ok ? '' : chip(`${icon('camera', 14)}No photos`, 'plum'));
const flags = k => healthFlags(k) + pickupFlags(k) + photoFlag(k);

/* Drawn stand-ins for photos, so no real child is shown. */
const PHOTOS = {
  yard: [
    'The yard',
    `<rect width="320" height="200" fill="#cfe6f3"/><circle cx="262" cy="42" r="20" fill="#ffe08a"/><path d="M0 132q70-34 150-12t170-14v94H0Z" fill="#8fc07a"/><path d="M0 128h320v6H0Zm0 26h320v6H0Z" fill="#c79a6b"/>${[14, 58, 102, 146, 190, 234, 278].map(x => `<path d="M${x} 112l11-10 11 10v62h-22Z" fill="#dcb384"/>`).join('')}<path d="M92 96q6-12 18-10 8 1 9 8l8 3-8 3q-3 9-15 8-10 0-12-12Z" fill="#35526b"/><path d="M204 94q6-12 18-10 8 1 9 8l8 3-8 3q-3 9-15 8-10 0-12-12Z" fill="#a4503c"/>`,
  ],
  water: [
    'The water table',
    `<rect width="320" height="200" fill="#f3e9d8"/><rect y="150" width="320" height="50" fill="#dcc9a8"/><rect x="36" y="78" width="248" height="58" rx="12" fill="#5f9fc4"/><path d="M48 96q24-10 48 0t48 0 48 0 48 0 32-2v30q0 8-8 8H56q-8 0-8-8Z" fill="#8cc5e3"/><path d="M60 136v52M260 136v52" stroke="#a7794e" stroke-width="12"/><path d="M112 88l30-34 14 12-26 32Z" fill="#e2703a"/><circle cx="196" cy="96" r="15" fill="#eef7fb"/><circle cx="226" cy="102" r="10" fill="#eef7fb"/><path d="M80 60h26l-4 28H84Z" fill="#f2b632"/>`,
  ],
  blocks: [
    'A block tower',
    `<rect width="320" height="200" fill="#e9eef7"/><rect y="158" width="320" height="42" fill="#cbb89d"/><rect x="128" y="124" width="64" height="34" rx="4" fill="#0f766e"/><rect x="136" y="92" width="48" height="32" rx="4" fill="#f2b632"/><rect x="132" y="62" width="56" height="30" rx="4" fill="#d3594a"/><path d="M136 62l24-30 24 30Z" fill="#3b6fd6"/><rect x="62" y="134" width="40" height="24" rx="4" fill="#d3594a"/><rect x="218" y="130" width="32" height="28" rx="4" fill="#3b6fd6"/><circle cx="270" cy="146" r="12" fill="#f2b632"/>`,
  ],
  paint: [
    'A painting',
    `<rect width="320" height="200" fill="#e4efe9"/><rect x="70" y="24" width="180" height="152" rx="6" fill="#fffdf7"/><path d="M96 128q22-62 58-34t74-34" fill="none" stroke="#3b6fd6" stroke-width="15" stroke-linecap="round"/><path d="M100 150q44-22 62-10t62-14" fill="none" stroke="#f2b632" stroke-width="15" stroke-linecap="round"/><path d="M150 112q16 12 34 4" fill="none" stroke="#4f9b57" stroke-width="13" stroke-linecap="round"/><rect x="146" y="14" width="28" height="18" rx="4" fill="#8a6a4a"/>`,
  ],
};
const picture = (img, cls = '') =>
  `<svg class="pic ${cls}" viewBox="0 0 320 200" role="img" aria-label="${esc(PHOTOS[img][0])}, a drawing in place of a photo" preserveAspectRatio="xMidYMid slice">${PHOTOS[img][1]}</svg>`;

/* A conversation about one child. */
const thread = (k, mine) =>
  `<ol class="thread">${S.msgs[k].map(m => `<li class="${m.from === mine ? 'mine' : ''}"><p class="who"><b>${m.from === mine && mine === 'family' ? 'You' : esc(m.name)}${m.from === 'family' && mine !== 'family' ? ' (family)' : m.from === 'staff' && mine === 'family' ? ', ' + esc(S.centres[kid(k).centre].name) : ''}</b> <span>${D.brief(m.at)}</span></p><p>${nl(m.text)}</p></li>`).join('')}</ol>`;

/* What each part of a page does when it is pressed (ACT) or sent (SEND). */
const ACT = {
  go(d, o) {
    const { a, page, ...rest } = o;
    d.route = { page, ...rest };
    d.note = null;
    d.top = 1;
  },
  centre(d, o) {
    d.centre = o.value;
    d.note = null;
    if (d.route.room) delete d.route.room;
  },
};
const SEND = {};
const LIVE = {};
const ok = (d, text) => {
  d.note = { text };
};
const num = s => {
  const n = parseFloat(String(s).replace(/[$,\s]/g, ''));
  return Number.isFinite(n) ? Math.round(n * 100) / 100 : NaN;
};

/* The office pages, part 1: today, centres, attendance, rooms, children, observations, planner. */
const OFF = 'owner regional director',
  EDU = OFF + ' educator';
const MENU = [
  ['today', 'Today', EDU + ' billing'],
  ['centres', 'Centres', 'owner regional'],
  ['attendance', 'Attendance', OFF],
  ['rooms', 'Rooms', EDU],
  ['children', 'Children', EDU],
  ['observations', 'Observations', EDU],
  ['planner', 'Planner', EDU],
  ['staff', 'Staff', OFF],
  ['schedule', 'Schedule', OFF],
  ['safety', 'Safety', OFF],
  ['inspection', 'Inspection', OFF],
  ['tablets', 'Tablets', OFF],
  ['menus', 'Menus', OFF],
  ['reports', 'Daily reports', OFF],
  ['announcements', 'Announcements', OFF],
  ['enrollment', 'Enrollment', OFF],
  ['documents', 'Documents', OFF],
  ['billing', 'Billing', 'owner director billing'],
  ['people', 'People', OFF],
  ['organisation', 'Organisation', 'owner'],
  ['audit', 'Audit log', OFF],
];
const PARENT = {
  child: 'children',
  staffer: 'staff',
  training: 'staff',
  timesheets: 'schedule',
  sheet: 'safety',
  occ: 'safety',
  occurrence: 'safety',
  analysis: 'safety',
  hazard: 'safety',
  roll: 'safety',
  records: 'inspection',
  invoices: 'billing',
  invoice: 'billing',
  payments: 'billing',
  childfees: 'billing',
  charges: 'billing',
  prices: 'billing',
  claim: 'billing',
};
const may = (p, page) => {
  const m = MENU.find(x => x[0] === (PARENT[page] || page));
  return !!m && m[2].split(' ').includes(p);
};
const OFFICE = {};
const centresOf = d => P.people[d.p].at.map(c => S.centres[c]).sort((a, b) => a.name.localeCompare(b.name));
const pickCentre = d => {
  const list = centresOf(d);
  return list.length < 2
    ? ''
    : `<label class="f inline"><span class="fl">Centre</span><select data-ch="centre">${list.map(c => `<option value="${c.id}"${c.id === d.centre ? ' selected' : ''}>${esc(c.name)}</option>`).join('')}</select></label>`;
};
const pickRoom = d => {
  const rooms = roomsOf(d.centre);
  if (!rooms.some(r => r.id === d.ui.room)) d.ui.room = rooms.find(r => r.id === P.room)?.id || rooms[0].id;
  return `<label class="f inline"><span class="fl">Room</span><select data-ch="room">${rooms.map(r => `<option value="${r.id}"${r.id === d.ui.room ? ' selected' : ''}>${esc(r.name)}</option>`).join('')}</select></label>`;
};
ACT.room = (d, o) => {
  d.ui.room = o.value;
  d.note = null;
};

function office(d) {
  const p = d.p,
    menu = MENU.filter(m => m[2].split(' ').includes(p));
  let page = d.route.page;
  if (P.without.includes(page)) page = PARENT[page];
  if (!OFFICE[page] || !may(p, page)) page = 'today';
  const here = PARENT[page] || page,
    items = menu
      .map(([k, t]) => `<button type="button" class="nv" data-a="go" data-page="${k}"${k === here ? ' aria-current="page"' : ''}>${t}</button>`)
      .join('');
  return `<div class="app office">
  <header class="ahead">${MARK}<b class="aname">Alaga</b><span class="aorg">${esc(P.org)}</span><span class="awho">${avatar(me(d), 'sm', TONE[p])}<span>${esc(me(d))}</span></span></header>
  <nav class="anav" aria-label="Pages">${items}</nav>
  <details class="amenu" data-o="menu"${d.open.menu ? ' open' : ''}><summary>${esc(menu.find(m => m[0] === here)?.[1] || 'Menu')}${icon('down', 18)}</summary><div>${items}</div></details>
  <div class="apage" data-page="${page}">${notice(d)}${OFFICE[page](d)}</div></div>`;
}

OFFICE.today = d => {
  const p = d.p,
    list = centresOf(d),
    head = `<h1>Welcome, ${esc(me(d))}</h1>`;
  if (p === 'educator') return `${head}<h2>Centres</h2><ul class="plain"><li>${esc(S.centres[P.main].name)}</li></ul>`;
  if (p === 'billing')
    return `${head}<h2>Centres</h2><div class="grid">${list
      .map(c => {
        const owed = allKids(c.id)
            .map(k => owedBy(k.id))
            .filter(x => x > 0)
            .reduce((a, b) => a + b, 0),
          n = toSend(c.id, nextMonth()).filter(x => x.lines).length;
        return `<section class="card"><h3>${link(esc(c.name), 'billingof', { c: c.id })}</h3><p class="${n ? '' : 'okt'}">${n ? `${n1(n, 'invoice')} to send for ${D.month(nextMonth())}` : `${D.month(nextMonth())} is sent`}</p><p class="${owed ? 'warnt' : 'okt'}">${owed ? `${money(owed)} overdue` : 'Nothing overdue'}</p></section>`;
      })
      .join('')}</div>`;
  const follow = list.flatMap(c =>
      staffOf(c.id)
        .map(m => [c, m, credAlerts(m)])
        .filter(x => x[2].length),
    ),
    learn = P.trainingIsAsked() ? list.map(c => [c, trainingWords(c.id)]).filter(x => x[1].todo) : [],
    claims = P.billing ? list.filter(c => !S.claims[c.id][lastMonth()]) : [];
  return `${head}
  ${follow.length ? `<section class="card"><h2>Staff credentials to follow up</h2><ul class="plain">${follow.map(([c, m, a]) => `<li>${link(esc(m.name), 'staffer', { id: m.id })} <span class="muted">(${esc(c.name)})</span>: ${a.map(esc).join('; ')}</li>`).join('')}</ul></section>` : ''}
  ${learn.length ? `<section class="card"><h2>Staff training on policies to do</h2><ul class="plain">${learn.map(([c, x]) => `<li>${link(esc(c.name), 'training', { c: c.id })}: ${x.text}</li>`).join('')}</ul></section>` : ''}
  ${claims.length ? `<section class="card"><h2>Monthly claims to send</h2><ul class="plain">${claims.map(c => `<li>${may(p, 'claim') ? link(D.month(lastMonth()), 'claim', { c: c.id }) : D.month(lastMonth())} <span class="muted">(${esc(c.name)})</span>: the last day to send it is ${D.date(claimDue(lastMonth()))}.</li>`).join('')}</ul></section>` : ''}
  <h2>Centres</h2><div class="grid">${list
    .map(c => {
      const n = dayCounts(c.id),
        over = roomsOf(c.id)
          .map(r => roomNow(r.id))
          .filter(x => x.over),
        unread = allKids(c.id).filter(k => S.msgs[k.id].some(m => m.from === 'family' && !m.seen)).length,
        bad = premises(c.id).length;
      return `<section class="card"><h3>${link(esc(c.name), 'attendanceof', { c: c.id })}</h3><p class="big">${n.in} of ${n.total} children in</p>${n.rest ? `<p>${n.rest}</p>` : ''}
    <p class="${over.length || bad ? 'badt' : 'okt'}">${over.length ? `${esc(listOf(over.map(x => x.r.name)))} ${over.length === 1 ? 'is' : 'are'} over ratio` : bad ? 'Too few staff on duty' : `All ${roomsOf(c.id).length} rooms within ratio`}</p><p>${n1(n.entries, 'report entry', 'report entries')} today</p><p>${unread ? `${n1(unread, 'family is', 'families are')} waiting for a reply` : 'No unread messages'}</p></section>`;
    })
    .join('')}</div>`;
};
const viaCentre = page => (d, o) => {
  d.centre = o.c;
  d.route = { page };
  d.note = null;
  d.top = 1;
};
const goBase = ACT.go;
ACT.go = (d, o) => {
  if (o.page === 'attendanceof') return viaCentre('attendance')(d, o);
  if (o.page === 'billingof') return viaCentre('billing')(d, o);
  if (o.c) d.centre = o.c;
  if (d.p === 'educator' && d.route.page === 'web') {
    const { a, page, ...rest } = o;
    d.ui.web = { page, ...rest };
    d.note = null;
    d.top = 1;
    return;
  }
  goBase(d, o);
};

OFFICE.centres = d => {
  const rows = centresOf(d).map(c => {
    const n = centreNumbers(c.id);
    return tr([
      link(esc(c.name), 'attendanceof', { c: c.id }),
      `${n.kids} of ${n.places} places (${n.pct}%)<span class="bar"><i style="width:${n.pct}%"></i></span>`,
      n.over
        ? `${(100 - (n.over / n.quarters) * 100).toFixed(1)}% in ratio<span class="sub">over at ${n.over} of ${n.quarters.toLocaleString('en-CA')} quarter hours</span>`
        : `100% in ratio<span class="sub">all ${n.quarters.toLocaleString('en-CA')} quarter hours</span>`,
      String(n.checks),
      n.follow ? link(String(n.follow), 'inspection', { c: c.id }) : '0',
      !P.billing
        ? '<span class="muted">With invoicing</span>'
        : !n.owed
          ? 'Nothing overdue'
          : d.p === 'owner'
            ? link(`${money(n.owed)} overdue`, 'payments', { c: c.id })
            : `${money(n.owed)} overdue`,
    ]);
  });
  return `<h1>Centres</h1><p class="lead">Each centre you manage, side by side. Ratios are this month's, checked every 15 minutes through the opening hours from the attendance kept; records to follow up are the inspection page's.</p>
  ${table(['Centre', 'Enrollment', 'Ratios this month', 'Staff checks missing or expired', 'Records to follow up', 'Balances'], rows, 'wide centres')}`;
};

OFFICE.attendance = d => {
  const c = d.centre,
    n = dayCounts(c),
    alerts = premises(c);
  return `<h1>Attendance</h1>${pickCentre(d)}
  <p class="count"><b>${n.in} of ${n.total}</b> children in</p>${n.rest ? `<p class="under">${n.rest}</p>` : ''}
  <p class="muted live"><span class="pulse"></span>As of ${D.time(S.now)}. This page keeps itself up to date.</p>
  ${alerts.map(a => box('bad', `<p>${icon('alert')}<span><b>${esc(a.text)}</b> <span class="src">${esc(a.src)}</span></span></p>`, 'alert')).join('')}
  <div class="split"><div class="grid rooms">${roomsOf(c)
    .map(r => roomCard(d, r.id))
    .join('')}</div>
  <aside class="card feed"><h2>Latest activity</h2><ul>${
    S.feed
      .filter(f => f.centre === c)
      .slice(0, 12)
      .map(f => `<li><time>${D.time(f.at)}</time> ${esc(f.text)}</li>`)
      .join('') || '<li class="muted">Nothing yet today.</li>'
  }</ul></aside></div>`;
};
function roomCard(d, rid) {
  const x = roomNow(rid),
    bad = x.msgs.filter(m => m.bad),
    notes = x.msgs.filter(m => !m.bad);
  return `<section class="card room ${x.over ? 'over' : ''}"><h2>${esc(x.r.name)}</h2><p class="rule">${esc(x.line)}</p><p><b>${n1(x.kids.length, 'child', 'children')} here · ${x.counting} staff counting</b></p>
  <div class="meter ${x.over ? 'bad' : ''}"><i style="width:${x.over ? 100 : Math.round(x.full * 100)}%"></i></div><p class="${x.over ? 'badt' : x.empty ? 'muted' : x.short === 'At the limit' ? 'warnt' : 'okt'}"><b>${x.short}</b></p>
  ${bad.map(m => `<p class="why badt">${esc(m.text)} <span class="src">${esc(m.src)}</span></p>`).join('')}${notes.map(m => `<p class="why">${esc(m.text)} <span class="src">${esc(m.src)}</span></p>`).join('')}
  ${x.adults.length ? `<p>Staff: ${x.adults.map(m => esc(m.name)).join(', ')}</p>` : ''}
  ${fold(d, 'kids-' + rid, `Children (${x.kids.length})`, x.kids.length ? `<ul class="names">${x.kids.map(k => `<li>${link(esc(k.name), 'child', { id: k.id })} <span class="muted">since ${D.time(S.att[k.id].since)}</span></li>`).join('')}</ul>` : empty('Nobody is checked in.'))}</section>`;
}

OFFICE.rooms = d => {
  const edit = d.p !== 'educator',
    c = d.centre;
  return `<h1>Rooms</h1>${pickCentre(d)}<h2>${esc(S.centres[c].name)}</h2>
  ${table(
    ['Room', 'Ratio', 'Qualified staff', 'Licensed capacity', 'Rest and sleep checks', ...(edit ? [''] : [])],
    roomsOf(c).map(r => {
      const g = P.groups[r.group];
      return (
        tr([
          `<b>${esc(r.name)}</b><span class="sub">${g.name}</span>`,
          `${P.ratio(g)}<span class="sub">Largest group ${g.max}</span>`,
          P.qualify(g),
          r.cap,
          `${r.rest ? `Rest ${D.time(r.rest[0])} to ${D.time(r.rest[0] + r.rest[1])}` : 'No rest period'}${r.check ? `<span class="sub">Sleep check every ${r.check} minutes</span>` : ''}`,
          ...(edit ? [btn('Change', 'editroom', { id: r.id }, 'small')] : []),
        ]) +
        (edit && d.ui.edit === r.id
          ? `<tr class="editing"><td colspan="6">${form(d, 'room', { id: r.id }, x => `<div class="cols">${x.text('cap', 'Licensed capacity', r.cap, { mode: 'numeric' })}${!P.mayRest(g) ? '' : x.text('rest', 'Rest period starts (optional)', r.rest ? hhmm(r.rest[0]) : '', { type: 'time' }) + x.text('len', 'Rest period lasts (minutes)', r.rest ? r.rest[1] : '', { mode: 'numeric' })}${x.text('check', 'Check each sleeping child every (minutes)', r.check || '', { mode: 'numeric' })}</div><p class="muted">${P.mayRest(g) ? `${P.restHint} ` : ''}${P.napHint}</p>`, 'Save the room', btn('Cancel', 'editroom', {}))}</td></tr>`
          : '')
      );
    }),
    'wide',
  )}
  ${P.roomRules(d)}`;
};
ACT.editroom = (d, o) => {
  d.ui.edit = o.id || null;
  d.note = null;
};
SEND.room = (d, v, o) => {
  const capn = parseInt(v.cap, 10),
    len = parseInt(v.len || '0', 10),
    chk = parseInt(v.check || '0', 10),
    start = toMins(v.rest);
  if (!(capn > 0 && capn < 200)) return 'Enter the licensed capacity as a number.';
  if (v.rest && !(len > 0 && len <= P.restMax)) return `A rest period lasts between 1 and ${P.restMax} minutes.`;
  if (chk < 0 || chk > 60) return 'Sleep checks are every 1 to 60 minutes.';
  A.roomChange(o.id, { cap: capn, rest: v.rest ? [start, len] : null, check: chk || 0 }, me(d));
  d.ui.edit = null;
  ok(d, `${room(o.id).name} is saved.`);
};

OFFICE.children = d => {
  const c = d.centre,
    all = allKids(c);
  return `<h1>Children</h1>${pickCentre(d)}${roomsOf(c)
    .map(r => {
      const ks = all.filter(k => k.room === r.id);
      return `<section><h2>${esc(r.name)} <span class="muted">(${ks.length})</span></h2><ul class="people">${ks.map(k => `<li><button type="button" class="person" data-a="go" data-page="child" data-id="${k.id}">${avatar(k.name)}<span><b>${esc(k.name)}</b><span class="muted">${ageText(k.dob, S.day)}</span><span class="flags">${flags(k)}</span></span></button></li>`).join('')}</ul></section>`;
    })
    .join('')}
  ${
    d.p === 'educator'
      ? ''
      : fold(
          d,
          'addkid',
          'Add a child',
          form(
            d,
            'addkid',
            { c },
            x =>
              `<div class="cols">${x.select(
                'room',
                'Room',
                roomsOf(c).map(r => [r.id, r.name]),
                roomsOf(c)[0].id,
              )}${x.text('first', 'First name')}${x.text('last', 'Last name')}${x.text('dob', 'Date of birth', '', { type: 'date' })}${x.text('parent', "A parent's full name")}${x.text('phone', "The parent's phone (optional)", '', { type: 'tel' })}</div>`,
            'Add child',
          ),
        )
  }`;
};
SEND.addkid = (d, v, o) => {
  if (!v.first.trim() || !v.last.trim()) return "Enter the child's first and last name.";
  if (!v.dob || v.dob > S.day) return 'Enter the date of birth.';
  if (!v.parent.trim()) return "Enter a parent's name.";
  const id = nid('k'),
    r = room(v.room),
    week = {};
  for (const w of WEEK) week[w] = [P.afterSchool.includes(r.id) ? [920, 1050] : [510, 990]];
  S.kids[id] = {
    id,
    first: v.first.trim(),
    last: v.last.trim(),
    name: `${v.first.trim()} ${v.last.trim()}`,
    centre: o.c,
    room: r.id,
    dob: v.dob,
    start: S.day,
    week,
    contacts: [{ id: id + 'm', name: v.parent.trim(), rel: 'Parent', phone: v.phone.trim(), email: '', guardian: true, emergency: false, pickup: 'yes' }],
    health: [],
    consent: { ok: false, by: v.parent.trim(), on: S.day },
    immun: { got: null },
    alone: null,
  };
  S.entries[id] = [];
  S.msgs[id] = [];
  S.att[id] = { st: week[dow(S.day)] ? 'due' : 'off', room: r.id, since: null, in: null, out: null, to: null, why: '' };
  if (P.billing) S.bill[id] = { lunch: false, fee: null, custom: null, subsidy: null };
  audit(me(d), `Child added: ${S.kids[id].name}`, [`Room: ${r.name}`], o.c);
  d.route = { page: 'child', id };
  d.top = 1;
  ok(d, `${S.kids[id].name} is added to ${r.name}, and shows on the classroom tablet now.`);
};

OFFICE.child = d => {
  const k = kid(d.route.id);
  if (!k) return gone('Children', 'children');
  const edit = d.p !== 'educator',
    a = S.att[k.id],
    obs = S.obs.filter(o => o.kids.includes(k.id)),
    incs = S.inc.filter(i => i.kid === k.id),
    auths = S.auths.filter(x => x.kid === k.id && x.to >= S.day);
  S.msgs[k.id].forEach(m => {
    if (m.from === 'family' && d.reading === k.id) m.seen = true;
  });
  const goals = P.goals.map(g => `${g} ${obs.filter(o => o.goals.includes(g)).length}`).join(', ');
  return `${back('Children', 'children')}<div class="who">${avatar(k.name, 'xl')}<div><h1>${esc(k.name)}</h1><p class="flags">${flags(k)}</p><p class="muted">${{ in: `In ${esc(room(a.room).name)} since ${D.time(a.since || 0)}`, due: 'Not here yet today', out: `Checked out at ${D.time(a.out || 0)}`, absent: 'Absent today', off: 'Not expected today', school: 'At school' }[a.st]}</p></div></div>
  <section><h2>Details</h2>${dl([
    ['Centre', esc(S.centres[k.centre].name)],
    ['Room', esc(room(k.room).name)],
    ['Date of birth', `${D.date(k.dob)} (${ageText(k.dob, S.day)})`],
    ['First day', D.date(k.start)],
    ['Usual week', esc(usualWords(k))],
    ['Immunization', P.immunization(k)],
  ])}</section>
  <section><h2>Health alerts</h2>${k.health.length ? `<ul class="cards">${k.health.map(h => `<li class="card ${h.severe ? 'badb' : 'warnb'}"><p><b>${esc(h.kind)}: ${esc(h.what)}</b>${h.severe ? ' ' + chip('Severe', 'bad') : ''}</p>${h.todo ? `<p>${esc(h.todo)}</p>` : ''}${edit ? btn('Remove', 'unhealth', { k: k.id, id: h.id }, 'small') : ''}</li>`).join('')}</ul>` : empty('No allergies, medical conditions or dietary needs recorded.')}
  ${
    edit
      ? fold(
          d,
          'health',
          'Add a health alert',
          form(
            d,
            'health',
            { k: k.id },
            x =>
              `<div class="cols">${x.select('kind', 'Kind', ['Allergy', 'Medical condition', 'Dietary need'], 'Allergy')}${x.text('what', 'What it is', '', { ph: 'For example, peanuts' })}</div>${x.check('severe', 'Severe, for example anaphylaxis')}${x.area('todo', 'What staff do (optional)', '', 2)}`,
            'Add alert',
          ),
        )
      : ''
  }</section>
  ${
    edit
      ? `<section><h2>Photo consent</h2><p>${k.consent.ok ? `Given by ${esc(k.consent.by)}: photos may be shared with the families of the children in them.` : `Not given: no photos of ${esc(k.first)} are shared.`}</p>${btn(k.consent.ok ? 'Record "Not shared"' : 'Record "May be shared"', 'consent', { k: k.id, ok: k.consent.ok ? '' : '1' }, 'small')}</section>
  <section><h2>Guardians and contacts</h2><ul class="cards two">${k.contacts.map(c => `<li class="card"><div class="mate">${avatar(c.name, 'sm')}<div><b>${esc(c.name)}</b><span class="muted">${esc(c.rel)}</span></div></div><p class="flags">${c.guardian ? chip('Guardian') : ''}${c.emergency ? chip('Emergency contact') : ''}${c.pickup === 'yes' ? chip('May pick up', 'ok') : c.pickup === 'never' ? chip('May not pick up', 'bad') : chip('Not on the pickup list')}</p>${c.note ? `<p>${esc(c.note)}</p>` : ''}<p class="muted">${tel(c.phone)}${c.email ? `<br>${esc(c.email)}` : ''}</p>${k.contacts.length > 1 && !(c.guardian && k.contacts.filter(y => y.guardian).length === 1) ? btn('Remove', 'uncontact', { k: k.id, id: c.id }, 'small') : ''}</li>`).join('')}</ul>
  ${fold(
    d,
    'contact',
    'Add a guardian or contact',
    form(
      d,
      'contact',
      { k: k.id },
      x =>
        `<div class="cols">${x.text('name', 'Full name')}${x.text('rel', 'Relationship', '', { ph: 'For example, grandmother' })}${x.text('phone', 'Phone (optional)', '', { type: 'tel' })}</div>${x.check('guardian', 'Parent or legal guardian')}${x.check('emergency', 'Emergency contact')}${x.radios(
          'pickup',
          'Pickup',
          [
            ['yes', 'May pick up'],
            ['no', 'Not on the pickup list'],
            ['never', 'May not pick up'],
          ],
          'yes',
        )}${x.text('note', 'Pickup note (optional)', '', { ph: 'For example, the court order and where the copy is kept' })}`,
      'Add contact',
    ),
  )}</section>`
      : ''
  }
  <section><h2>Observations and portfolio</h2><p>${n1(obs.length, 'observation')}: ${goals}. ${obs.filter(o => o.shared).length} shared with the family.</p>${obsList(d, obs, k.id)}${fold(d, 'obs', 'Log an observation', obsForm(d, [k.id], k.room))}</section>
  ${
    edit
      ? `<section data-sec="incidents"><h2>Incident reports</h2>${incs.length ? `<ul class="cards">${incs.map(i => `<li class="card">${incidentCard(i)}<p class="${i.signed ? 'okt' : 'warnt'}"><b>${i.signed ? `Signed by ${esc(i.signed.name)} on ${D.at(i.signed.at)}.` : 'Not signed by the family yet.'}</b></p></li>`).join('')}</ul>` : empty('No incident reports.')}</section>
  <section><h2>Medication authorizations</h2>${
    auths.length
      ? `<ul class="cards">${auths
          .map(
            x =>
              `<li class="card"><b>${esc(x.name)}</b>, ${esc(x.amount)} at ${x.times.map(D.time).join(', ')}, ${D.short(x.from)} to ${D.short(x.to)}.${x.note ? ` ${esc(x.note)}` : ''}<span class="sub">Signed by ${esc(x.by)} on ${D.at(x.on)}</span>${S.given
                .filter(g => g.auth === x.id)
                .map(g => `<span class="sub">Given at ${D.time(g.t)} by ${esc(g.by)}</span>`)
                .join('')}</li>`,
          )
          .join('')}</ul>`
      : empty('No medication authorized. A guardian authorizes medication on the family pages.')
  }</section>
  <section id="messages"><h2>Messages with the family</h2>${S.msgs[k.id].length ? thread(k.id, 'staff') : empty('No messages yet.')}${form(d, 'reply', { k: k.id }, x => x.area('text', `${S.msgs[k.id].length ? 'Reply' : 'Write'} to ${esc(k.first)}'s family`, '', 2), S.msgs[k.id].length ? 'Send the reply' : 'Send the message')}</section>`
      : ''
  }`;
};
const incidentCard = i =>
  `<p><b>${D.at(i.at)}</b> · ${esc(i.where)}</p>${dl([
    ['What happened', esc(i.what)],
    ['Injury', esc(i.injury || 'None')],
    ['First aid given', esc(i.aid || 'None')],
    ['Who at the centre was told', esc(i.told)],
    ['Logged by', esc(i.by)],
  ])}`;
const obsList = (d, list, k) =>
  list.length
    ? `<ul class="cards">${list.map(o => `<li class="card"><p><b>${D.day(o.day)}</b> ${o.goals.map(g => chip(g, 'blue')).join('')}</p>${o.photo ? picture(o.photo, 'thumb') : ''}<p>${esc(o.text)}</p>${o.kids.length > 1 ? `<p class="muted">With ${esc(listOf(o.kids.filter(x => x !== k).map(x => kid(x).name)))}</p>` : ''}<p class="muted">By ${esc(o.by)}. ${o.shared ? 'Shared with the family.' : 'Not shared with the family.'} ${btn(o.shared ? 'Stop sharing' : 'Share with the family', 'shareobs', { id: o.id }, 'small')}</p></li>`).join('')}</ul>`
    : '';
const obsForm = (d, ids, rid) =>
  form(
    d,
    'observe',
    { k: ids[0] },
    x =>
      `${x.area('text', 'What you saw', '', 3)}${x.checks('goals', P.goalWords.shows, P.goals)}${x.checks(
        'with',
        'Also in it (optional)',
        allKids(kid(ids[0]).centre)
          .filter(k => k.room === rid && !ids.includes(k.id))
          .map(k => [k.id, k.name]),
      )}${x.check('shared', 'Share with the family of each child in it', true)}`,
    'Log the observation',
  );
ACT.unhealth = (d, o) => {
  A.unhealth(o.k, o.id, me(d));
  ok(d, 'The alert is removed.');
};
ACT.consent = (d, o) => {
  A.consent(o.k, !!o.ok, me(d));
  ok(d, 'The answer is recorded.');
};
ACT.uncontact = (d, o) => {
  A.uncontact(o.k, o.id, me(d));
  ok(d, 'The contact is removed.');
};
ACT.shareobs = (d, o) => A.shareObs(o.id, me(d));
SEND.health = (d, v, o) => {
  if (!v.what.trim()) return 'Say what it is, for example peanuts.';
  A.health(o.k, { kind: v.kind, what: v.what.trim(), severe: !!v.severe, todo: v.todo.trim() }, me(d));
  d.open.health = false;
  ok(d, 'The alert is added. The classroom tablet shows it now.');
};
SEND.contact = (d, v, o) => {
  if (!v.name.trim() || !v.rel.trim()) return 'Enter a name and a relationship.';
  if (v.pickup === 'never' && !v.note.trim()) return 'Say why they may not pick up, for example the court order.';
  A.contact(
    o.k,
    {
      name: v.name.trim(),
      rel: v.rel.trim(),
      phone: v.phone.trim(),
      email: '',
      guardian: !!v.guardian,
      emergency: !!v.emergency,
      pickup: v.pickup,
      note: v.note.trim(),
    },
    me(d),
  );
  d.open.contact = false;
  ok(d, `${v.name.trim()} is added.`);
};
SEND.observe = (d, v, o) => {
  if (!v.text.trim()) return 'Write what you saw.';
  if (P.goalWords.needed && !v.goals?.length) return P.goalWords.needed;
  const list = [o.k, ...(v.with || [])];
  A.observe({ kids: list, text: v.text.trim(), goals: v.goals || [], shared: !!v.shared, photo: v.photo || null }, me(d));
  d.open.obs = false;
  ok(d, v.shared ? 'The observation is logged and shared with the family.' : 'The observation is logged.');
};
SEND.reply = (d, v, o) => {
  if (!v.text.trim()) return 'Write the message first.';
  A.message(o.k, 'staff', me(d), v.text.trim());
  ok(d, 'Sent.');
};

OFFICE.observations = d => {
  const pick = pickRoom(d),
    r = room(d.ui.room),
    m = d.ui.month || monthOf(S.day),
    ks = allKids(r.centre).filter(k => k.room === r.id),
    list = S.obs.filter(o => monthOf(o.day) === m && o.kids.some(x => kid(x).room === r.id)),
    prev = monthOf(addMonths(m + '-01', -1)),
    nx = monthOf(addMonths(m + '-01', 1));
  const none = ks.filter(k => !list.some(o => o.kids.includes(k.id)));
  return `<h1>Observations</h1>${pickCentre(d)}${pick}<h2>${esc(r.name)}, ${D.month(m)}</h2><p class="steps">${btn(icon('back', 16) + D.month(prev), 'month', { m: prev }, 'small')}${m < monthOf(S.day) ? btn(D.month(nx) + icon('next', 16), 'month', { m: nx }, 'small') : ''}</p>
  <p>${n1(list.length, 'observation')} of ${n1(ks.length, 'child', 'children')} in ${esc(r.name)}.</p>
  <ul class="goals">${P.goals
    .map(g => {
      const n = list.filter(o => o.goals.includes(g)).length,
        mx = Math.max(1, ...P.goals.map(q => list.filter(o => o.goals.includes(q)).length));
      return `<li><span>${g}</span><span class="bar wide"><i style="width:${(n / mx) * 100}%"></i></span><b>${n}</b></li>`;
    })
    .join('')}</ul>
  <h2>Children</h2>${none.length ? `<p class="muted">No observation yet: ${esc(listOf(none.map(k => k.name)))}.</p>` : ''}<ul class="rows">${ks.map(k => `<li>${link(esc(k.name), 'child', { id: k.id })}<span>${n1(list.filter(o => o.kids.includes(k.id)).length, 'observation')}</span></li>`).join('')}</ul>`;
};
ACT.month = (d, o) => {
  d.ui.month = o.m;
};

OFFICE.planner = d => {
  const pick = pickRoom(d),
    r = room(d.ui.room),
    wk = d.ui.week || monday(S.day);
  return `<h1>Planner</h1>${pickCentre(d)}${pick}<h2>${esc(r.name)}: week of ${D.day(wk)}</h2>${weekNav(wk)}
  <ul class="plan">${WEEK.map(w => {
    const x = addDays(wk, w - 1),
      list = S.plan.filter(p => p.room === r.id && p.day === x);
    return `<li${x === S.day ? ' class="now"' : ''}><h3>${D.day(x)}</h3>${list.length ? list.map(p => `<div class="act"><p><b>${esc(p.title)}</b> ${p.goals.map(g => chip(g, 'blue')).join('')}</p>${p.text ? `<p>${esc(p.text)}</p>` : ''}${btn('Take off the plan', 'unplan', { id: p.id }, 'small')}</div>`).join('') : `<p class="muted">${isOpen(x) ? 'Nothing planned.' : 'The centre is closed.'}</p>`}</li>`;
  }).join('')}</ul>
  <section class="card"><h2>Plan an activity</h2>${form(
    d,
    'plan',
    { room: r.id },
    x =>
      `<div class="cols">${x.select(
        'day',
        'Day',
        WEEK.map(w => {
          const y = addDays(wk, w - 1);
          return [y, D.day(y)];
        }),
        wk <= S.day && S.day <= addDays(wk, 4) ? S.day : wk,
      )}${x.text('title', 'Activity')}</div>${x.text('text', 'Description (optional)')}${x.checks('goals', P.goalWords.supports, P.goals)}`,
    'Add to the plan',
  )}</section>`;
};
const weekNav = wk =>
  `<p class="steps">${btn(icon('back', 16) + 'Week before', 'week', { w: addDays(wk, -7) }, 'small')}${wk !== monday(S.day) ? btn('This week', 'week', { w: monday(S.day) }, 'small') : ''}${btn('Week after' + icon('next', 16), 'week', { w: addDays(wk, 7) }, 'small')}</p>`;
ACT.week = (d, o) => {
  d.ui.week = o.w;
  d.note = null;
};
ACT.unplan = (d, o) => A.unplan(o.id, me(d));
SEND.plan = (d, v, o) => {
  if (!v.title.trim()) return 'Name the activity.';
  A.plan({ room: o.room, day: v.day, title: v.title.trim(), text: v.text.trim(), goals: v.goals || [] }, me(d));
  ok(d, `Planned for ${D.day(v.day)}.`);
};

/* The office pages, part 2: staff, schedule, inspection, tablets, menus, reports, families, records. */
OFFICE.staff = d => {
  const c = d.centre,
    list = staffOf(c),
    alerts = list.filter(m => credAlerts(m).length);
  return `<h1>Staff</h1>${pickCentre(d)}<h2>${esc(S.centres[c].name)}</h2>
  ${P.staffing(list)}
  <p>${alerts.length ? `<b class="warnt">${n1(alerts.length, 'staff member has', 'staff members have')} a credential missing, overdue or due within 30 days.</b>` : 'No credential is missing, overdue or due within 30 days.'}</p>
  <p>${link('Training on policies', 'training')}: ${trainingWords(c).text}</p>
  ${table(
    ['Name', 'Kind of staff', 'Qualification', 'Credentials', 'Since'],
    list.map(m =>
      tr([
        link(esc(m.name), 'staffer', { id: m.id }),
        `${P.kinds[m.kind]}${m.stands ? '<span class="sub">Takes the supervisor\'s place</span>' : ''}`,
        m.level ? `${icon('check', 15)} ${P.qualified(m)}<span class="sub">${esc(cred(m, 'cert')?.no || '')}</span>` : P.qualified(m),
        credAlerts(m).length ? `<b class="warnt">${credAlerts(m).map(esc).join('<br>')}</b>` : 'Up to date',
        D.date(m.since),
      ]),
    ),
    'wide',
  )}`;
};
/* How many of a centre's staff have training to do, of those who are asked to be trained. */
const trainingWords = c => {
  const asked = staffOf(c).filter(m => P.toTrain(m).length),
    todo = asked.filter(m => toTrain(m).length).length;
  return {
    todo,
    text: todo ? `${todo} of ${n1(asked.length, 'staff member')} ${todo === 1 ? 'has' : 'have'} training to do.` : 'everyone is trained on every policy.',
  };
};
const trainedWords = m => {
  const all = P.toTrain(m).length,
    left = toTrain(m).length;
  return { left, text: !all ? 'not needed for their kind of staff' : left ? `${left} of ${all} policies to do` : 'trained on every policy' };
};
OFFICE.staffer = d => {
  const m = staff(d.route.id);
  if (!m) return gone('Staff', 'staff');
  const trained = trainedWords(m);
  return `${back('Staff', 'staff')}<div class="who">${avatar(m.name, 'xl')}<div><h1>${esc(m.name)}</h1><p class="muted">${m.kind === 'other' ? 'Other staff' : P.kinds[m.kind]} at ${esc(S.centres[m.centre].name)} · ${P.qualified(m)}</p></div></div>
  <section><h2>Credentials</h2><ul class="cards">${P.credStates(m)
    .map(
      x =>
        `<li class="card ${x.alert ? 'warnb' : ''}"><p><b>${P.creds[x.type]}</b></p><p class="${x.alert ? 'warnt' : ''}">${esc(x.text)}</p>${x.latest ? `<p class="muted">${P.credForm(x.type).dated} ${D.date(x.latest.on)}${x.latest.no ? ` · ${esc(x.latest.no)}` : ''}</p>` : ''}</li>`,
    )
    .join('')}</ul>
  ${fold(
    d,
    'cred',
    'Record a credential',
    form(
      d,
      'credential',
      { id: m.id },
      x => {
        const f = P.credForm(x.v('type', 'aid'));
        return `<p class="muted">A renewal is recorded as a new credential; earlier ones stay on file.</p><div class="cols">${x.select('type', 'Credential', Object.entries(P.creds), 'aid', { live: P.credLabelsVary })}${x.text('on', f.on, S.day, { type: 'date' })}${f.ends ? x.text('ends', f.ends, addMonths(S.day, f.lasts), { type: 'date' }) : ''}${x.text('no', `${f.no} (optional)`)}</div>`;
      },
      'Record the credential',
    ),
  )}</section>
  <section><h2>Training on policies</h2><p class="${trained.left ? 'warnt' : 'okt'}"><b>${cap(trained.text)}</b></p><ul class="plain">${P.toTrain(m)
    .map(p => `<li>${p}: ${m.trained[p] ? `trained ${D.date(m.trained[p])}` : '<b class="warnt">to do</b>'}</li>`)
    .join('')}</ul>${link('Record a training', 'training')}</section>`;
};
SEND.credential = (d, v, o) => {
  const m = staff(o.id),
    f = P.credForm(v.type);
  if (!v.on || v.on > S.day) return f.when;
  if (f.ends && (v.type !== 'cert' || P.certExpires) && (!v.ends || v.ends <= v.on)) return f.until;
  A.credential(
    o.id,
    {
      type: v.type,
      on: v.on,
      ends: v.type === 'cert' && !P.certExpires ? null : v.ends || null,
      no: v.no.trim(),
      level: v.type === 'cert' ? Math.max(1, m.level) : 0,
    },
    me(d),
  );
  d.open.cred = false;
  ok(d, 'The credential is recorded.');
};
OFFICE.training = d => {
  const list = staffOf(d.centre);
  return `${back('Staff', 'staff')}<h1>Training on policies</h1>${pickCentre(d)}${P.trainingAsks()}<ul class="rows">${list
    .map(m => {
      const { left, text } = trainedWords(m);
      return `<li>${link(esc(m.name), 'staffer', { id: m.id })}<span class="${left ? 'warnt' : ''}">${text}</span></li>`;
    })
    .join('')}</ul>
  <section class="card"><h2>Record a training</h2><p class="muted">Everyone you tick was trained on every policy you tick.</p>${form(
    d,
    'train',
    { c: d.centre },
    x =>
      `${x.text('on', 'Day of the training', S.day, { type: 'date' })}${x.checks(
        'who',
        'Who was trained',
        list.map(m => [m.id, m.name]),
      )}${x.checks('what', 'What it was about', P.policies)}`,
    'Record the training',
  )}</section>`;
};
SEND.train = (d, v, o) => {
  if (!v.who?.length) return 'Tick who was trained.';
  if (!v.what?.length) return 'Tick what it was about.';
  if (!v.on || v.on > S.day) return 'Enter the day of the training.';
  A.train(v.who, v.what, v.on, me(d), o.c);
  ok(d, `Training recorded for ${n1(v.who.length, 'person', 'people')}.`);
};

OFFICE.schedule = d => {
  const c = d.centre,
    wk = d.ui.week || monday(S.day),
    list = staffOf(c),
    check = scheduleCheck(c, wk),
    clocked = list.filter(m => S.clock[m.id].in != null && S.clock[m.id].out == null),
    asks = S.off.filter(o => staff(o.staff).centre === c && o.to >= S.day);
  const all = check.flatMap(x => x.problems.map(p => ({ ...p, d: x.d }))),
    pickDay = check.find(x => x.d === d.ui.day) || check.find(x => x.problems.length) || check.find(x => x.d === S.day) || check[0],
    hours = pickDay.total.cells.map(x => D.time(x.h).replace(':00', ''));
  const cells = (row, one) => row.map(x => `<td class="${x.bad ? 'cellbad' : ''}">${one ? (x.kids ? x.staff : '–') : `${x.kids} / ${x.staff}`}</td>`).join('');
  return `<h1>Schedule</h1>${pickCentre(d)}<p>${link('Timesheets for payroll', 'timesheets')}</p>
  <section class="card"><h2>On the clock now</h2><p>${clocked.length ? clocked.map(m => `${esc(m.name)} <span class="muted">since ${D.time(S.clock[m.id].in)}</span>`).join(' · ') : 'Nobody is clocked in.'}</p></section>
  <h2>Week of ${D.day(wk)}</h2>${weekNav(wk)}
  <div class="tw"><table class="tb week"><thead><tr><th scope="col">Staff member</th>${WEEK.map(w => `<th scope="col">${D.day(addDays(wk, w - 1)).replace(/^(\w{3})\w*, (\w{3})\w*/, '$1, $2')}</th>`).join('')}<th scope="col">Hours</th></tr></thead><tbody>${list
    .map(m => {
      let t = 0;
      const tds = WEEK.map(w => {
        const x = addDays(wk, w - 1),
          off = offWork(m.id, x),
          sh = S.shifts.filter(s => s.staff === m.id && s.day === x).sort((a, b) => a.s - b.s);
        if (!isOpen(x) && !sh.length) return '<td class="muted">Closed</td>';
        if (off) return `<td>${chip('Time off', 'plum')}</td>`;
        sh.forEach(s => {
          t += s.e - s.s - s.brk;
        });
        return `<td>${sh.map(s => `<span class="shift"><b>${s.room ? esc(room(s.room).name) : 'No room'}</b>${D.time(s.s).replace(' ', '&nbsp;')}&nbsp;to ${D.time(s.e).replace(' ', '&nbsp;')}<button type="button" class="x" data-a="dropshift" data-id="${s.id}" aria-label="Remove ${esc(m.name)}'s shift on ${D.day(x)}">${icon('close', 14)}</button></span>`).join('')}</td>`;
      }).join('');
      return `<tr data-row="${m.id}"><th scope="row">${esc(m.name)}</th>${tds}<td>${t ? span(t) : '0 h'}</td></tr>`;
    })
    .join('')}</tbody></table></div>
  <p class="muted">Hours leave out the unpaid breaks.</p>
  ${asks.length ? `<section class="card" data-sec="off"><h2>Time off</h2><ul class="cards">${asks.map(o => `<li><p><b>${esc(staff(o.staff).name)}</b>: ${o.from === o.to ? D.day(o.from) : `${D.day(o.from)} to ${D.day(o.to)}`}${o.note ? ` <span class="muted">"${esc(o.note)}"</span>` : ''}</p>${o.state === 'asked' ? `<div class="acts">${btn('Approve', 'decide', { id: o.id, yes: 1 }, 'main')}${btn('Decline', 'decide', { id: o.id })}</div>` : `<p class="${o.state === 'yes' ? 'okt' : 'muted'}"><b>${o.state === 'yes' ? 'Approved' : 'Declined'}</b> by ${esc(o.decided)}</p>`}</li>`).join('')}</ul></section>` : ''}
  <section data-sec="ratio"><h2>Ratio check</h2>${all.length ? box('bad', `<p>${icon('alert')}<span><b>${n1(all.length, 'time')} this week to fix</b></span></p><ul class="plain">${all.map(p => `<li>${D.day(p.d)}, ${D.time(p.from)} to ${D.time(p.to)}. ${esc(p.text)}</li>`).join('')}</ul>`) : `<p class="okt"><b>No hour this week breaks a ratio with the shifts planned and the children's usual weeks.</b></p>`}
  <div class="tabs" role="group" aria-label="Day">${check.map(x => `<button type="button" class="tab" data-a="day" data-d="${x.d}" aria-pressed="${x.d === pickDay.d}">${DAYS[dow(x.d)].slice(0, 3)} ${du(x.d).getUTCDate()}${x.problems.length ? icon('alert', 15, 'needs fixing') : ''}</button>`).join('')}</div>
  <div class="tw"><table class="tb hours"><thead><tr><th scope="col">Room</th>${hours.map(h => `<th scope="col">${h}</th>`).join('')}</tr></thead><tbody>${pickDay.rows.map(r => `<tr><th scope="row">${esc(r.r.name)}</th>${cells(r.cells)}</tr>`).join('')}<tr class="sum"><th scope="row">Adults on the premises</th>${cells(pickDay.total.cells)}</tr>${pickDay.duty.map(r => `<tr><th scope="row">${r.name}</th>${cells(r.cells, true)}</tr>`).join('')}</tbody></table></div>
  <p class="muted">${P.scheduleNote}</p></section>
  <section class="card"><h2>Add a shift</h2>${form(
    d,
    'shift',
    {},
    x =>
      `<div class="cols">${x.select('who', 'Who', [['', 'Choose…'], ...list.map(m => [m.id, m.name])])}${x.select(
        'day',
        'Day',
        WEEK.map(w => {
          const y = addDays(wk, w - 1);
          return [y, D.day(y)];
        }),
        pickDay.d,
      )}${x.select('room', 'Room', [['', "No room (doesn't count toward a ratio)"], ...roomsOf(c).map(r => [r.id, r.name])])}${x.text('s', 'Starts', '09:00', { type: 'time' })}${x.text('e', 'Ends', '17:00', { type: 'time' })}${x.text('brk', 'Unpaid break, in minutes', '30', { mode: 'numeric' })}</div>`,
    'Add the shift',
  )}</section>`;
};
ACT.day = (d, o) => {
  d.ui.day = o.d;
};
ACT.dropshift = (d, o) => {
  A.dropShift(o.id, me(d));
  ok(d, 'The shift is removed. The ratio check below is up to date.');
};
ACT.decide = (d, o) => {
  const x = S.off.find(y => y.id === o.id);
  d.ui.week = monday(x.from);
  d.ui.day = x.from;
  A.decideOff(o.id, !!o.yes, me(d));
  const bad = o.yes && scheduleCheck(staff(x.staff).centre, monday(x.from)).find(y => y.d === x.from).problems.length;
  ok(d, o.yes ? (bad ? `Approved. ${D.day(x.from)} now has a gap: see the ratio check below.` : 'Approved.') : 'Declined.');
};
SEND.shift = (d, v) => {
  const s = toMins(v.s),
    e = toMins(v.e),
    brk = parseInt(v.brk || '0', 10);
  if (!v.who) return 'Choose who works the shift.';
  if (!(e > s)) return 'A shift ends after it starts.';
  if (!(brk >= 0 && brk < e - s)) return 'Enter the break in minutes.';
  if (S.shifts.some(x => x.staff === v.who && x.day === v.day && x.s < e && x.e > s)) return `${staff(v.who).name} already has a shift then.`;
  A.addShift({ staff: v.who, day: v.day, room: v.room || null, s, e, brk }, me(d));
  d.ui.day = v.day;
  ok(d, 'The shift is added.');
};
OFFICE.timesheets = d => {
  const to = addDays(monday(S.day), -1),
    from = addDays(to, -13);
  const rows = staffOf(d.centre)
    .filter(m => m.shift)
    .map(m => {
      let w = 0,
        s = 0,
        prob = 0;
      for (let x = from; x <= to; x = addDays(x, 1)) {
        if (!isOpen(x) || x < m.since) continue;
        const len = paidMins(m);
        s += len;
        if (m.id === P.forgot && x === addDays(from, 9)) {
          prob = 1;
          continue;
        }
        w += len - 4 + Math.round(wobble(m.id, x, 'ts') * 12);
      }
      const diff = w - s;
      return tr([
        esc(m.name),
        span(w),
        span(s),
        diff ? `${span(Math.abs(diff))} ${diff > 0 ? 'over' : 'under'}` : 'Even',
        prob ? `<b class="warnt">Clocked in on ${D.short(addDays(from, 9))} with no clock out</b>` : '',
      ]);
    });
  return `${back('Schedule', 'schedule')}<h1>Timesheets</h1>${pickCentre(d)}<h2>${D.day(from)} to ${D.day(to)}</h2>${table(['Staff member', 'Worked', 'Scheduled', 'Difference', 'To check'], rows, 'tight')}<p class="muted">From the time clock on the classroom tablets. In the app this downloads as a file for payroll.</p>`;
};

/* What an inspector would find missing, a part at a time. Each place's `found` lists the parts its province asks for. */
const FOUND = {
  incidents: c => ({
    title: 'Incident reports not signed',
    lines: S.inc
      .filter(i => kid(i.kid).centre === c && !i.signed && dayOf(i.at) < S.day)
      .map(i => `${link(esc(kid(i.kid).name), 'child', { id: i.kid })}, ${D.at(i.at)}`),
    good: 'Every incident report in the period is signed by the family.',
    foot: "A report from today isn't listed: families usually sign at pick-up.",
  }),
  staff: c => ({
    key: 'staff',
    title: 'Staff checks missing or expired',
    lines: staffOf(c)
      .filter(m => P.credStates(m).some(x => x.alert === 'over' || x.alert === 'missing'))
      .map(m => `${link(esc(m.name), 'staffer', { id: m.id })}: ${credAlerts(m).map(esc).join('; ')}`),
    good: "No staff member's credentials are missing or expired today.",
    foot: 'Credentials due soon are on the Staff page.',
  }),
  sleep: (c, rule = '') => ({
    title: 'Gaps in sleep checks',
    lines: S.gaps.filter(g => kid(g.kid).centre === c).map(g => `${link(esc(kid(g.kid).name), 'child', { id: g.kid })}, ${g.text}`),
    good: "No sleeping child went unchecked for longer than their room's interval.",
    foot: `Each room's interval is the one set now in Rooms, from the centre's sleep policy${rule}.`,
  }),
  left: c => ({
    title: 'Children never checked out',
    lines: S.left
      .filter(l => kid(l.kid).centre === c)
      .map(
        l =>
          `${link(esc(kid(l.kid).name), 'child', { id: l.kid })}, ${D.date(l.day)}: never checked out (last checked in to ${esc(room(kid(l.kid).room).name)} at ${D.time(l.in)}).`,
      ),
    good: 'Every child was checked out.',
    foot: 'Days before today only.',
  }),
};
OFFICE.inspection = d => {
  const c = d.centre,
    found = P.found(c),
    total = found.reduce((t, x) => t + x.lines.length, 0);
  return `<h1>Inspection</h1>${pickCentre(d)}<p class="lead">What an inspector would find missing in the centre's records. Each line links to the record to fix.</p><p class="count"><b>${total ? n1(total, 'thing') : 'Nothing'}</b> to look at, ${D.short(addDays(S.day, -30))} to ${D.short(S.day)}</p>
  ${found
    .map(
      x =>
        `<section class="card"><h2>${x.title} <span class="muted">(${x.lines.length})</span></h2>${x.lines.length ? `<ul class="plain">${x.lines.map(l => `<li>${l}</li>`).join('')}</ul>` : `<p class="okt">${icon('check', 16)}${x.good}</p>`}${x.foot ? `<p class="muted">${x.foot}</p>` : ''}</section>`,
    )
    .join('\n  ')}
  <section class="card"><h2>Room records</h2><p>One page with everything an inspector asks for about a room's day.</p><ul class="rows">${roomsOf(c)
    .map(r => `<li>${link(`${esc(r.name)}, today`, 'records', { id: r.id })}</li>`)
    .join('')}</ul></section>`;
};
OFFICE.records = d => {
  const r = room(d.route.id);
  if (!r) return gone('Inspection', 'inspection');
  const ks = allKids(r.centre).filter(k => k.room === r.id && S.att[k.id].st !== 'off'),
    t = m => (m == null ? '' : D.time(m));
  return `${back('Inspection', 'inspection')}<h1>${esc(r.name)}: ${D.dayYear(S.day)}</h1><p class="muted">Runs to ${D.time(S.now)}. In the app this is a PDF for a whole month.</p>
  <h2>Attendance</h2>${table(
    ['Child', 'In', 'Out', 'Released to'],
    ks.map(k => {
      const a = S.att[k.id];
      return tr([
        esc(k.name),
        a.spans?.length ? a.spans.map(s => t(s[0])).join('<br>') : a.st === 'absent' ? 'Absent' : '',
        (a.spans || []).map(s => t(s[1])).join('<br>'),
        esc(a.to || ''),
      ]);
    }),
  )}
  <h2>Daily reports, with sleep checks</h2>${
    ks.some(k => S.entries[k.id].length)
      ? ks
          .filter(k => S.entries[k.id].length)
          .map(k =>
            fold(
              d,
              'rec' + k.id,
              `${esc(k.name)} (${S.entries[k.id].length})`,
              `<ul class="plain">${S.entries[k.id].map(e => `<li><b>${D.time(e.t)}</b> ${esc(entryWords(e))}${e.checks?.length ? `<span class="sub">Checked ${e.checks.map(x => D.time(x.t)).join(', ')}</span>` : ''}</li>`).join('')}</ul>`,
            ),
          )
          .join('')
      : empty('Nothing yet today.')
  }
  <h2>Incidents and medication</h2><ul class="plain">${
    [
      ...S.inc
        .filter(i => ks.some(k => k.id === i.kid) && dayOf(i.at) === S.day)
        .map(i => `<li>${esc(kid(i.kid).name)}, ${D.time(minsOf(i.at))}: ${esc(i.what)} ${i.signed ? 'Signed.' : 'Not signed yet.'}</li>`),
      ...S.given
        .filter(g => ks.some(k => k.id === g.kid))
        .map(g => {
          const a = S.auths.find(x => x.id === g.auth);
          return `<li>${esc(kid(g.kid).name)}: ${esc(a.name)}, ${esc(a.amount)}, given at ${D.time(g.t)} by ${esc(g.by)}.</li>`;
        }),
    ].join('') || '<li class="muted">None today.</li>'
  }</ul>`;
};

OFFICE.tablets = d => {
  const list = staffOf(d.centre),
    st = m =>
      S.tries[m.id]?.until > S.now
        ? `<b class="badt">locked out until ${D.time(S.tries[m.id].until)}</b> ${btn('Clear it', 'clearlock', { id: m.id }, 'small')}`
        : m.pin
          ? 'PIN set'
          : '<span class="muted">no PIN</span>';
  return `<h1>Classroom tablets</h1>${pickCentre(d)}<p class="lead">Staff unlock a classroom tablet with their own PIN. Five wrong PINs lock that person out on that tablet for 15 minutes, or until you clear it here.</p>
  <section class="card"><h2>Registered tablets</h2><ul class="rows">${S.tabs
    .filter(t => t.centre === d.centre)
    .map(t => `<li><b>${icon('tablet', 18)}${esc(t.name)}</b><span class="muted">registered ${D.date(t.on)}</span></li>`)
    .join('')}</ul></section>
  <section class="card"><h2>Staff PINs</h2><p class="muted">Only staff with a PIN appear on their centre's tablets.</p><ul class="rows">${list.map(m => `<li><b>${esc(m.name)}</b><span>${st(m)}</span></li>`).join('')}</ul>
  ${form(
    d,
    'pin',
    {},
    x =>
      `<div class="cols">${x.select(
        'who',
        'Staff member',
        list.map(m => [m.id, m.name]),
        list[0]?.id,
      )}${x.text('pin', 'New PIN (4 to 6 digits)', '', { mode: 'numeric', max: 6 })}${x.text('again', 'The same PIN again', '', { mode: 'numeric', max: 6 })}</div>`,
    'Set PIN',
  )}</section>`;
};
ACT.clearlock = (d, o) => {
  delete S.tries[o.id];
  ok(d, `${staff(o.id).name} can try again now.`);
};
SEND.pin = (d, v) => {
  if (!/^\d{4,6}$/.test(v.pin)) return 'A PIN is 4 to 6 digits.';
  if (v.pin !== v.again) return "The two PINs aren't the same.";
  if (/^(\d)\1+$/.test(v.pin) || '0123456789'.includes(v.pin)) return 'That PIN is easy to guess. Choose another.';
  A.pin(v.who, v.pin, me(d));
  ok(d, `PIN set for ${staff(v.who).name}. It works on the classroom tablet now.`);
};

const monthsOf = wk => [...new Set([monthOf(wk), monthOf(addDays(wk, 4))])]; // a week can touch two months
OFFICE.menus = d => {
  const c = d.centre,
    wk = d.ui.week || monday(S.day),
    months = monthsOf(wk),
    bad = months.flatMap(m => menuConflicts(c, m));
  return `<h1>Menus</h1>${pickCentre(d)}${P.menuHint ? `<p>${P.menuHint}</p>` : ''}<h2>Week of ${D.dayYear(wk)}</h2>${weekNav(wk)}
  ${form(
    d,
    'menu',
    { c, wk },
    x =>
      `<div class="tw"><table class="tb menu"><thead><tr><th scope="col">Day</th>${MEALS.slice(0, 4)
        .map(m => `<th scope="col">${m}</th>`)
        .join('')}</tr></thead><tbody>${WEEK.map(w => {
        const y = addDays(wk, w - 1),
          ms = S.menus[c][y] || ['', '', '', '', ''];
        return `<tr><th scope="row">${D.day(y).replace(/^(\w{3})\w*, (\w{3})\w*/, '$1, $2')}</th>${!isOpen(y) ? '<td colspan="4" class="muted">The centre is closed.</td>' : [0, 1, 2, 3].map(i => `<td><textarea rows="2" name="m${w}${i}" aria-label="${MEALS[i]}, ${D.day(y)}" maxlength="120">${esc(x.v(`m${w}${i}`, ms[i]))}</textarea></td>`).join('')}</tr>`;
      }).join('')}</tbody></table></div>`,
    'Save the menu',
  )}
  <section class="card"><h2>Allergies: ${listOf(months.map(D.month))}</h2>${bad.length ? box('warn', `<p>${icon('alert')}<span><b>${n1(bad.length, 'possible conflict')} with children's allergies and dietary needs</b></span></p><ul class="plain">${bad.map(x => `<li><b>${D.day(x.d)}</b>, ${x.meal.toLowerCase()}: ${esc(x.text)}. ${link(esc(x.k.name), 'child', { id: x.k.id })}: ${esc(x.h.what.toLowerCase())}${x.h.severe ? ' (severe)' : ''}.</li>`).join('')}</ul>`) : `<p class="okt">${icon('check', 16)}No meal's words match a child's allergy or dietary need.</p>`}<p class="muted">Alaga matches the words of each meal. It can't see ingredients, so check labels and recipes as well.</p></section>
  <section class="card"><h2>Families</h2>${months.map(ym => (S.menuPub[c][ym] ? `<p class="okt">${icon('check', 16)}${D.month(ym)}'s menu is published. Families see every change you save.</p>` : `<p>Families don't see ${D.month(ym)}'s menu until it is published.</p>${btn(`Publish ${D.month(ym)} to families`, 'pubmenu', { c, ym }, 'main')}`)).join('')}</section>`;
};
ACT.pubmenu = (d, o) => {
  A.publishMenu(o.c, o.ym, me(d));
  ok(d, `${D.month(o.ym)}'s menu is published.`);
};
SEND.menu = (d, v, o) => {
  const days = {};
  for (const w of WEEK) days[addDays(o.wk, w - 1)] = [...[0, 1, 2, 3].map(i => (v[`m${w}${i}`] || '').trim()), ''];
  A.menu(o.c, days, me(d));
  const bad = monthsOf(o.wk)
    .flatMap(m => menuConflicts(o.c, m))
    .filter(x => days[x.d]);
  ok(d, bad.length ? `Saved. ${n1(bad.length, 'possible conflict')} with allergies this week: see below.` : 'The menu is saved.');
};

OFFICE.reports = d => {
  const c = d.centre,
    ks = allKids(c).filter(k => S.att[k.id].spans?.length),
    some = ks.filter(k => S.entries[k.id].length && !S.sent[k.id]).length;
  return `<h1>Daily reports</h1>${pickCentre(d)}<section class="card"><h2>Send time</h2><p>${S.sendAt[c] == null ? 'No send time is set: reports go only when someone sends them here.' : `Reports go to families at ${D.time(S.sendAt[c])} each day.`}</p>${form(d, 'sendat', { c }, x => x.text('at', "Send each day's reports at", S.sendAt[c] == null ? '17:30' : hhmm(S.sendAt[c]), { type: 'time' }), 'Save the send time', S.sendAt[c] == null ? '' : btn('Send only by hand', 'byhand', { c }))}<p class="muted">Guardians already see each entry on the child's page as soon as it's saved.</p></section>
  <h2>Today, ${D.day(S.day)}</h2>${some ? btn(`Send today's reports now (${some})`, 'sendall', { c }, 'main') : ''}
  ${
    ks.length
      ? table(
          ['Child', 'Entries', 'Sent', 'Family email', ''],
          ks.map(k => {
            const s = S.sent[k.id],
              n = S.entries[k.id].length;
            return tr([
              link(esc(k.name), 'child', { id: k.id }),
              n,
              s ? `${D.time(s.at)}${s.auto ? ', scheduled' : ''}` : n ? 'Not sent' : 'Nothing to send yet',
              mother(k).email ? '1 guardian' : 'None on file',
              n ? btn(s ? 'Send again' : 'Send', 'send1', { c, k: k.id }, 'small') : '',
            ]);
          }),
        )
      : empty('Nobody has been checked in yet today.')
  }`;
};
ACT.byhand = (d, o) => {
  A.setSend(o.c, null, me(d));
  ok(d, 'Reports now go only when you send them.');
};
ACT.sendall = (d, o) => {
  const n = A.sendReports(o.c, null, false, me(d));
  ok(d, `Sent for ${n1(n, 'child', 'children')}.`);
};
ACT.send1 = (d, o) => {
  A.sendReports(o.c, o.k, false, me(d));
  ok(d, `${kid(o.k).name}'s report is sent.`);
};
SEND.sendat = (d, v, o) => {
  const t = toMins(v.at);
  if (!(t >= 0)) return 'Enter a time.';
  A.setSend(o.c, t, me(d));
  ok(d, `Send time saved: ${D.time(t)}.`);
};

OFFICE.announcements = d => {
  const c = d.centre,
    list = S.ann.filter(a => a.centre === c);
  return `<h1>Announcements</h1>${pickCentre(d)}<section class="card"><h2>Write an announcement</h2>${form(
    d,
    'announce',
    { c },
    x =>
      `${x.select('to', 'To', [['all', `Every family at ${S.centres[c].name}`], ...roomsOf(c).map(r => [r.id, `The families in ${r.name}`])], 'all')}${x.text('title', 'Title')}${x.area('text', 'Announcement')}${x.radios(
        'when',
        'When',
        [
          ['now', 'Now'],
          ['set', 'At a set time today'],
        ],
        'now',
        { live: 1 },
      )}${x.v('when', 'now') === 'set' ? x.text('at', 'Time', hhmm(Math.min(1065, Math.ceil((S.now + 15) / 15) * 15)), { type: 'time' }) : ''}`,
    'Send the announcement',
  )}<p class="muted">Families see it on their pages for 30 days, and each guardian with an email address gets it by email. Guardians who may not pick a child up don't.</p></section>
  <h2>Sent and scheduled</h2>${list.length ? `<ul class="cards">${list.map(a => `<li class="card"><p><b>${esc(a.title)}</b></p><p class="muted">${a.wait != null ? `Goes to ${a.to === 'all' ? 'every family' : `the families in ${esc(room(a.to).name)}`} at ${D.time(a.wait)} today` : `Sent to ${a.to === 'all' ? 'every family' : `the families in ${esc(room(a.to).name)}`} on ${D.day(dayOf(a.at))} at ${D.time(minsOf(a.at))} by ${esc(a.by)}, with ${n1(a.emails, 'email')}`}.</p><p>${nl(a.text)}</p></li>`).join('')}</ul>` : empty('No announcements yet.')}`;
};
SEND.announce = (d, v, o) => {
  if (!v.title.trim() || !v.text.trim()) return 'Write a title and the announcement.';
  let wait = null;
  if (v.when === 'set') {
    wait = toMins(v.at);
    if (!(wait > S.now && wait < CLOSES)) return 'Choose a time later today, before the centre closes.';
  }
  const a = A.announce({ centre: o.c, to: v.to, title: v.title.trim(), text: v.text.trim(), wait }, me(d));
  ok(d, wait == null ? `Sent, with ${n1(a.emails, 'email')}.` : `It goes out at ${D.time(wait)}.`);
};

OFFICE.enrollment = d => {
  const c = d.centre,
    groups = waitGroups(c),
    forms = S.forms.filter(f => S.wait.find(w => w.id === f.wait).centre === c),
    closed = S.wait.filter(w => w.centre === c && w.closed && !S.forms.some(f => f.wait === w.id));
  return `<h1>Enrollment</h1>${pickCentre(d)}<section class="card"><h2>Inquiry form</h2><p>Families ask about a place at ${esc(S.centres[c].name)} with a link to this form, without signing in, and go on the waitlist. Put the link on your website or send it to them.</p>${c === P.main ? `<p>${btn(`Open the form as a new family${icon('arrow', 16)}`, 'persona', { p: 'family', page: 'inquiry' })}</p>` : ''}</section>
  <h2>Waitlist</h2>${groups.length ? `<p class="muted">Each child waits in the age group they'll be in on the day they'd start. Children you give a priority go first, then everyone by when they asked.</p>${groups.map(g => `<h3 class="group">${g.title} <span class="muted">(${g.list.length} waiting)</span></h3><ol class="cards">${g.list.map((w, i) => waitCard(d, w, i + 1)).join('')}</ol>`).join('')}` : empty('No one is waiting.')}
  ${
    forms.length
      ? `<h2>Places accepted</h2><ul class="cards">${forms
          .map(f => {
            const w = S.wait.find(x => x.id === f.wait);
            return `<li class="card"><p><b>${esc(w.first)} ${esc(w.last)}</b></p>${dl([
              ['Place', `${esc(room(f.room).name)}, from ${D.date(f.start)}`],
              [
                'Enrollment forms',
                f.signed
                  ? `<b class="okt">Signed by ${esc(f.signed.name)} on ${D.at(f.signed.at)}</b>`
                  : `Waiting for ${esc(w.parent)} to fill them in and sign`,
              ],
              [
                'First day',
                `${esc(w.first)} is added to ${esc(room(f.room).name)} on the first day, ${f.signed ? 'with the people on the forms' : 'once the forms are signed'}`,
              ],
            ])}</li>`;
          })
          .join('')}</ul>`
      : ''
  }
  ${closed.length ? `<h2>Off the waitlist</h2><ul class="cards">${closed.map(w => `<li class="card"><p><b>${esc(w.first)} ${esc(w.last)}</b></p><p class="muted">${esc(w.closed.why)}. ${D.date(dayOf(w.closed.at))}, by ${esc(w.closed.by)}.</p>${btn('Put back on the waitlist', 'reopen', { id: w.id }, 'small')}</li>`).join('')}</ul>` : ''}
  <section class="card"><h2>Waitlist policy</h2><p class="muted">${P.policyHint || ''}Families see this text on the inquiry form and on their waitlist link.</p>${form(d, 'policy', { c }, x => x.area('text', 'Policy', S.policy[c] || '', 5), 'Save the policy')}</section>`;
};
function waitCard(d, w, n) {
  const o = latestOffer(w),
    offering = d.ui.offering === w.id,
    closing = d.ui.closing === w.id,
    start = w.want > S.day ? (isOpen(w.want) ? w.want : openDay(w.want, 1)) : openDay(S.day, 1),
    m = ageMonths(w.dob, start),
    fit = roomsOf(w.centre).find(r => r.group === P.groupOf(w, m));
  return `<li class="card ${w.mine ? 'mineb' : ''}"><h4><span class="nth">${n}.</span> ${esc(w.first)} ${esc(w.last)} ${w.priority !== 'None' ? chip(esc(w.priority), 'ok') : ''}</h4>${dl([['Born', D.date(w.dob)], ['Wants to start', `${D.date(w.want)}, ${daysWords(w.days)}`], ['Parent', `${esc(w.parent)}<br><span class="muted">${esc(w.email)}${w.phone ? `, ${esc(w.phone)}` : ''}</span>`], w.notes && ['Notes', esc(w.notes)], ['Received', D.at(w.at)]])}
  ${o ? `<p class="offer">Offered ${esc(room(o.room).name)} from ${D.date(o.start)}, answer by ${D.date(o.answer)}: <b>${{ open: 'waiting for an answer', accepted: 'accepted', declined: 'declined', left: 'declined', withdrawn: 'withdrawn' }[o.state]}</b></p>` : ''}
  ${
    offering
      ? `<div class="inset"><h4>Offer ${esc(w.first)} ${esc(w.last)} a place</h4>${form(
          d,
          'offer',
          { id: w.id },
          x =>
            `<div class="cols">${x.select('room', 'Room', [['', 'Choose a room'], ...roomsOf(w.centre).map(r => [r.id, `${r.name} (${P.groups[r.group].name.toLowerCase()}, ${taken(r.id)} of ${r.cap} places taken)`])], fit?.id || '')}${x.text('start', 'First day', start, { type: 'date' })}${x.text('answer', 'The family answers by', openDay(addDays(S.day, 6), 1), { type: 'date' })}</div>${x.checks(
              'days',
              'Days',
              WEEK.map(q => [String(q), DAYS[q]]),
              w.days.map(String),
            )}`,
          'Send the offer',
          btn('Cancel', 'offering', {}),
        )}</div>`
      : ''
  }
  ${closing ? `<div class="inset">${form(d, 'closewait', { id: w.id }, x => x.select('why', `Why is ${esc(w.first)} coming off the waitlist?`, ['The family no longer needs care', 'The family took a place elsewhere', "The centre couldn't reach the family"], 'The family no longer needs care'), 'Take off the waitlist', btn('Keep waiting', 'closing', {}))}</div>` : ''}
  <div class="acts">${o?.state === 'open' ? btn('Withdraw the offer', 'withdraw', { id: o.id }) : offering ? '' : btn('Offer a place…', 'offering', { id: w.id }, 'main')}${closing ? '' : btn('Take off the waitlist…', 'closing', { id: w.id })}<label class="f inline"><span class="fl">Priority</span><select data-ch="priority" data-id="${w.id}">${['None', 'Sibling at the centre', "Staff member's child", 'Other, as the policy says'].map(p => `<option${p === w.priority ? ' selected' : ''}>${esc(p)}</option>`).join('')}</select></label></div></li>`;
}
ACT.offering = (d, o) => {
  d.ui.offering = o.id || null;
  d.ui.closing = null;
  d.note = null;
};
ACT.closing = (d, o) => {
  d.ui.closing = o.id || null;
  d.ui.offering = null;
  d.note = null;
};
ACT.priority = (d, o) => {
  const w = S.wait.find(x => x.id === o.id);
  w.priority = o.value;
  audit(me(d), `Waitlist priority changed: ${w.first} ${w.last}`, [o.value]);
};
ACT.withdraw = (d, o) => {
  A.withdraw(o.id, me(d));
  ok(d, 'The offer is withdrawn.');
};
ACT.reopen = (d, o) => {
  A.reopenWait(o.id, me(d));
  ok(d, 'Back on the waitlist.');
};
SEND.offer = (d, v, o) => {
  const w = S.wait.find(x => x.id === o.id),
    r = room(v.room);
  if (!r) return 'Choose a room.';
  if (!v.start || v.start <= S.day) return 'Choose a first day after today.';
  if (!v.answer || v.answer < S.day) return 'Choose the day the family answers by.';
  if (!(v.days || []).length) return 'Tick at least one day.';
  const m = ageMonths(w.dob, v.start),
    g = P.groups[r.group];
  if (m < g.from || m >= g.to)
    return `${w.first} will be ${ageText(w.dob, v.start)} on that day, and ${r.name} is for ${g.who || g.name.toLowerCase()}. Choose another room or day.`;
  if (taken(r.id) >= r.cap) return `${r.name} is full.`;
  A.offer(o.id, { room: r.id, start: v.start, answer: v.answer, days: v.days.map(Number) }, me(d));
  d.ui.offering = null;
  ok(d, `The offer is sent to ${w.email}.`);
};
SEND.closewait = (d, v, o) => {
  A.closeWait(o.id, v.why, me(d));
  d.ui.closing = null;
  ok(d, 'Taken off the waitlist.');
};
SEND.policy = (d, v, o) => {
  A.policy(o.c, v.text.trim(), me(d));
  ok(d, 'The policy is saved. Families see it now.');
};

OFFICE.documents = d => {
  const c = d.centre,
    list = S.docs.filter(x => x.centre === c);
  return `<h1>Documents</h1>${pickCentre(d)}<p class="lead">Families are asked to read each document and sign that they did. ${P.newVersion}</p>
  ${fold(
    d,
    'pub',
    'Publish a document',
    form(
      d,
      'publish',
      { c },
      x =>
        `<div class="cols">${x.select('kind', 'Document', P.documents, 'Parent handbook')}${x.text('title', 'Title', `Parent handbook ${+S.day.slice(0, 4) + 1}, revised`)}</div>${x.text('what', 'What changed (optional, shown to families)', '')}<p class="file">${icon('note', 18)}A sample PDF is attached for this demo.</p>`,
      'Publish to families',
    ),
  )}
  ${
    list.length
      ? list
          .map(x => {
            const ks = allKids(c),
              n = ks.filter(k => x.signed[k.id]).length;
            return `<section class="card"><h2>${x.title.startsWith(x.kind) ? '' : `${esc(x.kind)}: `}${esc(x.title)}</h2><p class="muted">Version ${x.ver}, published ${D.date(dayOf(x.at))} by ${esc(x.by)}.${x.what ? ` What changed: ${esc(x.what)}` : ''}</p><p><b>${n} of ${ks.length} families have signed.</b></p><span class="bar wide"><i style="width:${(n / ks.length) * 100}%"></i></span>${fold(
              d,
              'signed' + x.id,
              'Who has signed',
              table(
                ['Child', 'Room', 'Signed'],
                [...ks]
                  .sort((a, b) => !!x.signed[a.id] - !!x.signed[b.id] || a.name.localeCompare(b.name))
                  .map(k =>
                    tr([
                      esc(k.name),
                      esc(room(k.room).name),
                      x.signed[k.id] ? `${esc(x.signed[k.id].name)}, ${D.brief(x.signed[k.id].at)}` : `<b class="warnt">Not signed</b>: ${esc(mother(k).name)}`,
                    ]),
                  ),
              ),
              true,
            )}</section>`;
          })
          .join('')
      : empty(`${esc(S.centres[c].name)} hasn't published any documents yet.`)
  }`;
};
SEND.publish = (d, v, o) => {
  if (!v.title.trim()) return 'Give the document a title.';
  const x = A.publishDoc({ centre: o.c, kind: v.kind, title: v.title.trim(), what: v.what.trim() }, me(d));
  d.open.pub = false;
  ok(d, `${x.title} is published. Families are asked to sign.`);
};

OFFICE.people = d => {
  const names = P.people[d.p].at.map(c => S.centres[c].name),
    list = S.people.filter(u => d.p === 'owner' || names.some(n => u.where.includes(n)) || u.role === 'Owner'),
    roles = d.p === 'owner' ? ['Educator', 'Parent', 'Director', 'Billing admin', 'Regional manager', 'Owner'] : ['Educator', 'Parent', 'Director'];
  return `<h1>People</h1><section class="card"><h2>Invite someone</h2><p class="muted">They get an email with a link to choose a password. The link works for 7 days.</p>${form(d, 'invite', {}, x => `<div class="cols">${x.text('name', 'Name')}${x.text('email', 'Email', '', { type: 'email' })}${x.select('role', 'Role', roles, 'Educator')}${x.select('where', 'Centre', names, names[0])}</div>`, 'Send invitation')}</section>
  <h2>Everyone with a role here</h2>${table(
    ['Name', 'Email', 'Role', 'Centre', 'Status'],
    [...list]
      .sort((a, b) => a.name.localeCompare(b.name))
      .map(u => tr([esc(u.name), mailText(u.email), u.role, esc(u.where), u.status === 'Active' ? 'Active' : chip('Invited', 'warn')])),
    'wide',
  )}`;
};
SEND.invite = (d, v) => {
  if (!v.name.trim()) return 'Enter their name.';
  if (!/^\S+@\S+\.\S+$/.test(v.email.trim())) return 'Enter an email address, such as name@example.com.';
  if (S.people.some(u => u.email.toLowerCase() === v.email.trim().toLowerCase())) return 'That email address already has a role here.';
  A.invite(
    { name: v.name.trim(), email: v.email.trim(), role: v.role, where: ['Owner', 'Billing admin'].includes(v.role) ? 'Whole organisation' : v.where },
    me(d),
  );
  ok(d, `Invited ${v.name.trim()}. This is a demo, so no email is really sent.`);
};
OFFICE.organisation = d =>
  `<h1>Organisation</h1><section class="card"><h2>Name</h2><p class="count"><b>${esc(P.org)}</b></p></section><h2>Centres</h2><ul class="cards">${centresOf(d)
    .map(
      c =>
        `<li class="card"><p><b>${esc(c.name)}</b></p>${dl([
          ['Province', `${P.name}. It sets the centre's rules, such as its age groups and ratios`],
          ['Hours', `${D.time(OPENS)} to ${D.time(CLOSES)}, ${P.zone}${P.hoursHint ? `. ${P.hoursHint}` : ''}`],
          ['Address', esc(c.address)],
          [
            'Rooms',
            roomsOf(c.id)
              .map(r => esc(r.name))
              .join(', '),
          ],
        ])}${fold(
          d,
          'ren' + c.id,
          'Rename',
          form(d, 'rename', { c: c.id }, x => x.text('name', 'Centre name', c.name), 'Save name'),
        )}</li>`,
    )
    .join('')}</ul>`;
SEND.rename = (d, v, o) => {
  if (!v.name.trim()) return 'Enter a name.';
  A.rename(o.c, v.name.trim(), me(d));
  d.open['ren' + o.c] = false;
  ok(d, 'The name is saved.');
};
OFFICE.audit = d => {
  const mine = P.people[d.p].at,
    list = S.audit.filter(a => mine.includes(a.centre)),
    n = d.ui.audit || 25;
  return `<h1>Audit log</h1><p class="lead">Every change to your organisation's records, with who made it and when. It can't be edited.</p>${table(
    ['When', 'Who', 'What'],
    list.slice(0, n).map(a => tr([D.at(a.at), esc(a.who), `<b>${esc(a.what)}</b>${a.lines.map(l => `<span class="sub">${esc(l)}</span>`).join('')}`])),
    'log',
  )}${list.length > n ? btn('Show more', 'moreaudit') : ''}`;
};
ACT.moreaudit = d => {
  d.ui.audit = (d.ui.audit || 25) + 25;
};

/* The office pages, part 3: billing. The owner, the director and the billing admin see these. */
const BPAGES = [
  ['invoices', 'Invoices'],
  ['payments', 'Payments'],
  ['childfees', "Children's fees"],
  ['charges', 'One-time charges'],
  ['prices', 'Price list'],
  ['claim', 'Monthly claim'],
];
const bnav = (d, here) =>
  `${back('Billing', 'billing')}<nav class="subnav" aria-label="Billing pages">${BPAGES.map(([k, t]) => `<button type="button" class="nv" data-a="go" data-page="${k}"${k === here ? ' aria-current="page"' : ''}>${t}</button>`).join('')}</nav>`;
const owing = c =>
  allKids(c)
    .map(k => ({ k, owe: owedBy(k.id) }))
    .filter(x => Math.abs(x.owe) > 0.004);
OFFICE.billing = d => {
  if (!P.billing) return "<h1>Billing</h1><p>Alaga doesn't make invoices for centres in Ontario yet.</p>";
  const c = d.centre,
    nm = nextMonth(),
    send = toSend(c, nm),
    ready = send.filter(x => x.lines),
    owed = owing(c).filter(x => x.owe > 0),
    t = owed.reduce((a, x) => a + x.owe, 0),
    lm = lastMonth(),
    cl = S.claims[c][lm];
  const rows = [
    [
      'invoices',
      'Invoices',
      "Make each family's invoice for the month, and send it.",
      ready.length ? `${n1(ready.length, 'invoice')} to send for ${D.month(nm)}` : `${D.month(nm)} is sent`,
    ],
    [
      'payments',
      'Payments',
      'What families paid, and what they still owe.',
      t ? `${money(t)} overdue from ${n1(owed.length, 'family', 'families')}` : 'Nothing overdue',
    ],
    ['childfees', "Children's fees", 'What each family pays this month, and who pays.', ''],
    ['charges', 'One-time charges', 'A field trip, a late pick-up, or an amount to give back.', ''],
    ['prices', 'Price list', 'What a month of care costs, and the optional services.', ''],
    [
      'claim',
      'Monthly claim for Alberta',
      "The hours and wages to type into the province's portal.",
      cl ? `${D.month(lm)} was sent on ${D.date(cl.on)}` : `${D.month(lm)} to send by ${D.date(claimDue(lm))}`,
    ],
  ];
  return `<h1>Billing</h1>${pickCentre(d)}<ul class="cards two">${rows.map(([k, title, text, state]) => `<li class="card"><p>${link(`<b>${title}</b>`, k)}</p><p>${text}</p>${state ? `<p class="${/overdue|to send/.test(state) ? 'warnt' : 'okt'}"><b>${state}</b></p>` : ''}</li>`).join('')}</ul>${d.p === 'billing' ? '<p class="muted">A billing admin sees invoices, payments and prices. Children\'s profiles, photos, messages and health notes stay out of reach.</p>' : ''}`;
};
const lineRows = lines => lines.map(l => `<li><span>${esc(l.text)}</span><b>${money(l.amt)}</b></li>`).join('');
const months = () => {
  const out = [];
  for (let i = 1; i >= -2; i--) out.push(monthOf(addMonths(monthOf(S.day) + '-01', i)));
  return out;
};
const pickMonth = (d, dflt) =>
  `<label class="f inline"><span class="fl">Month</span><select data-ch="bmonth">${months()
    .map(m => `<option value="${m}"${m === (d.ui.bm || dflt) ? ' selected' : ''}>${D.month(m)}</option>`)
    .join('')}</select></label>`;
ACT.bmonth = (d, o) => {
  d.ui.bm = o.value;
  d.note = null;
};
OFFICE.invoices = d => {
  const c = d.centre,
    ym = d.ui.bm || nextMonth(),
    list = toSend(c, ym),
    ready = list.filter(x => x.lines),
    stuck = list.filter(x => !x.lines),
    sent = S.inv.filter(v => v.centre === c && v.month === ym).sort((a, b) => b.no - a.no),
    t = ready.reduce((a, x) => a + x.total, 0),
    paper = ready.filter(x => !x.payer.email).length;
  return `${bnav(d, 'invoices')}<h1>Invoices</h1>${pickCentre(d)}${pickMonth(d, nextMonth())}
  ${stuck.length ? box('warn', `<p>${icon('alert')}<span><b>${n1(stuck.length, 'child', 'children')} can't be billed yet</b></span></p><ul class="plain">${stuck.map(x => `<li>${esc(x.k.name)}: the price list has several fees for out-of-school care. ${link('Choose theirs', 'childfees')}</li>`).join('')}</ul>`) : ''}
  ${
    ready.length
      ? `<section class="card"><h2>To send</h2><p><b>${n1(ready.length, 'invoice')}, ${money(t)} in all.</b>${paper ? ` ${paper} ${paper === 1 ? 'goes to someone' : 'go to people'} with no email on file, so you print ${paper === 1 ? 'it' : 'them'}.` : ''}</p>${form(d, 'sendinv', { c, ym }, x => x.text('due', 'Pay by', ym + '-01' > S.day ? ym + '-01' : addDays(S.day, 7), { type: 'date' }), `Send all ${ready.length}`)}</section>
  <ul class="cards two bills">${ready.map(x => `<li class="card"><div class="bhead"><div><b>${esc(x.payer.name)}</b><span class="muted">${x.payer.email ? mailText(x.payer.email) : 'No email on file: print it once it is sent'}</span></div><b class="amt">${money(x.total)}</b></div><p>${esc(x.k.name)}</p><ul class="lines2">${lineRows(x.lines)}</ul>${btn('Send', 'send1inv', { k: x.k.id, c, ym }, 'small')}</li>`).join('')}</ul>`
      : ''
  }
  ${
    sent.length
      ? `<h2>Sent for ${D.month(ym)}</h2>${table(
          ['Invoice', 'Who pays', 'For', 'Amount', 'State', ''],
          sent.map(v =>
            tr([
              `No. ${v.no}`,
              esc(v.payer),
              esc(kid(v.kid).name),
              money(v.total),
              `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`,
              link('Open', 'invoice', { id: v.id }),
            ]),
          ),
          'wide',
        )}`
      : ready.length
        ? ''
        : empty(`No invoices for ${D.month(ym)}.`)
  }
  <section class="card"><h2>How families pay</h2><p class="muted">Every invoice you send from now on says this below the total.</p>${form(d, 'paytext', { c }, x => x.area('text', 'What it says', S.payText[c], 4), 'Save')}</section>`;
};
SEND.sendinv = (d, v, o) => {
  if (!v.due || v.due < S.day) return 'Choose a day to pay by, from today on.';
  const ids = toSend(o.c, o.ym)
      .filter(x => x.lines)
      .map(x => x.k.id),
    r = A.sendInvoices(o.c, o.ym, ids, v.due, me(d));
  ok(d, `${n1(r.n, 'invoice')} sent, with ${n1(r.emails, 'email')}.${r.n > r.emails ? ` Print the other ${r.n - r.emails} below.` : ''}`);
  d.top = 1;
};
ACT.send1inv = (d, o) => {
  const due = o.ym + '-01' > S.day ? o.ym + '-01' : addDays(S.day, 7),
    k = kid(o.k);
  A.sendInvoices(o.c, o.ym, [o.k], due, me(d));
  ok(d, `${mother(k).name}'s invoice is sent, to pay by ${D.date(due)}.`);
};
SEND.paytext = (d, v, o) => {
  S.payText[o.c] = v.text.trim();
  audit(me(d), 'How families pay: text changed', [], o.c);
  ok(d, 'Saved.');
};
const invoiceSheet = v =>
  `<div class="paper"><h1>Invoice ${v.no}</h1>${dl([
    ['Centre', esc(S.centres[v.centre].name)],
    ['Month', D.month(v.month)],
    ['Date', D.date(dayOf(v.at))],
    ['To pay by', D.date(v.due)],
    ['Payment', `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`],
  ])}<p><b>${esc(kid(v.kid).name)}</b></p><ul class="lines2">${lineRows(v.lines)}<li class="total"><span>To pay</span><b>${money(v.total)}</b></li></ul><p class="muted">${nl(S.payText[v.centre])}</p></div>`;
OFFICE.invoice = d => {
  const v = S.inv.find(x => x.id === d.route.id);
  return v
    ? `${back('Invoices', 'invoices')}<p class="muted">For ${esc(v.payer)}. ${v.emailed ? 'Sent by email.' : 'No email on file: print it.'}</p>${invoiceSheet(v)}`
    : gone('Invoices', 'invoices');
};
OFFICE.payments = d => {
  const c = d.centre,
    list = owing(c),
    owe = list.filter(x => x.owe > 0).sort((a, b) => b.owe - a.owe),
    ahead = list.filter(x => x.owe < 0),
    t = owe.reduce((a, x) => a + x.owe, 0),
    late = owe.reduce(
      (a, x) =>
        a +
        S.inv.filter(v => v.kid === x.k.id && v.due <= S.day).reduce((q, v) => q + v.total, 0) -
        S.pays.filter(p => p.kid === x.k.id).reduce((q, p) => q + p.amount, 0),
      0,
    ),
    n = d.ui.pays || 12;
  const recent = S.pays
    .map((p, i) => [p, i])
    .filter(([p]) => p.centre === c)
    .sort((a, b) => (a[0].day < b[0].day ? 1 : a[0].day > b[0].day ? -1 : b[1] - a[1]))
    .map(x => x[0]);
  return `${bnav(d, 'payments')}<h1>Payments</h1>${pickCentre(d)}
  <section class="card"><h2>Record a payment</h2>${form(
    d,
    'pay',
    { c },
    x =>
      `<div class="cols">${x.select(
        'kid',
        'Who paid',
        [
          ['', 'Choose'],
          ...allKids(c)
            .map(k => [k.id, `${mother(k).name} (${k.name})`])
            .sort((a, b) => a[1].localeCompare(b[1])),
        ],
        owe[0]?.k.id || '',
      )}${x.text('amount', 'Dollars', owe[0] ? owe[0].owe.toFixed(2) : '', { mode: 'decimal' })}${x.text('day', 'Day', S.day, { type: 'date' })}${x.select('how', 'How', ['E-transfer', 'Cheque', 'Cash', 'Direct deposit', 'Debit or credit card', 'Another way'], 'E-transfer')}${x.text('ref', "Reference (optional, such as a cheque's number)", '')}</div>`,
    'Record it',
  )}</section>
  <h2>What is owed</h2><p><b class="${t ? 'warnt' : 'okt'}">${t ? `${n1(owe.length, 'person owes', 'people owe')} ${money(t)} in all${late > 0.004 ? `, ${money(late)} of it overdue` : ''}.` : 'Nobody owes anything.'}</b></p>
  ${
    owe.length
      ? table(
          ['Who pays', 'For', 'Owes'],
          owe.map(x => tr([esc(mother(x.k).name), esc(x.k.name), `<b>${money(x.owe)}</b>`])),
        )
      : ''
  }${ahead.length ? `<p class="muted">Paid ahead: ${ahead.map(x => `${esc(mother(x.k).name)}, ${money(-x.owe)}`).join('; ')}. It comes off the next invoice.</p>` : ''}
  <h2>Recorded last</h2>${table(
    ['Day', 'Amount', 'Who paid', 'How', 'Recorded by', ''],
    recent
      .slice(0, n)
      .map(p =>
        tr([
          D.shortYear(p.day),
          `<b>${money(p.amount)}</b>`,
          esc(p.payer),
          `${p.how}${p.ref ? `<span class="sub">${esc(p.ref)}</span>` : ''}`,
          esc(p.by),
          btn('Remove', 'unpay', { id: p.id }, 'small'),
        ]),
      ),
    'wide',
  )}${recent.length > n ? btn('Show more', 'morepays') : ''}`;
};
ACT.morepays = d => {
  d.ui.pays = (d.ui.pays || 12) + 25;
};
ACT.unpay = (d, o) => {
  A.unpay(o.id, me(d));
  ok(d, 'The payment is removed. The audit log keeps that it was here.');
};
SEND.pay = (d, v, o) => {
  const n = num(v.amount),
    k = kid(v.kid);
  if (!k) return 'Choose who paid.';
  if (!(n > 0)) return 'Enter the amount in dollars.';
  if (!v.day || v.day > S.day) return "Enter the day it was paid. It can't be later than today.";
  A.pay({ centre: o.c, kid: k.id, payer: mother(k).name, amount: n, day: v.day, how: v.how, ref: v.ref.trim() }, me(d));
  const left = owedBy(k.id);
  ok(d, `${money(n)} from ${mother(k).name} is recorded. ${left > 0.004 ? `They still owe ${money(left)}.` : 'They owe nothing now.'}`);
};
OFFICE.childfees = d => {
  const c = d.centre,
    ym = d.ui.bm || nextMonth(),
    ks = allKids(c);
  let t = 0;
  const rows = ks.map(k => {
    const lines = feeLines(S, k, ym),
      b = S.bill[k.id],
      osc = room(k.room).group === 'osc',
      sum = lines?.reduce((a, l) => a + l.amt, 0) || 0;
    t += sum;
    return tr([
      `${esc(k.name)}<span class="sub">${esc(mother(k).name)} pays</span>`,
      osc ? 'Out-of-school care' : `Daycare<span class="sub">${usualHours(k).toFixed(0)} h a month</span>`,
      lines
        ? lines.map(l => `<span class="sub">${esc(l.text)}: ${money(l.amt)}</span>`).join('') +
          (b.custom ? `<span class="sub">${esc(b.custom.why)}</span>` : '')
        : `<span class="acts">${btn('After school', 'fee', { k: k.id, f: 'after' }, 'small')}${btn('Before and after school', 'fee', { k: k.id, f: 'before' }, 'small')}</span>`,
      lines ? `<b>${money(sum)}</b>` : '–',
      `<label class="ck"><input type="checkbox" data-ch="lunch" data-k="${k.id}"${b.lunch ? ' checked' : ''}><span>Hot lunch</span></label>`,
    ]);
  });
  return `${bnav(d, 'childfees')}<h1>Children's fees</h1>${pickCentre(d)}${pickMonth(d, nextMonth())}${
    ks.some(k => !feeLines(S, k, ym))
      ? box(
          'warn',
          `<p>${icon('alert')}<span><b>${ks
            .filter(k => !feeLines(S, k, ym))
            .map(k => esc(k.name))
            .join(', ')}</b> has no fee yet. Choose one in the table.</span></p>`,
        )
      : ''
  }${table(['Child', 'Care', 'What the family pays for', 'Family pays', 'Services'], rows, 'wide fees')}<p><b>All families: ${money(t)}</b></p>`;
};
ACT.fee = (d, o) => {
  S.bill[o.k].fee = o.f;
  audit(me(d), `Fee chosen: ${kid(o.k).name}`, [PRICES[o.f].name], kid(o.k).centre);
  ok(d, `${kid(o.k).name}: ${PRICES[o.f].name.toLowerCase()}, ${money(S.fees[kid(o.k).centre][o.f])} a month.`);
};
ACT.lunch = (d, o) => {
  const b = S.bill[o.k];
  b.lunch = o.checked;
  audit(me(d), `Hot lunch ${b.lunch ? 'added' : 'stopped'}: ${kid(o.k).name}`, [], kid(o.k).centre);
};
OFFICE.charges = d => {
  const c = d.centre,
    list = S.charges.filter(g => g.centre === c),
    open = list.filter(g => !g.inv),
    done = list.filter(g => g.inv),
    f = S.fees[c],
    KINDS = ['Field trip', 'Late pick-up', 'Late payment', 'Registration', 'Deposit', 'Credit'];
  return `${bnav(d, 'charges')}<h1>One-time charges</h1>${pickCentre(d)}<section class="card"><h2>Add a charge or a credit</h2>${form(
    d,
    'charge',
    { c },
    x =>
      `<div class="cols">${x.select('kind', 'For', KINDS, 'Field trip')}${x.text('amount', 'Dollars', f.trip.toFixed(2), { mode: 'decimal' })}${x.text('day', 'Day it is for', openDay(addDays(S.day, 9), 1), { type: 'date' })}${x.text('text', 'What the invoice says about it (optional)', '', { ph: 'For example, Puppet theatre' })}</div>${x.checks(
        'who',
        'Who it is for',
        allKids(c).map(k => [k.id, k.name]),
      )}`,
    'Add it',
  )}</section>
  <h2>For the next invoice</h2>${open.length ? `<ul class="rows">${open.map(g => `<li><span><b>${esc(kid(g.kid).name)}</b>: ${esc(g.kind)}${g.text ? `: ${esc(g.text)}` : ''}</span><span>${money(g.amount)}</span>${btn('Remove', 'uncharge', { id: g.id }, 'small')}</li>`).join('')}</ul>` : empty('Nothing waiting.')}
  ${done.length ? `<h2>On an invoice</h2><ul class="rows">${done.map(g => `<li><span><b>${esc(kid(g.kid).name)}</b>: ${esc(g.kind)}${g.text ? `: ${esc(g.text)}` : ''}</span><span>${money(g.amount)}</span>${link(`Invoice ${S.inv.find(v => v.id === g.inv)?.no ?? ''}`, 'invoice', { id: g.inv })}</li>`).join('')}</ul>` : ''}`;
};
ACT.uncharge = (d, o) => {
  A.uncharge(o.id, me(d));
  ok(d, 'Removed.');
};
SEND.charge = (d, v, o) => {
  const n = num(v.amount);
  if (!(n > 0)) return 'Enter the amount in dollars.';
  if (!v.who?.length) return 'Tick who it is for.';
  if (!v.day) return 'Choose the day it is for.';
  A.charge(
    v.who,
    { kind: v.kind, text: `${v.text.trim() ? v.text.trim() + ', ' : ''}${D.date(v.day)}`, amount: v.kind === 'Credit' ? -n : n, day: v.day },
    me(d),
  );
  ok(d, `Added for ${n1(v.who.length, 'child', 'children')}. It goes on the next invoice.`);
};
OFFICE.prices = d => {
  const c = d.centre,
    f = S.fees[c],
    row = key => {
      const p = PRICES[key];
      return tr([
        p.name,
        p.max ? money(p.max) : 'Your own',
        d.ui.price === key
          ? form(d, 'price', { c, key }, x => x.text('amount', 'New price', f[key].toFixed(2), { mode: 'decimal' }), 'Save', btn('Cancel', 'price', {}))
          : `<b>${money(f[key])}</b> ${p.unit || 'a month'}`,
        d.ui.price === key ? '' : btn('Change', 'price', { key }, 'small'),
      ]);
    },
    head = ['Fee', 'The most allowed', 'Price', ''];
  return `${bnav(d, 'prices')}<h1>Price list</h1>${pickCentre(d)}<p>This centre has Alberta's Affordability Grant, so the province's limits apply.</p><h2>Daycare, by the hours a month</h2><p class="muted">Alaga chooses each child's fee from their usual week.</p>${table(head, ['full', 'part', 'under'].map(row), 'price')}
  <h2>Out-of-school care, by the month</h2><p class="muted">These are your own fees. A family's Child Care Subsidy comes off.</p>${table(head, ['before', 'after'].map(row), 'price')}<h2>Optional services</h2><p class="muted">Charged only to a family that chose it, on its own line of the invoice.</p>${table(head, ['lunch', 'trip'].map(row), 'price')}`;
};
ACT.price = (d, o) => {
  d.ui.price = o.key || null;
  d.note = null;
};
SEND.price = (d, v, o) => {
  const n = num(v.amount),
    p = PRICES[o.key];
  if (!(n >= 0)) return 'Enter the price in dollars.';
  if (p.max && n > p.max) return `With the grant, the most a family can pay for this is ${money(p.max)} a month.`;
  A.price(o.c, o.key, n, me(d));
  d.ui.price = null;
  ok(d, `${p.name}: ${money(n)} from the next invoices on.`);
};
OFFICE.claim = d => {
  const c = d.centre,
    ym = lastMonth(),
    x = claimRows(c, ym),
    done = S.claims[c][ym],
    away = x.kids.filter(r => !r.h),
    noWage = x.people.filter(r => r.m.wage == null),
    osc = r => room(r.k.room).group === 'osc',
    kt = rows =>
      table(
        ['Child', 'Born', 'Usual hours', 'Days here', 'Hours attended'],
        rows.map(r =>
          tr([
            esc(r.k.name),
            D.shortYear(r.k.dob),
            osc(r)
              ? ''
              : `${r.usual.toFixed(2)} h<span class="sub">${r.usual >= 100 ? '100 hours or more' : r.usual >= 50 ? '50 to 99 hours' : 'under 50 hours'}</span>`,
            r.n,
            `<b>${r.h.toFixed(2)} h</b>`,
          ]),
        ),
        'wide',
      );
  return `${bnav(d, 'claim')}<h1>Monthly claim: ${D.month(ym)}</h1>${pickCentre(d)}<p class="lead">The hours and wages to type into Alberta's Child Care Licensing Portal, for the Affordability Grant and the wage top-up. Alaga works them out from the check-ins and the time clock. It doesn't send the claim.</p>
  ${done ? box('good', `<p>${icon('check')}<span><b>Marked as sent on ${D.date(done.on)}</b>${done.no ? `, confirmation ${esc(done.no)}` : ''}.</span></p>`) : `<p>The last day to send it is <b>${D.date(claimDue(ym))}</b>.</p>${away.length || noWage.length ? box('warn', `<p>${icon('alert')}<span><b>Before you send it</b></span></p><ul class="plain">${away.map(r => `<li>${esc(r.k.name)} didn't come that month: enter 0 hours.</li>`).join('')}${noWage.map(r => `<li>${esc(r.m.name)} has no wage recorded. The claim asks for it.</li>`).join('')}</ul>`) : ''}`}
  <h2>Daycare: children</h2>${kt(x.kids.filter(r => !osc(r)))}${x.kids.some(osc) ? `<h2>Out-of-school care: children</h2>${kt(x.kids.filter(osc))}` : ''}
  <h2>Educators</h2>${table(
    ['Educator', 'Certificate', 'Childcare hours', 'Administrative hours', 'Hourly wage'],
    x.people.map(r =>
      tr([
        esc(r.m.name),
        `Level ${r.m.level}<span class="sub">${esc(cred(r.m, 'cert')?.no || '')}</span>`,
        `${r.h.toFixed(2)} h`,
        `${r.admin.toFixed(2)} h`,
        d.ui.wage === r.m.id
          ? form(d, 'wage', { m: r.m.id }, y => y.text('w', 'Hourly wage', '', { mode: 'decimal' }), 'Save')
          : r.m.wage == null
            ? `<b class="warnt">Not recorded</b> ${btn('Add it', 'wage', { m: r.m.id }, 'small')}`
            : money(r.m.wage),
      ]),
    ),
    'wide',
  )}
  ${done ? '' : `<section class="card"><h2>When you've sent it</h2>${form(d, 'claim', { c, ym }, y => `<div class="cols">${y.text('on', 'Day it was sent', S.day, { type: 'date' })}${y.text('no', 'Confirmation number (optional)')}</div>`, 'Mark as sent')}</section>`}`;
};
ACT.wage = (d, o) => {
  d.ui.wage = o.m;
};
SEND.wage = (d, v, o) => {
  const n = num(v.w);
  if (!(n > 0 && n < 200)) return 'Enter the wage in dollars an hour.';
  staff(o.m).wage = n;
  d.ui.wage = null;
  audit(me(d), `Wage recorded: ${staff(o.m).name}`, [], staff(o.m).centre);
  ok(d, `${staff(o.m).name}'s wage is recorded.`);
};
SEND.claim = (d, v, o) => {
  if (!v.on || v.on > S.day) return 'Enter the day you sent it.';
  A.claim(o.c, o.ym, v.on, v.no.trim(), me(d));
  ok(d, `${D.month(o.ym)} is marked as sent. The reminder on the first page is gone.`);
  d.top = 1;
};

/* The Safety pages: the roll call and the drills, which both provinces have; then what is only Alberta's, the emergency
   records and the incidents to report. Each place's `safety` lists the parts its page has. */
OFFICE.safety = d => `<h1>Safety</h1>${pickCentre(d)}
  ${P.safety.map(part => part(d)).join('\n  ')}`;

/* ---------- the roll call ---------- */
function rollCalls(d) {
  const c = d.centre,
    rolls = S.rolls.filter(r => r.centre === c);
  return `<section class="card"><h2>Emergency roll call</h2>${form(d, 'roll', { c }, x => x.text('why', 'Why', '', { ph: 'For example, fire drill' }), 'Start a roll call')}<p class="muted">It lists, room by room, the children checked in and the staff on the clock right now.</p>${rolls.length ? `<ul class="plain">${rolls.map(r => `<li>${link(esc(r.why), 'roll', { id: r.id })} <span class="muted">${D.brief(r.at)}, ${r.people.filter(p => p.ok).length} of ${r.people.length} accounted for${r.end ? '' : ', still open'}</span></li>`).join('')}</ul>` : ''}</section>`;
}
SEND.roll = (d, v, o) => {
  if (!v.why.trim()) return 'Say why, for example fire drill.';
  if (!onDuty(o.c).length && !dayCounts(o.c).in) return 'Nobody is checked in or on the clock right now.';
  const r = A.roll(o.c, v.why.trim(), me(d));
  d.route = { page: 'roll', id: r.id };
  d.top = 1;
};
OFFICE.roll = d => {
  const r = S.rolls.find(x => x.id === d.route.id);
  if (!r) return gone('Safety', 'safety');
  const done = r.people.filter(p => p.ok).length,
    rooms = [...new Set(r.people.map(p => p.room))];
  return `${back('Safety', 'safety')}<h1>Emergency roll call: ${esc(r.why)}</h1><p>At ${esc(S.centres[r.centre].name)}. Started by ${esc(r.by)}, ${D.at(r.at)}.${r.end ? ` Ended by ${esc(r.end.by)}, ${D.at(r.end.at)}.` : ''}</p>
  <p class="count" role="status"><b>${done} of ${r.people.length}</b> accounted for</p>
  ${rooms
    .map(n => {
      const ps = r.people.filter(p => p.room === n);
      return `<section class="card"><h2>${esc(n)} <span class="muted">${ps.filter(p => p.ok).length} of ${ps.length}</span></h2><ul class="rows">${ps.map(p => `<li><span><b>${esc(p.name)}</b>${p.staff ? ' <span class="muted">(staff)</span>' : ''}</span>${p.ok ? `<span class="okt">${icon('check', 16)}Accounted for, ${D.time(p.ok.at)}</span>` : r.end ? '<b class="badt">Not accounted for</b>' : btn('Accounted for', 'account', { r: r.id, id: p.id }, 'small')}</li>`).join('')}</ul></section>`;
    })
    .join('')}
  ${r.end ? '' : `<div class="acts">${done < r.people.length ? btn('Mark everyone', 'accountall', { r: r.id }) : ''}${btn('End the roll call', 'endroll', { r: r.id }, 'main')}</div>`}`;
};
ACT.account = (d, o) => A.account(o.r, o.id, me(d));
ACT.accountall = (d, o) => {
  for (const p of S.rolls.find(x => x.id === o.r).people) if (!p.ok) A.account(o.r, p.id, me(d));
};
ACT.endroll = (d, o) => {
  A.endRoll(o.r, me(d));
  ok(d, 'The roll call is ended and kept on file.');
};

/* ---------- drills and tests ---------- */
const DRILLS = [
  'Fire drill',
  'Missing child drill',
  'Fire alarm system test',
  'Fire protection equipment test',
  'Other emergency drill (lockdown, shelter in place)',
];
const isDrill = kind => !kind.endsWith('test'); // a test takes no time to get out, and no children
function drills(d) {
  const c = d.centre,
    list = S.drills.filter(x => x.centre === c).sort((a, b) => b.at - a.at);
  return `<section><h2>Drills and tests</h2>${P.drillsDue(c)
    .map(x => `<p${x.tone ? ` class="${x.tone}"` : ''}><b>${x.text}</b>${x.src ? ` <span class="src">(${x.src})</span>` : ''}</p>`)
    .join('')}
  ${fold(
    d,
    'drill',
    'Record a drill or test',
    form(
      d,
      'drill',
      { c },
      x =>
        `<div class="cols">${x.select('kind', 'Drill or test', DRILLS, 'Fire drill', { live: true })}${x.text('at', 'Time held today', hhmm(Math.max(OPENS, S.now - 5)), { type: 'time' })}${isDrill(x.v('kind', 'Fire drill')) ? `${x.text('min', 'Minutes taken', '3', { mode: 'numeric' })}${x.text('sec', 'Seconds taken', '20', { mode: 'numeric' })}${x.text('kids', 'Children who took part', dayCounts(c).in, { mode: 'numeric' })}${x.text('staff', 'Staff who took part', onDuty(c).length, { mode: 'numeric' })}` : ''}</div>${x.text('note', 'Drill notes (optional)')}`,
      'Record it',
    ),
  )}${P.drillLog ? `<p class="muted">${P.drillLog}</p>` : ''}
  ${table(
    ['What', 'When', 'Time taken', 'Children', 'Staff', 'Recorded by'],
    list.map(x =>
      tr([
        `<span class="wrap2">${esc(x.kind)}${x.note ? `<span class="sub">${esc(x.note)}</span>` : ''}</span>`,
        `<span class="wrap2">${D.at(x.at)}</span>`,
        x.secs ? `${Math.floor(x.secs / 60)} min ${x.secs % 60} s` : '',
        x.kids ?? '',
        x.staff ?? '',
        esc(x.by),
      ]),
    ),
    'tight',
  )}</section>`;
}
SEND.drill = (d, v, o) => {
  const t = toMins(v.at),
    n = s => parseInt(s, 10) || 0,
    took = isDrill(v.kind) ? { secs: n(v.min) * 60 + n(v.sec), kids: n(v.kids), staff: n(v.staff) } : {};
  if (!(t <= S.now)) return 'Enter a time today that has passed.';
  if (took.secs <= 0) return 'Enter how long it took.';
  A.drill({ centre: o.c, kind: v.kind, at: stamp(S.day, t), ...took, note: v.note.trim() }, me(d));
  d.open.drill = false;
  ok(d, `${v.kind} recorded.`);
};

/* ---------- Alberta: the emergency records ---------- */
const missingRecords = c => allKids(c).filter(k => !k.contacts.some(x => x.emergency));
function emergencyRecords(d) {
  const c = d.centre,
    missing = missingRecords(c);
  return `<section class="card"><h2>Emergency records</h2><p>A staff member takes them to every outing and evacuation <span class="src">(${ALTA_REG}, ss. 4(2) and 24)</span>.</p><ul class="rows">${roomsOf(
    c,
  )
    .map(
      r =>
        `<li>${link(esc(r.name), 'sheet', { id: r.id })}<span class="muted">${n1(allKids(c).filter(k => k.room === r.id).length, 'child', 'children')}</span></li>`,
    )
    .join(
      '',
    )}</ul>${missing.length ? `<p class="warnt"><b>Still missing</b></p><ul class="plain">${missing.map(k => `<li>${link(esc(k.name), 'child', { id: k.id })} (${esc(room(k.room).name)}): an emergency contact who isn't a parent.</li>`).join('')}</ul>` : ''}</section>`;
}
OFFICE.sheet = d => {
  const r = room(d.route.id);
  if (!r) return gone('Safety', 'safety');
  return `${back('Safety', 'safety')}<h1>Emergency records: ${esc(r.name)}</h1>${emergencySheet(allKids(r.centre).filter(k => k.room === r.id))}`;
};
const emergencySheet = ks =>
  `<p class="lines"><span>Ambulance, fire or police <b>911</b></span><span>Poison control centre <b>1-800-332-1414</b></span></p><ul class="cards two sheet">${ks
    .map(
      k =>
        `<li class="card"><p><b>${esc(k.name)}</b> <span class="muted">born ${D.date(k.dob)}</span></p>${k.contacts
          .filter(c => c.pickup === 'never')
          .map(c => `<p class="badt">${icon('stop', 16)}<b>Never release to ${esc(c.name)} (${esc(c.rel)})</b></p>`)
          .join('')}<p>${k.contacts
          .filter(c => c.guardian)
          .map(c => `${esc(c.name)} (${esc(c.rel)}) ${tel(c.phone)}`)
          .join('<br>')}</p><p>${
          k.contacts
            .filter(c => c.emergency)
            .map(c => `Emergency contact: ${esc(c.name)} (${esc(c.rel)}) ${tel(c.phone)}`)
            .join('<br>') || '<b class="warnt">No emergency contact on file</b>'
        }</p><p>${k.health.length ? k.health.map(h => `<b class="${h.severe ? 'badt' : ''}">${esc(h.kind)}: ${esc(h.what)}${h.severe ? ' (severe)' : ''}</b> ${esc(h.todo)}`).join('<br>') : 'No allergies or other health needs on file'}</p></li>`,
    )
    .join('')}</ul>`;
FOUND.records = c => ({
  title: 'Emergency records with something missing',
  lines: missingRecords(c).map(
    k => `${link(esc(k.name), 'child', { id: k.id })} (${esc(room(k.room).name)}). Missing: an emergency contact who isn't a parent.`,
  ),
  good: 'Every emergency record is complete.',
  foot: 'The sheets are on the Safety page.',
});

/* ---------- Alberta: the incidents to report ---------- */
const occLeft = o => o.steps.filter(s => !s.at).length;
function incidentsToReport(d) {
  const c = d.centre,
    occ = S.occ.filter(o => o.centre === c);
  return `<section><h2>Incidents to report</h2>${
    occ.length
      ? `<ul class="cards">${occ
          .map(o => {
            const n = occLeft(o);
            return `<li class="card ${n ? 'warnb' : ''}"><p>${link(`<b>${esc(o.kind)}</b>`, 'occ', { id: o.id })}</p><p>${D.at(o.at)}</p><p class="${n ? 'warnt' : 'okt'}"><b>${n ? `${n1(n, 'checklist item')} left` : 'Checklist done'}</b></p>${o.written ? '' : `<p>The written report is due by the end of ${D.dayYear(o.due)}.</p>`}</li>`;
          })
          .join('')}</ul>`
      : empty('None.')
  }
  ${fold(d, 'occ', 'Start an incident', `<p>First get help for anyone who is hurt or in danger. Then start the incident here: Alaga lists what the province asks for, step by step, and keeps when each was done.</p>${form(d, 'occ', { c }, x => `${x.select('kind', 'What kind of incident it is', OCC)}<div class="cols">${x.text('at', 'Time it happened today', hhmm(Math.max(OPENS, S.now - 10)), { type: 'time' })}</div>${x.area('what', 'What happened')}${x.area('did', 'What was done straight away')}`, 'Start the incident')}`)}</section>`;
}
FOUND.reports = c => ({
  title: 'Incidents to report and drills',
  lines: S.occ
    .filter(o => o.centre === c && occLeft(o))
    .map(o => `${link(esc(o.kind), 'occ', { id: o.id })}, ${D.at(o.at)}: ${n1(occLeft(o), 'checklist item')} left.`),
  good: 'Every incident to report is done.',
  foot: 'As they stand today.',
});
const OCC = [
  'Accident or injury that needed emergency care or a night in hospital',
  'Missing child',
  'Serious illness that needed emergency care or a night in hospital',
  'Medication error that left a child seriously hurt or ill',
  'Emergency evacuation, not a drill or a false alarm',
  'Unexpected closure of the program',
  'Intruder at the centre',
  'Child taken by a parent or guardian without custody',
  'Child left at the centre outside its hours',
  "Something else that may seriously affect a child's health or safety",
];
SEND.occ = (d, v, o) => {
  const t = toMins(v.at);
  if (!(t <= S.now)) return 'Enter a time today that has passed.';
  if (!v.what.trim()) return 'Say what happened.';
  const x = A.startOcc(
    { centre: o.c, kind: v.kind, at: stamp(S.day, t), aware: stamp(S.day, t), what: v.what.trim(), did: v.did.trim() || 'Not recorded yet.' },
    me(d),
  );
  d.open.occ = false;
  d.route = { page: 'occ', id: x.id };
  d.top = 1;
};
OFFICE.occ = d => {
  const o = S.occ.find(x => x.id === d.route.id);
  if (!o) return gone('Safety', 'safety');
  return `${back('Safety', 'safety')}<h1>${esc(o.kind)}</h1><p>At ${esc(S.centres[o.centre].name)}. Happened ${D.at(o.at)}.</p>${o.reported ? `<p>Reported ${D.at(o.reported)}, ${span(o.reported - o.aware) || '0 min'} after you became aware of it.</p>` : '<p class="badt"><b>Not reported yet.</b></p>'}<p>${o.written ? `The written report was sent ${D.at(o.written)}.` : `The written report is due by the end of ${D.dayYear(o.due)}.`}</p>
  ${o.critical ? box('warn', '<p>The province treats this as a critical incident. Start a safety plan right away. A licensing officer visits within one business day where possible, and approves the plan.</p>') : ''}
  <h2>What happened</h2><p>${nl(o.what)}</p><h2>What was done straight away</h2><p>${nl(o.did)}</p>
  <h2>What the province asks for</h2><ol class="steplist">${o.steps.map(s => `<li class="${s.at ? 'done' : ''}"><span class="tick">${s.at ? icon('check', 16) : ''}</span><div><p><b>${esc(s.text)}</b></p><p class="src">${esc(s.src)}</p>${s.at ? `<p class="okt">Done ${D.at(s.at)}${s.note ? ` · ${esc(s.note)}` : ''}. Recorded by ${esc(s.by)}.</p>` : s.key === 'plan' ? `<div class="acts">${btn('They asked for one', 'occstep', { o: o.id, s: s.id, n: 'The licensing officer asked for a safety plan' })}${btn("They don't need it", 'occstep', { o: o.id, s: s.id, n: "The licensing officer doesn't need a safety plan" })}</div>` : btn('Mark done', 'occstep', { o: o.id, s: s.id }, 'main')}</div></li>`).join('')}</ol>`;
};
ACT.occstep = (d, o) => {
  A.occStep(o.o, o.s, o.n || '', me(d));
  ok(d, 'Recorded, with the time.');
};
Object.assign(A, {
  occStep(oid, sid, note, by) {
    const o = S.occ.find(x => x.id === oid),
      s = o.steps.find(x => x.id === sid);
    Object.assign(s, { at: nowAt(), note, by });
    if (s.key === 'written') o.written = nowAt();
    if (s.key === 'report') o.reported = nowAt();
    audit(by, `${o.kind}: ${s.text}`, [note && `Note: ${note}`], o.centre);
  },
  startOcc(o, by) {
    const critical = /Intruder|Missing|Death|without custody/.test(o.kind);
    const x = {
      id: nid('q'),
      critical,
      reported: null,
      written: null,
      plan: null,
      due: openDay(openDay(S.day, 1), 1),
      steps: ['tell', 'report', 'written', ...(critical ? ['plan'] : [])].map(key => ({
        id: nid('t'),
        key,
        text: ALTA_STEPS[key][0],
        src: ALTA_STEPS[key][1],
        at: null,
        note: '',
        by: '',
      })),
      ...o,
    };
    S.occ.unshift(x);
    audit(by, `Incident to report started: ${o.kind}`, [], o.centre);
    return x;
  },
});

/* What only Ontario's centres record: serious occurrences, with the yearly analysis of them, and hazards. Then what their
   Inspection page looks for. The rules are the app's own, in src/Alaga.Web/Safety and src/Alaga.Web/Inspection. */

/* ---------- serious occurrences: SeriousOccurrences.cs ---------- */
/* The five kinds, each with the licensing manual's sub-categories. */
const OCC_KINDS = {
  1: ['Category 1: Death of a child', []],
  2: ['Category 2: Abuse or neglect, or an allegation of it', []],
  3: ['Category 3: Life-threatening injury or illness', ['Injury', 'Illness']],
  4: ['Category 4: Missing or temporarily unsupervised child', ['Missing, child found', 'Missing, child still missing']],
  5: [
    'Category 5: Unplanned disruption of service',
    [
      ...['Fire', 'Flood', 'Gas leak', 'Carbon monoxide detected', 'Outbreak', 'Lockdown'],
      ...['Other emergency relocation or temporary closure', 'Public Health ordered closure'],
    ],
  ],
};
const occName = o => OCC_KINDS[o.cat][0] + (o.sub ? ` (${o.sub})` : '');
const occOf = id => S.occ.find(o => o.id === id);
/* The filing checklist, in order. The children's aid society is for abuse or neglect alone. */
const OCC_STEPS = {
  report: {
    text: 'Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours',
    src: `${ONT_REG}, s. 38(1)(b)`,
    ref: 'CCLS report number',
    done: 'Reported to the ministry',
  },
  aid: {
    text: "Report it to the children's aid society. Each person who suspects abuse or neglect reports it themselves, and doesn't rely on anyone else to",
    src: 'Child, Youth and Family Services Act, 2017, s. 125; licensing manual, appendix "Reportable serious occurrences"',
    ref: "Children's aid worker or file number",
    done: "Reported to the children's aid society",
  },
  tell: {
    text: 'Tell the families of the children involved, as soon as possible',
    src: `Licensing practice (not found in ${ONT_REG}: UNVERIFIED as a duty)`,
    done: 'Families told',
  },
  post: {
    text: 'Post a summary of the report and the action taken, where it can be seen, for at least 10 business days',
    src: `${ONT_REG}, s. 38(1)(c)`,
    done: 'Summary posted',
  },
};
const occSteps = o => Object.keys(OCC_STEPS).filter(key => key !== 'aid' || o.cat === 2);
const occToDo = o => occSteps(o).filter(key => !o.steps[key]).length;

/* S. 38(1)(b): the ministry has a report within 24 hours of the licensee or supervisor becoming aware. */
const occDue = o => o.aware + 1440;
const longSpan = mins => {
  const h = Math.floor((mins % 1440) / 60);
  return mins < 2880 ? span(mins) : `${Math.floor(mins / 1440)} days${h ? ` ${h} h` : ''}`;
};
function occClock(o) {
  const due = occDue(o),
    sent = o.steps.report?.at,
    left = due - nowAt();
  if (sent != null)
    return sent <= due
      ? { tone: 'okt', text: `Reported to the ministry ${D.at(sent)}, within the 24 hours.` }
      : { tone: 'badt', text: `Reported to the ministry ${D.at(sent)}, ${longSpan(sent - due)} after the 24 hours.` };
  return left > 0
    ? { tone: 'warnt', text: `${longSpan(left)} left to report to the ministry: due by ${D.at(due)}.` }
    : { tone: 'badt', late: true, text: `Report to the ministry overdue by ${longSpan(-left)}: it was due by ${D.at(due)}.` };
}

/* S. 38(1)(c): the summary stays up at least 10 business days after the day it goes up. Ontario's holidays on weekdays, which
   aren't business days: OntarioBusinessDays.cs. PublicDemoTests compares them. */
const ONT_NOT_BUSINESS = {
  '2026-09-07': 'Labour Day',
  '2026-10-12': 'Thanksgiving Day',
  '2026-11-11': 'Remembrance Day',
  '2026-12-25': 'Christmas Day',
  '2027-01-01': "New Year's Day",
  '2027-02-15': 'Family Day',
  '2027-03-26': 'Good Friday',
  '2027-03-29': 'Easter Monday',
  '2027-05-24': 'Victoria Day',
  '2027-07-01': 'Canada Day',
  '2027-09-06': 'Labour Day',
  '2027-10-11': 'Thanksgiving Day',
  '2027-11-11': 'Remembrance Day',
  '2027-12-27': 'Christmas Day (observed)',
};
function postingText(o) {
  const posted = o.steps.post,
    from = posted ? dayOf(posted.at) : S.day,
    names = [];
  let day = from;
  for (let n = 0; n < 10; ) {
    day = addDays(day, 1);
    if (dow(day) % 6 === 0) continue; // a Saturday or a Sunday
    if (ONT_NOT_BUSINESS[day]) names.push(`${ONT_NOT_BUSINESS[day]} (${D.monthDay(day)})`);
    else n++;
  }
  const others = names.length > 1 ? `, ${names.slice(0, -1).join(', ')} or ${names[names.length - 1]}` : names.map(x => ` or ${x}`).join('');
  return `${posted ? `Posted ${D.dayYear(from)}. Keep` : `If posted today, ${D.dayYear(from)}, keep`} it up until the end of ${D.dayYear(day)}: 10 business days after the day it goes up, not counting weekends${others}, as ${ONT_REG}, s. 38(1)(c) asks.`;
}

function seriousOccurrences(d) {
  const c = d.centre,
    list = S.occ.filter(o => o.centre === c).sort((a, b) => b.aware - a.aware);
  return `<section data-sec="occurrences"><h2>Serious occurrences at ${esc(S.centres[c].name)}</h2>${
    list.length
      ? `<ul class="cards">${list
          .map(o => {
            const n = occToDo(o),
              clock = occClock(o);
            return `<li class="card ${clock.late ? 'badb' : n ? 'warnb' : ''}"><p>${link(`<b>${esc(occName(o))}</b>`, 'occurrence', { id: o.id })}, ${D.at(o.at)}.</p><p class="${clock.tone}"><b>${clock.text}</b></p><p class="${n ? '' : 'muted'}">${n ? `${n1(n, 'checklist item')} left.` : 'Checklist done.'}</p></li>`;
          })
          .join('')}</ul>`
      : empty('None recorded.')
  }
  ${fold(
    d,
    'occurrence',
    'Start a serious occurrence',
    `<p>The ministry is to have a report within 24 hours of the licensee or supervisor becoming aware of it <span class="src">(${ONT_REG}, s. 38(1)(b))</span>. Starting it here keeps the clock and the checklist; the report itself is made in the Child Care Licensing System.</p>${form(
      d,
      'occurrence',
      { c },
      x => {
        const [, subs] = OCC_KINDS[x.v('cat')] || ['', []],
          moment = (n, day, time) =>
            `<div class="cols">${x.text(n + 'day', day, S.day, { type: 'date' })}${x.text(n + 'at', time, hhmm(S.now), { type: 'time' })}</div>`;
        return `${x.select('cat', 'Kind of serious occurrence', [['', 'Choose…'], ...Object.entries(OCC_KINDS).map(([k, [name]]) => [k, name])], '', { live: true })}${subs.length ? x.select('sub', `Sub-category${occNeedsSub(+x.v('cat')) ? '' : ' (optional)'}`, [['', 'Choose…'], ...subs]) : ''}
        ${moment('', 'Day it happened', 'Time it happened')}${moment('aware', 'Day you became aware', 'Time you became aware')}${x.area('what', 'What happened')}${x.area('did', 'What was done straight away')}`;
      },
      'Start the serious occurrence',
    )}`,
  )}</section>`;
}
const occNeedsSub = cat => cat === 3 || cat === 5;
/* A day and a time from a form, as a moment. */
const momentOf = (day, time) => (day && time ? stamp(day, toMins(time)) : null);
SEND.occurrence = (d, v, o) => {
  const cat = +v.cat,
    at = momentOf(v.day, v.at),
    aware = momentOf(v.awareday, v.awareat);
  if (!cat) return 'Choose the kind of serious occurrence.';
  if (occNeedsSub(cat) && !v.sub) return cat === 5 ? 'Choose what kind of disruption it was.' : 'Choose what kind of injury or illness it was.';
  if (at == null) return 'Say when it happened: the day and the time.';
  if (at > nowAt()) return "When it happened can't be in the future.";
  if (aware == null) return 'Say when you became aware of it: the day and the time.';
  if (aware > nowAt()) return "When you became aware can't be in the future.";
  if (aware < at) return "You can't have become aware of it before it happened.";
  if (!v.what.trim()) return 'Say what happened.';
  if (!v.did.trim()) return 'Say what was done straight away.';
  const x = A.occurrence({ centre: o.c, cat, sub: v.sub || '', at, aware, what: v.what.trim(), did: v.did.trim() }, me(d));
  d.open.occurrence = false;
  d.route = { page: 'occurrence', id: x.id };
  d.top = 1;
};

OFFICE.occurrence = d => {
  const o = occOf(d.route.id);
  if (!o) return gone('Safety', 'safety');
  const clock = occClock(o),
    centre = S.centres[o.centre].name,
    [notice, ...before] = o.notices,
    row = ([key, step]) => {
      const done = o.steps[key],
        extra = [done?.ref, done?.note].filter(Boolean).map(x => ` · ${esc(x)}`);
      return `<li class="${done ? 'done' : ''}"><span class="tick">${done ? icon('check', 16) : ''}</span><div><p><b>${step.text}</b></p><p class="src">${step.src}</p>${
        done
          ? `<p class="okt">Done ${D.at(done.at)}${extra.join('')}. Recorded by ${esc(done.by)}.</p>`
          : d.ui.occ === o.id + key
            ? form(
                d,
                'occstep',
                { o: o.id, k: key },
                x =>
                  `<div class="cols">${x.text('day', 'Day it was done', S.day, { type: 'date' })}${x.text('at', 'Time it was done', hhmm(S.now), { type: 'time' })}${step.ref ? x.text('ref', `${step.ref} (optional)`) : ''}</div>${x.text('note', 'Step note (optional)')}`,
                'Record it as done',
                btn('Cancel', 'occopen'),
              )
            : btn('Mark done', 'occopen', { k: o.id + key }, 'main')
      }</div></li>`;
    };
  return `${back('Safety', 'safety')}<h1>${esc(occName(o))}</h1><p>At ${esc(centre)}. Happened ${D.at(o.at)}; the licensee or supervisor became aware ${D.at(o.aware)}. Started by ${esc(o.by)}, ${D.at(o.started)}.</p>
  <p class="${clock.tone}" role="${clock.late ? 'alert' : 'status'}"><b>${clock.text}</b></p>
  <h2>What happened</h2><p>${nl(o.what)}</p><h3>What was done straight away</h3><p>${nl(o.did)}</p>
  <h2>Filing checklist</h2><ol class="steplist">${occSteps(o)
    .map(key => row([key, OCC_STEPS[key]]))
    .join('')}</ol>
  <section data-sec="notice"><h2>Posting notice</h2><p>${postingText(o)}</p>${
    notice
      ? `${noticeSheet(o, notice)}<p class="muted">Prepared by ${esc(notice.by)}, ${D.at(notice.at)}${before.length ? `; it replaces ${before.length === 1 ? 'an earlier one' : `${before.length} earlier ones`}` : ''}. In the app this is a PDF to print.</p>`
      : empty('No notice prepared yet.')
  }${
    d.ui.occ === o.id + 'notice'
      ? `<section class="card"><p class="muted">Anyone at the centre can read it: don't name children, families or staff.</p>${form(
          d,
          'notice',
          { o: o.id },
          x => `${x.area('summary', 'Summary of the report', notice?.summary || '', 4)}${x.area('action', 'Action taken', notice?.action || o.did)}`,
          'Save the notice',
          btn('Cancel', 'occopen'),
        )}</section>`
      : btn(notice ? 'Prepare a new notice' : 'Prepare the posting notice', 'occopen', { k: o.id + 'notice' })
  }</section>
  <h2>Updates</h2>${o.updates.length ? `<ul class="plain">${o.updates.map(u => `<li>${D.at(u.at)}: ${esc(u.note)}${u.ref ? ` (${esc(u.ref)})` : ''}. <span class="muted">Recorded by ${esc(u.by)}.</span></li>`).join('')}</ul>` : empty('No updates yet.')}${
    d.ui.occ === o.id + 'update'
      ? `<section class="card">${form(
          d,
          'occupdate',
          { o: o.id },
          x =>
            `<div class="cols">${x.text('day', 'Day of the update', S.day, { type: 'date' })}${x.text('at', 'Time of the update', hhmm(S.now), { type: 'time' })}${x.text('ref', 'Reference (optional)')}</div>${x.area('note', "What's new")}`,
          'Add the update',
          btn('Cancel', 'occopen'),
        )}</section>`
      : btn('Add an update', 'occopen', { k: o.id + 'update' })
  }`;
};
/* The notice as it goes on the wall. */
const noticeSheet = (o, notice) =>
  `<div class="paper"><h3>Serious occurrence notification</h3><p>${esc(S.centres[o.centre].name)}</p>${dl([
    ['Type of serious occurrence', esc(occName(o))],
    ['Date of the occurrence', D.dayYear(dayOf(o.at))],
    ['Reported to the ministry', o.steps.report ? D.dayYear(dayOf(o.steps.report.at)) : 'Not yet'],
    ['Summary of the report', nl(notice.summary)],
    ['Action taken', nl(notice.action)],
    ['Posting period', postingText(o)],
  ])}<p class="muted">Posted under ${ONT_REG}, s. 38(1)(c). Prepared by ${esc(notice.by)} with Alaga.</p></div>`;
/* Which part of an occurrence is open to fill in: a step of the checklist, the notice or an update. */
ACT.occopen = (d, o) => {
  d.ui.occ = o.k || null;
  d.note = null;
  d.errs = {};
};
const wrongMoment = (o, at) =>
  at == null
    ? 'Say when it was done: the day and the time.'
    : at > nowAt()
      ? "It can't have been done in the future."
      : at < o.at
        ? "That's before the occurrence happened."
        : '';
SEND.occstep = (d, v, { o: id, k: key }) => {
  const o = occOf(id),
    at = momentOf(v.day, v.at),
    wrong = wrongMoment(o, at);
  if (wrong) return wrong;
  if (key === 'post' && !o.notices.length) return 'Prepare the posting notice first.';
  A.occurrenceStep(id, key, { at, ref: (v.ref || '').trim(), note: v.note.trim() }, me(d));
  d.ui.occ = null;
  ok(d, `Recorded: ${OCC_STEPS[key].done}.`);
};
SEND.occupdate = (d, v, { o: id }) => {
  const at = momentOf(v.day, v.at),
    wrong = wrongMoment(occOf(id), at);
  if (wrong) return wrong;
  if (!v.note.trim()) return 'Say what the update is.';
  A.occurrenceUpdate(id, { at, ref: v.ref.trim(), note: v.note.trim() }, me(d));
  d.ui.occ = null;
  ok(d, 'Added the update.');
};
SEND.notice = (d, v, { o: id }) => {
  if (!v.summary.trim()) return 'Write the summary of the report.';
  if (!v.action.trim()) return 'Say what action was taken.';
  A.occurrenceNotice(id, { summary: v.summary.trim(), action: v.action.trim() }, me(d));
  d.ui.occ = null;
  ok(d, 'Saved the posting notice.');
};
Object.assign(A, {
  occurrence(o, by) {
    const x = { id: nid('q'), by, started: nowAt(), steps: {}, notices: [], updates: [], ...o };
    S.occ.unshift(x);
    audit(by, `Serious occurrence started: ${occName(x)}`, [`Happened: ${D.at(x.at)}`], x.centre);
    return x;
  },
  occurrenceStep(id, key, step, by) {
    const o = occOf(id);
    o.steps[key] = { ...step, by };
    audit(
      by,
      `${OCC_STEPS[key].done}: ${occName(o)}`,
      [`Done: ${D.at(step.at)}`, step.ref && `Reference: ${step.ref}`, step.note && `Note: ${step.note}`],
      o.centre,
    );
  },
  occurrenceUpdate(id, update, by) {
    const o = occOf(id);
    o.updates.push({ ...update, by });
    o.updates.sort((a, b) => a.at - b.at);
    audit(by, `Update to a serious occurrence: ${occName(o)}`, [update.note], o.centre);
  },
  occurrenceNotice(id, notice, by) {
    const o = occOf(id);
    o.notices.unshift({ ...notice, by, at: nowAt() });
    audit(by, `Posting notice prepared: ${occName(o)}`, [notice.summary], o.centre);
  },
});

/* ---------- the yearly analysis: OccurrenceAnalysis.cs ---------- */
const occIn = (c, year) => S.occ.filter(o => o.centre === c && dayOf(o.at).startsWith(year)).sort((a, b) => a.at - b.at);
const analysed = (c, year) => (S.analyses[c + year] ||= []);
function yearlyAnalysis(d) {
  const c = d.centre,
    years = [...new Set([S.day, ...S.occ.filter(o => o.centre === c).map(o => dayOf(o.at))].map(x => x.slice(0, 4)))].sort().reverse();
  return `<section><h2>Yearly analysis of serious occurrences</h2><p>Each year's serious occurrences counted, what repeats, and your patterns and actions, for the program adviser's licensing visit.</p><ul class="plain">${years
    .map(y => `<li>${link(`${y}: ${n1(occIn(c, y).length, 'serious occurrence')}`, 'analysis', { id: c + y })}</li>`)
    .join('')}</ul></section>`;
}
/* The parts of the day: what each is called, how a sentence says it, and the hour it ends. */
const DAY_PARTS = [
  ['Before 9 AM', 'before 9 AM', 9],
  ['9 AM to noon', 'between 9 AM and noon', 12],
  ['Noon to 3 PM', 'between noon and 3 PM', 15],
  ['3 PM and later', 'at 3 PM or later', 24],
];
const partOf = o => DAY_PARTS.findIndex(x => minsOf(o.at) < x[2] * 60);
const reportedIn = o => (!o.steps.report ? 2 : o.steps.report.at <= occDue(o) ? 0 : 1); // in time, late, or not at all
OFFICE.analysis = d => {
  const id = d.route.id || P.main + S.day.slice(0, 4),
    c = id.slice(0, 3),
    year = id.slice(3),
    centre = S.centres[c];
  if (!centre || !/^20\d\d$/.test(year) || !P.people[d.p].at.includes(c)) return gone('Safety', 'safety');
  const list = occIn(c, year),
    count = (labels, of) => labels.map((label, i) => [label, list.filter(o => of(o) === i).length]),
    kinds = [...new Set(list.map(occName))].map(k => [k, list.filter(o => occName(o) === k).length]).sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1)),
    subs = kinds.filter(([k]) => list.some(o => o.sub && occName(o) === k)),
    months = count(MONTHS, o => +dayOf(o.at).slice(5, 7) - 1),
    parts = count(
      DAY_PARTS.map(x => x[0]),
      partOf,
    ),
    reports = count(['Within the 24 hours', 'After the 24 hours', 'No report recorded'], reportedIn),
    busiest = parts.findIndex(x => x[1] * 2 > list.length),
    repeats = [
      ...kinds.filter(x => x[1] > 1).map(([k, n]) => `${n} of the same kind: ${esc(k)}.`),
      ...months.filter(x => x[1] > 1).map(([m, n]) => `${n} in ${m}.`),
      ...(list.length > 2 && busiest >= 0 ? [`${parts[busiest][1]} of ${list.length} happened ${DAY_PARTS[busiest][1]}.`] : []),
      ...(reports[1][1] ? [`${reports[1][1]} ${reports[1][1] === 1 ? 'was' : 'were'} reported to the ministry after the 24 hours.`] : []),
      ...(reports[2][1] ? [`${reports[2][1]} ${reports[2][1] === 1 ? 'has' : 'have'} no ministry report recorded.`] : []),
    ],
    [written] = analysed(c, year),
    numbers = (title, rows) =>
      `<section class="card"><h3>${title}</h3><ul class="lines2">${rows.map(([label, n]) => `<li><span>${esc(label)}</span><b>${n}</b></li>`).join('')}</ul></section>`;
  return `${back('Safety', 'safety')}<h1>Serious occurrences in ${year} at ${esc(centre.name)}</h1><p class="count"><b>${list.length}</b> serious occurrence${list.length === 1 ? '' : 's'}</p>
  <h2>The year in numbers</h2><div class="grid">${numbers(
    'By category',
    count(
      Object.values(OCC_KINDS).map(x => x[0]),
      o => o.cat - 1,
    ),
  )}${subs.length ? numbers('By sub-category', subs) : ''}${numbers('By month', months)}${numbers('By time of day', parts)}${numbers('Reported to the ministry', reports)}</div>
  <h3>What repeats</h3>${repeats.length ? `<ul class="plain">${repeats.map(x => `<li>${x}</li>`).join('')}</ul>` : empty('Nothing repeats.')}
  <section class="card"><h2>Your analysis</h2>${written ? `<p class="muted">Last saved by ${esc(written.by)}, ${D.at(written.at)}.</p>` : ''}${form(d, 'analysis', { c, y: year }, x => `${x.area('patterns', 'Patterns you see', written?.patterns || '', 4)}${x.area('actions', 'What will be done', written?.actions || '', 4)}`, 'Save the analysis')}<p class="muted">In the app, the program adviser gets this page as a PDF.</p></section>
  <h2>Each serious occurrence</h2>${
    list.length
      ? `<ol class="cards">${list
          .map(
            o =>
              `<li class="card"><p>${link(`<b>${esc(occName(o))}</b>`, 'occurrence', { id: o.id })}, ${D.dayYear(dayOf(o.at))}.</p><p class="muted">${['Reported within the 24 hours', 'Reported after the 24 hours', 'No ministry report recorded'][reportedIn(o)]}.</p><p>${nl(o.what)}</p><p><b>Done straight away:</b> ${nl(o.did)}</p></li>`,
          )
          .join('')}</ol>`
      : empty(`None in ${year}.`)
  }`;
};
SEND.analysis = (d, v, o) => {
  if (!v.patterns.trim()) return 'Write the patterns you see, or that there are none.';
  if (!v.actions.trim()) return 'Write what will be done, or that nothing more is needed.';
  analysed(o.c, o.y).unshift({ patterns: v.patterns.trim(), actions: v.actions.trim(), by: me(d), at: nowAt() });
  audit(me(d), `Yearly analysis saved: serious occurrences in ${o.y}`, [], o.c);
  ok(d, 'Analysis saved.');
};

/* ---------- hazards: Hazards.cs ---------- */
const hazardOf = id => S.hazards.find(h => h.id === id);
/* S. 24.3: the families are told of a hazard, unless it is a common one, from January 1, 2027. */
const hazardDue = h => !h.told && !h.common && S.day >= ONT_2027;
function hazards(d) {
  const c = d.centre,
    list = S.hazards.filter(h => h.centre === c).sort((a, b) => b.at - a.at),
    open = list.filter(h => !h.removed),
    shut = list.filter(h => h.removed),
    told = h =>
      h.told
        ? 'Families told.'
        : h.common
          ? "Common hazard: families needn't be told."
          : hazardDue(h)
            ? 'Families not told yet.'
            : 'Families not told (required from January 1, 2027).';
  return `<section data-sec="hazards"><h2>Hazards</h2><p>From January 1, 2027, a centre makes best efforts to remove or reduce the risk of hazards, and tells the families of enrolled children about a hazard and the steps taken, unless it is a common one managed by standard safety measures <span class="src">(${ONT_REG}, s. 24.3)</span>.</p>${
    open.length
      ? `<ul class="cards">${open.map(h => `<li class="card ${hazardDue(h) ? 'badb' : ''}"><p>${link(`<b>${esc(h.where)}</b>`, 'hazard', { id: h.id })}, found ${D.date(h.found)}.</p><p>${esc(h.what)}</p><p class="${h.told ? 'okt' : hazardDue(h) ? 'badt' : 'muted'}">${told(h)}</p></li>`).join('')}</ul>`
      : empty('No hazards open.')
  }
  ${shut.length ? fold(d, 'shut', `Removed hazards (${shut.length})`, `<ul class="plain">${shut.map(h => `<li>${link(esc(h.where), 'hazard', { id: h.id })}, found ${D.date(h.found)}, removed ${D.date(h.removed)}.</li>`).join('')}</ul>`) : ''}
  ${fold(
    d,
    'hazard',
    'Record a hazard',
    form(
      d,
      'hazard',
      { c },
      x =>
        `<div class="cols">${x.text('where', 'Where it is', '', { ph: 'Outdoor play space, by the north gate' })}${x.text('found', 'Day found', S.day, { type: 'date' })}</div>${x.area('what', 'What the hazard is')}${x.area('did', 'What has been or will be done')}${x.check('common', "A common hazard managed by standard safety measures (such as cleaning products locked away or outlet covers): the families don't need to be told")}`,
      'Record the hazard',
    ),
  )}</section>`;
}
SEND.hazard = (d, v, o) => {
  if (!v.where.trim()) return 'Say where it is.';
  if (!v.what.trim()) return 'Say what the hazard is.';
  if (!v.did.trim()) return 'Say what has been or will be done about it.';
  if (!v.found) return 'Give the day it was found.';
  if (v.found > S.day) return "It can't have been found in the future.";
  const h = A.hazard({ centre: o.c, where: v.where.trim(), what: v.what.trim(), did: v.did.trim(), found: v.found, common: !!v.common }, me(d));
  d.open.hazard = false;
  d.route = { page: 'hazard', id: h.id };
  d.top = 1;
};
OFFICE.hazard = d => {
  const h = hazardOf(d.route.id);
  if (!h) return gone('Safety', 'safety');
  const centre = S.centres[h.centre].name,
    rule = h.told
      ? `The families were told on ${D.date(h.told.on)}.`
      : h.common
        ? `A common hazard managed by standard safety measures: the families don't need to be told (${ONT_REG}, s. 24.3(3)).`
        : hazardDue(h)
          ? `Tell the families about this hazard and the steps taken (${ONT_REG}, s. 24.3(2)).`
          : `Telling the families about a hazard and the steps taken is required from January 1, 2027 (${ONT_REG}, s. 24.3(2)). You can tell them now.`;
  return `${back('Safety', 'safety')}<h1>Hazard: ${esc(h.where)}</h1><p>At ${esc(centre)}. Found ${D.date(h.found)}; recorded by ${esc(h.by)}, ${D.at(h.at)}.${h.removed ? ' <b>Removed.</b>' : ''}</p>
  <h2>What the hazard is</h2><p>${nl(h.what)}</p><h3>What has been or will be done</h3><p>${nl(h.did)}</p>
  <section data-sec="families"><h2>Telling the families</h2><p class="${h.told ? 'okt' : hazardDue(h) ? 'badt' : ''}">${rule}</p>${
    h.told
      ? fold(d, 'sent' + h.id, 'What they were sent', `<p>${nl(h.told.text)}</p>`)
      : h.removed
        ? ''
        : `<section class="card"><p class="muted">It goes to the families of every child enrolled at ${esc(centre)} as an announcement, by email and on their page. Change it as you need.</p>${form(d, 'tellhazard', { h: h.id }, x => x.area('text', 'Message to the families', hazardLetter(h), 9), 'Send to the families')}</section>`
  }</section>
  <h2>What happened next</h2>${h.next.length ? `<ol class="cards">${h.next.map(s => `<li class="card"><p><b>${s.what}</b>, ${D.at(s.at)}, by ${esc(s.by)}.</p>${s.note ? `<p>${nl(s.note)}</p>` : ''}</li>`).join('')}</ol>` : empty('Nothing yet.')}${
    h.removed
      ? ''
      : `<section class="card">${form(d, 'hazardnext', { h: h.id }, x => x.area('note', 'What was done'), 'Add the update', btn('Mark it removed', 'unhazard', { h: h.id }))}</section>`
  }`;
};
/* The first draft of what the families are told. */
const hazardLetter = h =>
  [
    `We found a hazard at ${S.centres[h.centre].name}.`,
    `Where: ${h.where}`,
    `What it is: ${h.what}`,
    `What we have done or will do: ${h.did}`,
    "Please speak to the centre's director with any questions.",
  ].join('\n\n');
SEND.tellhazard = (d, v, o) => {
  if (!v.text.trim()) return 'Write what the families are told.';
  const { emails } = A.tellHazard(o.h, v.text.trim(), me(d));
  ok(d, `The families were told, with ${n1(emails, 'email')}.`);
};
SEND.hazardnext = (d, v, o) => {
  if (!v.note.trim()) return 'Say what was done.';
  A.hazardNext(o.h, 'Update', v.note.trim(), me(d));
  ok(d, 'Update added.');
};
ACT.unhazard = (d, o) => {
  const key = 'hazardnext.' + o.h,
    note = (d.drafts[key]?.note || '').trim();
  d.errs[key] = note ? '' : 'Say how it was removed or made safe.';
  if (!note) return;
  delete d.drafts[key];
  A.hazardNext(o.h, 'Removed', note, me(d));
  ok(d, 'Marked removed.');
};
Object.assign(A, {
  hazard(h, by) {
    const x = { id: nid('y'), by, at: nowAt(), told: null, removed: null, next: [], ...h };
    S.hazards.push(x);
    audit(by, `Hazard recorded: ${x.where}`, [x.what], x.centre);
    return x;
  },
  hazardNext(id, what, note, by) {
    const h = hazardOf(id);
    h.next.push({ what, at: nowAt(), by, note });
    if (what === 'Removed') h.removed = S.day;
    audit(by, `Hazard, ${what.toLowerCase()}: ${h.where}`, [note], h.centre);
  },
  tellHazard(id, text, by) {
    const h = hazardOf(id);
    h.told = { on: S.day, text };
    A.hazardNext(id, 'Families told', '', by);
    return A.announce({ centre: h.centre, to: 'all', title: `Hazard at ${S.centres[h.centre].name}: ${h.where}`, text }, by);
  },
});

/* ---------- the Inspection page's Ontario sections ---------- */
/* The months since the first recorded fire drill that had none, of the last 12, before this one: Drills.cs. */
function drillsMissed(c) {
  const held = new Set(S.drills.filter(x => x.centre === c && x.kind === 'Fire drill').map(x => monthOf(dayOf(x.at)))),
    now = monthOf(S.day),
    missed = [];
  for (let i = 12; i > 0; i--) {
    const ym = monthOf(addMonths(now + '-01', -i));
    if (!held.has(ym) && [...held].some(x => x < ym)) missed.push(ym);
  }
  return missed;
}
Object.assign(FOUND, {
  training: c => ({
    title: 'Staff not trained on every policy',
    lines: staffOf(c)
      .map(m => [m, toTrain(m)])
      .filter(([, left]) => left.length)
      .map(
        ([m, left]) =>
          `${link(esc(m.name), 'staffer', { id: m.id })}: ${left.length} ${left.length === 1 ? 'policy' : 'policies'} to do: ${left.map(esc).join(', ')}.`,
      ),
    good: 'Everyone is trained on every policy.',
    foot: `As of today, whatever the period (${ONT_REG}, s. 58(1.1)). ${link('Record a training', 'training')}`,
  }),
  immunization: c => ({
    title: 'Immunization records',
    lines: allKids(c)
      .filter(k => !k.immun.school && (!k.immun.got || (k.immun.due && k.immun.due <= S.day)))
      .map(k => `${link(esc(k.name), 'child', { id: k.id })} (${esc(room(k.room).name)}): ${P.immunization(k)}`),
    good: "No child's immunization record is missing or overdue today.",
  }),
  documents: c => ({
    title: 'Parent handbook and program statement',
    lines: P.documents.flatMap(kind => {
      const doc = S.docs.find(x => x.centre === c && x.kind === kind);
      if (!doc)
        return kind === 'Parent handbook'
          ? `No parent handbook is published in Alaga, so families' receipt of it isn't on record (${ONT_REG}, s. 45).`
          : `No program statement is published in Alaga, so families' receipt of it isn't on record (${ONT_REG}, s. 45(1)(b) and s. 46).`;
      return allKids(c)
        .filter(k => !doc.signed[k.id])
        .map(k => `${link(esc(k.name), 'child', { id: k.id })}: ${esc(doc.kind)}, version ${doc.ver}: not signed by ${esc(mother(k).name)}.`);
    }),
    good: 'Every family has signed the current handbook and program statement.',
  }),
  occurrences(c) {
    const since = monthOf(addDays(S.day, -30));
    return {
      title: 'Serious occurrences, drills and hazards',
      lines: [
        ...S.occ
          .filter(o => o.centre === c && occToDo(o))
          .map(
            o =>
              `${link(esc(occName(o)), 'occurrence', { id: o.id })}, ${D.at(o.at)}: ${n1(occToDo(o), 'filing checklist item')} left.${occClock(o).late ? ' ' + occClock(o).text : ''}`,
          ),
        ...drillsMissed(c)
          .filter(ym => ym >= since)
          .map(ym => link(`No fire drill recorded in ${D.month(ym)} (${ONT_REG}, s. 68(2)).`, 'safety')),
        ...S.hazards
          .filter(h => h.centre === c && !h.removed && hazardDue(h))
          .map(h => `${link(esc(h.where), 'hazard', { id: h.id })}, found ${D.date(h.found)}: the families are still to be told (${ONT_REG}, s. 24.3(2)).`),
      ],
      good: 'No serious occurrence is open, no required drill was missed, and the families were told of every hazard.',
      foot: "Serious occurrences and hazards as they stand today; drills missed in the period's months.",
    };
  },
});

/* The classroom tablet: a PIN, then the room. Taps here show in the office and on the family's phone. */
const by$ = d => staff(d.ui.who)?.name || '';
const tabletName = () => `${room(P.room).name} tablet`;
function tablet(d) {
  if (d.route.page === 'web') return educatorWeb(d);
  if (!d.ui.who) return lockScreen(d);
  const m = staff(d.ui.who),
    rid = d.ui.room || (d.ui.room = P.room),
    x = roomNow(rid),
    c = S.clock[m.id],
    clocked = c.in != null && c.out == null,
    alerts = premises(P.main);
  return `<div class="app tab"><header class="thead"><div><b>${esc(m.name)}</b><span class="muted">Unlocked on ${esc(tabletName())}</span></div>
  <div class="tclock"><span><b>${clocked ? `On the clock since ${D.time(c.in)}` : c.out != null ? `Clocked out at ${D.time(c.out)}` : 'Clocked out'}</b></span>${btn(clocked ? 'Clock out' : 'Clock in', 'clock', {}, 'small')}${btn('Time off', 'timeoff', {}, 'small')}${btn(icon('lock', 16) + 'Lock', 'lock', {}, 'small')}</div></header>
  <nav class="rtabs" aria-label="Rooms">${roomsOf(P.main)
    .map(r => {
      const y = roomNow(r.id);
      return `<button type="button" class="rtab ${y.over ? 'over' : ''}" data-a="tabroom" data-id="${r.id}" aria-pressed="${r.id === rid}">${esc(r.name)}<span>${y.kids.length}</span></button>`;
    })
    .join('')}</nav>
  <div class="tpage">${notice(d)}${d.ui.off ? timeOffPanel(d, m) : ''}
  ${alerts.map(a => box('bad', `<p>${icon('alert')}<span><b>${esc(a.text)}</b> <span class="src">${esc(a.src)}</span></span></p>`, 'alert')).join('')}
  ${d.ui.emergency ? `<section class="card"><div class="phead"><h2>Emergency records: ${esc(x.r.name)}</h2>${btn('Close', 'emergency', {}, 'small')}</div><p class="muted">In the room now (${x.kids.length}), as this tablet had them at ${D.time(S.now)}.</p>${emergencySheet(x.kids)}</section>` : roomPanel(d, rid, x)}</div></div>`;
}
function lockScreen(d) {
  const list = staffOf(P.main).filter(m => m.pin),
    pick = d.ui.pick,
    t = S.tries[pick],
    out = t?.until > S.now;
  return `<div class="app tab lockp"><h1>${esc(tabletName())}</h1><p class="muted">${esc(ours())}</p>${
    pick
      ? `<div class="pinbox"><div class="mate">${avatar(staff(pick).name, 'lg')}<h2>${esc(staff(pick).name)}</h2></div>
    <p class="dots" role="status" aria-label="${(d.ui.pin || '').length} digits entered">${[0, 1, 2, 3].map(i => `<i class="${i < (d.ui.pin || '').length ? 'on' : ''}"></i>`).join('')}${(d.ui.pin || '').length > 4 ? [4, 5].map(i => `<i class="${i < d.ui.pin.length ? 'on' : ''}"></i>`).join('') : ''}</p>
    ${d.ui.pinErr ? `<p class="err" role="alert">${esc(d.ui.pinErr)}</p>` : `<p class="muted">Enter your PIN. In this demo it is <b>${esc(staff(pick).pin)}</b>.</p>`}
    <div class="pad">${[1, 2, 3, 4, 5, 6, 7, 8, 9].map(n => `<button type="button" class="key" data-a="key" data-n="${n}"${out ? ' disabled' : ''}>${n}</button>`).join('')}<button type="button" class="key alt" data-a="unpick">Back</button><button type="button" class="key" data-a="key" data-n="0"${out ? ' disabled' : ''}>0</button><button type="button" class="key alt" data-a="key" data-n="x"${out ? ' disabled' : ''}>Delete</button></div>
    ${btn('Unlock', 'unlock', {}, 'main wide')}</div>`
      : `<h2>Who are you?</h2><ul class="faces">${list.map(m => `<li><button type="button" class="face" data-a="pickme" data-id="${m.id}">${avatar(m.name, 'lg')}<span>${esc(m.name)}</span></button></li>`).join('')}</ul>`
  }</div>`;
}
ACT.pickme = (d, o) => {
  d.ui.pick = o.id;
  d.ui.pin = '';
  const t = S.tries[o.id];
  d.ui.pinErr = t?.until > S.now ? `Too many wrong PINs. Try again at ${D.time(t.until)}, or ask the director to clear it.` : '';
};
ACT.unpick = d => {
  d.ui.pick = null;
  d.ui.pin = '';
  d.ui.pinErr = '';
};
ACT.key = (d, o) => {
  d.ui.pinErr = '';
  d.ui.pin = o.n === 'x' ? (d.ui.pin || '').slice(0, -1) : ((d.ui.pin || '') + o.n).slice(0, 6);
  const m = staff(d.ui.pick);
  if (d.ui.pin === m.pin) ACT.unlock(d);
};
ACT.unlock = d => {
  const m = staff(d.ui.pick),
    t = S.tries[m.id] || { n: 0, until: 0 };
  if (t.until > S.now) return;
  if (d.ui.pin === m.pin) {
    delete S.tries[m.id];
    d.ui.who = m.id;
    d.ui.room = m.room && room(m.room)?.centre === P.main ? m.room : P.room;
    d.ui.pick = null;
    d.ui.pin = '';
    d.ui.sel = [];
    d.top = 1;
    return;
  }
  t.n = (t.until && t.until <= S.now ? 0 : t.n) + 1;
  t.until = 0;
  if (t.n >= 5) {
    t.until = S.now + 15;
    t.n = 0;
  }
  S.tries[m.id] = t;
  d.ui.pin = '';
  d.ui.pinErr = t.until
    ? `Too many wrong PINs. Try again at ${D.time(t.until)}, or ask the director to clear it.`
    : `That PIN isn't right. ${5 - t.n} ${5 - t.n === 1 ? 'try' : 'tries'} left.`;
};
ACT.lock = d => {
  d.ui.who = null;
  d.ui.pick = null;
  d.ui.panel = null;
  d.ui.sel = [];
  d.ui.off = false;
  d.ui.emergency = false;
  d.note = null;
  d.top = 1;
};
ACT.clock = d => {
  A.clock(d.ui.who);
  ok(d, S.clock[d.ui.who].out == null ? 'Clocked in.' : 'Clocked out.');
};
ACT.tabroom = (d, o) => {
  d.ui.room = o.id;
  d.ui.panel = null;
  d.ui.sel = [];
  d.note = null;
  d.ui.pickStaff = '';
};
ACT.timeoff = d => {
  d.ui.off = !d.ui.off;
  d.note = null;
};
ACT.emergency = d => {
  d.ui.emergency = !d.ui.emergency;
  d.top = 1;
};
const timeOffPanel = (d, m) => {
  const list = S.off.filter(o => o.staff === m.id && o.to >= S.day),
    dflt = openDay(addDays(monday(S.day), 13), 1);
  return `<section class="card"><div class="phead"><h2>Time off</h2>${btn('Close', 'timeoff', {}, 'small')}</div>${list.length ? `<ul class="plain">${list.map(o => `<li>${o.from === o.to ? D.day(o.from) : `${D.day(o.from)} to ${D.day(o.to)}`}: <b>${{ asked: 'waiting for the director', yes: 'approved', no: 'declined' }[o.state]}</b></li>`).join('')}</ul>` : empty("You haven't asked for any time off to come.")}${form(d, 'askoff', {}, x => `<div class="cols">${x.text('from', 'First day off', dflt, { type: 'date' })}${x.text('to', 'Last day off', dflt, { type: 'date' })}${x.text('note', 'Note for the director (optional)')}</div>`, 'Ask for time off')}</section>`;
};
SEND.askoff = (d, v) => {
  if (!v.from || v.from <= S.day) return 'Choose a day after today.';
  const to = v.to || v.from;
  if (to < v.from) return "The last day can't be before the first.";
  if (S.off.some(o => o.staff === d.ui.who && o.state !== 'no' && o.from <= to && o.to >= v.from)) return 'You already asked for one of those days.';
  A.askOff(d.ui.who, v.from, to, v.note.trim());
  ok(d, `Asked for ${v.from === to ? D.day(v.from) : `${D.day(v.from)} to ${D.day(to)}`}. The director will decide.`);
};

function roomPanel(d, rid, x) {
  const r = x.r,
    ks = allKids(r.centre)
      .filter(k => (S.att[k.id].st === 'in' ? S.att[k.id].room === rid : k.room === rid))
      .sort((a, b) => a.name.localeCompare(b.name)),
    sel = (d.ui.sel ||= []),
    others = staffOf(r.centre).filter(m => m.pin && S.on[m.id] !== rid);
  const state = x.over
    ? ['bad', 'Over ratio.']
    : x.limit && !x.empty
      ? ['warn', 'At the limit: one more child needs another staff member or a smaller group.']
      : x.empty
        ? ['', 'Nobody here now.']
        : ['good', 'Within ratio.'];
  return `<section class="ratio ${state[0]}" aria-live="polite"><div><h1>${esc(r.name)}</h1><p class="nums"><b>${n1(x.kids.length, 'child', 'children')} here</b><b>${x.counting} staff counting</b><b>${x.needed} needed</b></p><p class="rule">${esc(x.line)}</p></div><p class="state">${state[0] === 'bad' ? icon('alert', 22) : state[0] === 'good' ? icon('check', 22) : ''}${state[1]}</p></section>
  ${x.msgs.map(m => box(m.bad ? 'bad' : 'warn', `<p>${icon('alert')}<span><b>${esc(m.text)}</b> <span class="src">${esc(m.src)}</span></span></p>`, m.bad ? 'alert' : '')).join('')}
  <section class="tstaff"><h2>Staff in ${esc(r.name)}</h2>${x.adults.length ? `<ul>${x.adults.map(m => `<li>${avatar(m.name, 'sm', 'blue')}<b>${esc(m.name)}</b>${btn('Sign out', 'staffout', { id: m.id }, 'small')}</li>`).join('')}</ul>` : empty('Nobody is signed in to this room.')}
  <div class="pick"><label class="f"><span class="fl">Staff member</span><select data-ch="pickstaff"><option value="">Choose a person</option>${others.map(m => `<option value="${m.id}"${d.ui.pickStaff === m.id ? ' selected' : ''}>${esc(m.name)}${S.on[m.id] ? ` (in ${esc(room(S.on[m.id]).name)})` : ''}</option>`).join('')}</select></label>${btn(`Sign in to ${esc(r.name)}`, 'staffin')}</div></section>
  <section class="tkids"><div class="phead"><h2>Children</h2>${P.emergencyRecords ? btn('Emergency records', 'emergency', {}, 'small') : ''}</div>
  <div class="selbar ${sel.length ? 'some' : ''}"><b>${sel.length} selected</b><fieldset class="acts" aria-label="What to do with the children selected"${sel.length ? '' : ' disabled'}>${btn('Check in selected', 'selin', {}, 'small')}${ks.some(k => k.school) ? btn('Selected left for school', 'selschool', {}, 'small') : ''}${btn('Add to the report of selected', 'panel', { t: 'report', sel: 1 }, 'small')}${btn('Add a photo of selected', 'panel', { t: 'photo', sel: 1 }, 'small')}${btn('Log an observation of selected', 'panel', { t: 'obs', sel: 1 }, 'small')}${btn('Mark selected absent', 'panel', { t: 'absent', sel: 1 }, 'small')}<label class="f inline"><span class="fl">Move to</span><select data-ch="move"><option value="">Choose a room</option>${roomsOf(
    r.centre,
  )
    .filter(q => q.id !== rid)
    .map(q => `<option value="${q.id}">${esc(q.name)}</option>`)
    .join('')}</select></label></fieldset></div>
  ${d.ui.panel?.sel && sel.length ? `<div class="card panel">${PANELS[d.ui.panel.t](d, sel)}</div>` : ''}
  <ul class="kids">${ks.map(k => kidCard(d, k, sel)).join('')}</ul></section>`;
}
function kidCard(d, k, sel) {
  const a = S.att[k.id],
    inn = a.st === 'in',
    p = d.ui.panel,
    open = p && !p.sel && p.k === k.id,
    unread = S.msgs[k.id].filter(m => m.from === 'family' && !m.seen).length,
    nap = openNap(k.id),
    sl = sleepLate(k.id),
    med = S.auths
      .filter(x => x.kid === k.id && x.from <= S.day && x.to >= S.day)
      .flatMap(x => x.times.filter((t, i) => t <= S.now && S.given.filter(g => g.auth === x.id).length <= i));
  const st = {
    in: `Here since ${D.time(a.since || 0)}`,
    due: 'Not here yet',
    out: `${a.to === 'on their own' ? 'Left on their own' : 'Gone home'} at ${D.time(a.out || 0)}`,
    absent: 'Absent today',
    off: "Doesn't usually come today",
    school: `Left for school at ${D.time(a.out || 0)}`,
  }[a.st];
  const tab = (t, label, extra = '') =>
    `<button type="button" class="btn small ${open && p.t === t ? 'on' : ''}" data-a="panel" data-t="${t}" data-k="${k.id}" aria-expanded="${!!(open && p.t === t)}">${label}${extra}</button>`;
  return `<li class="kid ${inn ? '' : 'away'} ${open ? 'open' : ''}"><div class="ktop"><label class="pickk"><input type="checkbox" data-ch="sel" data-id="${k.id}"${sel.includes(k.id) ? ' checked' : ''} aria-label="Select ${esc(k.name)}">${avatar(k.name)}</label><div class="kname"><b>${esc(k.name)}</b><span class="muted">${esc(st)}</span><span class="flags">${flags(k)}${nap ? chip(`${icon('moon', 14)}Asleep since ${D.time(nap.t)}`, 'blue') : ''}${sl ? chip(sl.late ? `Sleep check was due at ${D.time(sl.due)}` : `Next sleep check by ${D.time(sl.due)}`, sl.late ? 'bad' : '') : ''}${med.length ? chip(`${icon('pill', 14)}Medication due at ${D.time(med[0])}`, 'warn') : ''}</span></div></div>
  <div class="kacts">${inn ? tab('checkout', 'Check out') + tab('report', 'Report', S.entries[k.id].length ? `<span class="n">${S.entries[k.id].length}</span>` : '') + tab('incident', 'Incident') + tab('med', 'Medication') : btn('Check in', 'checkin', { id: k.id }, `small ${a.st === 'due' || a.st === 'school' ? 'main' : ''}`)}${tab('msgs', 'Messages', unread ? `<span class="n hot">${unread}</span>` : '')}</div>
  ${open ? `<div class="panel">${PANELS[p.t](d, [k.id])}</div>` : ''}</li>`;
}
ACT.pickstaff = (d, o) => {
  d.ui.pickStaff = o.value;
};
ACT.staffin = d => {
  const m = staff(d.ui.pickStaff);
  if (!m) {
    d.note = { text: 'Choose a person first.', bad: 1 };
    return;
  }
  const r = room(d.ui.room);
  A.staffIn(m.id, r.id, by$(d));
  d.ui.pickStaff = '';
  ok(d, `${m.name} is signed in to ${r.name}.`);
};
ACT.staffout = (d, o) => {
  const from = S.on[o.id];
  A.staffOut(o.id, by$(d));
  if (roomNow(from).over) S.steps.over = 1;
  ok(d, `${staff(o.id).name} is signed out of ${room(from).name}.`);
};
ACT.sel = (d, o) => {
  const l = (d.ui.sel ||= []),
    i = l.indexOf(o.id);
  if (i < 0) l.push(o.id);
  else l.splice(i, 1);
  if (!l.length && d.ui.panel?.sel) d.ui.panel = null;
};
ACT.checkin = (d, o) => {
  A.checkIn(o.id, d.ui.room, by$(d));
  ok(d, `${kid(o.id).name} is checked in.`);
  if (o.id === P.kid) nudge('parent', `${theirs()} was checked in`);
};
/* "Checked in: 3 children. 1 child was already here." */
const summary = (done, list, all, one, more) =>
  `${done}: ${n1(list.length, 'child', 'children')}.${all.length > list.length ? ` ${all.length - list.length === 1 ? `1 child ${one}` : `${all.length - list.length} children ${more}`}.` : ''}`;
ACT.selin = d => {
  const all = d.ui.sel,
    l = all.filter(k => S.att[k].st !== 'in');
  l.forEach(k => A.checkIn(k, d.ui.room, by$(d)));
  d.ui.sel = [];
  ok(d, summary('Checked in', l, all, 'was already here', 'were already here'));
};
ACT.selschool = d => {
  const all = d.ui.sel,
    here = all.filter(k => S.att[k].st === 'in'),
    l = here.filter(k => kid(k).school),
    stay = here.filter(k => !kid(k).school);
  l.forEach(k => A.checkOut(k, { how: 'school' }, by$(d)));
  d.ui.sel = [];
  ok(
    d,
    summary('Left for school', l, [...l, ...all.filter(k => !here.includes(k))], 'was not checked in', 'were not checked in') +
      (stay.length ? ` Still checked in, because no parent allowed it: ${stay.map(k => kid(k).name).join(', ')}.` : ''),
  );
};
ACT.move = (d, o) => {
  const all = d.ui.sel,
    l = all.filter(k => S.att[k].st === 'in');
  if (!o.value) return;
  l.forEach(k => A.move(k, o.value, by$(d)));
  d.ui.sel = [];
  ok(d, summary(`Moved to ${room(o.value).name}`, l, all, 'was not checked in, so not moved', 'were not checked in, so not moved'));
};
ACT.panel = (d, o) => {
  const p = d.ui.panel,
    same = p && p.t === o.t && p.k === o.k && !!p.sel === !!o.sel;
  d.ui.panel = same ? null : { t: o.t, k: o.k, sel: o.sel ? 1 : 0 };
  if (!same && o.sel) d.scrollTo = '.tkids > .panel';
  d.ui.blocked = null;
  d.ui.editing = null;
  d.ui.adding = null;
  d.note = null;
  if (!same && o.t === 'msgs')
    S.msgs[o.k].forEach(m => {
      if (m.from === 'family') m.seen = true;
    });
};
ACT.closepanel = d => {
  d.ui.panel = null;
  d.ui.blocked = null;
  d.ui.editing = null;
};
const names = ids => esc(listOf(ids.map(k => kid(k).name)));
const cancel = btn('Cancel', 'closepanel');
const KINDS = ['Meal', 'Drink', 'Nap', 'Diaper', 'Toilet', 'Mood', 'Activity', 'Health', 'Note', 'Supply alert'];
const mealNow = () => (S.now < 570 ? 'Breakfast' : S.now < 660 ? 'Morning snack' : S.now < 840 ? 'Lunch' : 'Afternoon snack');
const menuFood = meal => (S.menus[P.main][S.day] || [])[MEALS.indexOf(meal)] || '';
const PANELS = {
  report(d, ids) {
    const one = ids.length === 1 && !d.ui.panel.sel,
      k = kid(ids[0]),
      list = one ? S.entries[k.id] : [],
      ed = d.ui.editing && list.find(e => e.id === d.ui.editing),
      add = !one || !list.length || d.ui.adding || ed;
    return `<h3>${one ? `${esc(k.name)}'s report` : `Add to the report of ${names(ids)}`}</h3>${
      one
        ? list.length
          ? `<ul class="entries">${list
              .map(
                e =>
                  `<li><time>${D.time(e.t)}</time><div><b>${esc(entryWords(e))}</b><span class="muted">by ${esc(e.by)}${
                    e.checks?.length
                      ? `. Checked ${e.checks
                          .map(c => D.time(c.t))
                          .slice(-3)
                          .join(', ')}, last ${esc(e.checks[e.checks.length - 1].pos)}`
                      : ''
                  }</span></div><div class="acts">${e.kind === 'Nap' && e.end == null ? btn('Awake now', 'wake', { k: k.id }, 'small') + btn('Sleep check', 'sleepcheck', { k: k.id }, 'small') : ''}${btn('Change', 'edit', { id: e.id }, 'small')}${btn('Remove', 'unentry', { k: k.id, id: e.id }, 'small')}</div></li>`,
              )
              .join('')}</ul>`
          : empty("Nothing in today's report yet.")
        : ''
    }
    ${add ? entryForm(d, ids, ed) : `<div class="acts">${btn('Add an entry', 'adding', {}, 'main')}${btn('Close the report', 'closepanel')}</div>`}`;
  },
  checkout(d, ids) {
    const k = kid(ids[0]),
      never = k.contacts.filter(c => c.pickup === 'never'),
      b = d.ui.blocked && k.contacts.find(c => c.id === d.ui.blocked);
    return `<h3>Check out ${esc(k.name)}</h3>${never.map(c => box('bad', `<p>${icon('stop')}<span><b>Never release ${esc(k.name)} to ${esc(c.name)} (${esc(c.rel)}).</b> ${esc(c.note)}</span></p>`)).join('')}
    ${
      !b
        ? ''
        : b.pickup === 'never'
          ? box(
              'alarm',
              `<p>${icon('stop', 26)}<span><b>Do not release ${esc(k.name)} to ${esc(b.name)}.</b> ${esc(b.name)} may not pick up ${esc(k.name)}: ${esc(b.note)} <b>Keep ${esc(k.name)} with you and tell the director now.</b></span></p>`,
              'alert',
            )
          : box(
              'warn',
              `<p>${icon('stop')}<span><b>${esc(b.name)} isn't on ${esc(k.name)}'s pickup list.</b> Don't release ${esc(k.name)} until a guardian confirms; a director can add ${esc(b.name)} to the list.</span></p>`,
              'alert',
            )
    }
    <p>Who has come for ${esc(k.name)}?</p><ul class="mates">${k.contacts.map(c => `<li class="${c.pickup === 'never' ? 'no' : ''}">${avatar(c.name, '', 'rose')}<div><b>${esc(c.name)}</b><span class="muted">${esc(c.rel)}${c.phone ? ` · ${esc(c.phone)}` : ''}</span><span class="${c.pickup === 'yes' ? 'okt' : 'badt'}">${{ yes: 'On the pickup list', no: 'Not on the pickup list', never: 'May not pick up' }[c.pickup]}</span></div>${c.pickup === 'yes' ? btn(`Release to ${esc(c.name)}`, 'release', { k: k.id, c: c.id }, 'main small') : btn(`${esc(c.name)} is here`, 'refuse', { k: k.id, c: c.id }, 'small')}</li>`).join('')}</ul>
    ${k.alone ? `<p class="muted">May leave on their own from ${D.time(k.alone.from)}. ${esc(k.alone.note)}</p>` : ''}<div class="acts">${k.alone && S.now >= k.alone.from ? btn('Left on their own', 'alone', { k: k.id }) : ''}${k.school && S.now < 720 ? btn('Left for school', 'school', { k: k.id }) : ''}${cancel}</div>`;
  },
  incident(d, ids) {
    const k = kid(ids[0]);
    return `<h3>Incident report for ${esc(k.name)}</h3>${form(d, 'incident', { k: k.id }, x => `<div class="cols">${x.text('at', 'When it happened', hhmm(Math.max(OPENS, S.now - 5)), { type: 'time' })}${x.text('where', 'Where', 'The yard')}</div>${x.area('what', 'What happened', 'Tripped on the edge of the sandbox and scraped a knee.', 2)}${x.text('injury', 'Injury (leave empty if there was none)', 'A small scrape on the left knee.')}${x.text('aid', 'First aid given', 'Cleaned with water and covered with a bandage.')}${x.text('told', 'Who at the centre was told (for example, the director)', P.people.director.name)}`, 'Save the incident report', cancel)}`;
  },
  med(d, ids) {
    const k = kid(ids[0]),
      list = S.auths.filter(x => x.kid === k.id && x.from <= S.day && x.to >= S.day);
    if (!list.length)
      return `<h3>Medication for ${esc(k.name)}</h3><p>No medication is authorized for ${esc(k.name)} today, so none can be given. A guardian authorizes medication on the family pages.</p>${btn('Close', 'closepanel')}`;
    return `<h3>Medication for ${esc(k.name)}</h3>${form(
      d,
      'dose',
      { k: k.id },
      x =>
        `${x.radios(
          'which',
          'Which medication',
          list.map(a => [
            a.id,
            `<b>${esc(a.name)}</b>: ${esc(a.amount)} at ${a.times.map(D.time).join(', ')}${a.note ? `. ${esc(a.note)}` : ''}${S.given
              .filter(g => g.auth === a.id)
              .map(g => `<span class="sub okt">Given at ${D.time(g.t)} by ${esc(g.by)}</span>`)
              .join('')}`,
          ]),
          list.length === 1 ? list[0].id : '',
          { cls: 'col' },
        )}<div class="cols">${x.text('at', 'Given at', hhmm(S.now), { type: 'time' })}${x.text('note', 'Note (optional)')}</div>`,
      'Record the dose',
      cancel,
    )}`;
  },
  msgs(d, ids) {
    const k = kid(ids[0]);
    return `<h3>Messages with ${esc(k.name)}'s family</h3>${S.msgs[k.id].length ? thread(k.id, 'staff') : empty('No messages yet.')}${form(d, 'tabreply', { k: k.id }, x => x.area('text', `${S.msgs[k.id].length ? 'Reply' : 'Write'} to ${esc(k.name)}'s family`, '', 2), S.msgs[k.id].length ? 'Send the reply' : 'Send the message', btn('Close the messages', 'closepanel'))}`;
  },
  photo(d, ids) {
    const no = ids.filter(k => !kid(k).consent.ok);
    return `<h3>In the photo: ${names(ids)}</h3>${
      no.length
        ? box(
            'bad',
            `<p>${icon('camera')}<span><b>No photos of ${names(no)}.</b> The family didn't agree to photos, so take ${no.length === 1 ? 'this child' : 'these children'} out of the selection first.</span></p>`,
          ) + cancel
        : form(
            d,
            'photo',
            {},
            x =>
              `${x.radios(
                'img',
                'Take or choose the photo (this demo has drawings to pick from)',
                Object.entries(PHOTOS).map(([id, p]) => [id, `${picture(id)}<span>${esc(p[0])}</span>`]),
                'water',
                { cls: 'pics' },
              )}${x.text('text', 'Caption (optional)', '', { ph: 'For example, scooping ice at the water table' })}`,
            'Save the photo',
            cancel,
          )
    }`;
  },
  obs(d, ids) {
    return `<h3>Observation of ${names(ids)}</h3>${form(d, 'tabobs', {}, x => `${x.area('text', 'What you saw', '', 3)}${x.checks('goals', P.goalWords.shows, P.goals)}${x.check('shared', `Share with the ${ids.length > 1 ? 'families' : 'family'}`, true)}`, 'Log the observation', cancel)}`;
  },
  absent(d, ids) {
    return `<h3>Mark absent: ${names(ids)}</h3>${form(d, 'absent', {}, x => x.text('why', 'Reason for absence (optional)', '', { ph: 'For example, a cold' }), 'Mark selected absent', cancel)}`;
  },
};
function entryForm(d, ids, ed) {
  const e = ed || {},
    key = ed ? 'change' : 'entry';
  return form(
    d,
    'entry',
    { id: ed ? ed.id : ids.join('-'), ed: ed ? 1 : 0 },
    x => {
      const kind = ed ? ed.kind : x.v('kind', 'Meal'),
        nap = ids.length === 1 && openNap(ids[0]);
      const f = {
        Meal: () => {
          const meal = x.v('meal', e.meal || mealNow());
          return `<div class="cols">${x.select('meal', 'Which meal', MEALS, e.meal || mealNow(), { live: 1 })}${x.text('food', 'Food (from the menu)', e.food ?? menuFood(meal))}</div>${x.radios('ate', 'How much was eaten', EATEN, e.ate || 'All')}`;
        },
        Drink: () =>
          `<div class="cols">${x.text('ml', 'How much, in ml', e.ml || '120', { mode: 'numeric' })}${x.text('what', 'What', e.what || 'milk')}</div>`,
        Nap: () =>
          ed
            ? `<div class="cols">${x.text('t', 'Fell asleep', hhmm(e.t), { type: 'time' })}${x.text('end', 'Woke up (leave empty while asleep)', e.end == null ? '' : hhmm(e.end), { type: 'time' })}</div>`
            : nap
              ? `<p class="muted">Asleep since ${D.time(nap.t)}. Use "Awake now" above when the nap ends.</p>`
              : `<div class="cols">${x.text('t', 'Fell asleep', hhmm(S.now), { type: 'time' })}${x.text('end', 'Woke up (leave empty while asleep)', '', { type: 'time' })}</div>`,
        Diaper: () =>
          x.radios(
            'result',
            'Diaper',
            ['dry', 'wet', 'bowel movement', 'wet and bowel movement'].map(v => [v, cap(v)]),
            e.result || 'wet',
          ),
        Toilet: () =>
          x.radios(
            'result',
            'Toilet',
            ['dry', 'wet', 'bowel movement', 'tried', 'accident'].map(v => [v, cap(v)]),
            e.result || 'wet',
          ),
        Mood: () =>
          x.radios(
            'mood',
            'Mood',
            ['happy', 'calm', 'tired', 'fussy', 'upset'].map(v => [v, cap(v)]),
            e.mood || 'happy',
          ),
        Activity: () => x.text('text', 'What they did', e.text ?? (S.plan.find(p => p.room === d.ui.room && p.day === S.day)?.title || '')),
        Health: () =>
          `<div class="cols">${x.text('temp', 'Temperature in °C (optional)', e.temp || '', { mode: 'decimal' })}${x.text('text', 'What you noticed', e.text || '')}</div>`,
        Note: () => x.area('text', 'Note', e.text || '', 2),
        'Supply alert': () => x.select('text', 'Please bring', ['diapers', 'wipes', 'diaper cream', 'formula', 'a change of clothes'], e.text || 'diapers'),
      }[kind]();
      return `${ed ? '' : x.radios('kind', 'What', KINDS, 'Meal', { live: 1, cls: 'pills' })}${f}<p class="muted">The family sees this as soon as it's saved.</p>`;
    },
    ed ? 'Save the change' : 'Save',
    ed || S.entries[ids[0]].length ? btn('Cancel', ed || d.ui.adding ? 'stopedit' : 'closepanel') : cancel,
  );
}
ACT.adding = d => {
  d.ui.adding = 1;
};
ACT.edit = (d, o) => {
  d.ui.editing = o.id;
  d.ui.adding = null;
};
ACT.stopedit = d => {
  d.ui.editing = null;
  d.ui.adding = null;
};
ACT.unentry = (d, o) => A.removeEntry(o.k, o.id, by$(d));
ACT.wake = (d, o) => A.wake(o.k, by$(d));
ACT.sleepcheck = (d, o) => {
  A.sleepCheck(o.k, 'on their back', by$(d));
  ok(d, `Sleep check recorded at ${D.time(S.now)}.`);
};
ACT.release = (d, o) => {
  const c = kid(o.k).contacts.find(x => x.id === o.c);
  A.checkOut(o.k, { how: 'pickup', to: o.c }, by$(d));
  d.ui.panel = null;
  d.ui.blocked = null;
  ok(d, `${kid(o.k).name} released to ${c.name}.`);
};
ACT.refuse = (d, o) => {
  d.ui.blocked = o.c;
  S.steps.blocked = 1;
};
ACT.alone = (d, o) => {
  A.checkOut(o.k, { how: 'alone' }, by$(d));
  d.ui.panel = null;
  ok(d, `${kid(o.k).name} left on their own.`);
};
ACT.school = (d, o) => {
  A.checkOut(o.k, { how: 'school' }, by$(d));
  d.ui.panel = null;
  ok(d, `${kid(o.k).name} left for school.`);
};
SEND.entry = (d, v, o) => {
  const ids = d.ui.panel.sel ? d.ui.sel : [d.ui.panel.k],
    ed = o.ed === '1' ? S.entries[ids[0]].find(e => e.id === o.id) : null,
    kind = ed ? ed.kind : v.kind,
    e = { kind };
  if (kind === 'Meal') Object.assign(e, { meal: v.meal, food: v.food.trim(), ate: v.ate });
  if (kind === 'Drink') {
    const ml = parseInt(v.ml, 10);
    if (!(ml > 0 && ml <= 1000)) return 'Enter how much in ml, up to 1000.';
    Object.assign(e, { ml, what: v.what.trim() });
  }
  if (kind === 'Nap') {
    if (!v.t) return ids.length === 1 && openNap(ids[0]) ? 'A nap is already going on.' : 'Enter when the nap started.';
    const t = toMins(v.t),
      end = v.end ? toMins(v.end) : null;
    if (t > S.now || (end != null && end > S.now)) return 'That time is later than now.';
    if (end != null && end <= t) return 'The nap ends after it starts.';
    Object.assign(e, { t, end });
  }
  if (kind === 'Diaper' || kind === 'Toilet') e.result = v.result;
  if (kind === 'Mood') e.mood = v.mood;
  if (['Activity', 'Note'].includes(kind)) {
    if (!v.text.trim()) return 'Write something first.';
    e.text = v.text.trim();
  }
  if (kind === 'Supply alert') e.text = v.text;
  if (kind === 'Health') {
    const t = v.temp ? num(v.temp) : 0;
    if (v.temp && !(t >= 34 && t <= 42)) return 'Enter a temperature between 34 and 42 °C.';
    if (!t && !v.text.trim()) return 'Write what you noticed, or a temperature.';
    e.temp = t || '';
    e.text = v.text.trim();
  }
  if (ed) A.changeEntry(ids[0], ed.id, e, by$(d));
  else
    for (const k of ids) {
      if (S.att[k].st !== 'in' && !d.ui.panel.sel) return `${kid(k).name} isn't here.`;
      if (S.att[k].st === 'in') A.entry(k, e, by$(d));
    }
  d.ui.editing = null;
  d.ui.adding = null;
  if (d.ui.panel.sel) {
    d.ui.panel = null;
    d.ui.sel = [];
  }
  ok(
    d,
    ed
      ? 'Changed. The family sees it now.'
      : ids.length > 1
        ? `Saved for ${n1(ids.length, 'child', 'children')}. Their families see it now.`
        : 'Saved. The family sees it now.',
  );
};
SEND.incident = (d, v, o) => {
  const t = toMins(v.at);
  if (!(t <= S.now)) return 'Enter a time today that has passed.';
  if (!v.what.trim()) return 'Say what happened.';
  if (!v.where.trim()) return 'Say where it happened.';
  if (!v.told.trim()) return 'Say who at the centre was told.';
  A.incident(
    { kid: o.k, at: stamp(S.day, t), where: v.where.trim(), what: v.what.trim(), injury: v.injury.trim(), aid: v.aid.trim(), told: v.told.trim() },
    by$(d),
  );
  d.ui.panel = null;
  ok(d, `The incident report for ${kid(o.k).name} is saved, and the family is asked to sign it.`);
};
SEND.dose = (d, v, o) => {
  const a = S.auths.find(x => x.id === v.which);
  if (!a) return 'Choose which medication was given.';
  const t = toMins(v.at);
  if (!(t >= 0)) return 'Choose when it was given.';
  if (t > S.now) return 'That time is later than now. Choose when it was given.';
  A.give(a.id, t, v.note.trim(), by$(d));
  d.ui.panel = null;
  ok(d, `${a.name} for ${kid(o.k).name}: recorded at ${D.time(t)}.`);
};
SEND.tabreply = (d, v, o) => {
  if (!v.text.trim()) return 'Write the message first.';
  A.message(o.k, 'staff', by$(d), v.text.trim());
  ok(d, 'Sent. The family sees it now.');
};
SEND.photo = (d, v) => {
  const ids = d.ui.sel;
  A.photo({ kids: [...ids], img: v.img, text: v.text.trim(), by: by$(d) });
  d.ui.panel = null;
  d.ui.sel = [];
  ok(d, `The photo is shared with ${ids.length === 1 ? `${kid(ids[0]).first}'s family` : `the families of ${listOf(ids.map(k => kid(k).first))}`}.`);
};
SEND.tabobs = (d, v) => {
  if (!v.text.trim()) return 'Write what you saw.';
  if (P.goalWords.needed && !v.goals?.length) return P.goalWords.needed;
  A.observe({ kids: [...d.ui.sel], text: v.text.trim(), goals: v.goals || [], shared: !!v.shared }, by$(d));
  d.ui.panel = null;
  d.ui.sel = [];
  ok(d, 'The observation is logged.');
};
SEND.absent = (d, v) => {
  const all = d.ui.sel,
    l = all.filter(k => S.att[k].st !== 'in');
  l.forEach(k => A.absent(k, v.why.trim(), by$(d)));
  d.ui.panel = null;
  d.ui.sel = [];
  ok(d, summary('Marked absent', l, all, 'was checked in, so not marked absent', 'were checked in, so not marked absent'));
};
/* The educator's few pages in a browser. */
const educatorWeb = d => {
  const keep = d.route;
  d.route = { ...(d.ui.web ||= { page: 'rooms' }) };
  const html = office(d);
  d.route = keep;
  return html;
};

/* The phones: a parent's family pages and mail, and the pages a new family opens from a link. */
const pcrumb = (label, page) => back(label, page);
function phone(d) {
  const mail = d.p === 'parent' ? 'parent' : 'family',
    unread = S.mail[mail].filter(m => !m.read).length,
    app = d.route.app === 'mail' ? 'mail' : 'web';
  const body = app === 'mail' ? mailApp(d, mail) : d.p === 'parent' ? parentPages(d) : newFamilyPages(d);
  return `<div class="app ph ${d.p}">${body}</div><nav class="dock" aria-label="Apps on the phone"><button type="button" data-a="app" data-app="web" aria-pressed="${app === 'web'}">${icon(d.p === 'parent' ? 'home' : 'note', 22)}<span>${d.p === 'parent' ? 'Alaga' : "Centre's pages"}</span></button><button type="button" data-a="app" data-app="mail" aria-pressed="${app === 'mail'}">${icon('mail', 22)}<span>Mail</span>${unread ? `<i class="n hot">${unread}</i>` : ''}</button></nav>`;
}
ACT.app = (d, o) => {
  d.note = null;
  d.top = 1;
  if (o.app === 'mail') {
    d.back = d.route.app === 'mail' ? d.back : { ...d.route };
    d.route = { app: 'mail', page: 'mail' };
  } else d.route = d.back ? { ...d.back } : { page: START[d.p] };
};
const mailBody = m => {
  const open = `<p>${btn(esc(m.link.text), 'openlink', { to: m.link.to, id: m.link.id ?? '' }, 'main')}</p>${m.aside ? `<p class="muted">${esc(m.aside)}</p>` : ''}`;
  return m.body.map(b => (b === LINK ? open : `<p>${nl(b)}</p>`)).join('') + (m.body.includes(LINK) ? '' : open);
};
/* The first words of an email, for the inbox. */
const peek = m =>
  m.body
    .filter(b => b !== LINK)
    .join(' ')
    .slice(0, 160);
function mailApp(d, who) {
  const list = S.mail[who],
    m = list.find(x => x.id === d.route.id);
  if (m)
    return `<header class="mhead">${back('Inbox', 'mail', { app: 'mail' })}</header><article class="msg"><h1>${esc(m.subject)}</h1><p class="muted">${esc(ours())} · ${D.at(m.at)}</p>${mailBody(m)}</article>`;
  return `<header class="mhead"><h1>Inbox</h1></header>${list.length ? `<ul class="inbox">${list.map(x => `<li><button type="button" class="${x.read ? '' : 'new'}" data-a="mail" data-id="${x.id}"><span class="from"><b>${esc(ours())}</b><time>${dayOf(x.at) === S.day ? D.time(minsOf(x.at)) : D.short(dayOf(x.at))}</time></span><span class="subj">${esc(x.subject)}</span><span class="peek">${esc(peek(x))}</span></button></li>`).join('')}</ul>` : `<p class="muted pad">Nothing here yet. Emails from the centre arrive here.</p>`}`;
}
ACT.mail = (d, o) => {
  const who = d.p === 'parent' ? 'parent' : 'family';
  S.mail[who].find(m => m.id === o.id).read = true;
  d.route = { app: 'mail', page: 'mail', id: o.id };
  d.top = 1;
};
ACT.openlink = (d, o) => {
  d.route = { page: o.to === 'home' ? 'home' : o.to, ...(o.id ? { id: o.id } : {}) };
  d.top = 1;
  d.note = null;
};

const FAM = {};
function parentPages(d) {
  let page = d.route.page;
  if (!FAM[page] || P.without.includes(page)) page = 'child';
  return `<header class="fhead"><button type="button" class="ahome" data-a="go" data-page="home" aria-label="Alaga: My children">${MARK}<b class="aname">Alaga</b></button><span class="aorg">${esc(P.org)}</span></header><div class="fpage" data-page="${page}">${notice(d)}${FAM[page](d)}</div>`;
}
const familyAnn = () => S.ann.filter(a => a.centre === P.main && a.wait == null && (a.to === 'all' || a.to === kid(P.kid).room) && a.at > nowAt() - 43200);
const annCards = list =>
  list
    .map(
      a =>
        `<section class="card tint"><p><b>${esc(a.title)}</b></p><p class="muted">${esc(a.by)}, ${esc(ours())} · ${D.day(dayOf(a.at))}, ${D.time(minsOf(a.at))}</p><p>${nl(a.text)}</p></section>`,
    )
    .join('');
const myDocs = () => S.docs.filter(x => x.centre === P.main),
  unsignedDocs = () => myDocs().filter(x => !x.signed[P.kid]).length;
const newReplies = () => S.msgs[P.kid].filter(m => m.from === 'staff' && !m.seen).length;
const tag = (n, one, many) => (n ? `<i class="n hot" aria-label="${n1(n, one, many)}">${n}</i>` : '');
const row = (label, page, extra = '', o = {}) =>
  `<li><button type="button" class="rowbtn" data-a="go" data-page="${page}"${at$(o)}><span>${label}</span>${extra}${icon('next', 18)}</button></li>`;
FAM.home = d => {
  const k = kid(P.kid),
    a = S.att[P.kid],
    ann = familyAnn(),
    owe = owedBy(P.kid);
  return `<h1>My children</h1><button type="button" class="person card" data-a="go" data-page="child">${avatar(k.name, 'lg', 'rose')}<span><b>${esc(k.name)}</b><span class="muted">${ageText(k.dob, S.day)} · ${esc(room(k.room).name)}</span><span class="${a.st === 'in' ? 'okt' : 'muted'}">${statusLine(a)}</span></span></button>
  <ul class="menu">${row('Documents', 'documents', unsignedDocs() ? `<b class="warnt">${n1(unsignedDocs(), 'document')} to sign</b>` : '<span class="muted">All signed</span>')}${row('Menu', 'menu', '<span class="muted">This month</span>')}${!P.billing ? '' : row('Invoices', 'invoices', owe > 0.004 ? `<b class="warnt">${money(owe)} to pay</b>` : '<span class="muted">You owe nothing</span>')}${row('Emails and notifications', 'email')}</ul>
  <h2>Announcements</h2>${ann.length ? annCards(ann) : empty('No announcements from the centre in the last 30 days.')}`;
};
const statusLine = a =>
  ({
    in: `At the centre since ${D.time(a.spans?.at(-1)[0] ?? 0)}`,
    out: `Left the centre at ${D.time(a.out || 0)}`,
    absent: 'Marked absent today',
  })[a.st] || 'Not checked in today';
FAM.child = d => {
  const k = kid(P.kid),
    a = S.att[P.kid],
    supply = S.entries[P.kid].filter(e => e.kind === 'Supply alert'),
    inc = S.inc.filter(i => i.kid === P.kid),
    tl = timeline(P.kid),
    meds = S.auths.filter(x => x.kid === P.kid && x.to >= S.day),
    ph = S.photos.filter(p => p.kids.includes(P.kid)),
    past = pastDays(P.kid, d.open.allreports ? 40 : 5),
    nap = openNap(P.kid);
  return `${pcrumb('My children', 'home')}<div class="who">${avatar(k.name, 'xl', 'rose')}<div><h1>${esc(k.name)}</h1><p class="muted">${esc(room(k.room).name)}, ${esc(ours())}</p></div></div>
  ${supply.length ? `<section class="card warnb"><h2>Supply alerts</h2><ul class="plain">${supply.map(e => `<li>${esc(entryWords(e))} <span class="muted">Asked at ${D.time(e.t)}</span></li>`).join('')}</ul></section>` : ''}
  ${inc.length ? `<section class="card ${inc.some(i => !i.signed) ? 'badb' : ''}"><h2>Incident reports</h2><ul class="plain">${inc.map(i => `<li>${link(`${D.day(dayOf(i.at))}, ${D.time(minsOf(i.at))}: ${esc(i.where)}`, 'incident', { id: i.id })}<br><b class="${i.signed ? 'okt' : 'badt'}">${i.signed ? 'You signed it' : 'Please read and sign'}</b></li>`).join('')}</ul></section>` : ''}
  <section class="card today"><h2>Today</h2><p class="stat"><b>${statusLine(a)}</b></p><p class="muted">${D.day(S.day)}</p>${nap ? `<p class="chipline">${chip(`${icon('moon', 14)}Asleep now`, 'blue')}</p>` : ''}
  ${tl.length ? `<ol class="tl">${tl.map(x => `<li class="${x.t >= S.now - 1 ? 'fresh' : ''}"><time>${D.time(x.t)}</time><div>${esc(x.text)}${x.photo ? picture(x.photo.img, 'inline') : ''}</div></li>`).join('')}</ol>` : empty('Nothing yet today.')}<p class="muted live"><span class="pulse"></span>This page updates by itself.</p></section>
  <ul class="menu">${row(`Messages with ${esc(ours())}`, 'messages', tag(newReplies(), 'new reply', 'new replies'))}${row(`${esc(theirs())}'s portfolio`, 'portfolio', `<span class="muted">${S.obs.filter(o => o.shared && o.kids.includes(P.kid)).length}</span>`)}${row('Medication', 'med', meds.length ? `<span class="muted">${meds.length} authorized</span>` : '<span class="muted">None</span>')}</ul>
  <h2>Photos</h2>${ph.length ? ph.map(p => photoCard(d, p)).join('') : empty('No photos yet today.')}
  <h2>Announcements</h2>${annCards(familyAnn()) || empty('None in the last 30 days.')}
  <h2>Details</h2>${dl([
    ['Full name', esc(k.name)],
    ['Date of birth', `${D.date(k.dob)} (${ageText(k.dob, S.day)})`],
    ['Room', esc(room(k.room).name)],
    ['First day', D.date(k.start)],
    ['Your relationship', 'Mother'],
    [
      'Photos',
      k.consent.ok
        ? `Agreed by ${esc(k.consent.by)}: photos of ${esc(k.first)} may be shared with the families of the children in them.`
        : `You asked us not to share photos of ${esc(k.first)}.`,
    ],
  ])}
  <h2>Health</h2>${k.health.length ? `<ul class="plain">${k.health.map(h => `<li><b>${esc(h.kind)}: ${esc(h.what)}</b>${h.severe ? ' (severe)' : ''}. ${esc(h.todo)}</li>`).join('')}</ul>` : empty('The centre has no allergies, medical conditions or dietary needs on file.')}
  <h2>Daily reports</h2><ul class="menu">${past.map(x => row(D.dayYear(x), 'report', '', { id: x })).join('')}</ul>${d.open.allreports ? '' : btn('Show earlier days', 'allreports', {}, 'small')}<p class="muted">Something wrong or missing? Tell the centre's director, who can change it.</p>`;
};
ACT.allreports = d => {
  d.open.allreports = true;
};
const photoCard = (d, p) => {
  const liked = p.likes.includes(me(d));
  return `<figure class="photo">${picture(p.img)}<figcaption>${p.text ? `<b>${esc(p.text)}</b>` : ''}<span class="muted">${D.day(p.day)}, ${D.time(p.t)}</span></figcaption><div class="acts"><button type="button" class="btn small ${liked ? 'on' : ''}" data-a="like" data-id="${p.id}" aria-pressed="${liked}">${icon('heart', 16)}${liked ? 'You like this' : 'Like'}</button></div>${p.notes.map(n => `<p class="comment"><b>${esc(n.who)}</b> ${esc(n.text)}</p>`).join('')}${form(d, 'photonote', { id: p.id }, x => x.text('text', 'Comment', ''), 'Send the comment')}<p class="muted">Seen by the centre's staff and ${p.kids.length > 1 ? 'the families of the children in it' : `${esc(theirs())}'s family`} only.</p></figure>`;
};
ACT.like = (d, o) => A.like(o.id, me(d));
SEND.photonote = (d, v, o) => {
  if (!v.text.trim()) return 'Write a comment first.';
  A.photoNote(o.id, me(d), v.text.trim());
};
FAM.incident = d => {
  const i = S.inc.find(x => x.id === d.route.id);
  if (!i) return gone(theirs(), 'child');
  return `${pcrumb(theirs(), 'child')}<h1>Incident report for ${esc(theirs())}</h1>${dl([
    ['When', D.at(i.at)],
    ['Where', esc(i.where)],
    ['What happened', esc(i.what)],
    ['Injury', esc(i.injury || 'None')],
    ['First aid given', esc(i.aid || 'None')],
    ['Who at the centre was told', esc(i.told)],
    ['Logged by', esc(i.by)],
  ])}
  ${i.signed ? box('good', `<p>${icon('check')}<span><b>Signed by ${esc(i.signed.name)}</b> on ${D.at(i.signed.at)}.</span></p>`) : `<section class="card"><h2>Sign the report</h2><p class="muted">Signing says you have read this report. It doesn't say you agree with it: if something is wrong, tell the centre's director.</p>${form(d, 'signinc', { id: i.id }, x => `${x.check('read', 'I have read this incident report')}${x.text('name', 'Type your full name to sign', '', { ph: me(d) })}`, 'Sign the report')}</section>`}`;
};
SEND.signinc = (d, v, o) => {
  if (!v.read) return 'Tick that you have read the report.';
  if (v.name.trim().length < 3) return 'Type your full name to sign.';
  A.signIncident(o.id, v.name.trim());
  ok(d, 'Thank you. The centre can see that you signed.');
};
FAM.messages = d => {
  if (d.live)
    S.msgs[P.kid].forEach(m => {
      if (m.from === 'staff') m.seen = true;
    });
  return `${pcrumb(kid(P.kid).name, 'child')}<h1>Messages about ${esc(theirs())}</h1><p class="muted">The centre's staff and ${esc(theirs())}'s guardians see these messages. For anything urgent, call the centre.</p>${S.msgs[P.kid].length ? thread(P.kid, 'family') : empty('No messages yet.')}${form(d, 'famsg', {}, x => x.area('text', `Write to ${esc(ours())}`, '', 3), 'Send')}`;
};
SEND.famsg = (d, v) => {
  if (!v.text.trim()) return 'Write a message first.';
  A.message(P.kid, 'family', me(d), v.text.trim());
  ok(d, 'Sent. The classroom tablet shows it now.');
};
FAM.portfolio = d => {
  const list = S.obs.filter(o => o.shared && o.kids.includes(P.kid)).sort((a, b) => (a.day < b.day ? 1 : -1)),
    ms = [...new Set(list.map(o => monthOf(o.day)))];
  return `${pcrumb(kid(P.kid).name, 'child')}<h1>${esc(theirs())}'s portfolio</h1><p class="muted">${P.portfolio(esc(theirs()))}</p>${
    ms
      .map(
        m =>
          `<h2>${D.month(m)}</h2>${list
            .filter(o => monthOf(o.day) === m)
            .map(
              o =>
                `<section class="card"><p><b>${D.day(o.day)}</b></p><p class="flags">${o.goals.map(g => chip(g, 'blue')).join('')}</p><p>${esc(o.text)}</p></section>`,
            )
            .join('')}`,
      )
      .join('') || empty('Nothing yet.')
  }`;
};
FAM.report = d => {
  const x = d.route.id;
  if (!/^\d{4}-\d\d-\d\d$/.test(x || '') || !kid(P.kid).week[dow(x)]) return gone(kid(P.kid).name, 'child');
  return `${pcrumb(kid(P.kid).name, 'child')}<h1>${esc(theirs())}'s day</h1><p class="muted">${esc(ours())}, ${D.dayYear(x)}</p><section class="card"><ol class="tl">${pastReport(
    P.kid,
    x,
  )
    .map(e => `<li><time>${D.time(e.t)}</time><div>${esc(e.text)}</div></li>`)
    .join('')}</ol></section>`;
};
FAM.med = d => {
  const list = S.auths.filter(a => a.kid === P.kid);
  return `${pcrumb(theirs(), 'child')}<h1>Medication for ${esc(theirs())}</h1>${
    list.length
      ? list
          .map(
            a =>
              `<section class="card"><p><b>${esc(a.name)}</b>, ${esc(a.amount)}</p><p>At ${a.times.map(D.time).join(', ')}, from ${D.date(a.from)} to ${D.date(a.to)}.${a.note ? ` ${esc(a.note)}` : ''}</p>${
                S.given
                  .filter(g => g.auth === a.id)
                  .map(g => `<p class="okt">${icon('check', 16)}Given at ${D.time(g.t)} by ${esc(g.by)}${g.note ? `: ${esc(g.note)}` : ''}</p>`)
                  .join('') || '<p class="muted">Not given yet today.</p>'
              }<p class="muted">You signed on ${D.at(a.on)}.</p></section>`,
          )
          .join('')
      : empty(`You haven't authorized any medication for ${esc(theirs())}.`)
  }
  <h2>Authorize a medication</h2><p class="muted">Bring the medication to the centre in its original container, labelled by the pharmacy.</p>${form(d, 'authorize', {}, x => `${x.text('name', 'Medication, as on the label', 'Amoxicillin')}${x.text('amount', 'How much each time (for example 5 mL)', '5 mL')}<div class="cols">${x.text('t1', 'Time', hhmm(Math.min(1020, Math.ceil((S.now + 10) / 30) * 30)), { type: 'time' })}${x.text('t2', 'Time 2 (optional)', '', { type: 'time' })}</div><div class="cols">${x.text('from', 'First day', S.day, { type: 'date' })}${x.text('to', 'Last day', addDays(S.day, 7), { type: 'date' })}</div>${x.text('note', 'Instructions (optional)', 'With food.')}${x.check('yes', `I authorize ${esc(ours())} to give ${esc(theirs())} this medication, in this amount, at these times, on these dates`)}${x.text('sign', 'Type your full name to sign', '', { ph: me(d) })}`, 'Authorize')}`;
};
SEND.authorize = (d, v) => {
  if (!v.name.trim() || !v.amount.trim()) return 'Enter the medication and how much each time.';
  const times = [v.t1, v.t2]
    .filter(Boolean)
    .map(toMins)
    .sort((a, b) => a - b);
  if (!times.length) return 'Enter at least one time of day.';
  if (!v.from || !v.to || v.to < v.from || v.to < S.day) return 'Check the first and last day.';
  if (!v.yes) return 'Tick that you authorize the centre to give it.';
  if (v.sign.trim().length < 3) return 'Type your full name to sign.';
  A.authorize({ kid: P.kid, name: v.name.trim(), amount: v.amount.trim(), times, from: v.from, to: v.to, note: v.note.trim(), by: v.sign.trim() });
  ok(d, 'Authorized. The classroom tablet shows when it is due.');
  d.top = 1;
};
FAM.menu = d => {
  const days = Object.keys(S.menus[P.main])
    .sort()
    .filter(x => x >= monday(S.day) && S.menuPub[P.main][monthOf(x)]);
  return `${pcrumb('My children', 'home')}<h1>Menu</h1>${days.map(x => `<section class="card ${x === S.day ? 'tint' : ''}"><p><b>${D.day(x)}</b>${x === S.day ? ' ' + chip('Today', 'ok') : ''}</p>${dl(MEALS.map((m, i) => (S.menus[P.main][x][i] ? [m, esc(S.menus[P.main][x][i])] : null)))}</section>`).join('') || empty('No menu is published yet.')}`;
};
const HANDBOOK = [
  ['Hours', 'We are open from 7:00 AM to 6:00 PM, Monday to Friday. Please call us by 9:00 AM if your child stays home.'],
  ['Pickup', 'We release a child only to people on the pickup list. A person we have not met shows photo ID.'],
  ['Illness', 'A child with a fever, vomiting or diarrhea stays home until 24 hours after it stops.'],
  ['Food', 'We serve breakfast, two snacks and lunch. Please tell us about allergies before the first day. We keep a nut-free kitchen for some rooms.'],
];
FAM.documents = d =>
  `${pcrumb('My children', 'home')}<h1>Documents</h1>${
    myDocs()
      .map(x => {
        const s = x.signed[P.kid];
        return `<section class="card"><h2>${esc(x.title)}</h2><p class="muted">Version ${x.ver}, published ${D.date(dayOf(x.at))}.${x.what ? ` What changed: ${esc(x.what)}` : ''}</p>${fold(d, 'read' + x.id, 'Read it (sample pages)', (P.pages[x.kind] || HANDBOOK).map(([h, t]) => `<p><b>${h}.</b> ${t}</p>`).join(''))}${s ? `<p class="okt">${icon('check', 16)}Signed by ${esc(s.name)} on ${D.at(s.at)}.</p>` : form(d, 'signdoc', { id: x.id }, y => `${y.check('read', `I have read the ${esc(x.title)} of ${esc(ours())}`)}${y.text('name', 'Type your full name to sign', '', { ph: me(d) })}`, 'Sign')}</section>`;
      })
      .join('') || empty('Nothing to read or sign.')
  }`;
SEND.signdoc = (d, v, o) => {
  if (!v.read) return 'Tick that you have read it.';
  if (v.name.trim().length < 3) return 'Type your full name to sign.';
  A.signDoc(o.id, P.kid, v.name.trim());
  ok(d, 'Signed. Thank you.');
};
FAM.invoices = d => {
  const list = S.inv.filter(v => v.kid === P.kid).sort((a, b) => b.no - a.no),
    pays = S.pays.filter(p => p.kid === P.kid).sort((a, b) => (a.day < b.day ? 1 : -1)),
    owe = owedBy(P.kid);
  return `${pcrumb('My children', 'home')}<h1>Invoices</h1><p class="count"><b>${owe > 0.004 ? `You owe ${money(owe)}` : 'You owe nothing'}</b></p><ul class="menu">${list.map(v => row(`Invoice ${v.no}, ${D.month(v.month)}<br><b>${money(v.total)}</b>`, 'invoice', `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`, { id: v.id })).join('')}</ul><h2>What you paid</h2><ul class="rows">${pays.map(p => `<li><span>${D.date(p.day)}<br><span class="muted">${p.how}${p.ref ? `, ${esc(p.ref)}` : ''}</span></span><b>${money(p.amount)}</b></li>`).join('')}</ul><p class="muted">The centre records payments by hand, so a new one can take a few days to show.</p>`;
};
FAM.invoice = d => {
  const v = S.inv.find(x => x.id === d.route.id && x.kid === P.kid);
  return v ? pcrumb('Invoices', 'invoices') + invoiceSheet(v) : gone('Invoices', 'invoices');
};
FAM.email = d =>
  `${pcrumb('My children', 'home')}<h1>Emails and notifications</h1><h2>What you hear about</h2><p>Emails go to ${esc(P.people.parent.email)}. To change the address, ask the director.</p>${form(
    d,
    'prefs',
    {},
    x =>
      `<fieldset class="set"><legend>By email</legend><div class="cks col">${[
        ['report', 'Daily reports'],
        ['reply', 'Replies from the centre to my messages'],
        ['announce', 'Announcements'],
        ['photo', 'New photos of my child (at most once an hour)'],
      ]
        .map(([k, t]) => x.check(k, t, S.prefs[k]))
        .join('')}</div></fieldset>`,
    'Save the settings',
  )}<p class="muted">Some things always come: an incident report to sign${P.billing ? ', a supply alert when your child needs something brought in, and an invoice' : ', and a supply alert when your child needs something brought in'}. Everything also shows in Alaga.</p>`;
SEND.prefs = (d, v) => {
  for (const k of Object.keys(S.prefs)) S.prefs[k] = !!v[k];
  ok(d, 'Your settings are saved.');
};

/* A family that isn't at the centre yet. */
const NEW = {};
const mineWait = () => S.wait.filter(w => w.mine);
function newFamilyPages(d) {
  let page = d.route.page;
  if (!NEW[page]) page = 'inquiry';
  return `<header class="fhead plain">${MARK}<b class="aname">${esc(ours())}</b></header><div class="fpage" data-page="${page}">${notice(d)}${NEW[page](d)}</div>`;
}
NEW.inquiry = d => {
  const sent = mineWait();
  if (sent.length && !d.ui.again) {
    const w = sent[sent.length - 1];
    return `<h1>Thank you</h1><p>${esc(w.first)} is on ${esc(ours())}'s waitlist. We've emailed you a link that shows ${esc(w.first)}'s place on it at any time.</p><div class="acts">${btn(`See ${esc(w.first)}'s place`, 'go', { page: 'place', id: w.id }, 'main')}${btn('Open the mail', 'app', { app: 'mail' })}</div><p>${btn('Ask about another child', 'again', {}, 'small')}</p>`;
  }
  const first = !sent.length,
    ask = P.asks,
    soon = firstOpen(addMonths(monthOf(S.day) + '-01', 1));
  return `<h1>Ask ${esc(ours())} about a place</h1><p>Tell the centre about your child and when you'd like care to start. Your child goes on the centre's waitlist, which costs nothing, and the centre will contact you.</p>${fold(d, 'pol', `How ${esc(ours())} orders its waitlist`, `<p>${nl(S.policy[P.main] || 'Ask the centre for its waitlist policy.')}</p>`)}
  ${form(
    d,
    'inquire',
    { n: sent.length },
    x =>
      `<h2>Your child</h2>${x.text('first', 'First name', first ? ask.first : '')}${x.text('last', 'Last name', ask.last)}${x.text('dob', 'Date of birth (or the expected date)', first ? addDays(addMonths(S.day, -ask.months), -9) : '', { type: 'date' })}<h2>Care you'd like</h2>${P.careKinds.length ? x.radios('care', 'Kind of care', P.careKinds, P.careKinds[0][0], { cls: 'col' }) : ''}${x.text('want', 'Start date', soon, { type: 'date' })}${x.checks(
        'days',
        'Days',
        WEEK.map(w => [String(w), DAYS[w]]),
        WEEK.map(String),
      )}<h2>You</h2>${x.text('parent', 'Your name', P.people.family.name)}${x.text('email', 'Email', P.people.family.email, { type: 'email' })}${x.text('phone', 'Phone (optional)', ask.phones[0], { type: 'tel' })}${x.area('notes', 'Anything else the centre should know (optional)', first ? ask.notes : '', 2)}${x.check('ok', `${esc(ours())} may keep these details to contact me about a place, and to put my child on its waitlist`)}`,
    'Send the inquiry',
  )}`;
};
ACT.again = d => {
  d.ui.again = 1;
  d.top = 1;
};
SEND.inquire = (d, v) => {
  if (!v.first.trim() || !v.last.trim()) return "Enter your child's first and last name.";
  if (!v.dob) return 'Enter the date of birth, or the expected date.';
  if (!v.want || v.want < S.day) return 'Choose a start date from today on.';
  if (v.dob > v.want) return 'The start date is before the date of birth.';
  if (!v.days?.length) return 'Tick at least one day.';
  if (!v.parent.trim()) return 'Enter your name.';
  if (!/^\S+@\S+\.\S+$/.test(v.email.trim())) return 'Enter your email address, such as name@example.com.';
  if (!v.ok) return 'Tick that the centre may keep these details.';
  A.inquire({
    first: v.first.trim(),
    last: v.last.trim(),
    dob: v.dob,
    want: v.want,
    days: v.days.map(Number),
    parent: v.parent.trim(),
    email: v.email.trim(),
    phone: v.phone.trim(),
    notes: v.notes.trim(),
    care: v.care || null,
  });
  d.ui.again = 0;
  d.top = 1;
};
NEW.place = d => {
  const w = S.wait.find(x => x.id === d.route.id) || mineWait().pop();
  if (!w) return NEW.inquiry(d);
  const p = !w.closed && placeOf(w),
    o = latestOffer(w);
  return `<h1>Your child's place at ${esc(ours())}</h1><p>Care asked for from ${D.date(w.want)}.${w.care ? `<br>Kind of care: ${w.care}.` : ''}</p>${o?.state === 'open' ? box('good', `<p><b>The centre offered ${esc(w.first)} a place.</b></p>${btn('See the offer', 'go', { page: 'offer', id: o.id }, 'main')}`) : ''}${p ? `<section class="card place"><p class="nthbig">${ordinal(p.n)}</p><p>of ${p.of} waiting in the ${esc(p.group.charAt(0).toLowerCase() + p.group.slice(1))} group.</p></section><p>The centre will contact you when it can offer a place. Being on the waitlist costs nothing.</p>` : `<p><b>${esc(w.first)} is no longer on the waitlist.</b> ${o?.state === 'accepted' ? 'You accepted a place.' : 'If you have questions, contact the centre.'}</p>`}<h2>How the centre orders its waitlist</h2><p>${nl(S.policy[P.main] || 'Ask the centre for its waitlist policy.')}</p>`;
};
NEW.offer = d => {
  const o = S.offers.find(x => x.id === d.route.id);
  if (!o) return NEW.inquiry(d);
  const w = S.wait.find(x => x.id === o.wait),
    f = S.forms.find(x => x.offer === o.id);
  const said = {
    accepted: `You accepted the place. Next come ${esc(w.first)}'s enrollment forms.`,
    declined: `You declined the place. ${esc(w.first)} is still on the waitlist.`,
    left: `You declined the place, and ${esc(w.first)} is off the waitlist.`,
    withdrawn: 'The centre withdrew this offer. If you have questions, contact the centre.',
  }[o.state];
  return `<h1>A place for ${esc(w.first)} at ${esc(ours())}</h1>${dl([
    ['Room', esc(room(o.room).name)],
    ['First day', D.dayYear(o.start)],
    ['Days', daysWords(o.days)],
  ])}${o.state === 'open' ? `<p>Please answer by the end of ${D.dayYear(o.answer)}. If you don't, the offer lapses.</p><div class="acts col">${btn('Accept the place', 'answer', { id: o.id, how: 'accepted' }, 'main')}${btn('Decline, and stay on the waitlist', 'answer', { id: o.id, how: 'declined' })}${btn('Decline, and take my child off the waitlist', 'answer', { id: o.id, how: 'left' })}</div>` : box(o.state === 'accepted' ? 'good' : '', `<p>${said}</p>${f ? btn(f.signed ? 'See the signed forms' : 'Fill in the forms', 'go', { page: 'forms', id: f.id }, 'main') : ''}`)}`;
};
ACT.answer = (d, o) => {
  A.answer(o.id, o.how);
  d.top = 1;
};
NEW.forms = d => {
  const f = S.forms.find(x => x.id === d.route.id);
  if (!f) return NEW.inquiry(d);
  const w = S.wait.find(x => x.id === f.wait),
    head = `<h1>Enrollment forms for ${esc(w.first)}</h1><p class="muted">${esc(ours())}, ${esc(room(f.room).name)}, from ${D.date(f.start)}, ${daysWords(f.days)}.</p>`;
  if (f.signed)
    return `${head}${box('good', `<p>${icon('check')}<span><b>Signed by ${esc(f.signed.name)}</b> on ${D.at(f.signed.at)}. ${esc(ours())} has the signed forms.</span></p>`)}${dl([['Allergies', esc(f.data.allergies || 'None')], ['Person 1', `${esc(f.data.p1)} (${esc(f.data.r1)}), ${esc(f.data.h1)}`], f.data.p2 && ['Person 2', `${esc(f.data.p2)} (${esc(f.data.r2)}), ${esc(f.data.h2)}`], ['Photos', f.data.photos === 'yes' ? 'Allowed' : 'No photos'], ['Skin products', f.data.skin === 'yes' ? 'Allowed' : 'No skin products']])}`;
  return `${head}${form(
    d,
    'enroll',
    { id: f.id },
    x =>
      `<h2>Health</h2>${x.text('allergies', 'Allergies (leave empty if none)', '')}${x.text('diet', 'Dietary needs (leave empty if none)', '')}<h2>Person 1</h2>${x.text('p1', 'Full name', w.parent)}${x.text('r1', 'Relationship to your child', 'Mother')}${x.text('h1', 'Phone', w.phone, { type: 'tel' })}<h2>Person 2 (optional)</h2>${x.text('p2', 'Full name', P.asks.second)}${x.text('r2', 'Relationship to your child', P.asks.rel)}${x.text('h2', 'Phone', P.asks.phones[1], { type: 'tel' })}<p class="muted">Both may pick ${esc(w.first)} up, and person 2 is the emergency contact.</p><h2>Consents</h2>${x.radios(
        'photos',
        `May ${esc(ours())} take photos of ${esc(w.first)} and share them with you?`,
        [
          ['yes', 'Yes, photos are allowed'],
          ['no', 'No photos'],
        ],
        'yes',
      )}${x.radios(
        'skin',
        `May staff put sunscreen, lotion and diaper cream on ${esc(w.first)}?`,
        [
          ['yes', 'Yes, skin products are allowed'],
          ['no', 'No skin products'],
        ],
        'yes',
      )}<h2>Sign</h2>${x.check('right', 'I confirm these forms are correct')}${x.text('sign', 'Type your full name to sign', '', { ph: w.parent })}`,
    'Sign and send',
  )}`;
};
SEND.enroll = (d, v, o) => {
  if (!v.p1.trim() || !v.h1.trim()) return 'Enter the name and phone of person 1.';
  if (!v.right) return 'Tick that the forms are correct.';
  if (v.sign.trim().length < 3) return 'Type your full name to sign.';
  A.signForms(o.id, v, v.sign.trim());
  d.top = 1;
};

/* Things to try: short tasks that take the visitor from one person's screen to another's. Both places share most of them,
   each with its own people; a place's `tasks` puts its list together. */
const see = (p, page, id) => ({ p, page, id });
const openTablet = (roomId, panel) => {
  const d = dev('educator');
  d.route = { page: 'tablet' };
  d.ui.who ||= P.who;
  d.ui.room = roomId;
  d.ui.emergency = false;
  d.ui.off = false;
  d.ui.sel = [];
  d.ui.panel = panel || null;
  if (panel?.t === 'msgs')
    S.msgs[panel.k].forEach(m => {
      if (m.from === 'family') m.seen = true;
    });
  d.scrollTo = panel ? '.kid.open' : '.ratio';
};
const goOffice = (p, page, o = {}, ui = {}) => {
  const d = dev(p);
  d.route = { page, ...o };
  Object.assign(d.ui, ui);
  d.top = 1;
  d.note = null;
};
const goPhone = (p, page, o = {}) => {
  const d = dev(p);
  d.route = { page, ...o };
  d.top = 1;
  d.note = null;
};
/* Shows a part of the page rather than its top. */
const showPart = (p, part) => {
  dev(p).top = 0;
  dev(p).scrollTo = part;
};
const mail1 = (who, to) => S.mail[who].find(m => m.link?.to === to);
const called = p => firstName(P.people[p].name);
const nextFri = () => S.off.find(o => o.staff === P.gap.away)?.from || addDays(monday(S.day), 11);
const gapDay = () => ({
  off: S.off.some(o => o.staff === P.gap.away && o.state === 'yes'),
  free: !S.shifts.some(x => x.staff === P.gap.spare && x.day === nextFri() && x.room === P.gap.from),
});
const goGap = to => {
  goOffice('director', 'schedule', {}, { week: monday(nextFri()), day: nextFri() });
  dev('director').centre = P.main;
  showPart('director', to);
};
const badDay = () => openDay(S.day, 1);
/* Ontario's: the serious occurrence that is still open, and the hazard that is still there. */
const outbreak = () => S.occ.find(o => o.centre === P.main && o.sub === 'Outbreak');
const goOutbreak = (part, typed) => {
  const { id } = outbreak(),
    step = part !== 'notice';
  goOffice('director', 'occurrence', { id }, { occ: id + part });
  showPart('director', step ? '.steplist' : '[data-sec="notice"]');
  if (typed) dev('director').drafts[step ? `occstep.${id}.${part}` : `notice.${id}`] = typed;
};
const gate = () => S.hazards.find(h => h.centre === P.main && !h.common);
const TASKS = {
  lunch: () => ({
    id: 'lunch',
    title: 'A lunch reaches the family',
    steps: [
      {
        p: 'educator',
        text: `On the tablet, save ${theirs()}'s lunch in her report.`,
        go: () => openTablet(P.room, { t: 'report', k: P.kid }),
        done: () => S.entries[P.kid].some(e => e.mine),
      },
      { p: 'parent', text: `Look at ${called('parent')}'s phone: it is there already.`, go: () => goPhone('parent', 'child'), see: see('parent', 'child') },
    ],
  }),
  ratio: (who, first) => ({
    id: 'ratio',
    title: 'A room goes over ratio',
    steps: [
      { p: 'educator', text: first, go: () => openTablet(P.room), done: () => S.steps.over },
      {
        p: 'director',
        text: `${called('director')} sees it on Attendance, with the rule it breaks.`,
        go: () => goOffice('director', 'attendance'),
        see: see('director', 'attendance'),
      },
      {
        p: 'educator',
        text: `Sign ${firstName(staff(who).name)} back in to ${room(P.room).name}.`,
        go: () => openTablet(P.room),
        done: () => S.steps.over && !roomNow(P.room).over,
      },
    ],
  }),
  pickup: (k, then) => ({
    id: 'pickup',
    title: `The wrong person comes for ${kid(k).first}`,
    steps: [
      {
        p: 'educator',
        text: `Check out ${kid(k).first}, and press "${kid(k).contacts.find(c => c.pickup === 'never').name} is here".`,
        go: () => openTablet(P.room, { t: 'checkout', k }),
        done: () => S.steps.blocked,
      },
      {
        p: 'educator',
        text: then,
        go: () => openTablet(P.room, { t: 'checkout', k }),
        done: () => S.steps.blocked && S.att[k].st === 'out',
      },
    ],
  }),
  message: () => ({
    id: 'message',
    title: 'A parent writes, the room answers',
    steps: [
      {
        p: 'educator',
        text: `Press Messages beside ${theirs()}, and answer ${called('parent')}.`,
        go: () => openTablet(P.room, { t: 'msgs', k: P.kid }),
        done: () => S.msgs[P.kid].some(m => m.from === 'staff'),
      },
      { p: 'parent', text: 'Read the answer on her phone.', go: () => goPhone('parent', 'messages'), see: see('parent', 'messages') },
    ],
  }),
  incident: () => ({
    id: 'incident',
    title: 'A scraped knee, signed for',
    steps: [
      {
        p: 'educator',
        text: `Save an incident report for ${theirs()}.`,
        go: () => openTablet(P.room, { t: 'incident', k: P.kid }),
        done: () => S.inc.some(i => i.kid === P.kid),
      },
      {
        p: 'parent',
        text: `${called('parent')} reads it and signs.`,
        go: () => {
          const i = S.inc.find(x => x.kid === P.kid);
          goPhone('parent', i ? 'incident' : 'child', i ? { id: i.id } : {});
        },
        done: () => S.inc.some(i => i.kid === P.kid && i.signed),
      },
      {
        p: 'director',
        text: `${called('director')} finds the signature on ${theirs()}'s page.`,
        go: () => {
          goOffice('director', 'child', { id: P.kid });
          showPart('director', '[data-sec="incidents"]');
        },
        see: see('director', 'child', P.kid),
      },
    ],
  }),
  place: () => ({
    id: 'place',
    title: 'From a first question to a signed place',
    steps: [
      {
        p: 'family',
        text: `${called('family')} asks for a place for ${P.asks.first}.`,
        go: () => goPhone('family', 'inquiry'),
        done: () => S.wait.some(w => w.mine),
      },
      {
        p: 'director',
        text: `${called('director')} offers ${P.asks.first} a place, on Enrollment.`,
        go: () => {
          const w = S.wait.find(x => x.mine && !x.closed);
          goOffice('director', 'enrollment', {}, w && !latestOffer(w) ? { offering: w.id } : {});
          if (w) showPart('director', '.mineb');
        },
        done: () => S.offers.some(o => S.wait.find(w => w.id === o.wait)?.mine),
      },
      {
        p: 'family',
        text: `${called('family')} accepts, from the email.`,
        go: () => {
          const m = mail1('family', 'offer');
          goPhone('family', 'mail', m ? { app: 'mail', id: m.id } : { app: 'mail' });
          if (m) m.read = true;
        },
        done: () => S.forms.length > 0,
      },
      {
        p: 'family',
        text: 'She fills in the enrollment forms and signs.',
        go: () => {
          const f = S.forms[S.forms.length - 1];
          goPhone('family', f ? 'forms' : 'inquiry', f ? { id: f.id } : {});
        },
        done: () => S.forms.some(f => f.signed),
      },
    ],
  }),
  money: () => ({
    id: 'money',
    title: "Next month's invoices",
    steps: [
      {
        p: 'billing',
        text: `${called('billing')} sends every invoice for the month at once.`,
        go: () => {
          goOffice('billing', 'invoices', {}, { bm: nextMonth() });
          dev('billing').centre = P.main;
        },
        done: () => S.inv.some(v => v.month === nextMonth() && v.kid === P.kid),
      },
      {
        p: 'parent',
        text: `${called('parent')} opens hers from the email.`,
        go: () => {
          const m = mail1('parent', 'invoice');
          goPhone('parent', 'mail', { app: 'mail', id: m.id });
          m.read = true;
        },
        see: see('parent', 'invoice'),
      },
      {
        p: 'billing',
        text: 'Record the e-transfer she sends.',
        go: () => {
          goOffice('billing', 'payments');
          const d = dev('billing'),
            owe = owedBy(P.kid);
          d.centre = P.main;
          if (owe > 0) d.drafts['pay.' + P.main] = { kid: P.kid, amount: owe.toFixed(2) };
        },
        done: () => S.pays.some(p => p.kid === P.kid && p.day === S.day),
      },
    ],
  }),
  occurrence: summary => ({
    id: 'occurrence',
    title: 'An outbreak, reported in time',
    steps: [
      {
        p: 'director',
        text: 'On Safety, open the outbreak. The ministry wants a report within 24 hours.',
        go: () => {
          goOffice('director', 'safety');
          showPart('director', '[data-sec="occurrences"]');
        },
        see: {
          ...see('director', 'occurrence'),
          get id() {
            return outbreak().id;
          },
        },
      },
      {
        p: 'director',
        text: "It is reported in the ministry's own system. Record that here, with the number it gave.",
        go: () => goOutbreak('report', { ref: 'DEMO-SO-1187' }),
        done: () => !!outbreak().steps.report,
      },
      {
        p: 'director',
        text: 'Save the notice that goes on the wall. It names nobody.',
        go: () => goOutbreak('notice', { summary }),
        done: () => outbreak().notices.length > 0,
      },
      {
        p: 'director',
        text: 'Record that it is posted. Alaga says until which day it stays up.',
        go: () => goOutbreak('post'),
        done: () => !!outbreak().steps.post,
      },
    ],
  }),
  hazard: () => ({
    id: 'hazard',
    title: 'A hazard, and telling the families',
    steps: [
      {
        p: 'director',
        text: 'On Safety, open the north gate, and send its message to the families.',
        go: () => {
          goOffice('director', 'hazard', { id: gate().id });
          showPart('director', '[data-sec="families"]');
        },
        done: () => !!gate().told,
      },
      { p: 'parent', text: `${called('parent')} reads it on her phone.`, go: () => goPhone('parent', 'home'), see: see('parent', 'home') },
    ],
  }),
  dayoff(take) {
    const { away, spare, to, s, e } = P.gap,
      name = firstName(staff(spare).name);
    return {
      id: 'dayoff',
      title: 'A day off, and the gap it leaves',
      steps: [
        {
          p: 'director',
          text: `Approve ${firstName(staff(away).name)}'s Friday off, on Schedule.`,
          go: () => goGap('[data-sec="off"]'),
          done: () => gapDay().off,
        },
        {
          p: 'director',
          text: take,
          go: () => {
            goGap(`[data-row="${spare}"]`);
            dev('director').far = 1;
          },
          done: () => gapDay().off && gapDay().free,
        },
        {
          p: 'director',
          text: `Add ${name} to ${room(to).name} that Friday, ${D.time(toMins(s))} to ${D.time(toMins(e))}.`,
          go: () => {
            goGap('form[data-f="shift"]');
            dev('director').drafts.shift = { who: spare, day: nextFri(), room: to, s, e, brk: '30' };
          },
          done: () => gapDay().off && !scheduleCheck(P.main, monday(nextFri())).find(x => x.d === nextFri()).problems.length,
        },
      ],
    };
  },
  menu: (title, food) => ({
    id: 'menu',
    title,
    steps: [
      {
        p: 'director',
        text: `On Menus, find the lunch with ${food}.`,
        go: () => goOffice('director', 'menus', {}, { week: monday(badDay()) }),
        see: see('director', 'menus'),
      },
      {
        p: 'director',
        text: 'Change that lunch, and save the menu.',
        go: () => goOffice('director', 'menus', {}, { week: monday(badDay()) }),
        done: () => !menuConflicts(P.main, monthOf(badDay())).length,
      },
    ],
  }),
};
const stories = () => (P.list ||= P.tasks()); // put together once, when the place's day has started
const stepDone = (s, i) => !!(s.steps[i].done ? s.steps[i].done() : S.steps[s.id + i]);
const storyAt = s => {
  let i = 0;
  while (i < s.steps.length && stepDone(s, i)) i++;
  return i;
};
const nextStory = () => stories().find(s => storyAt(s) < s.steps.length);
function markSeen() {
  // a "look at it" step is done once that page is on the screen, after the steps before it
  for (const s of stories()) {
    const i = storyAt(s),
      x = s.steps[i];
    if (!x?.see) continue;
    const d = devs[x.see.p];
    if (
      visible().includes(x.see.p) &&
      d?.route.page === x.see.page &&
      (!x.see.id || d.route.id === x.see.id) &&
      d.route.app !== 'mail' &&
      (i > 0 || UI.openStory === s.id)
    ) {
      S.steps[s.id + i] = 1;
      return true;
    }
  }
  return false;
}

/* The demo around the app: which province's centre you see, who you are, what time it is, and things to try. */
const UI = { p: 'director', side: false, play: false, toasts: [], openStory: null, info: '' };
const MOMENTS = [
  [440, 'Opening'],
  [575, 'Morning'],
  [695, 'Lunch'],
  [790, 'Nap'],
  [965, 'Pickup'],
  [1075, 'Closing'],
];
const START_AT = 695;
/* ---------- drawing ---------- */
const $ = (q, el = document) => el.querySelector(q);
const TRIO = ['director', 'educator', 'parent'];
const visible = () => (UI.side ? TRIO : [UI.p]);
const FRAMES = {
  browser: '<div class="chrome"><i></i><i></i><i></i><span class="url"></span></div><div class="scroll"></div>',
  tablet: '<div class="chrome"><i></i><i></i><i></i><span class="url"></span></div><div class="scroll"></div>',
  phone:
    '<div class="status"><b class="stime"></b><span class="island"></span><svg width="26" height="13" viewBox="0 0 26 13" aria-hidden="true"><rect x=".7" y=".7" width="21.600" height="11.600" rx="3.500" fill="none" stroke="currentColor" stroke-width="1.400"/><rect x="3" y="3" width="14" height="7" rx="1.500" fill="currentColor"/><path d="M24 4.500v4" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg></div><div class="scroll"></div><div class="dockslot"></div>',
};
let shown = '';
function drawStage() {
  const list = visible(),
    stage = $('#stage'),
    key = P.id + list.join();
  document.body.dataset.view = UI.side ? 'three' : 'one';
  document.body.dataset.device = UI.side ? '' : P.people[UI.p].device;
  if (shown !== key) {
    stage.className = 'stage ' + (UI.side ? 'three' : 'one');
    shown = key;
    stage.innerHTML = list
      .map(p => {
        const x = P.people[p];
        return `<section class="spot ${x.device}" aria-label="${esc(x.name)}, ${x.role}">${UI.side ? `<p class="tagline">${avatar(x.name, 'sm', TONE[p])}<b>${esc(x.name)}</b><span>${x.role}</span></p>` : ''}<div class="frame f-${x.device}" data-dev="${p}"><div class="screen">${FRAMES[x.device]}</div></div></section>`;
      })
      .join('');
  }
  for (const p of list) drawDev(p);
}
function drawDev(p) {
  const d = dev(p),
    f = $(`.frame[data-dev="${p}"]`),
    sc = $('.scroll', f),
    x = P.people[p];
  if (!f) return;
  let html,
    dock = '';
  d.live = true;
  if (x.device === 'phone') {
    const out = phone(d),
      cut = out.lastIndexOf('<nav class="dock"');
    html = out.slice(0, cut);
    dock = out.slice(cut);
  } else html = x.device === 'tablet' ? tablet(d) : office(d);
  d.live = false;
  const here = d.route.page + (d.route.id || ''),
    across = f.dataset.at === here ? [...sc.querySelectorAll('.tw')].map(x => x.scrollLeft) : [];
  keepFocus(f, () => {
    sc.innerHTML = html;
    if (dock) $('.dockslot', f).innerHTML = dock;
  });
  f.dataset.at = here;
  sc.querySelectorAll('.tw').forEach((x, i) => {
    if (d.far || across[i]) x.scrollLeft = d.far ? 9999 : across[i];
  });
  d.far = 0;
  if (p === 'educator') f.classList.toggle('as-web', d.route.page === 'web');
  if (x.device === 'phone') $('.stime', f).textContent = D.time(S.now).replace(/ [AP]M/, '');
  if (x.device !== 'phone') $('.url', f).textContent = 'Alaga · ' + P.org;
  if (d.top || d.scrollTo) {
    const to = d.scrollTo && $(d.scrollTo, sc),
      box = getComputedStyle(sc).overflowY !== 'visible' ? sc : null,
      bar = $('.selbar.some', sc),
      // A form for the selected children opens under their bar, which can stay on top of the list.
      gap = bar && to?.matches('.selbar ~ *') && getComputedStyle(bar).position === 'sticky' ? bar.offsetHeight + 20 : 12;
    if (box) {
      box.scrollTop = to ? Math.max(0, to.getBoundingClientRect().top - box.getBoundingClientRect().top + box.scrollTop - gap) : 0;
    }
    const y = (box || !to ? f : to).getBoundingClientRect().top;
    if (!UI.side && (y < 0 || (to && !box && (y < 60 || y > innerHeight * 0.6)) || (d.jump && y > innerHeight * 0.5)))
      scrollTo({ top: Math.max(0, y + scrollY - $('.whobar').offsetHeight - 12), behavior: 'auto' });
    d.top = 0;
    d.scrollTo = null;
    d.jump = 0;
  }
}
function keepFocus(root, change) {
  const a = document.activeElement,
    inside = a && root.contains(a) && a !== document.body;
  let find = null,
    sel = null;
  if (inside) {
    const form = a.closest('form');
    if (a.name && form)
      find = `form[data-fk="${CSS.escape(form.dataset.fk)}"] [name="${CSS.escape(a.name)}"]${a.type === 'radio' || a.type === 'checkbox' ? `[value="${CSS.escape(a.value)}"]` : ''}`;
    else if (a.dataset.a || a.dataset.ch)
      find = `${a.tagName.toLowerCase()}${Object.entries(a.dataset)
        .map(([k, v]) => `[data-${k}="${CSS.escape(v)}"]`)
        .join('')}`;
    else if (a.tagName === 'SUMMARY') find = a.parentNode === root ? 'summary' : `details[data-o="${CSS.escape(a.parentNode.dataset.o)}"]>summary`;
    try {
      sel = [a.selectionStart, a.selectionEnd];
    } catch {
      sel = null;
    }
  }
  change();
  if (find) {
    const b = $(find, root) || $('.scroll', root);
    if (b) {
      if (b.className === 'scroll') b.tabIndex = -1;
      b.focus({ preventScroll: true });
      if (sel?.[0] != null)
        try {
          b.setSelectionRange(...sel);
        } catch {
          /* not a text field */
        }
    }
  }
}
const SKY = [
  [420, 251, 236, 219],
  [510, 246, 241, 228],
  [630, 232, 241, 245],
  [780, 228, 240, 246],
  [930, 240, 241, 232],
  [1010, 250, 238, 217],
  [1080, 238, 225, 226],
];
function skyAt(t) {
  const i = Math.max(
      1,
      SKY.findIndex(x => x[0] >= t),
    ),
    a = SKY[i - 1],
    b = SKY[i],
    f = Math.min(1, Math.max(0, (t - a[0]) / (b[0] - a[0])));
  return `rgb(${[1, 2, 3].map(j => Math.round(a[j] + (b[j] - a[j]) * f)).join(' ')})`;
}
/* Draws a part again, and leaves someone who uses the keyboard on the button they were on. */
const redraw = (q, html) => {
  const part = $(q);
  keepFocus(part, () => {
    part.innerHTML = html;
  });
};
let lastP = '';
function drawTop() {
  const m = MOMENTS.reduce((a, x) => (S.now >= x[0] ? x[0] : a), 0);
  redraw(
    '#place',
    Object.values(PLACES)
      .map(x => `<button type="button" data-a="place" data-id="${x.id}" aria-pressed="${x === P}">${x.name}</button>`)
      .join(''),
  );
  redraw(
    '#clock',
    `<button type="button" class="playbtn" data-a="play" aria-label="${UI.play ? 'Pause the day' : 'Play the day'}">${icon(UI.play ? 'pause' : 'play', 20)}<span>${UI.play ? 'Pause' : S.now >= CLOSES ? 'Play again' : 'Play the day'}</span></button><p class="nowtime"><b id="nowt">${D.time(S.now)}</b><span class="long">${D.day(S.day)}</span><span class="short">${DAYS[dow(S.day)].slice(0, 3)}, ${D.short(S.day)}</span></p>`,
  );
  const r = $('#slide');
  if (document.activeElement !== r || UI.play) r.value = S.now;
  r.setAttribute('aria-valuetext', D.time(S.now));
  r.style.setProperty('--at', `${((S.now - OPENS) / (CLOSES - OPENS)) * 100}%`);
  redraw(
    '#moments',
    MOMENTS.map(
      ([t, n]) =>
        `<button type="button" data-a="jump" data-t="${t}" style="--x:${((t - OPENS) / (CLOSES - OPENS)).toFixed(3)}" aria-pressed="${t === m}">${n}</button>`,
    ).join(''),
  );
  redraw(
    '#people',
    Object.entries(P.people)
      .map(
        ([p, x]) =>
          `<button type="button" class="pers" data-a="be" data-p="${p}" aria-pressed="${!UI.side && UI.p === p}">${avatar(x.name, '', TONE[p])}<span><b>${esc(x.role)}</b><span>${esc(x.name)}</span></span>${S.unseen[p] && !visible().includes(p) ? `<i class="n hot" aria-label="${S.unseen[p]} new">${S.unseen[p]}</i>` : ''}</button>`,
      )
      .join(''),
  );
  if (lastP !== P.id + UI.p + UI.side) {
    lastP = P.id + UI.p + UI.side;
    const bar = $('#people'),
      on = $('[aria-pressed=true]', bar);
    if (on) {
      const a = on.getBoundingClientRect(),
        b = bar.getBoundingClientRect();
      if (a.left < b.left || a.right > b.right) bar.scrollLeft += a.left - b.left - (b.width - a.width) / 2;
    }
  }
  $('#sidebtn').setAttribute('aria-pressed', UI.side);
  document.body.style.setProperty('--sky', skyAt(S.now));
}
const swapper = () => {
  const web = dev('educator').route.page === 'web';
  return `<div class="swap" role="group" aria-label="Which device">${[
    ['tablet', 'On the tablet', !web],
    ['web', 'In a browser', web],
  ]
    .map(
      ([to, t, on]) => `<button type="button" data-a="swap" data-to="${to}" aria-pressed="${on}">${icon(to === 'web' ? 'laptop' : 'tablet', 18)}${t}</button>`,
    )
    .join('')}</div>`;
};
const narrow = () => innerWidth < 1100 && !UI.side; // the list then sits above the screen, and the step you are on in a strip at the bottom
function drawSide() {
  const all = stories(),
    doneN = all.filter(s => storyAt(s) === s.steps.length).length,
    cur = all.find(s => s.id === UI.openStory);
  redraw(
    '#about',
    UI.side
      ? `<h2>Side by side</h2><p>${P.about.together}</p>`
      : `<h2>You are ${esc(P.people[UI.p].name)}</h2><p>${P.about[UI.p].replace(P.centres[P.main].name, esc(ours()))}</p>${UI.p === 'educator' ? swapper() : ''}`,
  );
  redraw(
    '#tries',
    `<summary><b>Things to try</b><span>${doneN} of ${all.length} done</span>${icon('down', 18)}</summary><ul>${all
      .map(s => {
        const at = storyAt(s),
          fin = at === s.steps.length,
          open = UI.openStory === s.id;
        return `<li class="story ${fin ? 'fin' : ''} ${open ? 'open' : ''}"><button type="button" class="stitle" data-a="story" data-id="${s.id}" aria-expanded="${open}"><span class="tick">${fin ? icon('check', 15) : ''}</span><span>${s.title}</span><span class="cnt">${fin ? 'Done' : at ? `${at} of ${s.steps.length}` : ''}</span></button>${open ? `<ol>${s.steps.map((x, i) => `<li class="${i < at ? 'done' : i === at ? 'now' : ''}"><span class="tick">${i < at ? icon('check', 13) : i + 1}</span><div><p>${x.text}</p>${i === at ? `<button type="button" class="btn small main" data-a="step" data-id="${s.id}" data-i="${i}">Take me to ${called(x.p)}${icon('arrow', 15)}</button>` : ''}</div></li>`).join('')}</ol>${fin ? '<p class="fint">Done. Pick another, or look around.</p>' : ''}` : ''}</li>`;
      })
      .join('')}</ul>`,
  );
  const strip = $('#strip'),
    idle = UI.side && !cur && !UI.nostrip && nextStory();
  strip.hidden = (!cur && !idle) || (narrow() && $('#tries').open);
  document.body.dataset.strip = strip.hidden ? '' : '1';
  if (idle)
    redraw(
      '#strip',
      `<p><b>Things to try</b><span>${idle.title}</span></p><div><button type="button" class="btn small main" data-a="story" data-id="${idle.id}">Start</button><button type="button" class="x" data-a="nostrip" aria-label="Close">${icon('close', 18)}</button></div>`,
    );
  if (cur) {
    const at = storyAt(cur),
      x = cur.steps[at];
    redraw(
      '#strip',
      x
        ? `<p><b>${cur.title}</b><span>${at + 1} of ${cur.steps.length}. ${x.text}</span></p><div>${onStep(x) ? '' : `<button type="button" class="btn small main" data-a="step" data-id="${cur.id}" data-i="${at}">Take me there</button>`}<button type="button" class="x" data-a="story" data-id="${cur.id}" aria-label="Stop this one">${icon('close', 18)}</button></div>`
        : `<p><b>${cur.title}</b><span>Done.</span></p><div>${nextStory() ? `<button type="button" class="btn small main" data-a="story" data-id="${nextStory().id}">Next: ${nextStory().title}</button>` : ''}<button type="button" class="x" data-a="story" data-id="${cur.id}" aria-label="Close">${icon('close', 18)}</button></div>`,
    );
  }
}
const onStep = x => visible().includes(x.p) && UI.arrived === x.p; // side by side, the next step can be on another screen
function drawToasts() {
  $('#toasts').innerHTML = UI.toasts
    .map(
      t =>
        `<div class="toast">${t.p ? avatar(P.people[t.p].name, 'sm', TONE[t.p]) : ''}<p>${t.p ? `<b>${esc(called(t.p))}'s ${P.people[t.p].device === 'browser' ? 'screen' : P.people[t.p].device}</b> ` : ''}${esc(t.text)}</p>${t.p ? `<button type="button" class="btn small" data-a="look" data-i="${t.i}">See it</button>` : ''}<button type="button" class="x" data-a="drop" data-i="${t.i}" aria-label="Dismiss">${icon('close', 16)}</button></div>`,
    )
    .join('');
}
function draw() {
  while (markSeen());
  drawTop();
  drawStage();
  if (markSeen()) drawTop();
  drawSide();
  drawToasts();
  remember();
}

/* ---------- news for someone who isn't on the screen ---------- */
let tn = 0;
const WHERE = [
  [/over ratio/, 'attendance'],
  [/asked about a place|the place$|enrollment forms/, 'enrollment'],
  [/time off/, 'schedule'],
  [/^.* signed the /, 'documents'],
  [/incident report|wrote about/, 'child'],
];
function onNudge(p, kind, text) {
  if (quiet) return;
  if (visible().includes(p)) {
    if (UI.side && p === 'director' && /over ratio/.test(text) && dev(p).route.page === 'attendance') dev(p).scrollTo = '.room.over';
    return;
  }
  S.unseen[p] = (S.unseen[p] || 0) + 1;
  if (UI.toasts.some(t => t.p === p && t.text === text)) return;
  toast(p, text, () => {
    if (kind === 'mail') {
      const m = S.mail[p === 'parent' ? 'parent' : 'family'][0];
      goPhone(p, 'mail', { app: 'mail', id: m.id });
      m.read = true;
    } else if (p === 'parent')
      goPhone(
        'parent',
        /reply/i.test(text)
          ? 'messages'
          : /read and sign/.test(text)
            ? 'documents'
            : /menu/.test(text)
              ? 'menu'
              : /payment/i.test(text)
                ? 'invoices'
                : /portfolio/.test(text)
                  ? 'portfolio'
                  : 'child',
      );
    else if (p === 'educator') openTablet(P.room, /wrote/.test(text) ? { t: 'msgs', k: P.kid } : /Medication/.test(text) ? { t: 'med', k: P.kid } : null);
    else {
      const w = WHERE.find(([re]) => re.test(text));
      goOffice(p, w ? w[1] : 'today', w?.[1] === 'child' ? { id: P.kid } : {});
      if (w?.[1] === 'child') showPart(p, /wrote/.test(text) ? '#messages' : '[data-sec="incidents"]');
    }
  });
}
function toast(p, text, open) {
  const t = { i: ++tn, p, text, open };
  UI.toasts = [...UI.toasts.slice(-1), t];
  setTimeout(() => {
    if (UI.toasts.includes(t)) {
      UI.toasts = UI.toasts.filter(x => x !== t);
      drawToasts();
    }
  }, 9000);
}

/* ---------- from one province to the other ---------- */
/* Each has a day of its own, which waits as you left it while you look at the other. The same person's same page is on the
   screen there, at the same time of day, or later if you had been further. Who opened nothing there comes back to the page
   they left. */
let waiting = {};
const stayed = d => d.came?.route === d.route && d.came.web === d.ui.web;
function travel(id) {
  if (id === P.id) return;
  const was = { S, EV, devs, story: UI.openStory },
    there = waiting[id];
  waiting[P.id] = was;
  P = PLACES[id];
  if (there) {
    ({ S, EV, devs } = there);
    if (S.now < was.S.now) jump(was.S.now);
  } else {
    devs = {};
    startDay(today(), was.S.now);
  }
  UI.openStory = there?.story || null;
  UI.arrived = false;
  UI.toasts = [];
  if (!P.people[UI.p]) UI.p = 'director';
  for (const p of visible()) if (was.devs[p] && !stayed(was.devs[p])) samePage(p, was.devs[p]);
}
/* A page about one child, invoice or incident gives way to the list it is in, and one only the other province has too. */
function samePage(p, { route, ui }) {
  const d = dev(p),
    list = ({ page, id }) => (id || P.without.includes(page) ? (P.people[p].device === 'phone' ? START[p] : PARENT[page]) : page);
  if (d.route.page !== route.page) d.route = route.app ? { page: route.page, app: route.app } : { page: list(route) };
  if (ui.web && d.ui.web?.page !== ui.web.page) d.ui.web = { page: list(ui.web) };
  if (ui.who) d.ui.who ||= P.who;
  d.came = { route: d.route, web: d.ui.web };
  d.top = 1;
}

/* ---------- what the demo's own buttons do ---------- */
function be(p) {
  UI.p = p;
  UI.side = false;
  S.unseen[p] = 0;
  UI.toasts = UI.toasts.filter(t => t.p !== p);
  dev(p).jump = 1;
  dev(p).top = 1;
}
function jump(t) {
  t = Math.round(t);
  UI.arrived = false;
  if (t >= S.now) {
    quiet++;
    advance(t);
    quiet--;
  } else restart(t, true);
}
function restart(at, said) {
  const keep = {};
  for (const [p, d] of Object.entries(devs)) keep[p] = d.route.id || d.route.app ? null : d.route;
  startDay(S.day, at);
  devs = {};
  for (const [p, r] of Object.entries(keep)) if (r) dev(p).route = r;
  if (keep.educator && keep.educator.page === 'tablet') dev('educator').ui.who = null;
  UI.toasts = [];
  if (said) toast(null, 'The clock went back, so the day started again. What you changed today is cleared.');
}
let timer = null,
  held = false;
addEventListener('pointerdown', () => {
  held = true;
});
for (const e of ['pointerup', 'pointercancel', 'blur'])
  addEventListener(e, () => {
    held = false;
  });
function play(on) {
  UI.play = on;
  clearInterval(timer);
  if (!on) return;
  if (S.now >= CLOSES) restart(OPENS);
  timer = setInterval(() => {
    if (held) return;
    const t = nextEvent()?.t ?? S.now + 10;
    advance(Math.min(S.now + 10, Math.max(S.now + 2, t)));
    if (S.now >= CLOSES) play(false);
    draw();
  }, 750);
}
const SHELL = {
  place: o => travel(o.id),
  play: () => play(!UI.play),
  jump: o => jump(+o.t),
  be: o => be(o.p),
  side: () => {
    UI.side = !UI.side;
    if (UI.side) {
      S.unseen = {};
      if (!['tablet'].includes(dev('educator').route.page)) dev('educator').route = { page: 'tablet' };
      dev('educator').ui.who ||= P.who;
    }
  },
  again: () => {
    play(false);
    waiting = {};
    restart(START_AT);
    UI.openStory = null;
    toast(null, 'A fresh day. Everything you changed is cleared.');
  },
  story: o => {
    UI.openStory = UI.openStory === o.id ? null : o.id;
    UI.arrived = false;
  },
  step: o => {
    const s = stories().find(x => x.id === o.id),
      x = s.steps[+o.i];
    play(false);
    UI.openStory = s.id;
    if (narrow()) $('#tries').open = false;
    if (!(UI.side && TRIO.includes(x.p))) be(x.p);
    x.go();
    dev(x.p).jump = 1;
    UI.arrived = x.p;
  },
  look: o => {
    const t = UI.toasts.find(x => x.i === +o.i);
    if (!t) return;
    be(t.p);
    t.open();
    UI.toasts = UI.toasts.filter(x => x !== t);
  },
  nostrip: () => {
    UI.nostrip = true;
  },
  drop: o => {
    UI.toasts = UI.toasts.filter(x => x.i !== +o.i);
  },
  swap: o => {
    const d = dev('educator');
    d.route = { page: o.to };
    d.top = 1;
  },
};
ACT.persona = (d, o) => {
  be(o.p);
  goPhone(o.p, o.page);
};

/* ---------- listening ---------- */
const devOf = el => {
  const f = el.closest('[data-dev]');
  return f && dev(f.dataset.dev);
};
function inSight(e) {
  // on the screen, inside its device, and not under the bar that stays at the top
  const r = e.getBoundingClientRect(),
    sc = e.closest('.scroll'),
    own = getComputedStyle(sc).overflowY !== 'visible',
    b = sc.getBoundingClientRect(),
    bar = $('.whobar').getBoundingClientRect().bottom;
  return r.top >= Math.max(bar, own ? b.top : 0) - 2 && r.bottom <= Math.min(innerHeight, own ? b.bottom : innerHeight) + 2;
}
const tell = d => {
  const n = $(`.frame[data-dev="${d.p}"] .note`);
  if (n && !inSight(n)) {
    toast(null, d.note.text);
    drawToasts();
  }
}; // a message above the fold is said again beside the button
function readForm(f) {
  const out = {};
  for (const el of f.elements) {
    if (!el.name || el.closest('form') !== f) continue;
    if (el.type === 'checkbox') {
      out[el.name] ||= [];
      if (el.checked) out[el.name].push(el.value);
    } else if (el.type === 'radio') {
      if (el.checked) out[el.name] = el.value;
      else out[el.name] ??= '';
    } else out[el.name] = el.value;
  }
  for (const el of f.elements) if (el.type === 'checkbox' && !el.dataset.many) out[el.name] = out[el.name].length ? '1' : '';
  return out;
}
function saveDraft(f, el) {
  const d = devOf(f),
    k = f.dataset.fk,
    t = (d.drafts[k] ||= {});
  if (el.type === 'checkbox') t[el.name] = [...f.querySelectorAll(`[name="${CSS.escape(el.name)}"]`)].filter(x => x.checked).map(x => x.value);
  else if (el.name && (el.type !== 'radio' || el.checked)) t[el.name] = el.value;
}
document.addEventListener('click', e => {
  const b = e.target.closest('[data-a]');
  if (!b || b.disabled) return;
  const d = devOf(b),
    o = { ...b.dataset },
    was = d?.note;
  if (SHELL[o.a] && !d) SHELL[o.a](o);
  else if (d && ACT[o.a]) ACT[o.a](d, o);
  else return;
  if (d && ['go', 'panel', 'tabroom', 'mail', 'openlink'].includes(o.a)) d.errs = {};
  draw();
  if (d && d.note !== was) tell(d);
});
document.addEventListener('input', e => {
  const f = e.target.closest('form[data-f]');
  if (f && devOf(f)) saveDraft(f, e.target);
  if (e.target.id === 'slide') {
    $('#nowt').textContent = D.time(+e.target.value);
    e.target.style.setProperty('--at', `${((e.target.value - OPENS) / (CLOSES - OPENS)) * 100}%`);
  }
});
document.addEventListener('change', e => {
  const el = e.target;
  if (el.id === 'slide') {
    play(false);
    jump(+el.value);
    draw();
    return;
  }
  const f = el.closest('form[data-f]'),
    d = devOf(el);
  if (!d) return;
  if (f && el.name) {
    saveDraft(f, el);
    if (el.dataset.live) {
      const t = d.drafts[f.dataset.fk];
      if (el.name === 'kind' || el.name === 'meal') {
        for (const k of ['food', 'text', 'result', 'mood', 'ate', 't', 'end']) if (el.name === 'kind' || k === 'food') delete t[k];
      }
      d.errs = {};
      draw();
    }
    if (f.dataset.f === 'charge' && el.name === 'kind') {
      const t = d.drafts[f.dataset.fk];
      t.amount = el.value === 'Field trip' ? S.fees[d.centre].trip.toFixed(2) : '';
      draw();
    }
    if (f.dataset.f === 'pay' && el.name === 'kid' && el.value) {
      const owe = owedBy(el.value);
      d.drafts[f.dataset.fk].amount = owe > 0 ? owe.toFixed(2) : '';
      draw();
    }
    return;
  }
  if (el.dataset.ch && ACT[el.dataset.ch]) {
    const was = d.note;
    ACT[el.dataset.ch](d, { ...el.dataset, value: el.value, checked: el.checked });
    draw();
    if (d.note !== was) tell(d);
  }
});
document.addEventListener('submit', e => {
  const f = e.target.closest('form[data-f]');
  e.preventDefault();
  if (!f) return;
  const d = devOf(f),
    key = f.dataset.fk,
    v = readForm(f),
    { f: name, fk: _k, ...o } = f.dataset;
  for (const el of f.elements) if (el.name) saveDraft(f, el);
  d.note = null;
  const wrong = SEND[name](d, v, o);
  if (wrong) d.errs[key] = wrong;
  else {
    delete d.errs[key];
    delete d.drafts[key];
  }
  draw();
  if (!wrong) return tell(d);
  const e1 = $(`.frame[data-dev="${d.p}"] form[data-fk="${CSS.escape(key)}"] .err`);
  if (e1 && !inSight(e1)) e1.scrollIntoView({ block: 'center' });
});
document.addEventListener(
  'toggle',
  e => {
    const t = e.target;
    if (t.id === 'tries') {
      drawSide();
      return;
    }
    if (t.dataset?.o && t.isConnected) {
      const d = devOf(t);
      if (d) d.open[t.dataset.o] = t.open;
    }
  },
  true,
);
document.addEventListener('focusin', e => {
  if (UI.play && e.target.matches?.('.frame input, .frame textarea, .frame select')) {
    play(false);
    drawTop();
  }
});
document.addEventListener('keydown', e => {
  const d = devs.educator;
  if (
    !visible().includes('educator') ||
    !d ||
    d.ui.who ||
    !d.ui.pick ||
    d.route.page !== 'tablet' ||
    e.ctrlKey ||
    e.metaKey ||
    e.altKey ||
    e.target.matches?.('input,textarea,select')
  )
    return;
  if (/^\d$/.test(e.key)) ACT.key(d, { n: e.key });
  else if (e.key === 'Backspace') ACT.key(d, { n: 'x' });
  else return;
  e.preventDefault();
  draw();
});

/* ---------- the address, and starting ---------- */
const PAGES = {
  director: k => OFFICE[k] && may('director', k),
  owner: k => OFFICE[k] && may('owner', k),
  regional: k => OFFICE[k] && may('regional', k),
  billing: k => OFFICE[k] && may('billing', k),
  educator: k => k === 'tablet' || k === 'web',
  parent: k => FAM[k] || k === 'mail',
  family: k => NEW[k] || k === 'mail',
};
/* The address says whose screen is shown and which page, so a page can be sent to someone and the browser's Back button
   goes to the page before. Where the address itself led adds no step to go back to. */
let arriving = true;
function remember() {
  const { page, id } = dev(UI.p).route,
    h = [P.id === 'alberta' ? '' : P.id, ...(UI.side ? ['together'] : [UI.p, page, id])]
      .filter(Boolean)
      .join('-')
      .replace(/[^\w-]/g, '');
  if (location.hash.slice(1) !== h)
    try {
      history[arriving ? 'replaceState' : 'pushState'](null, '', '#' + h);
    } catch {
      /* a browser may refuse so many in a row: the address stays as it was */
    }
  arriving = false;
}
/* With nothing in the address it is the centre the home page shows first: Alberta's to a visitor whose device keeps Alberta's
   time, otherwise Ontario's. An address without a province is Alberta's, as every one was before Ontario had a centre here. */
const addressed = () => {
  const [id, ...rest] = location.hash.slice(1).split('-');
  if (!id) return [Intl.DateTimeFormat().resolvedOptions().timeZone === 'America/Edmonton' ? 'alberta' : 'ontario'];
  return ['ontario', 'alberta'].includes(id) ? [id, ...rest] : ['alberta', id, ...rest];
};
function fromHash() {
  const [place, p, page, ...id] = addressed();
  arriving = true;
  if ([p, page, ...id].some(x => x && (/\W/.test(x) || x in {})) || (p && p !== 'together' && !PLACES[place].people[p])) return; // not an address the demo wrote
  travel(place);
  if (!p) return;
  if (p === 'together') {
    if (!UI.side) SHELL.side();
    return;
  }
  be(p);
  if (page && PAGES[p](page) && !P.without.includes(page)) {
    const d = dev(p);
    d.route = { page, ...(id.length ? { id: id.join('-') } : {}), ...(page === 'mail' ? { app: 'mail' } : {}) };
  }
}
function today() {
  const t = new Date(),
    d = isoOf(new Date(Date.UTC(t.getFullYear(), t.getMonth(), t.getDate())));
  return d >= P.lastDay ? P.lastDay : firstOpen(d);
}
function start() {
  P = PLACES[addressed()[0]];
  startDay(today(), START_AT);
  fromHash();
  $('#tries').open = innerWidth >= 1100;
  $('#again').innerHTML = `${icon('redo', 18)}<span>Start the day again</span>`;
  $('#again').setAttribute('aria-label', 'Start the day again');
  $('#again').title = 'Start the day again';
  $('#sidebtn').innerHTML = `${icon('split', 20)}Side by side`;
  draw();
  window.addEventListener('hashchange', () => {
    fromHash();
    draw();
  });
  document.documentElement.dataset.ready = '1';
}
start();
})();

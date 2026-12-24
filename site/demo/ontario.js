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

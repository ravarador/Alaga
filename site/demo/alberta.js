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

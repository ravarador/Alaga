/* The made-up organisation. Nobody here is real: phone numbers are 555 numbers, emails end in example.com. */
const ORG = 'Prairie Sky Childcare (demo)';
const GROUPS = {
  // Alberta's age groups: Alta. Reg. 143/2008, Schedule 1, ss. 27 to 27.1
  inf: { name: 'Infants 12 to under 19 months', n: 4, rest: 8, max: 8, of: 3, from: 12, to: 19, care: 'Daycare' },
  tod: { name: '19 months to under 3 years', n: 6, rest: 12, max: 12, of: 3, from: 19, to: 36, care: 'Daycare' },
  pre: { name: '3 to under 4 years', n: 8, rest: 16, max: 16, of: 3, from: 36, to: 48, care: 'Daycare' },
  kin: { name: '4 years and older', n: 10, rest: 20, max: 20, of: 3, from: 48, to: 84, care: 'Daycare' },
  osc: { name: 'Out-of-school care', n: 15, rest: 0, max: 30, of: 4, from: 48, to: 156, care: 'Out-of-school care' },
};
const REG = 'Alta. Reg. 143/2008, Schedule 1';
const CENTRES = {
  cal: { id: 'cal', name: 'Prairie Sky Calgary', address: '100 Example Street SW, Calgary', phone: '403-555-0190' },
  air: { id: 'air', name: 'Prairie Sky Airdrie', address: '22 Sample Avenue NE, Airdrie', phone: '403-555-0290' },
  coc: { id: 'coc', name: 'Prairie Sky Cochrane', address: '8 Placeholder Way, Cochrane', phone: '403-555-0390' },
};
const ROOM_ROWS = [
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
const KID_ROWS = `1|Wren|Halliday|14|cubs|8:05|16:20|Nora Halliday|Paul Halliday|Grandfather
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
63|Wyatt|Brandt|52|eagles|9:00|16:00|Lotte Brandt|Dieter Brandt|Grandfather`
  .split('\n')
  .map(r => r.split('|'));
/* id, centre, name, kind, level, PIN, room, starts, ends, certificate, hired (months ago), wage */
const STAFF_ROWS = `priya|cal|Priya Nair|supervisor|3|2580||9:30|18:00|DEMO-AB-3001|16|33.50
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
samira|coc|Samira Khan|employee|2|6527|eagles|8:00|16:30|DEMO-AB-5005|18|23.25`
  .split('\n')
  .map(r => r.split('|'));
const LEVELS = { 1: 'Level 1 early childhood educator', 2: 'Level 2 early childhood educator', 3: 'Level 3 early childhood educator' };
const GOALS = ['Well-being', 'Play and playfulness', 'Communication and literacies', 'Diversity and social responsibility'];
const POLICIES = ['Child guidance', 'Emergencies', 'Screening staff and volunteers', 'Staff who are 16 or 17'];
const NO_EMAIL = ['Renee Lavoie', 'Hodan Osman', 'Jean McAllister', 'Vera Petrov', 'Nell Fisk'];
const PAY_TEXT = "Send an e-transfer to pay@prairiesky.example with your child's name, or bring a cheque to the office.";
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
const ACTIVITIES = {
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
};
const ACT_TEXT = {
  'Ice and scoops at the water table': 'Bring the frozen blocks out after snack; towels are under the sink.',
  'Shadow drawings': "Trace each other's shadow by the window, then again after lunch.",
  'Baking buns with Elena': 'Everyone kneads their own.',
  'Finger painting with two colours': 'Two colours only, so they see the third one appear.',
};
const EATEN = ['None', 'A little', 'Half', 'Most', 'All'];
const MEALS = ['Breakfast', 'Morning snack', 'Lunch', 'Afternoon snack', 'Dinner'];
const OPENS = 420,
  CLOSES = 1080;

/* Who you can be. `at` lists the centres they work with. */
const PEOPLE = {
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
};

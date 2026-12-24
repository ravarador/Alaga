/* A fresh day: everything that was already on file this morning, and what will happen by itself as the clock moves. */
function newState(day) {
  const S = {
    day,
    now: OPENS,
    evi: 0,
    seq: 1000,
    centres: JSON.parse(JSON.stringify(CENTRES)),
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
  const nn = n => String(n).padStart(2, '0');

  for (const [rid, centre, name, group, capacity, rest, check] of ROOM_ROWS)
    S.rooms[rid] = { id: rid, centre, name, group, cap: capacity, rest: rest && [...rest], check };

  for (const [n, first, lastName, age, room, arr, lv, mother, emerg, rel] of KID_ROWS) {
    const kid = 'k' + n,
      centre = S.rooms[room].centre,
      area = { cal: '01', air: '02', coc: '03' }[centre],
      months = +age;
    const a = toMins(arr),
      l = toMins(lv),
      week = {};
    for (const w of WEEK) if (n !== '13' || w === 2 || w === 4) week[w] = [[a, l]];
    if (n === '21' || n === '22')
      for (const w of WEEK)
        week[w] = [
          [435, 505],
          [a, l],
        ];
    const started = addMonths(day, -Math.max(1, Math.min(months - 11, 3 + ((+n * 5) % 10))));
    const contacts = [
      {
        id: kid + 'm',
        name: mother,
        rel: 'Mother',
        phone: `403-555-${area}${nn(+n)}`,
        email: NO_EMAIL.includes(mother) ? '' : mother.toLowerCase().replace(/ /g, '.') + '@example.com',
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
        phone: `403-555-${area}${nn(+n < 50 ? +n + 50 : +n + 20)}`,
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
      consent: { ok: n !== '10', by: mother, on: started },
      immun: { got: started, due: addMonths(day, 3 + (+n % 5)) },
      alone: null,
    };
    S.entries[kid] = [];
    S.msgs[kid] = [];
  }
  const K = S.kids;
  K.k6.health.push({
    id: id('h'),
    kind: 'Allergy',
    what: 'Tree nuts',
    severe: true,
    todo: 'Anaphylactic. EpiPen in the red bag by the Foxes door; call 911, then her mother.',
  });
  K.k17.health.push({ id: id('h'), kind: 'Medical condition', what: 'Asthma', severe: false, todo: 'Blue inhaler in his cubby, two puffs if he is wheezing.' });
  K.k41.health.push({ id: id('h'), kind: 'Allergy', what: 'Milk', severe: false, todo: 'Oat milk with his name on it, in the kitchen fridge.' });
  K.k60.health.push({
    id: id('h'),
    kind: 'Dietary need',
    what: 'Halal',
    severe: false,
    todo: 'Elena sends a separate plate when there is meat.'.replace('Elena', 'The kitchen'),
  });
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

  for (const [sid, centre, name, kind, level, pin, room, s, e, cert, months, wage] of STAFF_ROWS) {
    const since = +months ? addDays(addMonths(day, -months), -(months % 9)) : addDays(day, -21),
      back = n => addDays(day, -n);
    const creds = [];
    if (+level) creds.push({ id: id('c'), type: 'cert', on: addDays(since, -130), ends: null, no: cert });
    const aid = { hannah: 20, mehdi: -10 }[sid] ?? 200 + ((name.length * 37) % 500),
      check = { hannah: 25 }[sid] ?? 240 + ((name.length * 53) % 600);
    if (sid !== 'sophie')
      creds.push({ id: id('c'), type: 'aid', on: addMonths(back(-aid), -36), ends: back(-aid), no: `DEMO-FA-${4000 + creds.length + name.length * 7}` });
    creds.push({
      id: id('c'),
      type: 'check',
      on: sid === 'sophie' ? addDays(since, -12) : addMonths(back(-check), -36),
      ends: sid === 'sophie' ? addMonths(addDays(since, -12), 36) : back(-check),
      no: `DEMO-RC-${4000 + name.length * 11}`,
    });
    const trained = {},
      met = addMonths(day, -3);
    POLICIES.forEach((p, i) => {
      if (sid !== 'sophie') trained[p] = met;
      else if (i < 2) trained[p] = since;
    });
    S.staff[sid] = {
      id: sid,
      centre,
      name,
      kind,
      level: +level,
      pin,
      room: room || null,
      shift: s ? [toMins(s), toMins(e)] : null,
      since,
      wage: wage ? +wage : null,
      creds,
      trained,
      stands: sid === 'caleb' || sid === 'rosa' || sid === 'ahmed',
      phone: `403-555-${{ cal: '04', air: '05', coc: '06' }[centre]}${nn(10 + name.length * 3)}`,
    };
    S.on[sid] = null;
    S.clock[sid] = { in: null, out: null };
  }

  /* Shifts for three weeks, each with 30 minutes of unpaid break. */
  for (const wk of [0, 7, 14])
    for (const w of WEEK) {
      const d = addDays(monday(day), wk + w - 1);
      if (!isOpen(d)) continue;
      for (const m of Object.values(S.staff)) {
        if (!m.shift) continue;
        let [s, e] = m.shift;
        if (m.id === 'priya' && wk === 7 && w === 4) e = 900;
        S.shifts.push({ id: id('s'), staff: m.id, day: d, room: m.room, s, e, brk: m.id === 'ben' ? 0 : 30 });
        if (m.id === 'ben') S.shifts.push({ id: id('s'), staff: 'ben', day: d, room: 'club', s: 885, e: 1080, brk: 0 });
      }
    }
  let friday = addDays(monday(day), 11);
  if (!isOpen(friday)) friday = addDays(friday, 7);
  S.off.push({ id: id('o'), staff: 'mehdi', from: friday, to: friday, note: 'Moving house', state: 'asked' });

  /* Who is expected today. */
  for (const k of Object.values(K)) S.att[k.id] = { st: k.week[dow(day)] ? 'due' : 'off', room: k.room, since: null, in: null, out: null, to: null, why: '' };

  /* Menus, activities and observations. */
  for (const c of Object.keys(CENTRES)) {
    S.menus[c] = {};
    S.menuPub[c] = { [monthOf(day)]: true };
    for (const wk of [-7, 0, 7])
      for (const w of WEEK) {
        const d = addDays(monday(day), wk + w - 1);
        if (!isOpen(d)) continue;
        S.menus[c][d] = menuOf(d);
      }
  }
  S.menus.cal[next] = menuOf(next);
  S.menus.cal[next][2] = 'Pasta with walnut pesto';
  for (const wk of [0, 7])
    for (const [room, names] of Object.entries(ACTIVITIES))
      names.forEach((title, i) => {
        if ((wk && i % 2) || !isOpen(addDays(monday(day), wk + i))) return;
        const g = [GOALS[(i + title.length) % 4]];
        if (title.length % 3 === 0) g.push(GOALS[(i + title.length + 1) % 4]);
        S.plan.push({ id: id('p'), room, day: addDays(monday(day), wk + (wk ? i : i)), title, text: ACT_TEXT[title] || '', goals: g });
      });
  const back = n => {
    let d = day;
    for (let i = 0; i < n; i++) d = openDay(d, -1);
    return d;
  };
  const ob = (n, kids, text, goals, by, shared = true) =>
    S.obs.push({ id: id('b'), day: back(n), kids, text, goals: goals.map(g => GOALS[g]), by, shared, photo: null });
  ob(1, ['k4'], 'Filled and emptied the same bucket at the sand table over and over, laughing each time it tipped.', [1], 'Caleb Ross');
  ob(2, ['k4', 'k7'], 'Pointed at the birds on the fence and said "more bird" until we all looked.', [1, 2], 'Hannah Weiss');
  ob(5, ['k4'], 'Took longer than usual to settle for her nap. Rubbing her back helped.', [0], 'Caleb Ross', false);
  ob(3, ['k9'], 'Counted the ramps out loud, then moved one so his car would reach the rug.', [1], 'Hannah Weiss');
  ob(4, ['k14'], 'Asked what each letter on the bean label said, then copied two of them.', [2], 'Joy Adeyemi');
  ob(2, ['k14', 'k11'], 'Made room at the table for Rowan and showed him how to hold the watering can.', [0, 3], 'Joy Adeyemi');
  ob(1, ['k19'], 'Drew a map of the yard with the gate, the tree and a cross for the treasure.', [2, 1], 'Mehdi Karimi');
  ob(3, ['k2'], 'Pulled himself up at the window and waved at the mail carrier.', [0], 'Tala Cruz');

  /* Incidents, medication and messages. */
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
  /* Announcements and documents. */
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

  /* Waitlist. */
  const wait = (first, lastName, months, starts, parent, notes, ago, priority, care) =>
    S.wait.push({
      id: id('w'),
      centre: 'cal',
      first,
      last: lastName,
      dob: addMonths(day, -months),
      want: openDay(addMonths(day, starts), 1),
      days: [...WEEK],
      parent,
      email: parent.toLowerCase().replace(' ', '.') + '@example.com',
      phone: '',
      notes,
      at: at(addDays(day, -ago), 1180),
      priority,
      care,
      closed: null,
    });
  wait('Ezra', 'Whitfield', 9, 4, 'Lena Whitfield', 'Parental leave ends in the spring.'.replace(' in the spring', ' then'), 12, 'None', 'Daycare');
  wait('Kenji', 'Tanaka', 37, 2, 'Yuki Tanaka', "Mei's younger brother.", 5, 'Sibling at the centre', 'Daycare');
  wait('Noemi', 'Castellan', 20, 1, 'Ines Castellan', 'Three days a week would work too.', 9, 'None', 'Daycare');
  wait('Olive', 'Carmichael', 74, 1, 'Grant Carmichael', 'Grade 1, before and after school.', 20, 'None', 'Out-of-school care');
  S.policy.cal =
    "Brothers and sisters of children already here come first, then children of our staff, then everyone in the order they asked. We offer a place by email. If you don't answer by the date in the email, we offer it to the next family.";
  S.policy.air = S.policy.coc = 'Everyone in the order they asked.';

  /* Money. */
  for (const c of Object.keys(CENTRES)) {
    S.fees[c] = { full: 326.25, part: 230, under: 150, before: 430, after: 345, lunch: 45, trip: 18.5 };
    S.payText[c] = `${PAY_TEXT}\n${CENTRES[c].name}, ${CENTRES[c].address}. Questions: ${CENTRES[c].phone}`;
    S.sendAt[c] = 1050;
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
  const tripDay = d => {
    let x = d;
    while (!isOpen(x)) x = addDays(x, 1);
    return x;
  };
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
  for (const kid of ['k16', 'k17', 'k19']) trip(kid, 'Science centre', tripDay(prev + '-12'), 'later');
  for (const kid of ['k11', 'k14']) trip(kid, 'Puppet theatre', tripDay(nextM + '-12'), null);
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
  for (const c of Object.keys(CENTRES)) S.claims[c][prev2] = { on: prev + '-14', no: `DEMO-CLAIM-${{ cal: 280, air: 281, coc: 282 }[c]}` };

  /* Safety. */
  for (let i = 6; i >= 1; i--)
    for (const c of Object.keys(CENTRES)) {
      const d = tripDay(monthOf(addMonths(ym + '-01', -i)) + '-10');
      S.drills.push({
        id: id('l'),
        centre: c,
        kind: 'Fire drill',
        at: at(d, 620),
        secs: 185 + i * 5,
        kids: c === 'cal' ? 19 : 12,
        staff: c === 'cal' ? 7 : 5,
        note: '',
        by: { cal: 'Priya Nair', air: 'Grace Okafor', coc: 'Marion Tessier' }[c],
      });
    }
  for (const c of ['air', 'coc'])
    if (+day.slice(8) > 12)
      S.drills.push({
        id: id('l'),
        centre: c,
        kind: 'Fire drill',
        at: at(tripDay(ym + '-08'), 620),
        secs: 190,
        kids: 12,
        staff: 5,
        note: '',
        by: { air: 'Grace Okafor', coc: 'Marion Tessier' }[c],
      });
  const step = (text, src, doneAt, note = '') => ({ id: id('t'), text, src, at: doneAt, note, by: doneAt ? 'Priya Nair' : '' });
  const hurt = tripDay(addDays(day, -72));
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
    steps: [
      step('Tell the parents of each child involved, right away', 'Child care licensing handbook (September 2025), Part 3', at(last, 990)),
      step(
        "Report it right away in the Child Care Licensing Portal. If you can't, phone Childcare Connect",
        `${REG}, s. 7(2)`,
        at(last, 1005),
        'DEMO-INC-2077',
      ),
      step('Send the full written incident report within two working days', 'Child care licensing handbook (September 2025), Part 3', null),
      step('Start a safety plan right away, and record whether your licensing officer asks for it', 'alberta.ca, Report an incident', null),
    ],
  });
  S.occ.push({
    id: id('q'),
    centre: 'cal',
    kind: 'Accident or injury that needed emergency care or a night in hospital',
    critical: false,
    at: at(hurt, 635),
    aware: at(hurt, 635),
    reported: at(hurt, 670),
    written: at(addDays(hurt, dow(hurt) === 5 ? 3 : 1), 580),
    due: openDay(openDay(hurt, 1), 1),
    what: 'A child fell from the climber and hurt a wrist. The family took them to emergency; the wrist was sprained.',
    did: 'Cold pack and a sling. The family was called at once and came within fifteen minutes.',
    plan: null,
    steps: [
      step('Tell the parents of each child involved, right away', 'Child care licensing handbook (September 2025), Part 3', at(hurt, 640)),
      step("Report it right away in the Child Care Licensing Portal. If you can't, phone Childcare Connect", `${REG}, s. 7(2)`, at(hurt, 670), 'DEMO-INC-1893'),
      step(
        'Send the full written incident report within two working days',
        'Child care licensing handbook (September 2025), Part 3',
        at(addDays(hurt, dow(hurt) === 5 ? 3 : 1), 580),
      ),
    ],
  });
  for (const [c, names] of Object.entries({
    cal: ['Bears', 'Cubs', 'Foxes', 'Homework Club', 'Owls'],
    air: ['Herons', 'Moose Den', 'Otters'],
    coc: ['Eagles', 'Kestrels', 'Sparrows'],
  }))
    names.forEach((n, i) => S.tabs.push({ id: id('j'), centre: c, name: `${n} tablet`, on: back(30 + i) }));

  /* People who can sign in, and what they did lately. */
  const person = (name, email, role, where, status = 'Active') => S.people.push({ id: id('u'), name, email, role, where, status });
  for (const [key, p] of Object.entries(PEOPLE))
    if (key !== 'family')
      person(
        p.name,
        p.email,
        p.role,
        key === 'owner' || key === 'billing' ? 'Whole organisation' : key === 'regional' ? 'Prairie Sky Airdrie, Prairie Sky Calgary' : 'Prairie Sky Calgary',
      );
  person('Grace Okafor', 'grace.okafor@example.com', 'Director', 'Prairie Sky Airdrie');
  person('Marion Tessier', 'marion.tessier@example.com', 'Director', 'Prairie Sky Cochrane');
  for (const k of ['k5', 'k6', 'k9', 'k14', 'k16']) person(K[k].contacts[0].name, K[k].contacts[0].email, 'Parent', 'Prairie Sky Calgary');
  const log = (d, m, who, what, lines = [], centre = 'cal') => S.audit.unshift({ id: id('z'), at: at(d, m), who, what, lines, centre });
  log(back(3), 545, 'Priya Nair', 'Announcement sent: Outside every day', ['To: every family at Prairie Sky Calgary']);
  log(back(2), 500, 'Mona Hassan', 'Medication authorized for Layla Hassan: Amoxicillin', ['Amount: 5 mL', 'Times: 12:00 PM']);
  log(back(2), 910, 'Hannah Weiss', 'Observation logged: Poppy Lindgren, Theo Blackwood');
  log(back(2), 960, 'Owen Baptiste', 'Monthly claim marked as sent: ' + D.month(prev), ['Confirmation: DEMO-CLAIM-311'], 'air');
  log(last, 895, 'Caleb Ross', 'Observation logged: Poppy Lindgren');
  log(last, 935, 'Joy Adeyemi', 'Time off asked for', [`Day: ${D.day(friday)}`, 'Note: Moving house']);
  log(last, 980, 'Priya Nair', 'Incident to report started: Intruder at the centre');
  log(last, 1005, 'Priya Nair', 'Incident to report: reported in the licensing portal', ['Confirmation: DEMO-INC-2077']);
  log(last, 1050, 'Alaga', 'Daily reports sent: 25 children', ['Scheduled for 5:30 PM']);
  return S;
}

/* One month of care for a child, as invoice lines; null while the family's fee isn't chosen. */
function feeLines(S, k, ym) {
  const f = S.fees[k.centre],
    b = S.bill[k.id],
    lines = [],
    hours = usualHours(k);
  if (k.room && GROUPS[S.rooms[k.room].group].care === 'Out-of-school care') {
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
    w = dow(day);
  const sh = (id, s, e, room) => {
    add(s, 'clockin', { s: id });
    if (room) add(s, 'staffin', { s: id, room });
    add(e, 'clockout', { s: id });
  };
  for (const r of STAFF_ROWS) if (r[7]) sh(r[0], toMins(r[7]), toMins(r[8]), r[6]);
  sh('ben', 885, 1080, 'club');
  add(755, 'staffout', { s: 'hannah' });
  add(785, 'staffin', { s: 'hannah', room: 'bears' });
  add(785, 'staffout', { s: 'joy' });
  add(815, 'staffin', { s: 'joy', room: 'bears' });
  add(815, 'staffin', { s: 'hannah', room: 'foxes' });
  const menu = S.menus.cal[day] || menuOf(day);
  const who = {
    cubs: 'Tala Cruz',
    bears: 'Joy Adeyemi',
    owls: 'Mehdi Karimi',
    club: 'Ben Tran',
    otters: 'Daniel Cho',
    herons: 'Rosa Medina',
    moose: 'Lily Chen',
    sparrows: 'Ahmed Youssef',
    kestrels: 'Brigid Doyle',
    eagles: 'Samira Khan',
  };
  const pick = { k8: 'e', k10: 'e', k14: 'e', k19: 'e', k34: 'e', k57: 'e' };
  for (const r of KID_ROWS) {
    const kid = 'k' + r[0],
      n = +r[0],
      room = r[4],
      a = toMins(r[5]),
      l = toMins(r[6]),
      young = +r[3] < 36,
      sleeps = +r[3] < 45,
      j = (n * 7) % 9;
    if (n === 13 && w !== 2 && w !== 4) continue;
    if (n === 21 || n === 22) {
      add(435 + (j % 4), 'arrive', { kid });
      add(505, 'school', { kid });
    }
    add(a, 'arrive', { kid });
    if (n === 25) add(l, 'alone', { kid });
    else add(l, 'leave', { kid, to: kid + (pick[kid] || 'm') });
    const by = t => (room === 'foxes' ? (t < 920 ? 'Caleb Ross' : 'Hannah Weiss') : who[room]);
    const note = (t, o) => {
      if (t > a && t < l) add(t, 'entry', { kid, e: { ...o, by: by(t) } });
    };
    const ate = x => EATEN[2 + Math.floor(wobble(day, kid, x) * 3)];
    if (room === 'club') {
      note(935, { kind: 'Meal', meal: 'Afternoon snack', food: menu[3], ate: 'All' });
      continue;
    }
    if (a < 520) note(525 + (j % 5), { kind: 'Meal', meal: 'Breakfast', food: menu[0], ate: ate('b') });
    note(590 + (j % 4), { kind: 'Meal', meal: 'Morning snack', food: menu[1], ate: ate('s') });
    if (+r[3] < 30) note(565 + j * 2, { kind: 'Diaper', result: 'wet' });
    if (ACTIVITIES[room]) note(room === 'cubs' ? 645 : 632, { kind: 'Activity', text: ACTIVITIES[room][w - 1] });
    note({ cubs: 705, foxes: 710, bears: 720 }[room] ?? 722, { kind: 'Meal', meal: 'Lunch', food: menu[2], ate: ate('l') });
    if (young) note(735 + j, { kind: 'Diaper', result: n % 3 ? 'wet' : 'bowel movement' });
    if (sleeps) {
      const s0 = (S.rooms[room].rest ? S.rooms[room].rest[0] : 750) + 6 + j,
        s1 = s0 + 74 + j * 2;
      add(s0, 'nap', { kid, by: by(s0) });
      add(s1, 'wake', { kid });
      if (S.rooms[room].check) for (let t = s0 + 14; t < s1; t += 14) add(t, 'check', { kid, by: by(t), pos: n % 2 ? 'on their back' : 'on their side' });
    }
    note(900 + (j % 5), { kind: 'Meal', meal: 'Afternoon snack', food: menu[3], ate: ate('a') });
    if (n % 2 === 0 || n === 7) note(925 + j, { kind: 'Mood', mood: ['happy', 'happy', 'calm', 'tired'][n % 4] });
  }
  add(485, 'message', { kid: 'k4', from: 'Sara Lindgren', text: 'Poppy slept badly last night, so she may be tired early. Could she nap a bit sooner today?' });
  add(571, 'message', { kid: 'k6', from: 'Ritu Bhatt', text: "Anika's new EpiPen is in her bag. The old one runs out this month." });
  add(577, 'reply', { kid: 'k6', by: 'Hannah Weiss', text: 'Thank you. The new one is in the red bag by the door now, and the old one is in her backpack.' });
  add(641, 'photo', { kids: ['k4', 'k7'], img: 'yard', text: 'Looking for birds in the yard', by: 'Caleb Ross' });
  add(655, 'photo', { kids: ['k14', 'k11'], img: 'blocks', text: 'The tallest tower this week', by: 'Joy Adeyemi' });
  add(721, 'dose', { auth: 'k12', by: 'Joy Adeyemi' });
  return ev.map((e, i) => ({ ...e, i })).sort((x, y) => x.t - y.t || x.i - y.i);
}

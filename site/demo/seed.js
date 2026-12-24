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

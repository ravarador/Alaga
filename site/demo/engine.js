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
      const h =
        Math.round(
          (days.filter(d => wobble(m.id, d) > 0.03).reduce((t, d) => t + paidMins(m) - 5 + wobble(d, m.id) * 12, 0) /
            60) *
            100,
        ) / 100;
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

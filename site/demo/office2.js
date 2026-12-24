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
  return { todo, text: todo ? `${todo} of ${n1(asked.length, 'staff member')} ${todo === 1 ? 'has' : 'have'} training to do.` : 'everyone is trained on every policy.' };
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
  <section><h2>Training on policies</h2><p class="${trained.left ? 'warnt' : 'okt'}"><b>${cap(trained.text)}</b></p><ul class="plain">${P.toTrain(m).map(p => `<li>${p}: ${m.trained[p] ? `trained ${D.date(m.trained[p])}` : '<b class="warnt">to do</b>'}</li>`).join('')}</ul>${link('Record a training', 'training')}</section>`;
};
SEND.credential = (d, v, o) => {
  const m = staff(o.id),
    f = P.credForm(v.type);
  if (!v.on || v.on > S.day) return f.when;
  if (f.ends && (v.type !== 'cert' || P.certExpires) && (!v.ends || v.ends <= v.on)) return f.until;
  A.credential(
    o.id,
    { type: v.type, on: v.on, ends: v.type === 'cert' && !P.certExpires ? null : v.ends || null, no: v.no.trim(), level: v.type === 'cert' ? Math.max(1, m.level) : 0 },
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
  return `<h1>Documents</h1>${pickCentre(d)}<p class="lead">Families are asked to read each document and sign that they did. Publishing a changed document makes a new version, and families sign again.</p>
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

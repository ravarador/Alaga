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

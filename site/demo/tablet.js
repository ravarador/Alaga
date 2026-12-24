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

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

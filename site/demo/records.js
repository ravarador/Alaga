/* What only Ontario's centres record: serious occurrences, with the yearly analysis of them, and hazards. Then what their
   Inspection page looks for. The rules are the app's own, in src/Alaga.Web/Safety and src/Alaga.Web/Inspection. */

/* ---------- serious occurrences: SeriousOccurrences.cs ---------- */
/* The five kinds, each with the licensing manual's sub-categories. */
const OCC_KINDS = {
  1: ['Category 1: Death of a child', []],
  2: ['Category 2: Abuse or neglect, or an allegation of it', []],
  3: ['Category 3: Life-threatening injury or illness', ['Injury', 'Illness']],
  4: ['Category 4: Missing or temporarily unsupervised child', ['Missing, child found', 'Missing, child still missing']],
  5: [
    'Category 5: Unplanned disruption of service',
    [
      ...['Fire', 'Flood', 'Gas leak', 'Carbon monoxide detected', 'Outbreak', 'Lockdown'],
      ...['Other emergency relocation or temporary closure', 'Public Health ordered closure'],
    ],
  ],
};
const occName = o => OCC_KINDS[o.cat][0] + (o.sub ? ` (${o.sub})` : '');
const occOf = id => S.occ.find(o => o.id === id);
/* The filing checklist, in order. The children's aid society is for abuse or neglect alone. */
const OCC_STEPS = {
  report: {
    text: 'Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours',
    src: `${ONT_REG}, s. 38(1)(b)`,
    ref: 'CCLS report number',
    done: 'Reported to the ministry',
  },
  aid: {
    text: "Report it to the children's aid society. Each person who suspects abuse or neglect reports it themselves, and doesn't rely on anyone else to",
    src: 'Child, Youth and Family Services Act, 2017, s. 125; licensing manual, appendix "Reportable serious occurrences"',
    ref: "Children's aid worker or file number",
    done: "Reported to the children's aid society",
  },
  tell: {
    text: 'Tell the families of the children involved, as soon as possible',
    src: `Licensing practice (not found in ${ONT_REG}: UNVERIFIED as a duty)`,
    done: 'Families told',
  },
  post: {
    text: 'Post a summary of the report and the action taken, where it can be seen, for at least 10 business days',
    src: `${ONT_REG}, s. 38(1)(c)`,
    done: 'Summary posted',
  },
};
const occSteps = o => Object.keys(OCC_STEPS).filter(key => key !== 'aid' || o.cat === 2);
const occToDo = o => occSteps(o).filter(key => !o.steps[key]).length;

/* S. 38(1)(b): the ministry has a report within 24 hours of the licensee or supervisor becoming aware. */
const occDue = o => o.aware + 1440;
const longSpan = mins => {
  const h = Math.floor((mins % 1440) / 60);
  return mins < 2880 ? span(mins) : `${Math.floor(mins / 1440)} days${h ? ` ${h} h` : ''}`;
};
function occClock(o) {
  const due = occDue(o),
    sent = o.steps.report?.at,
    left = due - nowAt();
  if (sent != null)
    return sent <= due
      ? { tone: 'okt', text: `Reported to the ministry ${D.at(sent)}, within the 24 hours.` }
      : { tone: 'badt', text: `Reported to the ministry ${D.at(sent)}, ${longSpan(sent - due)} after the 24 hours.` };
  return left > 0
    ? { tone: 'warnt', text: `${longSpan(left)} left to report to the ministry: due by ${D.at(due)}.` }
    : { tone: 'badt', late: true, text: `Report to the ministry overdue by ${longSpan(-left)}: it was due by ${D.at(due)}.` };
}

/* S. 38(1)(c): the summary stays up at least 10 business days after the day it goes up. Ontario's holidays on weekdays, which
   aren't business days: OntarioBusinessDays.cs. PublicDemoTests compares them. */
const ONT_NOT_BUSINESS = {
  '2026-09-07': 'Labour Day',
  '2026-10-12': 'Thanksgiving Day',
  '2026-11-11': 'Remembrance Day',
  '2026-12-25': 'Christmas Day',
  '2027-01-01': "New Year's Day",
  '2027-02-15': 'Family Day',
  '2027-03-26': 'Good Friday',
  '2027-03-29': 'Easter Monday',
  '2027-05-24': 'Victoria Day',
  '2027-07-01': 'Canada Day',
  '2027-09-06': 'Labour Day',
  '2027-10-11': 'Thanksgiving Day',
  '2027-11-11': 'Remembrance Day',
  '2027-12-27': 'Christmas Day (observed)',
};
function postingText(o) {
  const posted = o.steps.post,
    from = posted ? dayOf(posted.at) : S.day,
    names = [];
  let day = from;
  for (let n = 0; n < 10; ) {
    day = addDays(day, 1);
    if (dow(day) % 6 === 0) continue; // a Saturday or a Sunday
    if (ONT_NOT_BUSINESS[day]) names.push(`${ONT_NOT_BUSINESS[day]} (${D.monthDay(day)})`);
    else n++;
  }
  const others = names.length > 1 ? `, ${names.slice(0, -1).join(', ')} or ${names[names.length - 1]}` : names.map(x => ` or ${x}`).join('');
  return `${posted ? `Posted ${D.dayYear(from)}. Keep` : `If posted today, ${D.dayYear(from)}, keep`} it up until the end of ${D.dayYear(day)}: 10 business days after the day it goes up, not counting weekends${others}, as ${ONT_REG}, s. 38(1)(c) asks.`;
}

function seriousOccurrences(d) {
  const c = d.centre,
    list = S.occ.filter(o => o.centre === c).sort((a, b) => b.aware - a.aware);
  return `<section data-sec="occurrences"><h2>Serious occurrences at ${esc(S.centres[c].name)}</h2>${
    list.length
      ? `<ul class="cards">${list
          .map(o => {
            const n = occToDo(o),
              clock = occClock(o);
            return `<li class="card ${clock.late ? 'badb' : n ? 'warnb' : ''}"><p>${link(`<b>${esc(occName(o))}</b>`, 'occurrence', { id: o.id })}, ${D.at(o.at)}.</p><p class="${clock.tone}"><b>${clock.text}</b></p><p class="${n ? '' : 'muted'}">${n ? `${n1(n, 'checklist item')} left.` : 'Checklist done.'}</p></li>`;
          })
          .join('')}</ul>`
      : empty('None recorded.')
  }
  ${fold(
    d,
    'occurrence',
    'Start a serious occurrence',
    `<p>The ministry is to have a report within 24 hours of the licensee or supervisor becoming aware of it <span class="src">(${ONT_REG}, s. 38(1)(b))</span>. Starting it here keeps the clock and the checklist; the report itself is made in the Child Care Licensing System.</p>${form(
      d,
      'occurrence',
      { c },
      x => {
        const [, subs] = OCC_KINDS[x.v('cat')] || ['', []],
          moment = (n, day, time) =>
            `<div class="cols">${x.text(n + 'day', day, S.day, { type: 'date' })}${x.text(n + 'at', time, hhmm(S.now), { type: 'time' })}</div>`;
        return `${x.select('cat', 'Kind of serious occurrence', [['', 'Choose…'], ...Object.entries(OCC_KINDS).map(([k, [name]]) => [k, name])], '', { live: true })}${subs.length ? x.select('sub', `Sub-category${occNeedsSub(+x.v('cat')) ? '' : ' (optional)'}`, [['', 'Choose…'], ...subs]) : ''}
        ${moment('', 'Day it happened', 'Time it happened')}${moment('aware', 'Day you became aware', 'Time you became aware')}${x.area('what', 'What happened')}${x.area('did', 'What was done straight away')}`;
      },
      'Start the serious occurrence',
    )}`,
  )}</section>`;
}
const occNeedsSub = cat => cat === 3 || cat === 5;
/* A day and a time from a form, as a moment. */
const momentOf = (day, time) => (day && time ? stamp(day, toMins(time)) : null);
SEND.occurrence = (d, v, o) => {
  const cat = +v.cat,
    at = momentOf(v.day, v.at),
    aware = momentOf(v.awareday, v.awareat);
  if (!cat) return 'Choose the kind of serious occurrence.';
  if (occNeedsSub(cat) && !v.sub) return cat === 5 ? 'Choose what kind of disruption it was.' : 'Choose what kind of injury or illness it was.';
  if (at == null) return 'Say when it happened: the day and the time.';
  if (at > nowAt()) return "When it happened can't be in the future.";
  if (aware == null) return 'Say when you became aware of it: the day and the time.';
  if (aware > nowAt()) return "When you became aware can't be in the future.";
  if (aware < at) return "You can't have become aware of it before it happened.";
  if (!v.what.trim()) return 'Say what happened.';
  if (!v.did.trim()) return 'Say what was done straight away.';
  const x = A.occurrence({ centre: o.c, cat, sub: v.sub || '', at, aware, what: v.what.trim(), did: v.did.trim() }, me(d));
  d.open.occurrence = false;
  d.route = { page: 'occurrence', id: x.id };
  d.top = 1;
};

OFFICE.occurrence = d => {
  const o = occOf(d.route.id);
  if (!o) return gone('Safety', 'safety');
  const clock = occClock(o),
    centre = S.centres[o.centre].name,
    [notice, ...before] = o.notices,
    row = ([key, step]) => {
      const done = o.steps[key],
        extra = [done?.ref, done?.note].filter(Boolean).map(x => ` · ${esc(x)}`);
      return `<li class="${done ? 'done' : ''}"><span class="tick">${done ? icon('check', 16) : ''}</span><div><p><b>${step.text}</b></p><p class="src">${step.src}</p>${
        done
          ? `<p class="okt">Done ${D.at(done.at)}${extra.join('')}. Recorded by ${esc(done.by)}.</p>`
          : d.ui.occ === o.id + key
            ? form(
                d,
                'occstep',
                { o: o.id, k: key },
                x =>
                  `<div class="cols">${x.text('day', 'Day it was done', S.day, { type: 'date' })}${x.text('at', 'Time it was done', hhmm(S.now), { type: 'time' })}${step.ref ? x.text('ref', `${step.ref} (optional)`) : ''}</div>${x.text('note', 'Step note (optional)')}`,
                'Record it as done',
                btn('Cancel', 'occopen'),
              )
            : btn('Mark done', 'occopen', { k: o.id + key }, 'main')
      }</div></li>`;
    };
  return `${back('Safety', 'safety')}<h1>${esc(occName(o))}</h1><p>At ${esc(centre)}. Happened ${D.at(o.at)}; the licensee or supervisor became aware ${D.at(o.aware)}. Started by ${esc(o.by)}, ${D.at(o.started)}.</p>
  <p class="${clock.tone}" role="${clock.late ? 'alert' : 'status'}"><b>${clock.text}</b></p>
  <h2>What happened</h2><p>${nl(o.what)}</p><h3>What was done straight away</h3><p>${nl(o.did)}</p>
  <h2>Filing checklist</h2><ol class="steplist">${occSteps(o)
    .map(key => row([key, OCC_STEPS[key]]))
    .join('')}</ol>
  <section data-sec="notice"><h2>Posting notice</h2><p>${postingText(o)}</p>${
    notice
      ? `${noticeSheet(o, notice)}<p class="muted">Prepared by ${esc(notice.by)}, ${D.at(notice.at)}${before.length ? `; it replaces ${before.length === 1 ? 'an earlier one' : `${before.length} earlier ones`}` : ''}. In the app this is a PDF to print.</p>`
      : empty('No notice prepared yet.')
  }${
    d.ui.occ === o.id + 'notice'
      ? `<section class="card"><p class="muted">Anyone at the centre can read it: don't name children, families or staff.</p>${form(
          d,
          'notice',
          { o: o.id },
          x => `${x.area('summary', 'Summary of the report', notice?.summary || '', 4)}${x.area('action', 'Action taken', notice?.action || o.did)}`,
          'Save the notice',
          btn('Cancel', 'occopen'),
        )}</section>`
      : btn(notice ? 'Prepare a new notice' : 'Prepare the posting notice', 'occopen', { k: o.id + 'notice' })
  }</section>
  <h2>Updates</h2>${o.updates.length ? `<ul class="plain">${o.updates.map(u => `<li>${D.at(u.at)}: ${esc(u.note)}${u.ref ? ` (${esc(u.ref)})` : ''}. <span class="muted">Recorded by ${esc(u.by)}.</span></li>`).join('')}</ul>` : empty('No updates yet.')}${
    d.ui.occ === o.id + 'update'
      ? `<section class="card">${form(
          d,
          'occupdate',
          { o: o.id },
          x =>
            `<div class="cols">${x.text('day', 'Day of the update', S.day, { type: 'date' })}${x.text('at', 'Time of the update', hhmm(S.now), { type: 'time' })}${x.text('ref', 'Reference (optional)')}</div>${x.area('note', "What's new")}`,
          'Add the update',
          btn('Cancel', 'occopen'),
        )}</section>`
      : btn('Add an update', 'occopen', { k: o.id + 'update' })
  }`;
};
/* The notice as it goes on the wall. */
const noticeSheet = (o, notice) =>
  `<div class="paper"><h3>Serious occurrence notification</h3><p>${esc(S.centres[o.centre].name)}</p>${dl([
    ['Type of serious occurrence', esc(occName(o))],
    ['Date of the occurrence', D.dayYear(dayOf(o.at))],
    ['Reported to the ministry', o.steps.report ? D.dayYear(dayOf(o.steps.report.at)) : 'Not yet'],
    ['Summary of the report', nl(notice.summary)],
    ['Action taken', nl(notice.action)],
    ['Posting period', postingText(o)],
  ])}<p class="muted">Posted under ${ONT_REG}, s. 38(1)(c). Prepared by ${esc(notice.by)} with Alaga.</p></div>`;
/* Which part of an occurrence is open to fill in: a step of the checklist, the notice or an update. */
ACT.occopen = (d, o) => {
  d.ui.occ = o.k || null;
  d.note = null;
  d.errs = {};
};
const wrongMoment = (o, at) =>
  at == null
    ? 'Say when it was done: the day and the time.'
    : at > nowAt()
      ? "It can't have been done in the future."
      : at < o.at
        ? "That's before the occurrence happened."
        : '';
SEND.occstep = (d, v, { o: id, k: key }) => {
  const o = occOf(id),
    at = momentOf(v.day, v.at),
    wrong = wrongMoment(o, at);
  if (wrong) return wrong;
  if (key === 'post' && !o.notices.length) return 'Prepare the posting notice first.';
  A.occurrenceStep(id, key, { at, ref: (v.ref || '').trim(), note: v.note.trim() }, me(d));
  d.ui.occ = null;
  ok(d, `Recorded: ${OCC_STEPS[key].done}.`);
};
SEND.occupdate = (d, v, { o: id }) => {
  const at = momentOf(v.day, v.at),
    wrong = wrongMoment(occOf(id), at);
  if (wrong) return wrong;
  if (!v.note.trim()) return 'Say what the update is.';
  A.occurrenceUpdate(id, { at, ref: v.ref.trim(), note: v.note.trim() }, me(d));
  d.ui.occ = null;
  ok(d, 'Added the update.');
};
SEND.notice = (d, v, { o: id }) => {
  if (!v.summary.trim()) return 'Write the summary of the report.';
  if (!v.action.trim()) return 'Say what action was taken.';
  A.occurrenceNotice(id, { summary: v.summary.trim(), action: v.action.trim() }, me(d));
  d.ui.occ = null;
  ok(d, 'Saved the posting notice.');
};
Object.assign(A, {
  occurrence(o, by) {
    const x = { id: nid('q'), by, started: nowAt(), steps: {}, notices: [], updates: [], ...o };
    S.occ.unshift(x);
    audit(by, `Serious occurrence started: ${occName(x)}`, [`Happened: ${D.at(x.at)}`], x.centre);
    return x;
  },
  occurrenceStep(id, key, step, by) {
    const o = occOf(id);
    o.steps[key] = { ...step, by };
    audit(
      by,
      `${OCC_STEPS[key].done}: ${occName(o)}`,
      [`Done: ${D.at(step.at)}`, step.ref && `Reference: ${step.ref}`, step.note && `Note: ${step.note}`],
      o.centre,
    );
  },
  occurrenceUpdate(id, update, by) {
    const o = occOf(id);
    o.updates.push({ ...update, by });
    o.updates.sort((a, b) => a.at - b.at);
    audit(by, `Update to a serious occurrence: ${occName(o)}`, [update.note], o.centre);
  },
  occurrenceNotice(id, notice, by) {
    const o = occOf(id);
    o.notices.unshift({ ...notice, by, at: nowAt() });
    audit(by, `Posting notice prepared: ${occName(o)}`, [notice.summary], o.centre);
  },
});

/* ---------- the yearly analysis: OccurrenceAnalysis.cs ---------- */
const occIn = (c, year) => S.occ.filter(o => o.centre === c && dayOf(o.at).startsWith(year)).sort((a, b) => a.at - b.at);
const analysed = (c, year) => (S.analyses[c + year] ||= []);
function yearlyAnalysis(d) {
  const c = d.centre,
    years = [...new Set([S.day, ...S.occ.filter(o => o.centre === c).map(o => dayOf(o.at))].map(x => x.slice(0, 4)))].sort().reverse();
  return `<section><h2>Yearly analysis of serious occurrences</h2><p>Each year's serious occurrences counted, what repeats, and your patterns and actions, for the program adviser's licensing visit.</p><ul class="plain">${years
    .map(y => `<li>${link(`${y}: ${n1(occIn(c, y).length, 'serious occurrence')}`, 'analysis', { id: c + y })}</li>`)
    .join('')}</ul></section>`;
}
/* The parts of the day: what each is called, how a sentence says it, and the hour it ends. */
const DAY_PARTS = [
  ['Before 9 AM', 'before 9 AM', 9],
  ['9 AM to noon', 'between 9 AM and noon', 12],
  ['Noon to 3 PM', 'between noon and 3 PM', 15],
  ['3 PM and later', 'at 3 PM or later', 24],
];
const partOf = o => DAY_PARTS.findIndex(x => minsOf(o.at) < x[2] * 60);
const reportedIn = o => (!o.steps.report ? 2 : o.steps.report.at <= occDue(o) ? 0 : 1); // in time, late, or not at all
OFFICE.analysis = d => {
  const id = d.route.id || P.main + S.day.slice(0, 4),
    c = id.slice(0, 3),
    year = id.slice(3),
    centre = S.centres[c];
  if (!centre || !/^20\d\d$/.test(year) || !P.people[d.p].at.includes(c)) return gone('Safety', 'safety');
  const list = occIn(c, year),
    count = (labels, of) => labels.map((label, i) => [label, list.filter(o => of(o) === i).length]),
    kinds = [...new Set(list.map(occName))].map(k => [k, list.filter(o => occName(o) === k).length]).sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1)),
    subs = kinds.filter(([k]) => list.some(o => o.sub && occName(o) === k)),
    months = count(MONTHS, o => +dayOf(o.at).slice(5, 7) - 1),
    parts = count(
      DAY_PARTS.map(x => x[0]),
      partOf,
    ),
    reports = count(['Within the 24 hours', 'After the 24 hours', 'No report recorded'], reportedIn),
    busiest = parts.findIndex(x => x[1] * 2 > list.length),
    repeats = [
      ...kinds.filter(x => x[1] > 1).map(([k, n]) => `${n} of the same kind: ${esc(k)}.`),
      ...months.filter(x => x[1] > 1).map(([m, n]) => `${n} in ${m}.`),
      ...(list.length > 2 && busiest >= 0 ? [`${parts[busiest][1]} of ${list.length} happened ${DAY_PARTS[busiest][1]}.`] : []),
      ...(reports[1][1] ? [`${reports[1][1]} ${reports[1][1] === 1 ? 'was' : 'were'} reported to the ministry after the 24 hours.`] : []),
      ...(reports[2][1] ? [`${reports[2][1]} ${reports[2][1] === 1 ? 'has' : 'have'} no ministry report recorded.`] : []),
    ],
    [written] = analysed(c, year),
    numbers = (title, rows) =>
      `<section class="card"><h3>${title}</h3><ul class="lines2">${rows.map(([label, n]) => `<li><span>${esc(label)}</span><b>${n}</b></li>`).join('')}</ul></section>`;
  return `${back('Safety', 'safety')}<h1>Serious occurrences in ${year} at ${esc(centre.name)}</h1><p class="count"><b>${list.length}</b> serious occurrence${list.length === 1 ? '' : 's'}</p>
  <h2>The year in numbers</h2><div class="grid">${numbers(
    'By category',
    count(
      Object.values(OCC_KINDS).map(x => x[0]),
      o => o.cat - 1,
    ),
  )}${subs.length ? numbers('By sub-category', subs) : ''}${numbers('By month', months)}${numbers('By time of day', parts)}${numbers('Reported to the ministry', reports)}</div>
  <h3>What repeats</h3>${repeats.length ? `<ul class="plain">${repeats.map(x => `<li>${x}</li>`).join('')}</ul>` : empty('Nothing repeats.')}
  <section class="card"><h2>Your analysis</h2>${written ? `<p class="muted">Last saved by ${esc(written.by)}, ${D.at(written.at)}.</p>` : ''}${form(d, 'analysis', { c, y: year }, x => `${x.area('patterns', 'Patterns you see', written?.patterns || '', 4)}${x.area('actions', 'What will be done', written?.actions || '', 4)}`, 'Save the analysis')}<p class="muted">In the app, the program adviser gets this page as a PDF.</p></section>
  <h2>Each serious occurrence</h2>${
    list.length
      ? `<ol class="cards">${list
          .map(
            o =>
              `<li class="card"><p>${link(`<b>${esc(occName(o))}</b>`, 'occurrence', { id: o.id })}, ${D.dayYear(dayOf(o.at))}.</p><p class="muted">${['Reported within the 24 hours', 'Reported after the 24 hours', 'No ministry report recorded'][reportedIn(o)]}.</p><p>${nl(o.what)}</p><p><b>Done straight away:</b> ${nl(o.did)}</p></li>`,
          )
          .join('')}</ol>`
      : empty(`None in ${year}.`)
  }`;
};
SEND.analysis = (d, v, o) => {
  if (!v.patterns.trim()) return 'Write the patterns you see, or that there are none.';
  if (!v.actions.trim()) return 'Write what will be done, or that nothing more is needed.';
  analysed(o.c, o.y).unshift({ patterns: v.patterns.trim(), actions: v.actions.trim(), by: me(d), at: nowAt() });
  audit(me(d), `Yearly analysis saved: serious occurrences in ${o.y}`, [], o.c);
  ok(d, 'Analysis saved.');
};

/* ---------- hazards: Hazards.cs ---------- */
const hazardOf = id => S.hazards.find(h => h.id === id);
/* S. 24.3: the families are told of a hazard, unless it is a common one, from January 1, 2027. */
const hazardDue = h => !h.told && !h.common && S.day >= ONT_2027;
function hazards(d) {
  const c = d.centre,
    list = S.hazards.filter(h => h.centre === c).sort((a, b) => b.at - a.at),
    open = list.filter(h => !h.removed),
    shut = list.filter(h => h.removed),
    told = h =>
      h.told
        ? 'Families told.'
        : h.common
          ? "Common hazard: families needn't be told."
          : hazardDue(h)
            ? 'Families not told yet.'
            : 'Families not told (required from January 1, 2027).';
  return `<section data-sec="hazards"><h2>Hazards</h2><p>From January 1, 2027, a centre makes best efforts to remove or reduce the risk of hazards, and tells the families of enrolled children about a hazard and the steps taken, unless it is a common one managed by standard safety measures <span class="src">(${ONT_REG}, s. 24.3)</span>.</p>${
    open.length
      ? `<ul class="cards">${open.map(h => `<li class="card ${hazardDue(h) ? 'badb' : ''}"><p>${link(`<b>${esc(h.where)}</b>`, 'hazard', { id: h.id })}, found ${D.date(h.found)}.</p><p>${esc(h.what)}</p><p class="${h.told ? 'okt' : hazardDue(h) ? 'badt' : 'muted'}">${told(h)}</p></li>`).join('')}</ul>`
      : empty('No hazards open.')
  }
  ${shut.length ? fold(d, 'shut', `Removed hazards (${shut.length})`, `<ul class="plain">${shut.map(h => `<li>${link(esc(h.where), 'hazard', { id: h.id })}, found ${D.date(h.found)}, removed ${D.date(h.removed)}.</li>`).join('')}</ul>`) : ''}
  ${fold(
    d,
    'hazard',
    'Record a hazard',
    form(
      d,
      'hazard',
      { c },
      x =>
        `<div class="cols">${x.text('where', 'Where it is', '', { ph: 'Outdoor play space, by the north gate' })}${x.text('found', 'Day found', S.day, { type: 'date' })}</div>${x.area('what', 'What the hazard is')}${x.area('did', 'What has been or will be done')}${x.check('common', "A common hazard managed by standard safety measures (such as cleaning products locked away or outlet covers): the families don't need to be told")}`,
      'Record the hazard',
    ),
  )}</section>`;
}
SEND.hazard = (d, v, o) => {
  if (!v.where.trim()) return 'Say where it is.';
  if (!v.what.trim()) return 'Say what the hazard is.';
  if (!v.did.trim()) return 'Say what has been or will be done about it.';
  if (!v.found) return 'Give the day it was found.';
  if (v.found > S.day) return "It can't have been found in the future.";
  const h = A.hazard({ centre: o.c, where: v.where.trim(), what: v.what.trim(), did: v.did.trim(), found: v.found, common: !!v.common }, me(d));
  d.open.hazard = false;
  d.route = { page: 'hazard', id: h.id };
  d.top = 1;
};
OFFICE.hazard = d => {
  const h = hazardOf(d.route.id);
  if (!h) return gone('Safety', 'safety');
  const centre = S.centres[h.centre].name,
    rule = h.told
      ? `The families were told on ${D.date(h.told.on)}.`
      : h.common
        ? `A common hazard managed by standard safety measures: the families don't need to be told (${ONT_REG}, s. 24.3(3)).`
        : hazardDue(h)
          ? `Tell the families about this hazard and the steps taken (${ONT_REG}, s. 24.3(2)).`
          : `Telling the families about a hazard and the steps taken is required from January 1, 2027 (${ONT_REG}, s. 24.3(2)). You can tell them now.`;
  return `${back('Safety', 'safety')}<h1>Hazard: ${esc(h.where)}</h1><p>At ${esc(centre)}. Found ${D.date(h.found)}; recorded by ${esc(h.by)}, ${D.at(h.at)}.${h.removed ? ' <b>Removed.</b>' : ''}</p>
  <h2>What the hazard is</h2><p>${nl(h.what)}</p><h3>What has been or will be done</h3><p>${nl(h.did)}</p>
  <section data-sec="families"><h2>Telling the families</h2><p class="${h.told ? 'okt' : hazardDue(h) ? 'badt' : ''}">${rule}</p>${
    h.told
      ? fold(d, 'sent' + h.id, 'What they were sent', `<p>${nl(h.told.text)}</p>`)
      : h.removed
        ? ''
        : `<section class="card"><p class="muted">It goes to the families of every child enrolled at ${esc(centre)} as an announcement, by email and on their page. Change it as you need.</p>${form(d, 'tellhazard', { h: h.id }, x => x.area('text', 'Message to the families', hazardLetter(h), 9), 'Send to the families')}</section>`
  }</section>
  <h2>What happened next</h2>${h.next.length ? `<ol class="cards">${h.next.map(s => `<li class="card"><p><b>${s.what}</b>, ${D.at(s.at)}, by ${esc(s.by)}.</p>${s.note ? `<p>${nl(s.note)}</p>` : ''}</li>`).join('')}</ol>` : empty('Nothing yet.')}${
    h.removed
      ? ''
      : `<section class="card">${form(d, 'hazardnext', { h: h.id }, x => x.area('note', 'What was done'), 'Add the update', btn('Mark it removed', 'unhazard', { h: h.id }))}</section>`
  }`;
};
/* The first draft of what the families are told. */
const hazardLetter = h =>
  [
    `We found a hazard at ${S.centres[h.centre].name}.`,
    `Where: ${h.where}`,
    `What it is: ${h.what}`,
    `What we have done or will do: ${h.did}`,
    "Please speak to the centre's director with any questions.",
  ].join('\n\n');
SEND.tellhazard = (d, v, o) => {
  if (!v.text.trim()) return 'Write what the families are told.';
  const { emails } = A.tellHazard(o.h, v.text.trim(), me(d));
  ok(d, `The families were told, with ${n1(emails, 'email')}.`);
};
SEND.hazardnext = (d, v, o) => {
  if (!v.note.trim()) return 'Say what was done.';
  A.hazardNext(o.h, 'Update', v.note.trim(), me(d));
  ok(d, 'Update added.');
};
ACT.unhazard = (d, o) => {
  const key = 'hazardnext.' + o.h,
    note = (d.drafts[key]?.note || '').trim();
  d.errs[key] = note ? '' : 'Say how it was removed or made safe.';
  if (!note) return;
  delete d.drafts[key];
  A.hazardNext(o.h, 'Removed', note, me(d));
  ok(d, 'Marked removed.');
};
Object.assign(A, {
  hazard(h, by) {
    const x = { id: nid('y'), by, at: nowAt(), told: null, removed: null, next: [], ...h };
    S.hazards.push(x);
    audit(by, `Hazard recorded: ${x.where}`, [x.what], x.centre);
    return x;
  },
  hazardNext(id, what, note, by) {
    const h = hazardOf(id);
    h.next.push({ what, at: nowAt(), by, note });
    if (what === 'Removed') h.removed = S.day;
    audit(by, `Hazard, ${what.toLowerCase()}: ${h.where}`, [note], h.centre);
  },
  tellHazard(id, text, by) {
    const h = hazardOf(id);
    h.told = { on: S.day, text };
    A.hazardNext(id, 'Families told', '', by);
    return A.announce({ centre: h.centre, to: 'all', title: `Hazard at ${S.centres[h.centre].name}: ${h.where}`, text }, by);
  },
});

/* ---------- the Inspection page's Ontario sections ---------- */
/* The months since the first recorded fire drill that had none, of the last 12, before this one: Drills.cs. */
function drillsMissed(c) {
  const held = new Set(S.drills.filter(x => x.centre === c && x.kind === 'Fire drill').map(x => monthOf(dayOf(x.at)))),
    now = monthOf(S.day),
    missed = [];
  for (let i = 12; i > 0; i--) {
    const ym = monthOf(addMonths(now + '-01', -i));
    if (!held.has(ym) && [...held].some(x => x < ym)) missed.push(ym);
  }
  return missed;
}
Object.assign(FOUND, {
  training: c => ({
    title: 'Staff not trained on every policy',
    lines: staffOf(c)
      .map(m => [m, toTrain(m)])
      .filter(([, left]) => left.length)
      .map(
        ([m, left]) =>
          `${link(esc(m.name), 'staffer', { id: m.id })}: ${left.length} ${left.length === 1 ? 'policy' : 'policies'} to do: ${left.map(esc).join(', ')}.`,
      ),
    good: 'Everyone is trained on every policy.',
    foot: `As of today, whatever the period (${ONT_REG}, s. 58(1.1)). ${link('Record a training', 'training')}`,
  }),
  immunization: c => ({
    title: 'Immunization records',
    lines: allKids(c)
      .filter(k => !k.immun.school && (!k.immun.got || (k.immun.due && k.immun.due <= S.day)))
      .map(k => `${link(esc(k.name), 'child', { id: k.id })} (${esc(room(k.room).name)}): ${P.immunization(k)}`),
    good: "No child's immunization record is missing or overdue today.",
  }),
  documents: c => ({
    title: 'Parent handbook and program statement',
    lines: P.documents.flatMap(kind => {
      const doc = S.docs.find(x => x.centre === c && x.kind === kind);
      if (!doc)
        return kind === 'Parent handbook'
          ? `No parent handbook is published in Alaga, so families' receipt of it isn't on record (${ONT_REG}, s. 45).`
          : `No program statement is published in Alaga, so families' receipt of it isn't on record (${ONT_REG}, s. 45(1)(b) and s. 46).`;
      return allKids(c)
        .filter(k => !doc.signed[k.id])
        .map(k => `${link(esc(k.name), 'child', { id: k.id })}: ${esc(doc.kind)}, version ${doc.ver}: not signed by ${esc(mother(k).name)}.`);
    }),
    good: 'Every family has signed the current handbook and program statement.',
  }),
  occurrences(c) {
    const since = monthOf(addDays(S.day, -30));
    return {
      title: 'Serious occurrences, drills and hazards',
      lines: [
        ...S.occ
          .filter(o => o.centre === c && occToDo(o))
          .map(
            o =>
              `${link(esc(occName(o)), 'occurrence', { id: o.id })}, ${D.at(o.at)}: ${n1(occToDo(o), 'filing checklist item')} left.${occClock(o).late ? ' ' + occClock(o).text : ''}`,
          ),
        ...drillsMissed(c)
          .filter(ym => ym >= since)
          .map(ym => link(`No fire drill recorded in ${D.month(ym)} (${ONT_REG}, s. 68(2)).`, 'safety')),
        ...S.hazards
          .filter(h => h.centre === c && !h.removed && hazardDue(h))
          .map(h => `${link(esc(h.where), 'hazard', { id: h.id })}, found ${D.date(h.found)}: the families are still to be told (${ONT_REG}, s. 24.3(2)).`),
      ],
      good: 'No serious occurrence is open, no required drill was missed, and the families were told of every hazard.',
      foot: "Serious occurrences and hazards as they stand today; drills missed in the period's months.",
    };
  },
});

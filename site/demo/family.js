/* The phones: Sara's family pages and mail, and the pages a new family opens from a link. */
const KID = 'k4';
const pcrumb = (label, page) => back(label, page);
function phone(d) {
  const mail = d.p === 'parent' ? 'parent' : 'family',
    unread = S.mail[mail].filter(m => !m.read).length,
    app = d.route.app === 'mail' ? 'mail' : 'web';
  const body = app === 'mail' ? mailApp(d, mail) : d.p === 'parent' ? parentPages(d) : newFamilyPages(d);
  return `<div class="app ph ${d.p}">${body}</div><nav class="dock" aria-label="Apps on the phone"><button type="button" data-a="app" data-app="web" aria-pressed="${app === 'web'}">${icon(d.p === 'parent' ? 'home' : 'note', 22)}<span>${d.p === 'parent' ? 'Alaga' : "Centre's pages"}</span></button><button type="button" data-a="app" data-app="mail" aria-pressed="${app === 'mail'}">${icon('mail', 22)}<span>Mail</span>${unread ? `<i class="n hot">${unread}</i>` : ''}</button></nav>`;
}
ACT.app = (d, o) => {
  d.note = null;
  d.top = 1;
  if (o.app === 'mail') {
    d.back = d.route.app === 'mail' ? d.back : { ...d.route };
    d.route = { app: 'mail', page: 'mail' };
  } else d.route = d.back ? { ...d.back } : { page: START[d.p] };
};
const mailBody = m => {
  const open = `<p>${btn(esc(m.link.text), 'openlink', { to: m.link.to, id: m.link.id ?? '' }, 'main')}</p>${m.aside ? `<p class="muted">${esc(m.aside)}</p>` : ''}`;
  return m.body.map(b => (b === LINK ? open : `<p>${nl(b)}</p>`)).join('') + (m.body.includes(LINK) ? '' : open);
};
/* The first words of an email, for the inbox. */
const peek = m =>
  m.body
    .filter(b => b !== LINK)
    .join(' ')
    .slice(0, 160);
function mailApp(d, who) {
  const list = S.mail[who],
    m = list.find(x => x.id === d.route.id);
  if (m)
    return `<header class="mhead">${back('Inbox', 'mail', { app: 'mail' })}</header><article class="msg"><h1>${esc(m.subject)}</h1><p class="muted">${esc(S.centres.cal.name)} · ${D.at(m.at)}</p>${mailBody(m)}</article>`;
  return `<header class="mhead"><h1>Inbox</h1></header>${list.length ? `<ul class="inbox">${list.map(x => `<li><button type="button" class="${x.read ? '' : 'new'}" data-a="mail" data-id="${x.id}"><span class="from"><b>${esc(S.centres.cal.name)}</b><time>${dayOf(x.at) === S.day ? D.time(minsOf(x.at)) : D.short(dayOf(x.at))}</time></span><span class="subj">${esc(x.subject)}</span><span class="peek">${esc(peek(x))}</span></button></li>`).join('')}</ul>` : `<p class="muted pad">Nothing here yet. Emails from the centre arrive here.</p>`}`;
}
ACT.mail = (d, o) => {
  const who = d.p === 'parent' ? 'parent' : 'family';
  S.mail[who].find(m => m.id === o.id).read = true;
  d.route = { app: 'mail', page: 'mail', id: o.id };
  d.top = 1;
};
ACT.openlink = (d, o) => {
  d.route = { page: o.to === 'home' ? 'home' : o.to, ...(o.id ? { id: o.id } : {}) };
  d.top = 1;
  d.note = null;
};

const FAM = {};
function parentPages(d) {
  let page = d.route.page;
  if (!FAM[page]) page = 'child';
  return `<header class="fhead"><button type="button" class="ahome" data-a="go" data-page="home" aria-label="Alaga: My children">${MARK}<b class="aname">Alaga</b></button><span class="aorg">${esc(ORG)}</span></header><div class="fpage" data-page="${page}">${notice(d)}${FAM[page](d)}</div>`;
}
const familyAnn = () => S.ann.filter(a => a.centre === 'cal' && a.wait == null && (a.to === 'all' || a.to === kid(KID).room) && a.at > nowAt() - 43200);
const annCards = list =>
  list
    .map(
      a =>
        `<section class="card tint"><p><b>${esc(a.title)}</b></p><p class="muted">${esc(a.by)}, ${esc(S.centres.cal.name)} · ${D.day(dayOf(a.at))}, ${D.time(minsOf(a.at))}</p><p>${nl(a.text)}</p></section>`,
    )
    .join('');
const myDocs = () => S.docs.filter(x => x.centre === 'cal'),
  unsignedDocs = () => myDocs().filter(x => !x.signed[KID]).length;
const newReplies = () => S.msgs[KID].filter(m => m.from === 'staff' && !m.seen).length;
const tag = (n, one, many) => (n ? `<i class="n hot" aria-label="${n1(n, one, many)}">${n}</i>` : '');
const row = (label, page, extra = '', o = {}) =>
  `<li><button type="button" class="rowbtn" data-a="go" data-page="${page}"${at$(o)}><span>${label}</span>${extra}${icon('next', 18)}</button></li>`;
FAM.home = d => {
  const k = kid(KID),
    a = S.att[KID],
    ann = familyAnn(),
    owe = owedBy(KID);
  return `<h1>My children</h1><button type="button" class="person card" data-a="go" data-page="child">${avatar(k.name, 'lg', 'rose')}<span><b>${esc(k.name)}</b><span class="muted">${ageText(k.dob, S.day)} · ${esc(room(k.room).name)}</span><span class="${a.st === 'in' ? 'okt' : 'muted'}">${statusLine(a)}</span></span></button>
  <ul class="menu">${row('Documents', 'documents', unsignedDocs() ? `<b class="warnt">${n1(unsignedDocs(), 'document')} to sign</b>` : '<span class="muted">All signed</span>')}${row('Menu', 'menu', '<span class="muted">This month</span>')}${row('Invoices', 'invoices', owe > 0.004 ? `<b class="warnt">${money(owe)} to pay</b>` : '<span class="muted">You owe nothing</span>')}${row('Emails and notifications', 'email')}</ul>
  <h2>Announcements</h2>${ann.length ? annCards(ann) : empty('No announcements from the centre in the last 30 days.')}`;
};
const statusLine = a =>
  ({
    in: `At the centre since ${D.time(a.spans?.at(-1)[0] ?? 0)}`,
    out: `Left the centre at ${D.time(a.out || 0)}`,
    absent: 'Marked absent today',
  })[a.st] || 'Not checked in today';
FAM.child = d => {
  const k = kid(KID),
    a = S.att[KID],
    supply = S.entries[KID].filter(e => e.kind === 'Supply alert'),
    inc = S.inc.filter(i => i.kid === KID),
    tl = timeline(KID),
    meds = S.auths.filter(x => x.kid === KID && x.to >= S.day),
    ph = S.photos.filter(p => p.kids.includes(KID)),
    past = pastDays(KID, d.open.allreports ? 40 : 5),
    nap = openNap(KID);
  return `${pcrumb('My children', 'home')}<div class="who">${avatar(k.name, 'xl', 'rose')}<div><h1>${esc(k.name)}</h1><p class="muted">${esc(room(k.room).name)}, ${esc(S.centres.cal.name)}</p></div></div>
  ${supply.length ? `<section class="card warnb"><h2>Supply alerts</h2><ul class="plain">${supply.map(e => `<li>${esc(entryWords(e))} <span class="muted">Asked at ${D.time(e.t)}</span></li>`).join('')}</ul></section>` : ''}
  ${inc.length ? `<section class="card ${inc.some(i => !i.signed) ? 'badb' : ''}"><h2>Incident reports</h2><ul class="plain">${inc.map(i => `<li>${link(`${D.day(dayOf(i.at))}, ${D.time(minsOf(i.at))}: ${esc(i.where)}`, 'incident', { id: i.id })}<br><b class="${i.signed ? 'okt' : 'badt'}">${i.signed ? 'You signed it' : 'Please read and sign'}</b></li>`).join('')}</ul></section>` : ''}
  <section class="card today"><h2>Today</h2><p class="stat"><b>${statusLine(a)}</b></p><p class="muted">${D.day(S.day)}</p>${nap ? `<p class="chipline">${chip(`${icon('moon', 14)}Asleep now`, 'blue')}</p>` : ''}
  ${tl.length ? `<ol class="tl">${tl.map(x => `<li class="${x.t >= S.now - 1 ? 'fresh' : ''}"><time>${D.time(x.t)}</time><div>${esc(x.text)}${x.photo ? picture(x.photo.img, 'inline') : ''}</div></li>`).join('')}</ol>` : empty('Nothing yet today.')}<p class="muted live"><span class="pulse"></span>This page updates by itself.</p></section>
  <ul class="menu">${row(`Messages with ${esc(S.centres.cal.name)}`, 'messages', tag(newReplies(), 'new reply', 'new replies'))}${row("Poppy's portfolio", 'portfolio', `<span class="muted">${S.obs.filter(o => o.shared && o.kids.includes(KID)).length}</span>`)}${row('Medication', 'med', meds.length ? `<span class="muted">${meds.length} authorized</span>` : '<span class="muted">None</span>')}</ul>
  <h2>Photos</h2>${ph.length ? ph.map(p => photoCard(d, p)).join('') : empty('No photos yet today.')}
  <h2>Announcements</h2>${annCards(familyAnn()) || empty('None in the last 30 days.')}
  <h2>Details</h2>${dl([
    ['Full name', esc(k.name)],
    ['Date of birth', `${D.date(k.dob)} (${ageText(k.dob, S.day)})`],
    ['Room', esc(room(k.room).name)],
    ['First day', D.date(k.start)],
    ['Your relationship', 'Mother'],
    [
      'Photos',
      k.consent.ok
        ? `Agreed by ${esc(k.consent.by)}: photos of Poppy may be shared with the families of the children in them.`
        : 'You asked us not to share photos of Poppy.',
    ],
  ])}
  <h2>Health</h2>${k.health.length ? `<ul class="plain">${k.health.map(h => `<li><b>${esc(h.kind)}: ${esc(h.what)}</b>${h.severe ? ' (severe)' : ''}. ${esc(h.todo)}</li>`).join('')}</ul>` : empty('The centre has no allergies, medical conditions or dietary needs on file.')}
  <h2>Daily reports</h2><ul class="menu">${past.map(x => row(D.dayYear(x), 'report', '', { id: x })).join('')}</ul>${d.open.allreports ? '' : btn('Show earlier days', 'allreports', {}, 'small')}<p class="muted">Something wrong or missing? Tell the centre's director, who can change it.</p>`;
};
ACT.allreports = d => {
  d.open.allreports = true;
};
const photoCard = (d, p) => {
  const liked = p.likes.includes(me(d));
  return `<figure class="photo">${picture(p.img)}<figcaption>${p.text ? `<b>${esc(p.text)}</b>` : ''}<span class="muted">${D.day(p.day)}, ${D.time(p.t)}</span></figcaption><div class="acts"><button type="button" class="btn small ${liked ? 'on' : ''}" data-a="like" data-id="${p.id}" aria-pressed="${liked}">${icon('heart', 16)}${liked ? 'You like this' : 'Like'}</button></div>${p.notes.map(n => `<p class="comment"><b>${esc(n.who)}</b> ${esc(n.text)}</p>`).join('')}${form(d, 'photonote', { id: p.id }, x => x.text('text', 'Comment', ''), 'Send the comment')}<p class="muted">Seen by the centre's staff and ${p.kids.length > 1 ? 'the families of the children in it' : "Poppy's family"} only.</p></figure>`;
};
ACT.like = (d, o) => A.like(o.id, me(d));
SEND.photonote = (d, v, o) => {
  if (!v.text.trim()) return 'Write a comment first.';
  A.photoNote(o.id, me(d), v.text.trim());
};
FAM.incident = d => {
  const i = S.inc.find(x => x.id === d.route.id);
  if (!i) return gone('Poppy', 'child');
  return `${pcrumb('Poppy', 'child')}<h1>Incident report for Poppy</h1>${dl([
    ['When', D.at(i.at)],
    ['Where', esc(i.where)],
    ['What happened', esc(i.what)],
    ['Injury', esc(i.injury || 'None')],
    ['First aid given', esc(i.aid || 'None')],
    ['Who at the centre was told', esc(i.told)],
    ['Logged by', esc(i.by)],
  ])}
  ${i.signed ? box('good', `<p>${icon('check')}<span><b>Signed by ${esc(i.signed.name)}</b> on ${D.at(i.signed.at)}.</span></p>`) : `<section class="card"><h2>Sign the report</h2><p class="muted">Signing says you have read this report. It doesn't say you agree with it: if something is wrong, tell the centre's director.</p>${form(d, 'signinc', { id: i.id }, x => `${x.check('read', 'I have read this incident report')}${x.text('name', 'Type your full name to sign', '', { ph: me(d) })}`, 'Sign the report')}</section>`}`;
};
SEND.signinc = (d, v, o) => {
  if (!v.read) return 'Tick that you have read the report.';
  if (v.name.trim().length < 3) return 'Type your full name to sign.';
  A.signIncident(o.id, v.name.trim());
  ok(d, 'Thank you. The centre can see that you signed.');
};
FAM.messages = d => {
  if (d.live)
    S.msgs[KID].forEach(m => {
      if (m.from === 'staff') m.seen = true;
    });
  return `${pcrumb('Poppy Lindgren', 'child')}<h1>Messages about Poppy</h1><p class="muted">The centre's staff and Poppy's guardians see these messages. For anything urgent, call the centre.</p>${S.msgs[KID].length ? thread(KID, 'family') : empty('No messages yet.')}${form(d, 'famsg', {}, x => x.area('text', `Write to ${esc(S.centres.cal.name)}`, '', 3), 'Send')}`;
};
SEND.famsg = (d, v) => {
  if (!v.text.trim()) return 'Write a message first.';
  A.message(KID, 'family', me(d), v.text.trim());
  ok(d, 'Sent. The classroom tablet shows it now.');
};
FAM.portfolio = d => {
  const list = S.obs.filter(o => o.shared && o.kids.includes(KID)).sort((a, b) => (a.day < b.day ? 1 : -1)),
    ms = [...new Set(list.map(o => monthOf(o.day)))];
  return `${pcrumb('Poppy Lindgren', 'child')}<h1>Poppy's portfolio</h1><p class="muted">What the educators saw Poppy do. Some show goals of "Flight: Alberta's Early Learning and Care Framework".</p>${
    ms
      .map(
        m =>
          `<h2>${D.month(m)}</h2>${list
            .filter(o => monthOf(o.day) === m)
            .map(
              o =>
                `<section class="card"><p><b>${D.day(o.day)}</b></p><p class="flags">${o.goals.map(g => chip(g, 'blue')).join('')}</p><p>${esc(o.text)}</p></section>`,
            )
            .join('')}`,
      )
      .join('') || empty('Nothing yet.')
  }`;
};
FAM.report = d => {
  const x = d.route.id;
  if (!/^\d{4}-\d\d-\d\d$/.test(x || '') || !kid(KID).week[dow(x)]) return gone('Poppy Lindgren', 'child');
  return `${pcrumb('Poppy Lindgren', 'child')}<h1>Poppy's day</h1><p class="muted">${esc(S.centres.cal.name)}, ${D.dayYear(x)}</p><section class="card"><ol class="tl">${pastReport(
    KID,
    x,
  )
    .map(e => `<li><time>${D.time(e.t)}</time><div>${esc(e.text)}</div></li>`)
    .join('')}</ol></section>`;
};
FAM.med = d => {
  const list = S.auths.filter(a => a.kid === KID);
  return `${pcrumb('Poppy', 'child')}<h1>Medication for Poppy</h1>${
    list.length
      ? list
          .map(
            a =>
              `<section class="card"><p><b>${esc(a.name)}</b>, ${esc(a.amount)}</p><p>At ${a.times.map(D.time).join(', ')}, from ${D.date(a.from)} to ${D.date(a.to)}.${a.note ? ` ${esc(a.note)}` : ''}</p>${
                S.given
                  .filter(g => g.auth === a.id)
                  .map(g => `<p class="okt">${icon('check', 16)}Given at ${D.time(g.t)} by ${esc(g.by)}${g.note ? `: ${esc(g.note)}` : ''}</p>`)
                  .join('') || '<p class="muted">Not given yet today.</p>'
              }<p class="muted">You signed on ${D.at(a.on)}.</p></section>`,
          )
          .join('')
      : empty("You haven't authorized any medication for Poppy.")
  }
  <h2>Authorize a medication</h2><p class="muted">Bring the medication to the centre in its original container, labelled by the pharmacy.</p>${form(d, 'authorize', {}, x => `${x.text('name', 'Medication, as on the label', 'Amoxicillin')}${x.text('amount', 'How much each time (for example 5 mL)', '5 mL')}<div class="cols">${x.text('t1', 'Time', hhmm(Math.min(1020, Math.ceil((S.now + 10) / 30) * 30)), { type: 'time' })}${x.text('t2', 'Time 2 (optional)', '', { type: 'time' })}</div><div class="cols">${x.text('from', 'First day', S.day, { type: 'date' })}${x.text('to', 'Last day', addDays(S.day, 7), { type: 'date' })}</div>${x.text('note', 'Instructions (optional)', 'With food.')}${x.check('yes', `I authorize ${esc(S.centres.cal.name)} to give Poppy this medication, in this amount, at these times, on these dates`)}${x.text('sign', 'Type your full name to sign', '', { ph: me(d) })}`, 'Authorize')}`;
};
SEND.authorize = (d, v) => {
  if (!v.name.trim() || !v.amount.trim()) return 'Enter the medication and how much each time.';
  const times = [v.t1, v.t2]
    .filter(Boolean)
    .map(toMins)
    .sort((a, b) => a - b);
  if (!times.length) return 'Enter at least one time of day.';
  if (!v.from || !v.to || v.to < v.from || v.to < S.day) return 'Check the first and last day.';
  if (!v.yes) return 'Tick that you authorize the centre to give it.';
  if (v.sign.trim().length < 3) return 'Type your full name to sign.';
  A.authorize({ kid: KID, name: v.name.trim(), amount: v.amount.trim(), times, from: v.from, to: v.to, note: v.note.trim(), by: v.sign.trim() });
  ok(d, 'Authorized. The classroom tablet shows when it is due.');
  d.top = 1;
};
FAM.menu = d => {
  const days = Object.keys(S.menus.cal)
    .sort()
    .filter(x => x >= monday(S.day) && S.menuPub.cal[monthOf(x)]);
  return `${pcrumb('My children', 'home')}<h1>Menu</h1>${days.map(x => `<section class="card ${x === S.day ? 'tint' : ''}"><p><b>${D.day(x)}</b>${x === S.day ? ' ' + chip('Today', 'ok') : ''}</p>${dl(MEALS.map((m, i) => (S.menus.cal[x][i] ? [m, esc(S.menus.cal[x][i])] : null)))}</section>`).join('') || empty('No menu is published yet.')}`;
};
const HANDBOOK = [
  ['Hours', 'We are open from 7:00 AM to 6:00 PM, Monday to Friday. Please call us by 9:00 AM if your child stays home.'],
  ['Pickup', 'We release a child only to people on the pickup list. A person we have not met shows photo ID.'],
  ['Illness', 'A child with a fever, vomiting or diarrhea stays home until 24 hours after it stops.'],
  ['Food', 'We serve breakfast, two snacks and lunch. Please tell us about allergies before the first day. We keep a nut-free kitchen for some rooms.'],
];
FAM.documents = d =>
  `${pcrumb('My children', 'home')}<h1>Documents</h1>${
    myDocs()
      .map(x => {
        const s = x.signed[KID];
        return `<section class="card"><h2>${esc(x.title)}</h2><p class="muted">Version ${x.ver}, published ${D.date(dayOf(x.at))}.${x.what ? ` What changed: ${esc(x.what)}` : ''}</p>${fold(d, 'read' + x.id, 'Read it (sample pages)', HANDBOOK.map(([h, t]) => `<p><b>${h}.</b> ${t}</p>`).join(''))}${s ? `<p class="okt">${icon('check', 16)}Signed by ${esc(s.name)} on ${D.at(s.at)}.</p>` : form(d, 'signdoc', { id: x.id }, y => `${y.check('read', `I have read the ${esc(x.title)} of ${esc(S.centres.cal.name)}`)}${y.text('name', 'Type your full name to sign', '', { ph: me(d) })}`, 'Sign')}</section>`;
      })
      .join('') || empty('Nothing to read or sign.')
  }`;
SEND.signdoc = (d, v, o) => {
  if (!v.read) return 'Tick that you have read it.';
  if (v.name.trim().length < 3) return 'Type your full name to sign.';
  A.signDoc(o.id, KID, v.name.trim());
  ok(d, 'Signed. Thank you.');
};
FAM.invoices = d => {
  const list = S.inv.filter(v => v.kid === KID).sort((a, b) => b.no - a.no),
    pays = S.pays.filter(p => p.kid === KID).sort((a, b) => (a.day < b.day ? 1 : -1)),
    owe = owedBy(KID);
  return `${pcrumb('My children', 'home')}<h1>Invoices</h1><p class="count"><b>${owe > 0.004 ? `You owe ${money(owe)}` : 'You owe nothing'}</b></p><ul class="menu">${list.map(v => row(`Invoice ${v.no}, ${D.month(v.month)}<br><b>${money(v.total)}</b>`, 'invoice', `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`, { id: v.id })).join('')}</ul><h2>What you paid</h2><ul class="rows">${pays.map(p => `<li><span>${D.date(p.day)}<br><span class="muted">${p.how}${p.ref ? `, ${esc(p.ref)}` : ''}</span></span><b>${money(p.amount)}</b></li>`).join('')}</ul><p class="muted">The centre records payments by hand, so a new one can take a few days to show.</p>`;
};
FAM.invoice = d => {
  const v = S.inv.find(x => x.id === d.route.id && x.kid === KID);
  return v ? pcrumb('Invoices', 'invoices') + invoiceSheet(v) : gone('Invoices', 'invoices');
};
FAM.email = d =>
  `${pcrumb('My children', 'home')}<h1>Emails and notifications</h1><h2>What you hear about</h2><p>Emails go to ${esc(PEOPLE.parent.email)}. To change the address, ask the director.</p>${form(
    d,
    'prefs',
    {},
    x =>
      `<fieldset class="set"><legend>By email</legend><div class="cks col">${[
        ['report', 'Daily reports'],
        ['reply', 'Replies from the centre to my messages'],
        ['announce', 'Announcements'],
        ['photo', 'New photos of my child (at most once an hour)'],
      ]
        .map(([k, t]) => x.check(k, t, S.prefs[k]))
        .join('')}</div></fieldset>`,
    'Save the settings',
  )}<p class="muted">Some things always come: an incident report to sign, a supply alert when your child needs something brought in, and an invoice. Everything also shows in Alaga.</p>`;
SEND.prefs = (d, v) => {
  for (const k of Object.keys(S.prefs)) S.prefs[k] = !!v[k];
  ok(d, 'Your settings are saved.');
};

/* A family that isn't at the centre yet. */
const NEW = {};
const mineWait = () => S.wait.filter(w => w.mine);
function newFamilyPages(d) {
  let page = d.route.page;
  if (!NEW[page]) page = 'inquiry';
  return `<header class="fhead plain">${MARK}<b class="aname">${esc(S.centres.cal.name)}</b></header><div class="fpage" data-page="${page}">${notice(d)}${NEW[page](d)}</div>`;
}
NEW.inquiry = d => {
  const sent = mineWait();
  if (sent.length && !d.ui.again) {
    const w = sent[sent.length - 1];
    return `<h1>Thank you</h1><p>${esc(w.first)} is on ${esc(S.centres.cal.name)}'s waitlist. We've emailed you a link that shows ${esc(w.first)}'s place on it at any time.</p><div class="acts">${btn(`See ${esc(w.first)}'s place`, 'go', { page: 'place', id: w.id }, 'main')}${btn('Open the mail', 'app', { app: 'mail' })}</div><p>${btn('Ask about another child', 'again', {}, 'small')}</p>`;
  }
  const first = !sent.length,
    soon = tripStart(1);
  return `<h1>Ask ${esc(S.centres.cal.name)} about a place</h1><p>Tell the centre about your child and when you'd like care to start. Your child goes on the centre's waitlist, which costs nothing, and the centre will contact you.</p>${fold(d, 'pol', `How ${esc(S.centres.cal.name)} orders its waitlist`, `<p>${nl(S.policy.cal || 'Ask the centre for its waitlist policy.')}</p>`)}
  ${form(
    d,
    'inquire',
    { n: sent.length },
    x =>
      `<h2>Your child</h2>${x.text('first', 'First name', first ? 'Milo' : '')}${x.text('last', 'Last name', 'Moreau')}${x.text('dob', 'Date of birth (or the expected date)', first ? addDays(addMonths(S.day, -20), -9) : '', { type: 'date' })}<h2>Care you'd like</h2>${x.radios(
        'care',
        'Kind of care',
        [
          ['Daycare', '<b>Daycare</b><span class="sub">4 or more hours in a row each day, for children who haven\'t started Grade 1.</span>'],
          ['Out-of-school care', '<b>Out-of-school care</b><span class="sub">Before and after school, at lunch and when schools are closed.</span>'],
        ],
        'Daycare',
        { cls: 'col' },
      )}${x.text('want', 'Start date', soon, { type: 'date' })}${x.checks(
        'days',
        'Days',
        WEEK.map(w => [String(w), DAYS[w]]),
        WEEK.map(String),
      )}<h2>You</h2>${x.text('parent', 'Your name', 'Tessa Moreau')}${x.text('email', 'Email', PEOPLE.family.email, { type: 'email' })}${x.text('phone', 'Phone (optional)', '403-555-0477', { type: 'tel' })}${x.area('notes', 'Anything else the centre should know (optional)', first ? 'Milo naps once a day, after lunch.' : '', 2)}${x.check('ok', `${esc(S.centres.cal.name)} may keep these details to contact me about a place, and to put my child on its waitlist`)}`,
    'Send the inquiry',
  )}`;
};
const tripStart = n => {
  let x = addMonths(monthOf(S.day) + '-01', n);
  while (!isOpen(x)) x = addDays(x, 1);
  return x;
};
ACT.again = d => {
  d.ui.again = 1;
  d.top = 1;
};
SEND.inquire = (d, v) => {
  if (!v.first.trim() || !v.last.trim()) return "Enter your child's first and last name.";
  if (!v.dob) return 'Enter the date of birth, or the expected date.';
  if (!v.want || v.want < S.day) return 'Choose a start date from today on.';
  if (v.dob > v.want) return 'The start date is before the date of birth.';
  if (!v.days?.length) return 'Tick at least one day.';
  if (!v.parent.trim()) return 'Enter your name.';
  if (!/^\S+@\S+\.\S+$/.test(v.email.trim())) return 'Enter your email address, such as name@example.com.';
  if (!v.ok) return 'Tick that the centre may keep these details.';
  A.inquire({
    first: v.first.trim(),
    last: v.last.trim(),
    dob: v.dob,
    want: v.want,
    days: v.days.map(Number),
    parent: v.parent.trim(),
    email: v.email.trim(),
    phone: v.phone.trim(),
    notes: v.notes.trim(),
    care: v.care,
  });
  d.ui.again = 0;
  d.top = 1;
};
NEW.place = d => {
  const w = S.wait.find(x => x.id === d.route.id) || mineWait().pop();
  if (!w) return NEW.inquiry(d);
  const p = !w.closed && placeOf(w),
    o = latestOffer(w);
  return `<h1>Your child's place at ${esc(S.centres.cal.name)}</h1><p>Care asked for from ${D.date(w.want)}.<br>Kind of care: ${w.care}.</p>${o?.state === 'open' ? box('good', `<p><b>The centre offered ${esc(w.first)} a place.</b></p>${btn('See the offer', 'go', { page: 'offer', id: o.id }, 'main')}`) : ''}${p ? `<section class="card place"><p class="nthbig">${ordinal(p.n)}</p><p>of ${p.of} waiting in the ${esc(p.group.charAt(0).toLowerCase() + p.group.slice(1))} group.</p></section><p>The centre will contact you when it can offer a place. Being on the waitlist costs nothing.</p>` : `<p><b>${esc(w.first)} is no longer on the waitlist.</b> ${o?.state === 'accepted' ? 'You accepted a place.' : 'If you have questions, contact the centre.'}</p>`}<h2>How the centre orders its waitlist</h2><p>${nl(S.policy.cal || 'Ask the centre for its waitlist policy.')}</p>`;
};
NEW.offer = d => {
  const o = S.offers.find(x => x.id === d.route.id);
  if (!o) return NEW.inquiry(d);
  const w = S.wait.find(x => x.id === o.wait),
    f = S.forms.find(x => x.offer === o.id);
  const said = {
    accepted: `You accepted the place. Next come ${esc(w.first)}'s enrollment forms.`,
    declined: `You declined the place. ${esc(w.first)} is still on the waitlist.`,
    left: `You declined the place, and ${esc(w.first)} is off the waitlist.`,
    withdrawn: 'The centre withdrew this offer. If you have questions, contact the centre.',
  }[o.state];
  return `<h1>A place for ${esc(w.first)} at ${esc(S.centres.cal.name)}</h1>${dl([
    ['Room', esc(room(o.room).name)],
    ['First day', D.dayYear(o.start)],
    ['Days', daysWords(o.days)],
  ])}${o.state === 'open' ? `<p>Please answer by the end of ${D.dayYear(o.answer)}. If you don't, the offer lapses.</p><div class="acts col">${btn('Accept the place', 'answer', { id: o.id, how: 'accepted' }, 'main')}${btn('Decline, and stay on the waitlist', 'answer', { id: o.id, how: 'declined' })}${btn('Decline, and take my child off the waitlist', 'answer', { id: o.id, how: 'left' })}</div>` : box(o.state === 'accepted' ? 'good' : '', `<p>${said}</p>${f ? btn(f.signed ? 'See the signed forms' : 'Fill in the forms', 'go', { page: 'forms', id: f.id }, 'main') : ''}`)}`;
};
ACT.answer = (d, o) => {
  A.answer(o.id, o.how);
  d.top = 1;
};
NEW.forms = d => {
  const f = S.forms.find(x => x.id === d.route.id);
  if (!f) return NEW.inquiry(d);
  const w = S.wait.find(x => x.id === f.wait),
    head = `<h1>Enrollment forms for ${esc(w.first)}</h1><p class="muted">${esc(S.centres.cal.name)}, ${esc(room(f.room).name)}, from ${D.date(f.start)}, ${daysWords(f.days)}.</p>`;
  if (f.signed)
    return `${head}${box('good', `<p>${icon('check')}<span><b>Signed by ${esc(f.signed.name)}</b> on ${D.at(f.signed.at)}. ${esc(S.centres.cal.name)} has the signed forms.</span></p>`)}${dl([['Allergies', esc(f.data.allergies || 'None')], ['Person 1', `${esc(f.data.p1)} (${esc(f.data.r1)}), ${esc(f.data.h1)}`], f.data.p2 && ['Person 2', `${esc(f.data.p2)} (${esc(f.data.r2)}), ${esc(f.data.h2)}`], ['Photos', f.data.photos === 'yes' ? 'Allowed' : 'No photos'], ['Skin products', f.data.skin === 'yes' ? 'Allowed' : 'No skin products']])}`;
  return `${head}${form(
    d,
    'enroll',
    { id: f.id },
    x =>
      `<h2>Health</h2>${x.text('allergies', 'Allergies (leave empty if none)', '')}${x.text('diet', 'Dietary needs (leave empty if none)', '')}<h2>Person 1</h2>${x.text('p1', 'Full name', w.parent)}${x.text('r1', 'Relationship to your child', 'Mother')}${x.text('h1', 'Phone', w.phone, { type: 'tel' })}<h2>Person 2 (optional)</h2>${x.text('p2', 'Full name', 'Louis Moreau')}${x.text('r2', 'Relationship to your child', 'Grandfather')}${x.text('h2', 'Phone', '403-555-0478', { type: 'tel' })}<p class="muted">Both may pick ${esc(w.first)} up, and person 2 is the emergency contact.</p><h2>Consents</h2>${x.radios(
        'photos',
        `May ${esc(S.centres.cal.name)} take photos of ${esc(w.first)} and share them with you?`,
        [
          ['yes', 'Yes, photos are allowed'],
          ['no', 'No photos'],
        ],
        'yes',
      )}${x.radios(
        'skin',
        `May staff put sunscreen, lotion and diaper cream on ${esc(w.first)}?`,
        [
          ['yes', 'Yes, skin products are allowed'],
          ['no', 'No skin products'],
        ],
        'yes',
      )}<h2>Sign</h2>${x.check('right', 'I confirm these forms are correct')}${x.text('sign', 'Type your full name to sign', '', { ph: w.parent })}`,
    'Sign and send',
  )}`;
};
SEND.enroll = (d, v, o) => {
  if (!v.p1.trim() || !v.h1.trim()) return 'Enter the name and phone of person 1.';
  if (!v.right) return 'Tick that the forms are correct.';
  if (v.sign.trim().length < 3) return 'Type your full name to sign.';
  A.signForms(o.id, v, v.sign.trim());
  d.top = 1;
};

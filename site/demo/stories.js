/* Things to try: short tasks that take the visitor from one person's screen to another's. Both places share most of them,
   each with its own people; a place's `tasks` puts its list together. */
const see = (p, page, id) => ({ p, page, id });
const openTablet = (roomId, panel) => {
  const d = dev('educator');
  d.route = { page: 'tablet' };
  d.ui.who ||= P.who;
  d.ui.room = roomId;
  d.ui.emergency = false;
  d.ui.off = false;
  d.ui.sel = [];
  d.ui.panel = panel || null;
  if (panel?.t === 'msgs')
    S.msgs[panel.k].forEach(m => {
      if (m.from === 'family') m.seen = true;
    });
  d.scrollTo = panel ? '.kid.open' : '.ratio';
};
const goOffice = (p, page, o = {}, ui = {}) => {
  const d = dev(p);
  d.route = { page, ...o };
  Object.assign(d.ui, ui);
  d.top = 1;
  d.note = null;
};
const goPhone = (p, page, o = {}) => {
  const d = dev(p);
  d.route = { page, ...o };
  d.top = 1;
  d.note = null;
};
/* Shows a part of the page rather than its top. */
const showPart = (p, part) => {
  dev(p).top = 0;
  dev(p).scrollTo = part;
};
const mail1 = (who, to) => S.mail[who].find(m => m.link?.to === to);
const called = p => firstName(P.people[p].name);
const nextFri = () => S.off.find(o => o.staff === P.gap.away)?.from || addDays(monday(S.day), 11);
const gapDay = () => ({
  off: S.off.some(o => o.staff === P.gap.away && o.state === 'yes'),
  free: !S.shifts.some(x => x.staff === P.gap.spare && x.day === nextFri() && x.room === P.gap.from),
});
const goGap = to => {
  goOffice('director', 'schedule', {}, { week: monday(nextFri()), day: nextFri() });
  dev('director').centre = P.main;
  showPart('director', to);
};
const badDay = () => openDay(S.day, 1);
/* Ontario's: the serious occurrence that is still open, and the hazard that is still there. */
const outbreak = () => S.occ.find(o => o.centre === P.main && o.sub === 'Outbreak');
const goOutbreak = (part, typed) => {
  const { id } = outbreak(),
    step = part !== 'notice';
  goOffice('director', 'occurrence', { id }, { occ: id + part });
  showPart('director', step ? '.steplist' : '[data-sec="notice"]');
  if (typed) dev('director').drafts[step ? `occstep.${id}.${part}` : `notice.${id}`] = typed;
};
const gate = () => S.hazards.find(h => h.centre === P.main && !h.common);
const TASKS = {
  lunch: () => ({
    id: 'lunch',
    title: 'A lunch reaches the family',
    steps: [
      {
        p: 'educator',
        text: `On the tablet, save ${theirs()}'s lunch in her report.`,
        go: () => openTablet(P.room, { t: 'report', k: P.kid }),
        done: () => S.entries[P.kid].some(e => e.mine),
      },
      { p: 'parent', text: `Look at ${called('parent')}'s phone: it is there already.`, go: () => goPhone('parent', 'child'), see: see('parent', 'child') },
    ],
  }),
  ratio: (who, first) => ({
    id: 'ratio',
    title: 'A room goes over ratio',
    steps: [
      { p: 'educator', text: first, go: () => openTablet(P.room), done: () => S.steps.over },
      {
        p: 'director',
        text: `${called('director')} sees it on Attendance, with the rule it breaks.`,
        go: () => goOffice('director', 'attendance'),
        see: see('director', 'attendance'),
      },
      {
        p: 'educator',
        text: `Sign ${firstName(staff(who).name)} back in to ${room(P.room).name}.`,
        go: () => openTablet(P.room),
        done: () => S.steps.over && !roomNow(P.room).over,
      },
    ],
  }),
  pickup: (k, then) => ({
    id: 'pickup',
    title: `The wrong person comes for ${kid(k).first}`,
    steps: [
      {
        p: 'educator',
        text: `Check out ${kid(k).first}, and press "${kid(k).contacts.find(c => c.pickup === 'never').name} is here".`,
        go: () => openTablet(P.room, { t: 'checkout', k }),
        done: () => S.steps.blocked,
      },
      {
        p: 'educator',
        text: then,
        go: () => openTablet(P.room, { t: 'checkout', k }),
        done: () => S.steps.blocked && S.att[k].st === 'out',
      },
    ],
  }),
  message: () => ({
    id: 'message',
    title: 'A parent writes, the room answers',
    steps: [
      {
        p: 'educator',
        text: `Press Messages beside ${theirs()}, and answer ${called('parent')}.`,
        go: () => openTablet(P.room, { t: 'msgs', k: P.kid }),
        done: () => S.msgs[P.kid].some(m => m.from === 'staff'),
      },
      { p: 'parent', text: 'Read the answer on her phone.', go: () => goPhone('parent', 'messages'), see: see('parent', 'messages') },
    ],
  }),
  incident: () => ({
    id: 'incident',
    title: 'A scraped knee, signed for',
    steps: [
      {
        p: 'educator',
        text: `Save an incident report for ${theirs()}.`,
        go: () => openTablet(P.room, { t: 'incident', k: P.kid }),
        done: () => S.inc.some(i => i.kid === P.kid),
      },
      {
        p: 'parent',
        text: `${called('parent')} reads it and signs.`,
        go: () => {
          const i = S.inc.find(x => x.kid === P.kid);
          goPhone('parent', i ? 'incident' : 'child', i ? { id: i.id } : {});
        },
        done: () => S.inc.some(i => i.kid === P.kid && i.signed),
      },
      {
        p: 'director',
        text: `${called('director')} finds the signature on ${theirs()}'s page.`,
        go: () => {
          goOffice('director', 'child', { id: P.kid });
          showPart('director', '[data-sec="incidents"]');
        },
        see: see('director', 'child', P.kid),
      },
    ],
  }),
  place: () => ({
    id: 'place',
    title: 'From a first question to a signed place',
    steps: [
      {
        p: 'family',
        text: `${called('family')} asks for a place for ${P.asks.first}.`,
        go: () => goPhone('family', 'inquiry'),
        done: () => S.wait.some(w => w.mine),
      },
      {
        p: 'director',
        text: `${called('director')} offers ${P.asks.first} a place, on Enrollment.`,
        go: () => {
          const w = S.wait.find(x => x.mine && !x.closed);
          goOffice('director', 'enrollment', {}, w && !latestOffer(w) ? { offering: w.id } : {});
          if (w) showPart('director', '.mineb');
        },
        done: () => S.offers.some(o => S.wait.find(w => w.id === o.wait)?.mine),
      },
      {
        p: 'family',
        text: `${called('family')} accepts, from the email.`,
        go: () => {
          const m = mail1('family', 'offer');
          goPhone('family', 'mail', m ? { app: 'mail', id: m.id } : { app: 'mail' });
          if (m) m.read = true;
        },
        done: () => S.forms.length > 0,
      },
      {
        p: 'family',
        text: 'She fills in the enrollment forms and signs.',
        go: () => {
          const f = S.forms[S.forms.length - 1];
          goPhone('family', f ? 'forms' : 'inquiry', f ? { id: f.id } : {});
        },
        done: () => S.forms.some(f => f.signed),
      },
    ],
  }),
  money: () => ({
    id: 'money',
    title: "Next month's invoices",
    steps: [
      {
        p: 'billing',
        text: `${called('billing')} sends every invoice for the month at once.`,
        go: () => {
          goOffice('billing', 'invoices', {}, { bm: nextMonth() });
          dev('billing').centre = P.main;
        },
        done: () => S.inv.some(v => v.month === nextMonth() && v.kid === P.kid),
      },
      {
        p: 'parent',
        text: `${called('parent')} opens hers from the email.`,
        go: () => {
          const m = mail1('parent', 'invoice');
          goPhone('parent', 'mail', { app: 'mail', id: m.id });
          m.read = true;
        },
        see: see('parent', 'invoice'),
      },
      {
        p: 'billing',
        text: 'Record the e-transfer she sends.',
        go: () => {
          goOffice('billing', 'payments');
          const d = dev('billing'),
            owe = owedBy(P.kid);
          d.centre = P.main;
          if (owe > 0) d.drafts['pay.' + P.main] = { kid: P.kid, amount: owe.toFixed(2) };
        },
        done: () => S.pays.some(p => p.kid === P.kid && p.day === S.day),
      },
    ],
  }),
  occurrence: summary => ({
    id: 'occurrence',
    title: 'An outbreak, reported in time',
    steps: [
      {
        p: 'director',
        text: 'On Safety, open the outbreak. The ministry wants a report within 24 hours.',
        go: () => {
          goOffice('director', 'safety');
          showPart('director', '[data-sec="occurrences"]');
        },
        see: {
          ...see('director', 'occurrence'),
          get id() {
            return outbreak().id;
          },
        },
      },
      {
        p: 'director',
        text: "It is reported in the ministry's own system. Record that here, with the number it gave.",
        go: () => goOutbreak('report', { ref: 'DEMO-SO-1187' }),
        done: () => !!outbreak().steps.report,
      },
      {
        p: 'director',
        text: 'Save the notice that goes on the wall. It names nobody.',
        go: () => goOutbreak('notice', { summary }),
        done: () => outbreak().notices.length > 0,
      },
      {
        p: 'director',
        text: 'Record that it is posted. Alaga says until which day it stays up.',
        go: () => goOutbreak('post'),
        done: () => !!outbreak().steps.post,
      },
    ],
  }),
  hazard: () => ({
    id: 'hazard',
    title: 'A hazard, and telling the families',
    steps: [
      {
        p: 'director',
        text: 'On Safety, open the north gate, and send its message to the families.',
        go: () => {
          goOffice('director', 'hazard', { id: gate().id });
          showPart('director', '[data-sec="families"]');
        },
        done: () => !!gate().told,
      },
      { p: 'parent', text: `${called('parent')} reads it on her phone.`, go: () => goPhone('parent', 'home'), see: see('parent', 'home') },
    ],
  }),
  dayoff(take) {
    const { away, spare, to, s, e } = P.gap,
      name = firstName(staff(spare).name);
    return {
      id: 'dayoff',
      title: 'A day off, and the gap it leaves',
      steps: [
        {
          p: 'director',
          text: `Approve ${firstName(staff(away).name)}'s Friday off, on Schedule.`,
          go: () => goGap('[data-sec="off"]'),
          done: () => gapDay().off,
        },
        {
          p: 'director',
          text: take,
          go: () => {
            goGap(`[data-row="${spare}"]`);
            dev('director').far = 1;
          },
          done: () => gapDay().off && gapDay().free,
        },
        {
          p: 'director',
          text: `Add ${name} to ${room(to).name} that Friday, ${D.time(toMins(s))} to ${D.time(toMins(e))}.`,
          go: () => {
            goGap('form[data-f="shift"]');
            dev('director').drafts.shift = { who: spare, day: nextFri(), room: to, s, e, brk: '30' };
          },
          done: () => gapDay().off && !scheduleCheck(P.main, monday(nextFri())).find(x => x.d === nextFri()).problems.length,
        },
      ],
    };
  },
  menu: (title, food) => ({
    id: 'menu',
    title,
    steps: [
      {
        p: 'director',
        text: `On Menus, find the lunch with ${food}.`,
        go: () => goOffice('director', 'menus', {}, { week: monday(badDay()) }),
        see: see('director', 'menus'),
      },
      {
        p: 'director',
        text: 'Change that lunch, and save the menu.',
        go: () => goOffice('director', 'menus', {}, { week: monday(badDay()) }),
        done: () => !menuConflicts(P.main, monthOf(badDay())).length,
      },
    ],
  }),
};
const stories = () => (P.list ||= P.tasks()); // put together once, when the place's day has started
const stepDone = (s, i) => !!(s.steps[i].done ? s.steps[i].done() : S.steps[s.id + i]);
const storyAt = s => {
  let i = 0;
  while (i < s.steps.length && stepDone(s, i)) i++;
  return i;
};
const nextStory = () => stories().find(s => storyAt(s) < s.steps.length);
function markSeen() {
  // a "look at it" step is done once that page is on the screen, after the steps before it
  for (const s of stories()) {
    const i = storyAt(s),
      x = s.steps[i];
    if (!x?.see) continue;
    const d = devs[x.see.p];
    if (
      visible().includes(x.see.p) &&
      d?.route.page === x.see.page &&
      (!x.see.id || d.route.id === x.see.id) &&
      d.route.app !== 'mail' &&
      (i > 0 || UI.openStory === s.id)
    ) {
      S.steps[s.id + i] = 1;
      return true;
    }
  }
  return false;
}

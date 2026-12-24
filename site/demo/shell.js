/* The demo around the app: which province's centre you see, who you are, what time it is, and things to try. */
const UI = { p: 'director', side: false, play: false, toasts: [], openStory: null, info: '' };
const MOMENTS = [
  [440, 'Opening'],
  [575, 'Morning'],
  [695, 'Lunch'],
  [790, 'Nap'],
  [965, 'Pickup'],
  [1075, 'Closing'],
];
const START_AT = 695;
/* ---------- drawing ---------- */
const $ = (q, el = document) => el.querySelector(q);
const TRIO = ['director', 'educator', 'parent'];
const visible = () => (UI.side ? TRIO : [UI.p]);
const FRAMES = {
  browser: '<div class="chrome"><i></i><i></i><i></i><span class="url"></span></div><div class="scroll"></div>',
  tablet: '<div class="chrome"><i></i><i></i><i></i><span class="url"></span></div><div class="scroll"></div>',
  phone:
    '<div class="status"><b class="stime"></b><span class="island"></span><svg width="26" height="13" viewBox="0 0 26 13" aria-hidden="true"><rect x=".7" y=".7" width="21.600" height="11.600" rx="3.500" fill="none" stroke="currentColor" stroke-width="1.400"/><rect x="3" y="3" width="14" height="7" rx="1.500" fill="currentColor"/><path d="M24 4.500v4" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg></div><div class="scroll"></div><div class="dockslot"></div>',
};
let shown = '';
function drawStage() {
  const list = visible(),
    stage = $('#stage'),
    key = P.id + list.join();
  document.body.dataset.view = UI.side ? 'three' : 'one';
  document.body.dataset.device = UI.side ? '' : P.people[UI.p].device;
  if (shown !== key) {
    stage.className = 'stage ' + (UI.side ? 'three' : 'one');
    shown = key;
    stage.innerHTML = list
      .map(p => {
        const x = P.people[p];
        return `<section class="spot ${x.device}" aria-label="${esc(x.name)}, ${x.role}">${UI.side ? `<p class="tagline">${avatar(x.name, 'sm', TONE[p])}<b>${esc(x.name)}</b><span>${x.role}</span></p>` : ''}<div class="frame f-${x.device}" data-dev="${p}"><div class="screen">${FRAMES[x.device]}</div></div></section>`;
      })
      .join('');
  }
  for (const p of list) drawDev(p);
}
function drawDev(p) {
  const d = dev(p),
    f = $(`.frame[data-dev="${p}"]`),
    sc = $('.scroll', f),
    x = P.people[p];
  if (!f) return;
  let html,
    dock = '';
  d.live = true;
  if (x.device === 'phone') {
    const out = phone(d),
      cut = out.lastIndexOf('<nav class="dock"');
    html = out.slice(0, cut);
    dock = out.slice(cut);
  } else html = x.device === 'tablet' ? tablet(d) : office(d);
  d.live = false;
  const here = d.route.page + (d.route.id || ''),
    across = f.dataset.at === here ? [...sc.querySelectorAll('.tw')].map(x => x.scrollLeft) : [];
  keepFocus(f, () => {
    sc.innerHTML = html;
    if (dock) $('.dockslot', f).innerHTML = dock;
  });
  f.dataset.at = here;
  sc.querySelectorAll('.tw').forEach((x, i) => {
    if (d.far || across[i]) x.scrollLeft = d.far ? 9999 : across[i];
  });
  d.far = 0;
  if (p === 'educator') f.classList.toggle('as-web', d.route.page === 'web');
  if (x.device === 'phone') $('.stime', f).textContent = D.time(S.now).replace(/ [AP]M/, '');
  if (x.device !== 'phone') $('.url', f).textContent = 'Alaga · ' + P.org;
  if (d.top || d.scrollTo) {
    const to = d.scrollTo && $(d.scrollTo, sc),
      box = getComputedStyle(sc).overflowY !== 'visible' ? sc : null,
      bar = $('.selbar.some', sc),
      // A form for the selected children opens under their bar, which can stay on top of the list.
      gap = bar && to?.matches('.selbar ~ *') && getComputedStyle(bar).position === 'sticky' ? bar.offsetHeight + 20 : 12;
    if (box) {
      box.scrollTop = to ? Math.max(0, to.getBoundingClientRect().top - box.getBoundingClientRect().top + box.scrollTop - gap) : 0;
    }
    const y = (box || !to ? f : to).getBoundingClientRect().top;
    if (!UI.side && (y < 0 || (to && !box && (y < 60 || y > innerHeight * 0.6)) || (d.jump && y > innerHeight * 0.5)))
      scrollTo({ top: Math.max(0, y + scrollY - $('.whobar').offsetHeight - 12), behavior: 'auto' });
    d.top = 0;
    d.scrollTo = null;
    d.jump = 0;
  }
}
function keepFocus(root, change) {
  const a = document.activeElement,
    inside = a && root.contains(a) && a !== document.body;
  let find = null,
    sel = null;
  if (inside) {
    const form = a.closest('form');
    if (a.name && form)
      find = `form[data-fk="${CSS.escape(form.dataset.fk)}"] [name="${CSS.escape(a.name)}"]${a.type === 'radio' || a.type === 'checkbox' ? `[value="${CSS.escape(a.value)}"]` : ''}`;
    else if (a.dataset.a || a.dataset.ch)
      find = `${a.tagName.toLowerCase()}${Object.entries(a.dataset)
        .map(([k, v]) => `[data-${k}="${CSS.escape(v)}"]`)
        .join('')}`;
    else if (a.tagName === 'SUMMARY') find = a.parentNode === root ? 'summary' : `details[data-o="${CSS.escape(a.parentNode.dataset.o)}"]>summary`;
    try {
      sel = [a.selectionStart, a.selectionEnd];
    } catch {
      sel = null;
    }
  }
  change();
  if (find) {
    const b = $(find, root) || $('.scroll', root);
    if (b) {
      if (b.className === 'scroll') b.tabIndex = -1;
      b.focus({ preventScroll: true });
      if (sel?.[0] != null)
        try {
          b.setSelectionRange(...sel);
        } catch {
          /* not a text field */
        }
    }
  }
}
const SKY = [
  [420, 251, 236, 219],
  [510, 246, 241, 228],
  [630, 232, 241, 245],
  [780, 228, 240, 246],
  [930, 240, 241, 232],
  [1010, 250, 238, 217],
  [1080, 238, 225, 226],
];
function skyAt(t) {
  const i = Math.max(
      1,
      SKY.findIndex(x => x[0] >= t),
    ),
    a = SKY[i - 1],
    b = SKY[i],
    f = Math.min(1, Math.max(0, (t - a[0]) / (b[0] - a[0])));
  return `rgb(${[1, 2, 3].map(j => Math.round(a[j] + (b[j] - a[j]) * f)).join(' ')})`;
}
/* Draws a part again, and leaves someone who uses the keyboard on the button they were on. */
const redraw = (q, html) => {
  const part = $(q);
  keepFocus(part, () => {
    part.innerHTML = html;
  });
};
let lastP = '';
function drawTop() {
  const m = MOMENTS.reduce((a, x) => (S.now >= x[0] ? x[0] : a), 0);
  redraw(
    '#place',
    Object.values(PLACES)
      .map(x => `<button type="button" data-a="place" data-id="${x.id}" aria-pressed="${x === P}">${x.name}</button>`)
      .join(''),
  );
  redraw(
    '#clock',
    `<button type="button" class="playbtn" data-a="play" aria-label="${UI.play ? 'Pause the day' : 'Play the day'}">${icon(UI.play ? 'pause' : 'play', 20)}<span>${UI.play ? 'Pause' : S.now >= CLOSES ? 'Play again' : 'Play the day'}</span></button><p class="nowtime"><b id="nowt">${D.time(S.now)}</b><span class="long">${D.day(S.day)}</span><span class="short">${DAYS[dow(S.day)].slice(0, 3)}, ${D.short(S.day)}</span></p>`,
  );
  const r = $('#slide');
  if (document.activeElement !== r || UI.play) r.value = S.now;
  r.setAttribute('aria-valuetext', D.time(S.now));
  r.style.setProperty('--at', `${((S.now - OPENS) / (CLOSES - OPENS)) * 100}%`);
  redraw(
    '#moments',
    MOMENTS.map(
      ([t, n]) =>
        `<button type="button" data-a="jump" data-t="${t}" style="--x:${((t - OPENS) / (CLOSES - OPENS)).toFixed(3)}" aria-pressed="${t === m}">${n}</button>`,
    ).join(''),
  );
  redraw(
    '#people',
    Object.entries(P.people)
      .map(
        ([p, x]) =>
          `<button type="button" class="pers" data-a="be" data-p="${p}" aria-pressed="${!UI.side && UI.p === p}">${avatar(x.name, '', TONE[p])}<span><b>${esc(x.role)}</b><span>${esc(x.name)}</span></span>${S.unseen[p] && !visible().includes(p) ? `<i class="n hot" aria-label="${S.unseen[p]} new">${S.unseen[p]}</i>` : ''}</button>`,
      )
      .join(''),
  );
  if (lastP !== P.id + UI.p + UI.side) {
    lastP = P.id + UI.p + UI.side;
    const bar = $('#people'),
      on = $('[aria-pressed=true]', bar);
    if (on) {
      const a = on.getBoundingClientRect(),
        b = bar.getBoundingClientRect();
      if (a.left < b.left || a.right > b.right) bar.scrollLeft += a.left - b.left - (b.width - a.width) / 2;
    }
  }
  $('#sidebtn').setAttribute('aria-pressed', UI.side);
  document.body.style.setProperty('--sky', skyAt(S.now));
}
const swapper = () => {
  const web = dev('educator').route.page === 'web';
  return `<div class="swap" role="group" aria-label="Which device">${[
    ['tablet', 'On the tablet', !web],
    ['web', 'In a browser', web],
  ]
    .map(
      ([to, t, on]) => `<button type="button" data-a="swap" data-to="${to}" aria-pressed="${on}">${icon(to === 'web' ? 'laptop' : 'tablet', 18)}${t}</button>`,
    )
    .join('')}</div>`;
};
const narrow = () => innerWidth < 1100 && !UI.side; // the list then sits above the screen, and the step you are on in a strip at the bottom
function drawSide() {
  const all = stories(),
    doneN = all.filter(s => storyAt(s) === s.steps.length).length,
    cur = all.find(s => s.id === UI.openStory);
  redraw(
    '#about',
    UI.side
      ? `<h2>Side by side</h2><p>${P.about.together}</p>`
      : `<h2>You are ${esc(P.people[UI.p].name)}</h2><p>${P.about[UI.p].replace(P.centres[P.main].name, esc(ours()))}</p>${UI.p === 'educator' ? swapper() : ''}`,
  );
  redraw(
    '#tries',
    `<summary><b>Things to try</b><span>${doneN} of ${all.length} done</span>${icon('down', 18)}</summary><ul>${all
      .map(s => {
        const at = storyAt(s),
          fin = at === s.steps.length,
          open = UI.openStory === s.id;
        return `<li class="story ${fin ? 'fin' : ''} ${open ? 'open' : ''}"><button type="button" class="stitle" data-a="story" data-id="${s.id}" aria-expanded="${open}"><span class="tick">${fin ? icon('check', 15) : ''}</span><span>${s.title}</span><span class="cnt">${fin ? 'Done' : at ? `${at} of ${s.steps.length}` : ''}</span></button>${open ? `<ol>${s.steps.map((x, i) => `<li class="${i < at ? 'done' : i === at ? 'now' : ''}"><span class="tick">${i < at ? icon('check', 13) : i + 1}</span><div><p>${x.text}</p>${i === at ? `<button type="button" class="btn small main" data-a="step" data-id="${s.id}" data-i="${i}">Take me to ${called(x.p)}${icon('arrow', 15)}</button>` : ''}</div></li>`).join('')}</ol>${fin ? '<p class="fint">Done. Pick another, or look around.</p>' : ''}` : ''}</li>`;
      })
      .join('')}</ul>`,
  );
  const strip = $('#strip'),
    idle = UI.side && !cur && !UI.nostrip && nextStory();
  strip.hidden = (!cur && !idle) || (narrow() && $('#tries').open);
  document.body.dataset.strip = strip.hidden ? '' : '1';
  if (idle)
    redraw(
      '#strip',
      `<p><b>Things to try</b><span>${idle.title}</span></p><div><button type="button" class="btn small main" data-a="story" data-id="${idle.id}">Start</button><button type="button" class="x" data-a="nostrip" aria-label="Close">${icon('close', 18)}</button></div>`,
    );
  if (cur) {
    const at = storyAt(cur),
      x = cur.steps[at];
    redraw(
      '#strip',
      x
        ? `<p><b>${cur.title}</b><span>${at + 1} of ${cur.steps.length}. ${x.text}</span></p><div>${onStep(x) ? '' : `<button type="button" class="btn small main" data-a="step" data-id="${cur.id}" data-i="${at}">Take me there</button>`}<button type="button" class="x" data-a="story" data-id="${cur.id}" aria-label="Stop this one">${icon('close', 18)}</button></div>`
        : `<p><b>${cur.title}</b><span>Done.</span></p><div>${nextStory() ? `<button type="button" class="btn small main" data-a="story" data-id="${nextStory().id}">Next: ${nextStory().title}</button>` : ''}<button type="button" class="x" data-a="story" data-id="${cur.id}" aria-label="Close">${icon('close', 18)}</button></div>`,
    );
  }
}
const onStep = x => visible().includes(x.p) && UI.arrived === x.p; // side by side, the next step can be on another screen
function drawToasts() {
  $('#toasts').innerHTML = UI.toasts
    .map(
      t =>
        `<div class="toast">${t.p ? avatar(P.people[t.p].name, 'sm', TONE[t.p]) : ''}<p>${t.p ? `<b>${esc(called(t.p))}'s ${P.people[t.p].device === 'browser' ? 'screen' : P.people[t.p].device}</b> ` : ''}${esc(t.text)}</p>${t.p ? `<button type="button" class="btn small" data-a="look" data-i="${t.i}">See it</button>` : ''}<button type="button" class="x" data-a="drop" data-i="${t.i}" aria-label="Dismiss">${icon('close', 16)}</button></div>`,
    )
    .join('');
}
function draw() {
  while (markSeen());
  drawTop();
  drawStage();
  if (markSeen()) drawTop();
  drawSide();
  drawToasts();
  remember();
}

/* ---------- news for someone who isn't on the screen ---------- */
let tn = 0;
const WHERE = [
  [/over ratio/, 'attendance'],
  [/asked about a place|the place$|enrollment forms/, 'enrollment'],
  [/time off/, 'schedule'],
  [/^.* signed the /, 'documents'],
  [/incident report|wrote about/, 'child'],
];
function onNudge(p, kind, text) {
  if (quiet) return;
  if (visible().includes(p)) {
    if (UI.side && p === 'director' && /over ratio/.test(text) && dev(p).route.page === 'attendance') dev(p).scrollTo = '.room.over';
    return;
  }
  S.unseen[p] = (S.unseen[p] || 0) + 1;
  if (UI.toasts.some(t => t.p === p && t.text === text)) return;
  toast(p, text, () => {
    if (kind === 'mail') {
      const m = S.mail[p === 'parent' ? 'parent' : 'family'][0];
      goPhone(p, 'mail', { app: 'mail', id: m.id });
      m.read = true;
    } else if (p === 'parent')
      goPhone(
        'parent',
        /reply/i.test(text)
          ? 'messages'
          : /read and sign/.test(text)
            ? 'documents'
            : /menu/.test(text)
              ? 'menu'
              : /payment/i.test(text)
                ? 'invoices'
                : /portfolio/.test(text)
                  ? 'portfolio'
                  : 'child',
      );
    else if (p === 'educator') openTablet(P.room, /wrote/.test(text) ? { t: 'msgs', k: P.kid } : /Medication/.test(text) ? { t: 'med', k: P.kid } : null);
    else {
      const w = WHERE.find(([re]) => re.test(text));
      goOffice(p, w ? w[1] : 'today', w?.[1] === 'child' ? { id: P.kid } : {});
      if (w?.[1] === 'child') showPart(p, /wrote/.test(text) ? '#messages' : '[data-sec="incidents"]');
    }
  });
}
function toast(p, text, open) {
  const t = { i: ++tn, p, text, open };
  UI.toasts = [...UI.toasts.slice(-1), t];
  setTimeout(() => {
    if (UI.toasts.includes(t)) {
      UI.toasts = UI.toasts.filter(x => x !== t);
      drawToasts();
    }
  }, 9000);
}

/* ---------- from one province to the other ---------- */
/* Each has a day of its own, which waits as you left it while you look at the other. The same person's same page is on the
   screen there, at the same time of day, or later if you had been further. Who opened nothing there comes back to the page
   they left. */
let waiting = {};
const stayed = d => d.came?.route === d.route && d.came.web === d.ui.web;
function travel(id) {
  if (id === P.id) return;
  const was = { S, EV, devs, story: UI.openStory },
    there = waiting[id];
  waiting[P.id] = was;
  P = PLACES[id];
  if (there) {
    ({ S, EV, devs } = there);
    if (S.now < was.S.now) jump(was.S.now);
  } else {
    devs = {};
    startDay(today(), was.S.now);
  }
  UI.openStory = there?.story || null;
  UI.arrived = false;
  UI.toasts = [];
  if (!P.people[UI.p]) UI.p = 'director';
  for (const p of visible()) if (was.devs[p] && !stayed(was.devs[p])) samePage(p, was.devs[p]);
}
/* A page about one child, invoice or incident gives way to the list it is in, and one only the other province has too. */
function samePage(p, { route, ui }) {
  const d = dev(p),
    list = ({ page, id }) => (id || P.without.includes(page) ? (P.people[p].device === 'phone' ? START[p] : PARENT[page]) : page);
  if (d.route.page !== route.page) d.route = route.app ? { page: route.page, app: route.app } : { page: list(route) };
  if (ui.web && d.ui.web?.page !== ui.web.page) d.ui.web = { page: list(ui.web) };
  if (ui.who) d.ui.who ||= P.who;
  d.came = { route: d.route, web: d.ui.web };
  d.top = 1;
}

/* ---------- what the demo's own buttons do ---------- */
function be(p) {
  UI.p = p;
  UI.side = false;
  S.unseen[p] = 0;
  UI.toasts = UI.toasts.filter(t => t.p !== p);
  dev(p).jump = 1;
  dev(p).top = 1;
}
function jump(t) {
  t = Math.round(t);
  UI.arrived = false;
  if (t >= S.now) {
    quiet++;
    advance(t);
    quiet--;
  } else restart(t, true);
}
function restart(at, said) {
  const keep = {};
  for (const [p, d] of Object.entries(devs)) keep[p] = d.route.id || d.route.app ? null : d.route;
  startDay(S.day, at);
  devs = {};
  for (const [p, r] of Object.entries(keep)) if (r) dev(p).route = r;
  if (keep.educator && keep.educator.page === 'tablet') dev('educator').ui.who = null;
  UI.toasts = [];
  if (said) toast(null, 'The clock went back, so the day started again. What you changed today is cleared.');
}
let timer = null,
  held = false;
addEventListener('pointerdown', () => {
  held = true;
});
for (const e of ['pointerup', 'pointercancel', 'blur'])
  addEventListener(e, () => {
    held = false;
  });
function play(on) {
  UI.play = on;
  clearInterval(timer);
  if (!on) return;
  if (S.now >= CLOSES) restart(OPENS);
  timer = setInterval(() => {
    if (held) return;
    const t = nextEvent()?.t ?? S.now + 10;
    advance(Math.min(S.now + 10, Math.max(S.now + 2, t)));
    if (S.now >= CLOSES) play(false);
    draw();
  }, 750);
}
const SHELL = {
  place: o => travel(o.id),
  play: () => play(!UI.play),
  jump: o => jump(+o.t),
  be: o => be(o.p),
  side: () => {
    UI.side = !UI.side;
    if (UI.side) {
      S.unseen = {};
      if (!['tablet'].includes(dev('educator').route.page)) dev('educator').route = { page: 'tablet' };
      dev('educator').ui.who ||= P.who;
    }
  },
  again: () => {
    play(false);
    waiting = {};
    restart(START_AT);
    UI.openStory = null;
    toast(null, 'A fresh day. Everything you changed is cleared.');
  },
  story: o => {
    UI.openStory = UI.openStory === o.id ? null : o.id;
    UI.arrived = false;
  },
  step: o => {
    const s = stories().find(x => x.id === o.id),
      x = s.steps[+o.i];
    play(false);
    UI.openStory = s.id;
    if (narrow()) $('#tries').open = false;
    if (!(UI.side && TRIO.includes(x.p))) be(x.p);
    x.go();
    dev(x.p).jump = 1;
    UI.arrived = x.p;
  },
  look: o => {
    const t = UI.toasts.find(x => x.i === +o.i);
    if (!t) return;
    be(t.p);
    t.open();
    UI.toasts = UI.toasts.filter(x => x !== t);
  },
  nostrip: () => {
    UI.nostrip = true;
  },
  drop: o => {
    UI.toasts = UI.toasts.filter(x => x.i !== +o.i);
  },
  swap: o => {
    const d = dev('educator');
    d.route = { page: o.to };
    d.top = 1;
  },
};
ACT.persona = (d, o) => {
  be(o.p);
  goPhone(o.p, o.page);
};

/* ---------- listening ---------- */
const devOf = el => {
  const f = el.closest('[data-dev]');
  return f && dev(f.dataset.dev);
};
function inSight(e) {
  // on the screen, inside its device, and not under the bar that stays at the top
  const r = e.getBoundingClientRect(),
    sc = e.closest('.scroll'),
    own = getComputedStyle(sc).overflowY !== 'visible',
    b = sc.getBoundingClientRect(),
    bar = $('.whobar').getBoundingClientRect().bottom;
  return r.top >= Math.max(bar, own ? b.top : 0) - 2 && r.bottom <= Math.min(innerHeight, own ? b.bottom : innerHeight) + 2;
}
const tell = d => {
  const n = $(`.frame[data-dev="${d.p}"] .note`);
  if (n && !inSight(n)) {
    toast(null, d.note.text);
    drawToasts();
  }
}; // a message above the fold is said again beside the button
function readForm(f) {
  const out = {};
  for (const el of f.elements) {
    if (!el.name || el.closest('form') !== f) continue;
    if (el.type === 'checkbox') {
      out[el.name] ||= [];
      if (el.checked) out[el.name].push(el.value);
    } else if (el.type === 'radio') {
      if (el.checked) out[el.name] = el.value;
      else out[el.name] ??= '';
    } else out[el.name] = el.value;
  }
  for (const el of f.elements) if (el.type === 'checkbox' && !el.dataset.many) out[el.name] = out[el.name].length ? '1' : '';
  return out;
}
function saveDraft(f, el) {
  const d = devOf(f),
    k = f.dataset.fk,
    t = (d.drafts[k] ||= {});
  if (el.type === 'checkbox') t[el.name] = [...f.querySelectorAll(`[name="${CSS.escape(el.name)}"]`)].filter(x => x.checked).map(x => x.value);
  else if (el.name && (el.type !== 'radio' || el.checked)) t[el.name] = el.value;
}
document.addEventListener('click', e => {
  const b = e.target.closest('[data-a]');
  if (!b || b.disabled) return;
  const d = devOf(b),
    o = { ...b.dataset },
    was = d?.note;
  if (SHELL[o.a] && !d) SHELL[o.a](o);
  else if (d && ACT[o.a]) ACT[o.a](d, o);
  else return;
  if (d && ['go', 'panel', 'tabroom', 'mail', 'openlink'].includes(o.a)) d.errs = {};
  draw();
  if (d && d.note !== was) tell(d);
});
document.addEventListener('input', e => {
  const f = e.target.closest('form[data-f]');
  if (f && devOf(f)) saveDraft(f, e.target);
  if (e.target.id === 'slide') {
    $('#nowt').textContent = D.time(+e.target.value);
    e.target.style.setProperty('--at', `${((e.target.value - OPENS) / (CLOSES - OPENS)) * 100}%`);
  }
});
document.addEventListener('change', e => {
  const el = e.target;
  if (el.id === 'slide') {
    play(false);
    jump(+el.value);
    draw();
    return;
  }
  const f = el.closest('form[data-f]'),
    d = devOf(el);
  if (!d) return;
  if (f && el.name) {
    saveDraft(f, el);
    if (el.dataset.live) {
      const t = d.drafts[f.dataset.fk];
      if (el.name === 'kind' || el.name === 'meal') {
        for (const k of ['food', 'text', 'result', 'mood', 'ate', 't', 'end']) if (el.name === 'kind' || k === 'food') delete t[k];
      }
      d.errs = {};
      draw();
    }
    if (f.dataset.f === 'charge' && el.name === 'kind') {
      const t = d.drafts[f.dataset.fk];
      t.amount = el.value === 'Field trip' ? S.fees[d.centre].trip.toFixed(2) : '';
      draw();
    }
    if (f.dataset.f === 'pay' && el.name === 'kid' && el.value) {
      const owe = owedBy(el.value);
      d.drafts[f.dataset.fk].amount = owe > 0 ? owe.toFixed(2) : '';
      draw();
    }
    return;
  }
  if (el.dataset.ch && ACT[el.dataset.ch]) {
    const was = d.note;
    ACT[el.dataset.ch](d, { ...el.dataset, value: el.value, checked: el.checked });
    draw();
    if (d.note !== was) tell(d);
  }
});
document.addEventListener('submit', e => {
  const f = e.target.closest('form[data-f]');
  e.preventDefault();
  if (!f) return;
  const d = devOf(f),
    key = f.dataset.fk,
    v = readForm(f),
    { f: name, fk: _k, ...o } = f.dataset;
  for (const el of f.elements) if (el.name) saveDraft(f, el);
  d.note = null;
  const wrong = SEND[name](d, v, o);
  if (wrong) d.errs[key] = wrong;
  else {
    delete d.errs[key];
    delete d.drafts[key];
  }
  draw();
  if (!wrong) return tell(d);
  const e1 = $(`.frame[data-dev="${d.p}"] form[data-fk="${CSS.escape(key)}"] .err`);
  if (e1 && !inSight(e1)) e1.scrollIntoView({ block: 'center' });
});
document.addEventListener(
  'toggle',
  e => {
    const t = e.target;
    if (t.id === 'tries') {
      drawSide();
      return;
    }
    if (t.dataset?.o && t.isConnected) {
      const d = devOf(t);
      if (d) d.open[t.dataset.o] = t.open;
    }
  },
  true,
);
document.addEventListener('focusin', e => {
  if (UI.play && e.target.matches?.('.frame input, .frame textarea, .frame select')) {
    play(false);
    drawTop();
  }
});
document.addEventListener('keydown', e => {
  const d = devs.educator;
  if (
    !visible().includes('educator') ||
    !d ||
    d.ui.who ||
    !d.ui.pick ||
    d.route.page !== 'tablet' ||
    e.ctrlKey ||
    e.metaKey ||
    e.altKey ||
    e.target.matches?.('input,textarea,select')
  )
    return;
  if (/^\d$/.test(e.key)) ACT.key(d, { n: e.key });
  else if (e.key === 'Backspace') ACT.key(d, { n: 'x' });
  else return;
  e.preventDefault();
  draw();
});

/* ---------- the address, and starting ---------- */
const PAGES = {
  director: k => OFFICE[k] && may('director', k),
  owner: k => OFFICE[k] && may('owner', k),
  regional: k => OFFICE[k] && may('regional', k),
  billing: k => OFFICE[k] && may('billing', k),
  educator: k => k === 'tablet' || k === 'web',
  parent: k => FAM[k] || k === 'mail',
  family: k => NEW[k] || k === 'mail',
};
/* The address says whose screen is shown and which page, so a page can be sent to someone and the browser's Back button
   goes to the page before. Where the address itself led adds no step to go back to. */
let arriving = true;
function remember() {
  const { page, id } = dev(UI.p).route,
    h = [P.id === 'alberta' ? '' : P.id, ...(UI.side ? ['together'] : [UI.p, page, id])]
      .filter(Boolean)
      .join('-')
      .replace(/[^\w-]/g, '');
  if (location.hash.slice(1) !== h)
    try {
      history[arriving ? 'replaceState' : 'pushState'](null, '', '#' + h);
    } catch {
      /* a browser may refuse so many in a row: the address stays as it was */
    }
  arriving = false;
}
/* With nothing in the address it is the centre the home page shows first: Alberta's to a visitor whose device keeps Alberta's
   time, otherwise Ontario's. An address without a province is Alberta's, as every one was before Ontario had a centre here. */
const addressed = () => {
  const [id, ...rest] = location.hash.slice(1).split('-');
  if (!id) return [Intl.DateTimeFormat().resolvedOptions().timeZone === 'America/Edmonton' ? 'alberta' : 'ontario'];
  return ['ontario', 'alberta'].includes(id) ? [id, ...rest] : ['alberta', id, ...rest];
};
function fromHash() {
  const [place, p, page, ...id] = addressed();
  arriving = true;
  if ([p, page, ...id].some(x => x && (/\W/.test(x) || x in {})) || (p && p !== 'together' && !PLACES[place].people[p])) return; // not an address the demo wrote
  travel(place);
  if (!p) return;
  if (p === 'together') {
    if (!UI.side) SHELL.side();
    return;
  }
  be(p);
  if (page && PAGES[p](page) && !P.without.includes(page)) {
    const d = dev(p);
    d.route = { page, ...(id.length ? { id: id.join('-') } : {}), ...(page === 'mail' ? { app: 'mail' } : {}) };
  }
}
function today() {
  const t = new Date(),
    d = isoOf(new Date(Date.UTC(t.getFullYear(), t.getMonth(), t.getDate())));
  return d >= P.lastDay ? P.lastDay : firstOpen(d);
}
function start() {
  P = PLACES[addressed()[0]];
  startDay(today(), START_AT);
  fromHash();
  $('#tries').open = innerWidth >= 1100;
  $('#again').innerHTML = `${icon('redo', 18)}<span>Start the day again</span>`;
  $('#again').setAttribute('aria-label', 'Start the day again');
  $('#again').title = 'Start the day again';
  $('#sidebtn').innerHTML = `${icon('split', 20)}Side by side`;
  draw();
  window.addEventListener('hashchange', () => {
    fromHash();
    draw();
  });
  document.documentElement.dataset.ready = '1';
}
start();

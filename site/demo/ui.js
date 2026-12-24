/* Small pieces every screen uses: avatars, forms that keep what you typed, tables, notices. */
const TONE = { director: 'teal', educator: 'blue', parent: 'rose', owner: 'plum', regional: 'moss', billing: 'clay', family: 'sky' };
const MARK =
  '<svg class="mark" viewBox="0 0 32 32" width="28" height="28" aria-hidden="true"><rect width="32" height="32" rx="9" fill="#0f766e"/><path d="M22.600 19.800a7.600 7.600 0 1 1 .3-7.100" fill="none" stroke="#fff" stroke-width="3.400" stroke-linecap="round"/><circle cx="16" cy="16.200" r="2.500" fill="#fff"/></svg>'.replace(
    /(\.\d)00/g,
    '$1',
  );
const avatar = (name, size = '', tone = '') => `<span class="av ${size} ${tone}" aria-hidden="true">${esc(initials(name))}</span>`;
let devs = {};
const newDev = p => ({ p, route: { page: START[p] }, drafts: {}, open: {}, errs: {}, note: null, centre: P.main, ui: {} });
const START = { director: 'attendance', educator: 'tablet', parent: 'child', owner: 'centres', regional: 'centres', billing: 'billing', family: 'inquiry' };
const dev = p => (devs[p] ||= newDev(p));
const me = d => P.people[d.p].name;

/* Buttons and links that act: data-a names the action, data-* its details. */
const at$ = o =>
  Object.entries(o || {})
    .map(([k, v]) => (v == null || v === false ? '' : ` data-${k}="${esc(v)}"`))
    .join('');
const btn = (label, a, o = {}, cls = '') => `<button type="button" class="btn ${cls}" data-a="${a}"${at$(o)}>${label}</button>`;
const link = (label, page, o = {}, cls = '') => `<button type="button" class="lnk ${cls}" data-a="go" data-page="${page}"${at$(o)}>${label}</button>`;
const back = (label, page, o = {}) =>
  `<p class="crumb"><button type="button" class="lnk" data-a="go" data-page="${page}"${at$(o)}>${icon('back', 16)}${esc(label)}</button></p>`;
/* A page whose incident, invoice or roll call is gone, as after a reload: what was made in the day goes with it. */
const gone = (label, page) => `${back(label, page)}<p class="muted">This isn't here any more: the day has started again since.</p>`;

/* A form remembers what was typed while the page around it is drawn again. */
function form(d, name, o, body, submit, extra = '') {
  const key = [name, ...Object.values(o || {})].join('.'),
    draft = d.drafts[key] || {};
  const v = (n, dflt = '') => draft[n] ?? dflt;
  const wrap = (label, inner, hint) => `<label class="f"><span class="fl">${label}</span>${inner}${hint ? `<span class="hint">${hint}</span>` : ''}</label>`;
  const x = {
    v,
    text: (n, label, dflt = '', o2 = {}) =>
      wrap(
        label,
        `<input name="${n}" type="${o2.type || 'text'}" value="${esc(v(n, dflt))}"${o2.max ? ` maxlength="${o2.max}"` : ' maxlength="160"'}${o2.ph ? ` placeholder="${esc(o2.ph)}"` : ''}${o2.min ? ` min="${o2.min}"` : ''}${o2.step ? ` step="${o2.step}"` : ''}${o2.mode ? ` inputmode="${o2.mode}"` : ''} autocomplete="off">`,
        o2.hint,
      ),
    area: (n, label, dflt = '', rows = 3, hint = '') =>
      wrap(label, `<textarea name="${n}" rows="${rows}" maxlength="1000">${esc(v(n, dflt))}</textarea>`, hint),
    select: (n, label, opts, dflt = '', o2 = {}) => {
      const cur = String(v(n, dflt));
      return wrap(
        label,
        `<select name="${n}"${o2.live ? ' data-live="1"' : ''}>${opts
          .map(op => {
            const [val, txt] = Array.isArray(op) ? op : [op, op];
            return `<option value="${esc(val)}"${String(val) === cur ? ' selected' : ''}>${esc(txt)}</option>`;
          })
          .join('')}</select>`,
        o2.hint,
      );
    },
    check: (n, label, dflt = false) =>
      `<label class="ck"><input type="checkbox" name="${n}" value="1"${(draft[n] ?? (dflt ? ['1'] : [])).length ? ' checked' : ''}><span>${label}</span></label>`,
    checks: (n, legend, opts, dflt = []) => {
      const cur = draft[n] ?? dflt;
      return `<fieldset class="set"><legend>${legend}</legend><div class="cks">${opts
        .map(op => {
          const [val, txt] = Array.isArray(op) ? op : [op, op];
          return `<label class="ck"><input type="checkbox" name="${n}" value="${esc(val)}"${cur.includes(String(val)) ? ' checked' : ''} data-many="1"><span>${esc(txt)}</span></label>`;
        })
        .join('')}</div></fieldset>`;
    },
    radios: (n, legend, opts, dflt = '', o2 = {}) => {
      const cur = v(n, dflt);
      return `<fieldset class="set"><legend>${legend}</legend><div class="cks ${o2.cls || ''}">${opts
        .map(op => {
          const [val, txt] = Array.isArray(op) ? op : [op, esc(op)];
          return `<label class="ck"><input type="radio" name="${n}" value="${esc(val)}"${String(val) === String(cur) ? ' checked' : ''}${o2.live ? ' data-live="1"' : ''}><span>${txt}</span></label>`;
        })
        .join('')}</div></fieldset>`;
    },
  };
  const err = d.errs[key];
  return `<form class="form" data-f="${name}" data-fk="${esc(key)}"${at$(o)} novalidate>${body(x)}${err ? `<p class="err" role="alert">${esc(err)}</p>` : ''}<div class="acts"><button type="submit" class="btn main">${submit}</button>${extra}</div></form>`;
}
const notice = d => (d.note ? `<p class="note ${d.note.bad ? 'bad' : ''}" role="status">${esc(d.note.text)}</p>` : '');
const box = (kind, inner, role = '') => `<div class="box ${kind}"${role ? ` role="${role}"` : ''}>${inner}</div>`;
const table = (head, rows, cls = '') =>
  `<div class="tw"><table class="tb ${cls}"><thead><tr>${head.map(h => `<th scope="col">${h}</th>`).join('')}</tr></thead><tbody>${rows.join('')}</tbody></table></div>`;
const tr = (cells, cls = '') => `<tr class="${cls}">${cells.map((c, i) => (i ? `<td>${c}</td>` : `<th scope="row">${c}</th>`)).join('')}</tr>`;
const fold = (d, key, summary, inner, open = false) =>
  `<details class="fold" data-o="${esc(key)}"${(d.open[key] ?? open) ? ' open' : ''}><summary>${summary}</summary>${inner}</details>`;
const dl = rows =>
  `<dl class="dl">${rows
    .filter(Boolean)
    .map(([k, v]) => `<div><dt>${k}</dt><dd>${v}</dd></div>`)
    .join('')}</dl>`;
const chip = (text, tone = '') => `<span class="chip ${tone}">${text}</span>`;
const tel = p => (p ? `<span class="tel">${esc(p)}</span>` : 'No phone number on file');
const mailText = m => esc(m).replace('@', '<wbr>@');
const empty = text => `<p class="muted">${text}</p>`;

/* Flags beside a child's name. */
const healthFlags = k => k.health.map(h => chip(`${h.severe ? icon('alert', 14) + 'Severe: ' : ''}${esc(h.what)}`, h.severe ? 'bad' : 'warn')).join('');
const pickupFlags = k =>
  k.contacts
    .filter(c => c.pickup === 'never')
    .map(c => chip(`${icon('stop', 14)}May not pick up: ${esc(c.name)}`, 'bad'))
    .join('');
const photoFlag = k => (k.consent.ok ? '' : chip(`${icon('camera', 14)}No photos`, 'plum'));
const flags = k => healthFlags(k) + pickupFlags(k) + photoFlag(k);

/* Drawn stand-ins for photos, so no real child is shown. */
const PHOTOS = {
  yard: [
    'The yard',
    `<rect width="320" height="200" fill="#cfe6f3"/><circle cx="262" cy="42" r="20" fill="#ffe08a"/><path d="M0 132q70-34 150-12t170-14v94H0Z" fill="#8fc07a"/><path d="M0 128h320v6H0Zm0 26h320v6H0Z" fill="#c79a6b"/>${[14, 58, 102, 146, 190, 234, 278].map(x => `<path d="M${x} 112l11-10 11 10v62h-22Z" fill="#dcb384"/>`).join('')}<path d="M92 96q6-12 18-10 8 1 9 8l8 3-8 3q-3 9-15 8-10 0-12-12Z" fill="#35526b"/><path d="M204 94q6-12 18-10 8 1 9 8l8 3-8 3q-3 9-15 8-10 0-12-12Z" fill="#a4503c"/>`,
  ],
  water: [
    'The water table',
    `<rect width="320" height="200" fill="#f3e9d8"/><rect y="150" width="320" height="50" fill="#dcc9a8"/><rect x="36" y="78" width="248" height="58" rx="12" fill="#5f9fc4"/><path d="M48 96q24-10 48 0t48 0 48 0 48 0 32-2v30q0 8-8 8H56q-8 0-8-8Z" fill="#8cc5e3"/><path d="M60 136v52M260 136v52" stroke="#a7794e" stroke-width="12"/><path d="M112 88l30-34 14 12-26 32Z" fill="#e2703a"/><circle cx="196" cy="96" r="15" fill="#eef7fb"/><circle cx="226" cy="102" r="10" fill="#eef7fb"/><path d="M80 60h26l-4 28H84Z" fill="#f2b632"/>`,
  ],
  blocks: [
    'A block tower',
    `<rect width="320" height="200" fill="#e9eef7"/><rect y="158" width="320" height="42" fill="#cbb89d"/><rect x="128" y="124" width="64" height="34" rx="4" fill="#0f766e"/><rect x="136" y="92" width="48" height="32" rx="4" fill="#f2b632"/><rect x="132" y="62" width="56" height="30" rx="4" fill="#d3594a"/><path d="M136 62l24-30 24 30Z" fill="#3b6fd6"/><rect x="62" y="134" width="40" height="24" rx="4" fill="#d3594a"/><rect x="218" y="130" width="32" height="28" rx="4" fill="#3b6fd6"/><circle cx="270" cy="146" r="12" fill="#f2b632"/>`,
  ],
  paint: [
    'A painting',
    `<rect width="320" height="200" fill="#e4efe9"/><rect x="70" y="24" width="180" height="152" rx="6" fill="#fffdf7"/><path d="M96 128q22-62 58-34t74-34" fill="none" stroke="#3b6fd6" stroke-width="15" stroke-linecap="round"/><path d="M100 150q44-22 62-10t62-14" fill="none" stroke="#f2b632" stroke-width="15" stroke-linecap="round"/><path d="M150 112q16 12 34 4" fill="none" stroke="#4f9b57" stroke-width="13" stroke-linecap="round"/><rect x="146" y="14" width="28" height="18" rx="4" fill="#8a6a4a"/>`,
  ],
};
const picture = (img, cls = '') =>
  `<svg class="pic ${cls}" viewBox="0 0 320 200" role="img" aria-label="${esc(PHOTOS[img][0])}, a drawing in place of a photo" preserveAspectRatio="xMidYMid slice">${PHOTOS[img][1]}</svg>`;

/* A conversation about one child. */
const thread = (k, mine) =>
  `<ol class="thread">${S.msgs[k].map(m => `<li class="${m.from === mine ? 'mine' : ''}"><p class="who"><b>${m.from === mine && mine === 'family' ? 'You' : esc(m.name)}${m.from === 'family' && mine !== 'family' ? ' (family)' : m.from === 'staff' && mine === 'family' ? ', ' + esc(S.centres[kid(k).centre].name) : ''}</b> <span>${D.brief(m.at)}</span></p><p>${nl(m.text)}</p></li>`).join('')}</ol>`;

/* What each part of a page does when it is pressed (ACT) or sent (SEND). */
const ACT = {
  go(d, o) {
    const { a, page, ...rest } = o;
    d.route = { page, ...rest };
    d.note = null;
    d.top = 1;
  },
  centre(d, o) {
    d.centre = o.value;
    d.note = null;
    if (d.route.room) delete d.route.room;
  },
};
const SEND = {};
const LIVE = {};
const ok = (d, text) => {
  d.note = { text };
};
const num = s => {
  const n = parseFloat(String(s).replace(/[$,\s]/g, ''));
  return Number.isFinite(n) ? Math.round(n * 100) / 100 : NaN;
};

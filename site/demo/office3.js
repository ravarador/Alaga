/* The office pages, part 3: billing. The owner, the director and the billing admin see these. */
const BPAGES = [
  ['invoices', 'Invoices'],
  ['payments', 'Payments'],
  ['childfees', "Children's fees"],
  ['charges', 'One-time charges'],
  ['prices', 'Price list'],
  ['claim', 'Monthly claim'],
];
const bnav = (d, here) =>
  `${back('Billing', 'billing')}<nav class="subnav" aria-label="Billing pages">${BPAGES.map(([k, t]) => `<button type="button" class="nv" data-a="go" data-page="${k}"${k === here ? ' aria-current="page"' : ''}>${t}</button>`).join('')}</nav>`;
const owing = c =>
  allKids(c)
    .map(k => ({ k, owe: owedBy(k.id) }))
    .filter(x => Math.abs(x.owe) > 0.004);
OFFICE.billing = d => {
  if (!P.billing) return "<h1>Billing</h1><p>Alaga doesn't make invoices for centres in Ontario yet.</p>";
  const c = d.centre,
    nm = nextMonth(),
    send = toSend(c, nm),
    ready = send.filter(x => x.lines),
    owed = owing(c).filter(x => x.owe > 0),
    t = owed.reduce((a, x) => a + x.owe, 0),
    lm = lastMonth(),
    cl = S.claims[c][lm];
  const rows = [
    [
      'invoices',
      'Invoices',
      "Make each family's invoice for the month, and send it.",
      ready.length ? `${n1(ready.length, 'invoice')} to send for ${D.month(nm)}` : `${D.month(nm)} is sent`,
    ],
    [
      'payments',
      'Payments',
      'What families paid, and what they still owe.',
      t ? `${money(t)} overdue from ${n1(owed.length, 'family', 'families')}` : 'Nothing overdue',
    ],
    ['childfees', "Children's fees", 'What each family pays this month, and who pays.', ''],
    ['charges', 'One-time charges', 'A field trip, a late pick-up, or an amount to give back.', ''],
    ['prices', 'Price list', 'What a month of care costs, and the optional services.', ''],
    [
      'claim',
      'Monthly claim for Alberta',
      "The hours and wages to type into the province's portal.",
      cl ? `${D.month(lm)} was sent on ${D.date(cl.on)}` : `${D.month(lm)} to send by ${D.date(claimDue(lm))}`,
    ],
  ];
  return `<h1>Billing</h1>${pickCentre(d)}<ul class="cards two">${rows.map(([k, title, text, state]) => `<li class="card"><p>${link(`<b>${title}</b>`, k)}</p><p>${text}</p>${state ? `<p class="${/overdue|to send/.test(state) ? 'warnt' : 'okt'}"><b>${state}</b></p>` : ''}</li>`).join('')}</ul>${d.p === 'billing' ? '<p class="muted">A billing admin sees invoices, payments and prices. Children\'s profiles, photos, messages and health notes stay out of reach.</p>' : ''}`;
};
const lineRows = lines => lines.map(l => `<li><span>${esc(l.text)}</span><b>${money(l.amt)}</b></li>`).join('');
const months = () => {
  const out = [];
  for (let i = 1; i >= -2; i--) out.push(monthOf(addMonths(monthOf(S.day) + '-01', i)));
  return out;
};
const pickMonth = (d, dflt) =>
  `<label class="f inline"><span class="fl">Month</span><select data-ch="bmonth">${months()
    .map(m => `<option value="${m}"${m === (d.ui.bm || dflt) ? ' selected' : ''}>${D.month(m)}</option>`)
    .join('')}</select></label>`;
ACT.bmonth = (d, o) => {
  d.ui.bm = o.value;
  d.note = null;
};
OFFICE.invoices = d => {
  const c = d.centre,
    ym = d.ui.bm || nextMonth(),
    list = toSend(c, ym),
    ready = list.filter(x => x.lines),
    stuck = list.filter(x => !x.lines),
    sent = S.inv.filter(v => v.centre === c && v.month === ym).sort((a, b) => b.no - a.no),
    t = ready.reduce((a, x) => a + x.total, 0),
    paper = ready.filter(x => !x.payer.email).length;
  return `${bnav(d, 'invoices')}<h1>Invoices</h1>${pickCentre(d)}${pickMonth(d, nextMonth())}
  ${stuck.length ? box('warn', `<p>${icon('alert')}<span><b>${n1(stuck.length, 'child', 'children')} can't be billed yet</b></span></p><ul class="plain">${stuck.map(x => `<li>${esc(x.k.name)}: the price list has several fees for out-of-school care. ${link('Choose theirs', 'childfees')}</li>`).join('')}</ul>`) : ''}
  ${
    ready.length
      ? `<section class="card"><h2>To send</h2><p><b>${n1(ready.length, 'invoice')}, ${money(t)} in all.</b>${paper ? ` ${paper} ${paper === 1 ? 'goes to someone' : 'go to people'} with no email on file, so you print ${paper === 1 ? 'it' : 'them'}.` : ''}</p>${form(d, 'sendinv', { c, ym }, x => x.text('due', 'Pay by', ym + '-01' > S.day ? ym + '-01' : addDays(S.day, 7), { type: 'date' }), `Send all ${ready.length}`)}</section>
  <ul class="cards two bills">${ready.map(x => `<li class="card"><div class="bhead"><div><b>${esc(x.payer.name)}</b><span class="muted">${x.payer.email ? mailText(x.payer.email) : 'No email on file: print it once it is sent'}</span></div><b class="amt">${money(x.total)}</b></div><p>${esc(x.k.name)}</p><ul class="lines2">${lineRows(x.lines)}</ul>${btn('Send', 'send1inv', { k: x.k.id, c, ym }, 'small')}</li>`).join('')}</ul>`
      : ''
  }
  ${
    sent.length
      ? `<h2>Sent for ${D.month(ym)}</h2>${table(
          ['Invoice', 'Who pays', 'For', 'Amount', 'State', ''],
          sent.map(v =>
            tr([
              `No. ${v.no}`,
              esc(v.payer),
              esc(kid(v.kid).name),
              money(v.total),
              `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`,
              link('Open', 'invoice', { id: v.id }),
            ]),
          ),
          'wide',
        )}`
      : ready.length
        ? ''
        : empty(`No invoices for ${D.month(ym)}.`)
  }
  <section class="card"><h2>How families pay</h2><p class="muted">Every invoice you send from now on says this below the total.</p>${form(d, 'paytext', { c }, x => x.area('text', 'What it says', S.payText[c], 4), 'Save')}</section>`;
};
SEND.sendinv = (d, v, o) => {
  if (!v.due || v.due < S.day) return 'Choose a day to pay by, from today on.';
  const ids = toSend(o.c, o.ym)
      .filter(x => x.lines)
      .map(x => x.k.id),
    r = A.sendInvoices(o.c, o.ym, ids, v.due, me(d));
  ok(d, `${n1(r.n, 'invoice')} sent, with ${n1(r.emails, 'email')}.${r.n > r.emails ? ` Print the other ${r.n - r.emails} below.` : ''}`);
  d.top = 1;
};
ACT.send1inv = (d, o) => {
  const due = o.ym + '-01' > S.day ? o.ym + '-01' : addDays(S.day, 7),
    k = kid(o.k);
  A.sendInvoices(o.c, o.ym, [o.k], due, me(d));
  ok(d, `${mother(k).name}'s invoice is sent, to pay by ${D.date(due)}.`);
};
SEND.paytext = (d, v, o) => {
  S.payText[o.c] = v.text.trim();
  audit(me(d), 'How families pay: text changed', [], o.c);
  ok(d, 'Saved.');
};
const invoiceSheet = v =>
  `<div class="paper"><h1>Invoice ${v.no}</h1>${dl([
    ['Centre', esc(S.centres[v.centre].name)],
    ['Month', D.month(v.month)],
    ['Date', D.date(dayOf(v.at))],
    ['To pay by', D.date(v.due)],
    ['Payment', `<b class="${invoiceState(v) === 'Paid' ? 'okt' : 'warnt'}">${invoiceState(v)}</b>`],
  ])}<p><b>${esc(kid(v.kid).name)}</b></p><ul class="lines2">${lineRows(v.lines)}<li class="total"><span>To pay</span><b>${money(v.total)}</b></li></ul><p class="muted">${nl(S.payText[v.centre])}</p></div>`;
OFFICE.invoice = d => {
  const v = S.inv.find(x => x.id === d.route.id);
  return v
    ? `${back('Invoices', 'invoices')}<p class="muted">For ${esc(v.payer)}. ${v.emailed ? 'Sent by email.' : 'No email on file: print it.'}</p>${invoiceSheet(v)}`
    : gone('Invoices', 'invoices');
};
OFFICE.payments = d => {
  const c = d.centre,
    list = owing(c),
    owe = list.filter(x => x.owe > 0).sort((a, b) => b.owe - a.owe),
    ahead = list.filter(x => x.owe < 0),
    t = owe.reduce((a, x) => a + x.owe, 0),
    late = owe.reduce(
      (a, x) =>
        a +
        S.inv.filter(v => v.kid === x.k.id && v.due <= S.day).reduce((q, v) => q + v.total, 0) -
        S.pays.filter(p => p.kid === x.k.id).reduce((q, p) => q + p.amount, 0),
      0,
    ),
    n = d.ui.pays || 12;
  const recent = S.pays
    .map((p, i) => [p, i])
    .filter(([p]) => p.centre === c)
    .sort((a, b) => (a[0].day < b[0].day ? 1 : a[0].day > b[0].day ? -1 : b[1] - a[1]))
    .map(x => x[0]);
  return `${bnav(d, 'payments')}<h1>Payments</h1>${pickCentre(d)}
  <section class="card"><h2>Record a payment</h2>${form(
    d,
    'pay',
    { c },
    x =>
      `<div class="cols">${x.select(
        'kid',
        'Who paid',
        [
          ['', 'Choose'],
          ...allKids(c)
            .map(k => [k.id, `${mother(k).name} (${k.name})`])
            .sort((a, b) => a[1].localeCompare(b[1])),
        ],
        owe[0]?.k.id || '',
      )}${x.text('amount', 'Dollars', owe[0] ? owe[0].owe.toFixed(2) : '', { mode: 'decimal' })}${x.text('day', 'Day', S.day, { type: 'date' })}${x.select('how', 'How', ['E-transfer', 'Cheque', 'Cash', 'Direct deposit', 'Debit or credit card', 'Another way'], 'E-transfer')}${x.text('ref', "Reference (optional, such as a cheque's number)", '')}</div>`,
    'Record it',
  )}</section>
  <h2>What is owed</h2><p><b class="${t ? 'warnt' : 'okt'}">${t ? `${n1(owe.length, 'person owes', 'people owe')} ${money(t)} in all${late > 0.004 ? `, ${money(late)} of it overdue` : ''}.` : 'Nobody owes anything.'}</b></p>
  ${
    owe.length
      ? table(
          ['Who pays', 'For', 'Owes'],
          owe.map(x => tr([esc(mother(x.k).name), esc(x.k.name), `<b>${money(x.owe)}</b>`])),
        )
      : ''
  }${ahead.length ? `<p class="muted">Paid ahead: ${ahead.map(x => `${esc(mother(x.k).name)}, ${money(-x.owe)}`).join('; ')}. It comes off the next invoice.</p>` : ''}
  <h2>Recorded last</h2>${table(
    ['Day', 'Amount', 'Who paid', 'How', 'Recorded by', ''],
    recent
      .slice(0, n)
      .map(p =>
        tr([
          D.shortYear(p.day),
          `<b>${money(p.amount)}</b>`,
          esc(p.payer),
          `${p.how}${p.ref ? `<span class="sub">${esc(p.ref)}</span>` : ''}`,
          esc(p.by),
          btn('Remove', 'unpay', { id: p.id }, 'small'),
        ]),
      ),
    'wide',
  )}${recent.length > n ? btn('Show more', 'morepays') : ''}`;
};
ACT.morepays = d => {
  d.ui.pays = (d.ui.pays || 12) + 25;
};
ACT.unpay = (d, o) => {
  A.unpay(o.id, me(d));
  ok(d, 'The payment is removed. The audit log keeps that it was here.');
};
SEND.pay = (d, v, o) => {
  const n = num(v.amount),
    k = kid(v.kid);
  if (!k) return 'Choose who paid.';
  if (!(n > 0)) return 'Enter the amount in dollars.';
  if (!v.day || v.day > S.day) return "Enter the day it was paid. It can't be later than today.";
  A.pay({ centre: o.c, kid: k.id, payer: mother(k).name, amount: n, day: v.day, how: v.how, ref: v.ref.trim() }, me(d));
  const left = owedBy(k.id);
  ok(d, `${money(n)} from ${mother(k).name} is recorded. ${left > 0.004 ? `They still owe ${money(left)}.` : 'They owe nothing now.'}`);
};
OFFICE.childfees = d => {
  const c = d.centre,
    ym = d.ui.bm || nextMonth(),
    ks = allKids(c);
  let t = 0;
  const rows = ks.map(k => {
    const lines = feeLines(S, k, ym),
      b = S.bill[k.id],
      osc = room(k.room).group === 'osc',
      sum = lines?.reduce((a, l) => a + l.amt, 0) || 0;
    t += sum;
    return tr([
      `${esc(k.name)}<span class="sub">${esc(mother(k).name)} pays</span>`,
      osc ? 'Out-of-school care' : `Daycare<span class="sub">${usualHours(k).toFixed(0)} h a month</span>`,
      lines
        ? lines.map(l => `<span class="sub">${esc(l.text)}: ${money(l.amt)}</span>`).join('') +
          (b.custom ? `<span class="sub">${esc(b.custom.why)}</span>` : '')
        : `<span class="acts">${btn('After school', 'fee', { k: k.id, f: 'after' }, 'small')}${btn('Before and after school', 'fee', { k: k.id, f: 'before' }, 'small')}</span>`,
      lines ? `<b>${money(sum)}</b>` : '–',
      `<label class="ck"><input type="checkbox" data-ch="lunch" data-k="${k.id}"${b.lunch ? ' checked' : ''}><span>Hot lunch</span></label>`,
    ]);
  });
  return `${bnav(d, 'childfees')}<h1>Children's fees</h1>${pickCentre(d)}${pickMonth(d, nextMonth())}${
    ks.some(k => !feeLines(S, k, ym))
      ? box(
          'warn',
          `<p>${icon('alert')}<span><b>${ks
            .filter(k => !feeLines(S, k, ym))
            .map(k => esc(k.name))
            .join(', ')}</b> has no fee yet. Choose one in the table.</span></p>`,
        )
      : ''
  }${table(['Child', 'Care', 'What the family pays for', 'Family pays', 'Services'], rows, 'wide fees')}<p><b>All families: ${money(t)}</b></p>`;
};
ACT.fee = (d, o) => {
  S.bill[o.k].fee = o.f;
  audit(me(d), `Fee chosen: ${kid(o.k).name}`, [PRICES[o.f].name], kid(o.k).centre);
  ok(d, `${kid(o.k).name}: ${PRICES[o.f].name.toLowerCase()}, ${money(S.fees[kid(o.k).centre][o.f])} a month.`);
};
ACT.lunch = (d, o) => {
  const b = S.bill[o.k];
  b.lunch = o.checked;
  audit(me(d), `Hot lunch ${b.lunch ? 'added' : 'stopped'}: ${kid(o.k).name}`, [], kid(o.k).centre);
};
OFFICE.charges = d => {
  const c = d.centre,
    list = S.charges.filter(g => g.centre === c),
    open = list.filter(g => !g.inv),
    done = list.filter(g => g.inv),
    f = S.fees[c],
    KINDS = ['Field trip', 'Late pick-up', 'Late payment', 'Registration', 'Deposit', 'Credit'];
  return `${bnav(d, 'charges')}<h1>One-time charges</h1>${pickCentre(d)}<section class="card"><h2>Add a charge or a credit</h2>${form(
    d,
    'charge',
    { c },
    x =>
      `<div class="cols">${x.select('kind', 'For', KINDS, 'Field trip')}${x.text('amount', 'Dollars', f.trip.toFixed(2), { mode: 'decimal' })}${x.text('day', 'Day it is for', openDay(addDays(S.day, 9), 1), { type: 'date' })}${x.text('text', 'What the invoice says about it (optional)', '', { ph: 'For example, Puppet theatre' })}</div>${x.checks(
        'who',
        'Who it is for',
        allKids(c).map(k => [k.id, k.name]),
      )}`,
    'Add it',
  )}</section>
  <h2>For the next invoice</h2>${open.length ? `<ul class="rows">${open.map(g => `<li><span><b>${esc(kid(g.kid).name)}</b>: ${esc(g.kind)}${g.text ? `: ${esc(g.text)}` : ''}</span><span>${money(g.amount)}</span>${btn('Remove', 'uncharge', { id: g.id }, 'small')}</li>`).join('')}</ul>` : empty('Nothing waiting.')}
  ${done.length ? `<h2>On an invoice</h2><ul class="rows">${done.map(g => `<li><span><b>${esc(kid(g.kid).name)}</b>: ${esc(g.kind)}${g.text ? `: ${esc(g.text)}` : ''}</span><span>${money(g.amount)}</span>${link(`Invoice ${S.inv.find(v => v.id === g.inv)?.no ?? ''}`, 'invoice', { id: g.inv })}</li>`).join('')}</ul>` : ''}`;
};
ACT.uncharge = (d, o) => {
  A.uncharge(o.id, me(d));
  ok(d, 'Removed.');
};
SEND.charge = (d, v, o) => {
  const n = num(v.amount);
  if (!(n > 0)) return 'Enter the amount in dollars.';
  if (!v.who?.length) return 'Tick who it is for.';
  if (!v.day) return 'Choose the day it is for.';
  A.charge(
    v.who,
    { kind: v.kind, text: `${v.text.trim() ? v.text.trim() + ', ' : ''}${D.date(v.day)}`, amount: v.kind === 'Credit' ? -n : n, day: v.day },
    me(d),
  );
  ok(d, `Added for ${n1(v.who.length, 'child', 'children')}. It goes on the next invoice.`);
};
OFFICE.prices = d => {
  const c = d.centre,
    f = S.fees[c],
    row = key => {
      const p = PRICES[key];
      return tr([
        p.name,
        p.max ? money(p.max) : 'Your own',
        d.ui.price === key
          ? form(d, 'price', { c, key }, x => x.text('amount', 'New price', f[key].toFixed(2), { mode: 'decimal' }), 'Save', btn('Cancel', 'price', {}))
          : `<b>${money(f[key])}</b> ${p.unit || 'a month'}`,
        d.ui.price === key ? '' : btn('Change', 'price', { key }, 'small'),
      ]);
    },
    head = ['Fee', 'The most allowed', 'Price', ''];
  return `${bnav(d, 'prices')}<h1>Price list</h1>${pickCentre(d)}<p>This centre has Alberta's Affordability Grant, so the province's limits apply.</p><h2>Daycare, by the hours a month</h2><p class="muted">Alaga chooses each child's fee from their usual week.</p>${table(head, ['full', 'part', 'under'].map(row), 'price')}
  <h2>Out-of-school care, by the month</h2><p class="muted">These are your own fees. A family's Child Care Subsidy comes off.</p>${table(head, ['before', 'after'].map(row), 'price')}<h2>Optional services</h2><p class="muted">Charged only to a family that chose it, on its own line of the invoice.</p>${table(head, ['lunch', 'trip'].map(row), 'price')}`;
};
ACT.price = (d, o) => {
  d.ui.price = o.key || null;
  d.note = null;
};
SEND.price = (d, v, o) => {
  const n = num(v.amount),
    p = PRICES[o.key];
  if (!(n >= 0)) return 'Enter the price in dollars.';
  if (p.max && n > p.max) return `With the grant, the most a family can pay for this is ${money(p.max)} a month.`;
  A.price(o.c, o.key, n, me(d));
  d.ui.price = null;
  ok(d, `${p.name}: ${money(n)} from the next invoices on.`);
};
OFFICE.claim = d => {
  const c = d.centre,
    ym = lastMonth(),
    x = claimRows(c, ym),
    done = S.claims[c][ym],
    away = x.kids.filter(r => !r.h),
    noWage = x.people.filter(r => r.m.wage == null),
    osc = r => room(r.k.room).group === 'osc',
    kt = rows =>
      table(
        ['Child', 'Born', 'Usual hours', 'Days here', 'Hours attended'],
        rows.map(r =>
          tr([
            esc(r.k.name),
            D.shortYear(r.k.dob),
            osc(r)
              ? ''
              : `${r.usual.toFixed(2)} h<span class="sub">${r.usual >= 100 ? '100 hours or more' : r.usual >= 50 ? '50 to 99 hours' : 'under 50 hours'}</span>`,
            r.n,
            `<b>${r.h.toFixed(2)} h</b>`,
          ]),
        ),
        'wide',
      );
  return `${bnav(d, 'claim')}<h1>Monthly claim: ${D.month(ym)}</h1>${pickCentre(d)}<p class="lead">The hours and wages to type into Alberta's Child Care Licensing Portal, for the Affordability Grant and the wage top-up. Alaga works them out from the check-ins and the time clock. It doesn't send the claim.</p>
  ${done ? box('good', `<p>${icon('check')}<span><b>Marked as sent on ${D.date(done.on)}</b>${done.no ? `, confirmation ${esc(done.no)}` : ''}.</span></p>`) : `<p>The last day to send it is <b>${D.date(claimDue(ym))}</b>.</p>${away.length || noWage.length ? box('warn', `<p>${icon('alert')}<span><b>Before you send it</b></span></p><ul class="plain">${away.map(r => `<li>${esc(r.k.name)} didn't come that month: enter 0 hours.</li>`).join('')}${noWage.map(r => `<li>${esc(r.m.name)} has no wage recorded. The claim asks for it.</li>`).join('')}</ul>`) : ''}`}
  <h2>Daycare: children</h2>${kt(x.kids.filter(r => !osc(r)))}${x.kids.some(osc) ? `<h2>Out-of-school care: children</h2>${kt(x.kids.filter(osc))}` : ''}
  <h2>Educators</h2>${table(
    ['Educator', 'Certificate', 'Childcare hours', 'Administrative hours', 'Hourly wage'],
    x.people.map(r =>
      tr([
        esc(r.m.name),
        `Level ${r.m.level}<span class="sub">${esc(cred(r.m, 'cert')?.no || '')}</span>`,
        `${r.h.toFixed(2)} h`,
        `${r.admin.toFixed(2)} h`,
        d.ui.wage === r.m.id
          ? form(d, 'wage', { m: r.m.id }, y => y.text('w', 'Hourly wage', '', { mode: 'decimal' }), 'Save')
          : r.m.wage == null
            ? `<b class="warnt">Not recorded</b> ${btn('Add it', 'wage', { m: r.m.id }, 'small')}`
            : money(r.m.wage),
      ]),
    ),
    'wide',
  )}
  ${done ? '' : `<section class="card"><h2>When you've sent it</h2>${form(d, 'claim', { c, ym }, y => `<div class="cols">${y.text('on', 'Day it was sent', S.day, { type: 'date' })}${y.text('no', 'Confirmation number (optional)')}</div>`, 'Mark as sent')}</section>`}`;
};
ACT.wage = (d, o) => {
  d.ui.wage = o.m;
};
SEND.wage = (d, v, o) => {
  const n = num(v.w);
  if (!(n > 0 && n < 200)) return 'Enter the wage in dollars an hour.';
  staff(o.m).wage = n;
  d.ui.wage = null;
  audit(me(d), `Wage recorded: ${staff(o.m).name}`, [], staff(o.m).centre);
  ok(d, `${staff(o.m).name}'s wage is recorded.`);
};
SEND.claim = (d, v, o) => {
  if (!v.on || v.on > S.day) return 'Enter the day you sent it.';
  A.claim(o.c, o.ym, v.on, v.no.trim(), me(d));
  ok(d, `${D.month(o.ym)} is marked as sent. The reminder on the first page is gone.`);
  d.top = 1;
};

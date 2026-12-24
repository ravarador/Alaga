/* What the emails to a family say, in the app's own words. Each names what writes it in src/Alaga.Web: when that
   changes, change it here too. In a body, LINK stands where the app's email has its link. */
const LINK = Symbol('link');
const calgary = () => S.centres.cal.name;
const sentAt = at => `Sent at ${D.time(minsOf(at))} on ${D.day(dayOf(at))}.`;
const MAIL = {
  // Reports/ReportSending.cs
  report: (day, entries) => ({
    subject: `Poppy's daily report for ${D.day(day)}`,
    body: [
      `Here is Poppy's day at ${calgary()} on ${D.dayYear(day)}.`,
      entries.map(e => `${D.time(e.t)}: ${e.text}`).join('\n'),
      'You can also read it in Alaga:',
    ],
    link: day === S.day ? { text: "Open Poppy's page", to: 'child' } : { text: 'Open the report', to: 'report', id: day },
  }),
  // Reports/SupplyAlertSending.cs
  supply: (alert, at) => ({
    subject: 'Supply alert for Poppy',
    body: [`${calgary()} asks you to bring something for Poppy:`, alert, `${sentAt(at)}\nYou can also see it in Alaga:`],
    link: { text: "Open Poppy's page", to: 'child' },
  }),
  // Incidents/IncidentService.cs
  incident: i => ({
    subject: 'Incident report for Poppy: please read and sign',
    body: [
      `${calgary()} logged an incident involving Poppy at ${D.time(minsOf(i.at))} on ${D.day(dayOf(i.at))}.`,
      [`Where: ${i.where}`, `What happened: ${i.what}`, `Injury: ${i.injury || 'None'}`, ...(i.aid ? [`First aid given: ${i.aid}`] : [])].join('\n'),
      'Please read the report and sign it in Alaga:',
    ],
    link: { text: 'Read the report', to: 'incident', id: i.id },
  }),
  // Messages/MessageService.cs
  message: m => ({
    subject: `New message from ${calgary()} about Poppy`,
    body: [`${m.name} at ${calgary()} wrote about Poppy:`, m.text, `${sentAt(m.at)}\nTo answer, open the conversation in Alaga:`],
    link: { text: 'Open the messages', to: 'messages' },
  }),
  // Announcements/AnnouncementSending.cs
  announcement: a => ({
    subject: `${calgary()}: ${a.title}`,
    body: [
      `${a.by} at ${calgary()} sent this to ${a.to === 'all' ? 'every family at the centre' : `the families in ${room(a.to).name}`}:`,
      a.title,
      a.text,
      `${sentAt(a.at)}\nYou can also see it in Alaga:`,
    ],
    link: { text: 'Open Alaga', to: 'home' },
  }),
  // Photos/PhotoEmailSending.cs
  photos: n => ({
    subject: n === 1 ? 'A new photo of Poppy' : `${n} new photos of Poppy`,
    body: [
      `${calgary()} shared ${n === 1 ? 'a new photo' : `${n} new photos`} of Poppy.`,
      'You get this email at most once an hour. To stop it, open Emails and notifications from My children in Alaga.',
      `See ${n === 1 ? 'it' : 'them'} on Poppy's page in Alaga:`,
    ],
    link: { text: "Open Poppy's page", to: 'child' },
  }),
  // Billing/InvoiceEmails.cs
  invoice: v => ({
    subject: `Invoice ${v.no} from ${calgary()}: ${money(v.total)} by ${MONTHS[du(v.due).getUTCMonth()]} ${du(v.due).getUTCDate()}`,
    body: [
      `Here is invoice ${v.no} from ${calgary()} for ${D.month(v.month)}.`,
      [kid(v.kid).name, ...v.lines.map(l => `${l.text}: ${money(l.amt)}`)].join('\n'),
      `To pay: ${money(v.total)} by ${D.date(v.due)}.`,
      S.payText[v.centre],
      'All your invoices and what you paid are in Alaga:',
    ],
    link: { text: 'Open the invoice', to: 'invoice', id: v.id },
  }),
  // Enrollment/InquiryService.cs
  inquiry: w => ({
    subject: `Your inquiry to ${calgary()}`,
    body: [
      `${calgary()} has your inquiry about a place for your child. The centre will contact you.`,
      "Your child is now on the centre's waitlist, at no cost. See their place on it here:",
      LINK,
      "Keep this link to yourself: anyone with it sees your child's place.",
      "If you didn't send it, you can ignore this email.",
    ],
    link: { text: `See ${w.first}'s place`, to: 'place', id: w.id },
  }),
  // Enrollment/Offers.cs
  offer: (w, o) => ({
    subject: `A place for ${w.first} at ${calgary()}`,
    body: [
      `${calgary()} is offering ${w.first} a place in ${room(o.room).name} from ${D.date(o.start)}, ${daysWords(o.days)}.`,
      `Please accept or decline by the end of ${D.date(o.answer)}:`,
      LINK,
      "If you don't answer by then, the offer lapses.",
    ],
    link: { text: 'See the offer and answer', to: 'offer', id: o.id },
  }),
  // Enrollment/EnrollmentForms.cs. The app has the family choose a password first; the demo has none to choose.
  forms: (w, f) => ({
    subject: `Next: ${w.first}'s enrollment forms for ${calgary()}`,
    body: [
      `Thank you for accepting the place at ${calgary()}. Open the link below to choose a password for your Alaga account, then fill in and sign ${w.first}'s enrollment forms. The link works for 7 days.`,
      LINK,
    ],
    aside: 'In this demo there is no password to choose: the link opens the forms.',
    link: { text: 'Open the forms', to: 'forms', id: f.id },
  }),
};

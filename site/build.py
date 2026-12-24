#!/usr/bin/env python3
"""Builds Alaga's public website from site/src: the shared header, footer and pilot block go in once, here.

    python site/build.py          writes the web app's copy to src/Alaga.Web/wwwroot/site (commit it)
    python site/build.py preview  writes a stand-alone preview to site/out, with relative links

The web app serves the pages at /, /day, /rules, /alberta, /billing, /start and /demo (see src/Alaga.Web/PublicSite.cs).

The demo, at /demo, is a page of its own kind: site/demo holds its page, its look and its script, which is in several
files that go into one here, in the order of DEMO. Its notes name files of the app's code, and anyone can read what the
website serves, so the notes stay here.
"""
import re, shutil, sys, pathlib

ROOT = pathlib.Path(__file__).resolve().parent
SRC = ROOT / 'src'
PREVIEW = len(sys.argv) > 1 and sys.argv[1] == 'preview'
OUT = ROOT / 'out' if PREVIEW else ROOT.parent / 'src' / 'Alaga.Web' / 'wwwroot' / 'site'
APP_FONTS = ROOT.parent / 'src' / 'Alaga.Shared' / 'wwwroot' / 'fonts'
DEMO = ['core', 'data', 'alberta', 'ontario', 'mail', 'seed', 'engine', 'ui', 'office1', 'office2', 'office3', 'safety', 'records', 'tablet', 'family', 'stories', 'shell']
OUT.mkdir(parents=True, exist_ok=True)

FONTS = '<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Red+Hat+Display:wght@500;700;900&family=Red+Hat+Text:wght@400;500;700&family=Red+Hat+Mono:wght@500;600&display=swap">'
DESCRIPTION = ('Alaga is childcare management software for licensed centres in Ontario and Alberta: attendance and live ratios, '
               'daily reports, family messaging, billing and licensing records, in one app.')
# A page about something else has its own.
DESCRIPTIONS = {'alberta.html': ('Alaga checks an Alberta centre by Alta. Reg. 143/2008: ratios for daycare, out-of-school care and '
                                 'preschool care, who must be on duty, emergency records, incident reports, the monthly claim and each family\'s invoice.')}
NAV = [('index.html', 'Product'), ('day.html', 'A day in the app'), ('demo.html', 'Demo'), ('rules.html', 'Ontario rules'), ('alberta.html', 'Alberta rules'), ('billing.html', 'Billing'), ('start.html', 'Getting started')]
# The web app serves each page at a clean address.
WEB_PATHS = {'index.html': '/', 'day.html': '/day', 'rules.html': '/rules', 'alberta.html': '/alberta', 'billing.html': '/billing', 'start.html': '/start', 'demo.html': '/demo'}
WEB_TITLES = {'index.html': 'Alaga · Childcare management software for Ontario and Alberta'}

if PREVIEW:
    FORM_NOTE = 'Design preview only: nothing was sent. The real pilot application comes with the launch.'
else:
    FORM_NOTE = "Pilot applications aren't open yet, so nothing was sent. Please check back soon."

def header(cur):
    links = ''.join('<a href="%s"%s>%s</a>' % (h, ' aria-current="page"' if h == cur else '', t) for h, t in NAV)
    return ('<header class="site-h"><div class="wrap">'
            '<a class="brand" href="index.html"><i aria-hidden="true"></i>Alaga</a>'
            '<button class="navtoggle" type="button" aria-expanded="false" aria-controls="nav"><i aria-hidden="true"></i>Menu</button>'
            '<nav class="nav" id="nav" aria-label="Main">' + links + '<a class="btn" href="#pilot">Apply to pilot</a></nav>'
            '</div></header>')

FOOTER = ('<footer class="site-f"><div class="wrap">'
          '<div><a class="brand" href="index.html"><i aria-hidden="true"></i>Alaga</a>'
          '<p>Childcare management software for licensed centres in Ontario and Alberta. In development, with pilot centres from May 2027.</p></div>'
          '<nav aria-label="Footer">' + ''.join('<a href="%s">%s</a>' % n for n in NAV) + '<a href="#pilot">Apply to pilot</a>'
          + ('' if PREVIEW else '<a href="/status">System status</a>') + '</nav>'
          '<p class="f-fine">© 2026 Alaga · Made in Ontario · Records stored in Canada · Children, families and numbers shown are made-up examples</p>'
          '</div></footer>')

# The provinces a pilot form offers. Alberta's own page doesn't ask.
PROVINCE = ('<label for="pv">Province</label><select id="pv" required><option value="">Choose one</option>'
            '<option>Ontario</option><option>Alberta</option><option>Another province or territory</option></select>')

PILOT = ('<section id="pilot" style="padding-top:0"><div class="wrap"><div class="pilot">'
         '<div><h2>Become a pilot centre.</h2><p>We\'re choosing a few licensed centres in Ontario and Alberta to use it free from May 2027 and shape what gets built next.</p>'
         '<ul><li>Free through the pilot, then a founding-centre discount</li><li>We set it up and import your children and families</li><li>Start with one room, and add the rest when it\'s saving time</li></ul>'
         '<p><a class="more" href="start.html">How a pilot starts</a></p></div>'
         '<form data-preview><label for="cn">Centre name</label><input id="cn" type="text" autocomplete="organization" placeholder="Your centre">'
         + PROVINCE +
         '<label for="em">Work email</label><input id="em" type="email" placeholder="director@yourcentre.ca" autocomplete="email" required>'
         '<button class="btn" type="submit">Apply to pilot</button></form>'
         '</div></div></section>')

def web_links(page):
    """Points page links at the web app's addresses: day.html#x becomes /day#x, index.html becomes /, and site.css becomes /site/site.css."""
    def to_web(m):
        return 'href="%s%s"' % (WEB_PATHS[m.group(1)], m.group(2) or '')
    page = re.sub(r'href="((?:index|day|rules|alberta|billing|start|demo)\.html)(#[^"]*)?"', to_web, page)
    return re.sub(r'(href|src)="((?:site|demo)\.(?:css|js))"', r'\1="/site/\2"', page)

def write(name, text):
    (OUT / name).write_text(text, encoding='utf-8', newline='\n')
    print('built', name, len(text))

for f in sorted(SRC.glob('*.html')):
    s = f.read_text(encoding='utf-8')
    m = re.match(r'<!--title:(.*?)-->\n', s)
    title = m.group(1).strip(); s = s[m.end():]
    s = s.replace('{{HEADER}}', header(f.name)).replace('{{FOOTER}}', FOOTER).replace('{{PILOT}}', PILOT).replace('{{PROVINCE}}', PROVINCE)
    # Every pilot form, shared or on its own page, says what happened when it's sent.
    s = s.replace('<form data-preview>', '<form data-preview data-note="%s">' % FORM_NOTE.replace('"', '&quot;'))
    tail = '<script src="site.js"></script>\n'
    if not PREVIEW:
        title = WEB_TITLES.get(f.name, title)
    page = ('<!doctype html>\n<html lang="en">\n<head>\n<meta charset="utf-8">\n<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">\n'
            '<title>%s</title>\n' % title
            + ('' if PREVIEW else '<meta name="description" content="%s">\n' % DESCRIPTIONS.get(f.name, DESCRIPTION))
            + '%s\n<link rel="stylesheet" href="site.css">\n' % FONTS)
    # Page styles stay in the head; everything else is the body.
    styles = ''.join(re.findall(r'<style>.*?</style>\n?', s, flags=re.S))
    body = re.sub(r'<style>.*?</style>\n?', '', s, flags=re.S)
    page += styles + '</head>\n<body>\n' + body + tail + '</body>\n</html>\n'
    if not PREVIEW:
        page = web_links(page)
    assert '{{' not in page, f.name
    write(f.name, page)
for a in ('site.css', 'site.js'):
    write(a, (ROOT / a).read_text(encoding='utf-8'))

read_demo = lambda name: (ROOT / 'demo' / name).read_text(encoding='utf-8')
page, look = read_demo('page.html'), read_demo('style.css')
if PREVIEW:
    page = re.sub(r'<a href="/status">.*?</a>', '', page)
    shutil.copytree(APP_FONTS, OUT / 'fonts', dirs_exist_ok=True)
else:
    page, look = web_links(page), look.replace('url(fonts/', 'url(/_content/Alaga.Shared/fonts/')

def without_notes(text):
    """Leaves out every note on lines of its own. One behind code stays, so it can't name a file (PublicSiteTests)."""
    return re.sub(r'^[ \t]*(?://[^\n]*|/\*(?:(?!\*/).)*\*/)[ \t]*\n', '', text, flags=re.M | re.S)

FROM = '/* Put together from other files: a change made here is lost. */\n'
write('demo.html', page)
write('demo.css', FROM + without_notes(look))
write('demo.js', FROM + "(() => {\n'use strict';\n" + '\n'.join(without_notes(read_demo(n + '.js')) for n in DEMO) + '})();\n')
print('wrote', OUT)

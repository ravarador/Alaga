// Shared by every page: the phone menu, preview-only forms, "seen" flags and count-ups.
(function () {
  document.documentElement.classList.add('js');

  // Phone menu.
  var head = document.querySelector('.site-h'), tog = head && head.querySelector('.navtoggle');
  if (tog) {
    tog.addEventListener('click', function () {
      var open = head.classList.toggle('open');
      tog.setAttribute('aria-expanded', String(open));
    });
    head.querySelectorAll('.nav a').forEach(function (a) {
      a.addEventListener('click', function () { head.classList.remove('open'); tog.setAttribute('aria-expanded', 'false'); });
    });
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && head.classList.contains('open')) { head.classList.remove('open'); tog.setAttribute('aria-expanded', 'false'); tog.focus(); }
    });
  }

  // Pilot applications aren't open yet, so the form sends nothing: say so instead of pretending.
  document.querySelectorAll('form[data-preview]').forEach(function (f) {
    f.addEventListener('submit', function (e) {
      e.preventDefault();
      var n = f.querySelector('.pv-note');
      if (!n) { n = document.createElement('p'); n.className = 'pv-note'; n.setAttribute('role', 'status'); f.appendChild(n); }
      n.textContent = f.getAttribute('data-note') || 'Nothing was sent.';
    });
  });

  var reduce = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (!('IntersectionObserver' in window)) { document.querySelectorAll('[data-seen]').forEach(function (el) { el.classList.add('seen'); }); return; }
  var io = new IntersectionObserver(function (entries) {
    entries.forEach(function (en) {
      if (!en.isIntersecting) return;
      var el = en.target;
      el.classList.add('seen');
      io.unobserve(el);
      // Count-ups keep their final value in the markup; they only replay it.
      if (el.hasAttribute('data-count') && !reduce) {
        var end = parseFloat(el.getAttribute('data-count')), dec = (el.getAttribute('data-count').split('.')[1] || '').length;
        var pre = el.getAttribute('data-pre') || '', t0 = performance.now(), dur = 900;
        (function tick(t) {
          var p = Math.min(1, (t - t0) / dur), v = end * (1 - Math.pow(1 - p, 3));
          el.textContent = pre + v.toLocaleString('en-CA', { minimumFractionDigits: dec, maximumFractionDigits: dec });
          if (p < 1) requestAnimationFrame(tick);
        })(t0);
      }
    });
  }, { threshold: 0.3 });
  document.querySelectorAll('[data-seen],[data-count]').forEach(function (el) { io.observe(el); });
})();

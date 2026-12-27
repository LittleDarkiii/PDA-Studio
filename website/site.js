// Kleine Helfer: mobiles Menü, Einblenden, Reiter im Editor-Abschnitt, Vergleichsregler. Ohne Bibliotheken.
(() => {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;

  const menu = document.querySelector('.menu'), nav = document.querySelector('.top nav');
  if (menu) {
    const set = open => { nav.classList.toggle('open', open); menu.setAttribute('aria-expanded', open); };
    menu.addEventListener('click', () => set(!nav.classList.contains('open')));
    nav.addEventListener('click', e => { if (e.target.closest('a')) set(false); });
    addEventListener('keydown', e => { if (e.key === 'Escape') set(false); });
  }

  const reveal = new IntersectionObserver(items => items.forEach(i => {
    if (i.isIntersecting) { i.target.classList.add('in'); reveal.unobserve(i.target); }
  }), { rootMargin: '0px 0px -8% 0px' });
  document.querySelectorAll('[data-reveal]').forEach(el => reveal.observe(el));

  // Menüpunkt des sichtbaren Abschnitts hervorheben
  const links = [...document.querySelectorAll('.top nav a[href^="#"]')];
  const spy = new IntersectionObserver(items => items.forEach(i => {
    links.find(a => a.hash === '#' + i.target.id).setAttribute('aria-current', i.isIntersecting);
  }), { rootMargin: '-40% 0px -55% 0px' });
  links.forEach(a => { const t = document.querySelector(a.hash); if (t) spy.observe(t); });

  const tabs = [...document.querySelectorAll('[role="tab"]')];
  const show = tab => tabs.forEach(t => {
    const on = t === tab;
    t.setAttribute('aria-selected', on);
    t.tabIndex = on ? 0 : -1;
    document.getElementById(t.getAttribute('aria-controls')).hidden = !on;
  });
  tabs.forEach((t, i) => {
    t.addEventListener('click', () => show(t));
    t.addEventListener('keydown', e => {
      const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0;
      if (!step) return;
      const next = tabs[(i + step + tabs.length) % tabs.length];
      show(next); next.focus(); e.preventDefault();
    });
  });
  if (tabs.length) show(tabs[0]);

  document.querySelectorAll('.compare input').forEach(r =>
    r.addEventListener('input', () => r.parentElement.style.setProperty('--pos', r.value + '%')));

  // Das Programmfenster richtet sich beim Scrollen auf
  const win = document.querySelector('.window');
  if (win && !still) {
    const tilt = () => {
      const p = Math.min(1, Math.max(0, scrollY / 420));
      win.style.setProperty('--tilt', (9 * (1 - p)).toFixed(2) + 'deg');
    };
    addEventListener('scroll', tilt, { passive: true });
    tilt();
  }

  // Fortschrittsweg im Kopf und leichte Tiefe der schwebenden Ausschnitte
  const bar = document.querySelector('.progress'), floats = [...document.querySelectorAll('.float')];
  const scroll = () => {
    const max = document.documentElement.scrollHeight - innerHeight;
    if (bar) bar.style.setProperty('--p', max > 0 ? scrollY / max : 0);
    if (!still && scrollY < 1400) floats.forEach(f => f.style.setProperty('--shift', (scrollY / 600 * f.dataset.depth).toFixed(1) + 'px'));
  };
  addEventListener('scroll', scroll, { passive: true });
  scroll();

  // Zusammenspiel: Einstieg wählen, passende Ausgaben hervorheben
  const starts = [...document.querySelectorAll('.graph button')];
  const pick = b => {
    starts.forEach(x => x.setAttribute('aria-pressed', x === b));
    document.querySelectorAll('.outs p').forEach(p => p.classList.toggle('off', !b.dataset.out.split(' ').includes(p.dataset.k)));
  };
  starts.forEach(b => b.addEventListener('click', () => pick(b)));
  if (starts.length) pick(starts.find(b => b.getAttribute('aria-pressed') === 'true'));

  // Landschaft umschalten: Karte und Höhenprofil
  const pics = [...document.querySelectorAll('.scape__pick button')], pic = document.getElementById('scape-img');
  pics.forEach(b => b.addEventListener('click', () => {
    pics.forEach(x => x.setAttribute('aria-pressed', x === b));
    pic.classList.add('swap');
    pic.onload = () => pic.classList.remove('swap');
    pic.src = b.dataset.img;
    pic.alt = (document.documentElement.lang === 'en' ? 'Generated map: ' : 'Erzeugte Karte: ') + b.dataset.name;
    if (pic.complete) pic.classList.remove('swap');
    document.querySelector('.profile .line').setAttribute('d', b.dataset.line);
    document.querySelector('.profile .area').setAttribute('d', b.dataset.area);
    document.getElementById('scape-range').textContent = b.dataset.range;
  }));
})();

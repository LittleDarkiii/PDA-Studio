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
})();

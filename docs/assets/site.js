const languages = document.querySelectorAll('.language a');
const modes = document.querySelectorAll('[data-mode]');
const activeLanguage = document.documentElement.lang;
for (const link of languages) {
  if (link.lang === activeLanguage) link.setAttribute('aria-current', 'page');
}

function updateLinks() {
  for (const link of languages) {
    link.hash = location.hash;
    link.search = location.search;
  }
}
function setMode(mode) {
  for (const button of modes) {
    const active = mode === button.dataset.mode;
    button.setAttribute('aria-pressed', String(active));
    const panel = document.getElementById(button.dataset.mode);
    document.getElementById(button.dataset.mode + '-title').hidden = !active;
    panel.hidden = !active;
    if (active) document.getElementById('zoom').href = panel.querySelector('a').href;
  }
  updateLinks();
}
for (const button of modes) {
  button.addEventListener('click', () => {
    const url = new URL(location.href);
    url.searchParams.set('mode', button.dataset.mode);
    url.hash = 'features';
    history.replaceState(null, '', url);
    setMode(button.dataset.mode);
  });
}
window.addEventListener('hashchange', updateLinks);
setMode(new URL(location.href).searchParams.get('mode') === 'develop' ? 'develop' : 'cull');
document.documentElement.classList.add('interactive');

const menu = document.getElementById('menu');
const bar = document.querySelector('.bar');
function toggleMenu(open) {
  bar.classList.toggle('open', open);
  menu.setAttribute('aria-expanded', String(open));
}
document.addEventListener('click', event => {
  toggleMenu(menu.contains(event.target) && !bar.classList.contains('open'));
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && bar.classList.contains('open')) {
    toggleMenu(false);
    menu.focus();
  }
});

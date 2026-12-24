// miracinema.app: the page is complete without this script (a screen is then a link to its capture). It puts
// this device's download first, and opens a screen big over the page.
const ua = navigator.userAgent;
const touchMac = /Macintosh/.test(ua) && navigator.maxTouchPoints > 1;
const device = /iPhone|iPad|iPod/.test(ua) || touchMac ? 'phone' : /Mac OS X|Macintosh/.test(ua) ? 'mac' : 'windows';
if (device !== 'windows') {
  document.querySelectorAll('.actions [data-for]').forEach(link => { link.hidden = !link.dataset.for.split(' ').includes(device); });
}
if (/Windows|Mac OS X|Macintosh|iPhone|iPad|iPod/.test(ua)) {
  document.querySelector(`.rows [data-for="${device}"]`)?.classList.add('yours');
}

const text = document.body.dataset;
const icons = document.querySelector('.actions use')?.getAttribute('href').replace(/#.*$/, '') ?? 'img/icons.svg';
const viewer = document.createElement('dialog');
viewer.className = 'viewer';
const figure = document.createElement('figure');
const close = document.createElement('button');
close.type = 'button';
close.className = 'close';
close.setAttribute('aria-label', text.close ?? 'Close');
close.innerHTML = `<svg class="icon" aria-hidden="true"><use href="${icons}#close"/></svg>`;
viewer.append(figure, close);
document.body.append(viewer);
close.addEventListener('click', () => viewer.close());
viewer.addEventListener('click', event => { if (event.target === viewer) viewer.close(); });
viewer.addEventListener('close', () => figure.replaceChildren());

const show = link => {
  const kind = link.dataset.view;
  const caption = document.createElement('figcaption');
  const shown = link.querySelector('img');
  const img = document.createElement('img');
  img.src = link.getAttribute('href');
  img.alt = shown.alt;
  caption.textContent = shown.alt;
  const body = document.createElement('div');
  body.className = kind;
  if (kind === 'phone') {
    const screen = document.createElement('div');
    screen.className = 'screen';
    screen.append(img);
    body.append(screen);
  } else body.append(img);
  figure.replaceChildren(body, caption);
  viewer.showModal();
};
for (const link of document.querySelectorAll('[data-view]')) {
  link.addEventListener('click', event => {
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    show(link);
  });
}

// The reader's device, known before the page is drawn so that no picture is swapped under their eyes: the one they chose
// last (kept in this browser, sent nowhere), or else the one they read on. A phone gets the iPhone's.
(() => {
  let device;
  try { device = localStorage.getItem('device'); } catch { /* storage refused: guessed each time */ }
  if (!['windows', 'mac', 'iphone'].includes(device)) {
    const mac = /Macintosh/.test(navigator.userAgent);
    if (/iPhone|iPad/.test(navigator.userAgent) || (mac && navigator.maxTouchPoints > 1) || matchMedia('(max-width: 760px)').matches) device = 'iphone';
    else device = mac ? 'mac' : 'windows';
  }
  document.documentElement.dataset.device = device;
  document.documentElement.classList.add('js');
})();

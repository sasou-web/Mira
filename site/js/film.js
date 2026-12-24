// miracinema.app, « One take »: the page is one shot, and scrolling is its clock. `t` counts screens of film, from 0
// (the title) to LENGTH (the mark); every position is worked out from `t` alone, so the shot runs backwards as well,
// and stops anywhere. The rule: a thing slides, grows or turns over; never two pictures through each other, never words
// over Mira's own (the player's subtitles excepted). What fades does so in time, not with the wheel: stopping halfway
// leaves nothing half there. tools/site/check.mjs checks the rule at every `t`, on every shape of screen.
// Lengths written as numbers are in units: a 1440th of the width on a wide window, a 402nd on a tall one (`unit`).
(() => {
  'use strict';
  const LENGTH = 13;
  const root = document.documentElement;
  const images = new URL('../img/', document.currentScript.src).href;
  const $ = (selector, parent = document) => parent.querySelector(selector);
  const $$ = (selector, parent = document) => [...parent.querySelectorAll(selector)];

  // The film shown full screen: its poster, its picture (3840 × 2160, and where its subject is), its page in Mira, its
  // place in the Movies page. To show another: tools/site/images.py, then here.
  const FILMS = {
    wide: { title: 'Akira', about: '1988 · 2 hr 4 min', from: 3420, length: 7440, poster: 'akira', still: 'still-akira', subject: [0.5, 0.3], slot: 13 },
    tall: { title: 'Howl’s Moving Castle', about: '2004 · 1 hr 59 min', from: 2700, length: 7140, poster: 'howl-s-moving-castle', still: 'still-howl', subject: [0.545, 0.4], slot: 4 },
  };
  // The posters of the first screen, in the order of the Movies page they gather into, so that none crosses another:
  // centre x, centre y, width, turn, tilt, light; then where it waits around the mark at the end (x, y, width).
  // Wide: the second and third rows of the page. Tall: the first two (`null`: the film's own).
  const POSTERS = {
    wide: [
      ['django-unchained', 60, -190, 150, 8, -2, 0.6, -190, 230], ['in-the-mood-for-love', 318, -150, 150, 6, 1, 0.6, 200, -420],
      ['nightcrawler', 560, 194, 120, -6, 1.5, 0.55, 440, 150], ['drive', 800, -150, 140, -6, -1, 0.6, 1010, -420],
      ['5-centimeters-per-second', 985, 208, 142, 7, -1.5, 0.6, 1174, 100], ['paprika', 1216, 300, 258, -9, 1.6, 1, 1395, 330],
      ['perfect-blue', 66, 316, 188, 10, 1.4, 0.8, -8, 330], ['akira', 322, 300, 262, -8, -1.6, 1, 226, 336],
      ['the-wind-rises', 566, 404, 132, 8, -1, 0.65, 452, 410], ['porco-rosso', 776, 300, 214, -7, 1.2, 0.95, 985, 372],
      ['kiki-s-delivery-service', 980, 422, 118, -8, 1.8, 0.55, 1172, 470], ['castle-in-the-sky', 1570, 660, 150, -8, -2, 0.6, 1600, 470],
    ],
    tall: [
      ['dune', 32, 196, 128, 10, -1.6, 0.85, 40, 172, 112], ['arrival', 201, -130, 100, 4, 1, 0.6, 201, 132, 96],
      ['once-upon-a-time-in-hollywood', 364, 182, 116, -9, 1.4, 0.8, 362, 176, 112], ['kill-bill-vol-1', 34, 398, 106, -8, 1.6, 0.75, 44, 592, 112],
      ['howl-s-moving-castle', 202, 290, 178, -7, -1.2, 1, 201, 566, 132], ['django-unchained', 368, 384, 130, 8, -1.4, 0.95, 360, 604, 118],
    ],
    // A phone with little height: one row, the others wait outside.
    short: [
      ['dune', 78, 182, 114, 9, -1.6, 0.85, 40, 172, 112], ['arrival', 201, -130, 100, 4, 1, 0.6, 201, 132, 96],
      ['once-upon-a-time-in-hollywood', 324, 182, 114, -9, 1.4, 0.85, 362, 176, 112], ['kill-bill-vol-1', -90, 300, 106, -8, 1.6, 0.75, 44, 592, 112],
      ['howl-s-moving-castle', 201, 182, 120, -5, -1, 1, 201, 566, 132], ['django-unchained', 492, 300, 114, 8, -1.4, 0.95, 360, 604, 118],
    ],
  };
  // The Movies page's capture starts here on a wide window (tools/site/images.py, MOVIES_TOP).
  const MOVIES_TOP = 870;

  const clamp = (x, low = 0, high = 1) => (x < low ? low : x > high ? high : x);
  const mix = (a, b, k) => a + (b - a) * k;
  const part = (t, from, to) => clamp((t - from) / (to - from));
  const ease = {
    inOut: x => (x < 0.5 ? 4 * x * x * x : 1 - (-2 * x + 2) ** 3 / 2),
    out: x => 1 - (1 - x) ** 3,
    soft: x => x * x * (3 - 2 * x),
    gather: x => ease.soft(x) * 0.6 + ease.inOut(x) * 0.4,
  };
  const mixBox = (a, b, k) => ({ x: mix(a.x, b.x, k), y: mix(a.y, b.y, k), w: mix(a.w, b.w, k), h: mix(a.h, b.h, k), r: mix(a.r, b.r, k) });
  const mixPlace = (a, b, k) => ({ x: mix(a.x, b.x, k), y: mix(a.y, b.y, k), s: mix(a.s, b.s, k) });
  const round = n => Math.round(n * 1000) / 1000;
  const px = n => `${round(n)}px`;
  const move = (x, y, more = '') => `translate3d(${px(x)}, ${px(y)}, 0)${more}`;
  const seen = opacity => ({ opacity: round(opacity), visibility: opacity < 0.01 ? 'hidden' : 'visible' });
  // Writes a style only when it changes.
  const written = new WeakMap();
  const put = (element, styles) => {
    let last = written.get(element);
    if (!last) written.set(element, last = {});
    for (const name in styles) if (last[name] !== styles[name]) element.style[name] = last[name] = styles[name];
  };
  const setImage = (img, name) => {
    const source = images + name;
    if (img.src !== source) img.src = source;
  };

  const track = $('#track');
  const stage = $('#stage');
  const bar = $('#bar');
  const [posters, movies, moviesPage, hole, swapped, floor, monitor, mac, screen, still, poster, player, tracks, film, who, mark, lines, hero] =
    ['posters', 'movies', 'movies-page', 'hole', 'swapped', 'floor', 'monitor', 'mac', 'screen', 'still', 'poster', 'player', 'tracks', 'film', 'who', 'mark', 'lines', 'hero']
      .map(id => document.getElementById(id));
  const filmPage = $('img', film);
  const macPicture = $('img', mac);
  const [monitorBody, monitorFoot] = [$('b', monitor), $('i', monitor)];
  const [title, time, progress] = [$('.title', player), $('.time', player), $('.progress i', player)];
  const friends = $$('.friend');
  const phones = $$('.phone').map(body => ({ body, name: body.nextElementSibling, screen: $('.screen', body), playing: $('.playing', body), face: $('.face', body) }));
  const words = $$('p', lines).map(line => ({ line, from: Number(line.dataset.from), to: Number(line.dataset.to ?? 99) }));

  let tall, short, unit, shown, place, cards = [];

  /** Where everything stands on a stage of W × H pixels, `low` of which a phone's browser bar may hide. */
  function layout(W, H, low) {
    tall = W / H < 0.85;
    root.classList.toggle('tall', tall);
    unit = tall ? W / 402 : W / 1440;
    root.style.setProperty('--u', `${tall ? 1 : unit}px`);
    shown = FILMS[tall ? 'tall' : 'wide'];
    pictures(W);
    const height = (H - low) / unit;
    short = W < 600 && tall && height < 660;
    root.classList.toggle('short', short);
    title.textContent = shown.title;
    title.append(Object.assign(document.createElement('small'), { textContent: shown.about }));

    // The Movies page: two rows in sight, the film's and the one before it.
    const columns = tall ? 3 : 6;
    const [cellWidth, cellHeight] = tall ? [115.3, 172.6] : [196, 294];
    const firstRow = tall ? 0 : 1;
    const cell = n => (tall
      ? { x: 16 + (n % 3) * 127.3, y: 200 + Math.floor(n / 3) * 260 }
      : { x: 110 + (n % 6) * 218, y: 524 + Math.floor(n / 6) * 398 });
    const spot = cell(shown.slot);
    const scrollFrom = tall ? 0 : cell(firstRow * columns).y - 46;
    const floorAt = height - (tall ? 130 : 104); // under it, the black of the subtitles
    const scrollTo = tall ? Math.max(0, spot.y + cellHeight + 34 - floorAt) : Math.max(scrollFrom + 40, spot.y - (height - 108 - cellHeight) / 2 - 16);
    put(moviesPage, { top: px(tall ? 0 : MOVIES_TOP * unit) });
    put(hole, { left: px(spot.x * unit - 1), top: px(spot.y * unit - 1), width: px(cellWidth * unit + 2), height: px(cellHeight * unit + 2), borderRadius: px(14 * unit) });
    if (tall) {
      setImage($('img', swapped), `p/${shown.poster}.webp`);
      $('b', swapped).textContent = shown.title;
      $('span', swapped).textContent = shown.about.slice(0, 4);
      put(swapped, { transform: `translate(${px(spot.x * unit)}, ${px(spot.y * unit)}) scale(${unit})` });
    }

    // The posters fill the room above the title.
    const top = tall ? 70 : 92;
    const room = hero.offsetTop / unit - (tall ? 18 : 20) - top;
    const tallest = short ? 184 : tall ? 410 : 408;
    const scale = Math.min(room / tallest, tall ? 1.04 : 1.06);
    const lift = (room - tallest * scale) / 2;
    const depth = tall ? 900 : 1500;
    const shrink = Math.min(1, height / 874);
    put(posters, { perspective: px(depth * unit) });
    posters.textContent = '';
    cards = POSTERS[short ? 'short' : tall ? 'tall' : 'wide'].map(([name, x, y, w, turn, tilt, light, endX, endY, endW], n) => {
      const body = document.createElement('div');
      const picture = document.createElement('img');
      picture.alt = '';
      picture.draggable = false;
      setImage(picture, `p/${name}.webp`);
      body.append(picture);
      Object.assign(body.style, { width: px(cellWidth * unit), height: px(cellHeight * unit), borderRadius: px(14 * unit) });
      posters.append(body);
      const home = cell(n + firstRow * columns);
      return {
        body, picture, turn, tilt, light, w: w * scale, x, y: top + lift + (y - 92) * scale,
        late: Math.abs(n % columns - (columns - 1) / 2) * 0.02,
        endX, endY: tall ? endY * shrink : endY + (floorAt - 565) / 2, endW: tall ? endW * shrink : w,
        homeX: home.x + cellWidth / 2, homeY: home.y + cellHeight / 2,
      };
    });

    const box = (x, y, w, h, r) => ({ x: x * unit, y: y * unit, w: w * unit, h: h * unit, r: r * unit });
    const full = { x: 0, y: 0, w: W, h: H, r: 0 };
    // On a low window, the film's page goes up to leave the subtitle its line. On a phone with room for it, the line
    // stands in the page itself, under the summary.
    const inside = tall && height > 800;
    const raise = tall ? Math.max(0, 508 - floorAt) : Math.max(0, 735 + 76 - height);
    place = {
      W, H, full, height, floorAt, scrollFrom, scrollTo, depth, cellWidth, cellHeight, raise,
      cell: box(spot.x, spot.y - scrollTo, cellWidth, cellHeight, 14),
      page: tall ? box(0, -raise, 402, 332, 0) : { x: 0, y: -raise * unit, w: W, h: W * 9 / 16, r: 0 },
      pagePicture: tall ? { x: -94 * unit, y: -raise * unit, s: 590 * unit / 1920 } : { x: 0, y: -raise * unit, s: W / 1920 },
    };
    film.style.setProperty('--from', px((inside ? 606 : tall ? 482 : 700 - raise) * unit));
    film.style.setProperty('--to', px((tall ? 40 : 32) * unit));
    floor.style.setProperty('--to', px(floorAt * unit));
    floor.style.setProperty('--from', px((floorAt - (tall ? 110 : 150)) * unit));
    words[2].line.style.bottom = inside ? px(H - 706 * unit - 66 - parseFloat(getComputedStyle(lines).bottom)) : '';
    devices();
  }

  /** The three devices, set once and for all: afterwards, only the camera moves. */
  function devices() {
    const { W, floorAt } = place;
    const fit = tall ? Math.min(1, (floorAt - 152) / 572) : Math.min(1.04, (floorAt - 30) / 566);
    const top = tall ? Math.max(0, (floorAt - 144 - 478 * fit) / 2 - 30) : (floorAt - 566) / 2;
    const width = (tall ? 340 : 760) * fit;
    const pc = {
      x: (tall ? 201 - 170 * fit : 720 - 653 * fit) * unit, y: (top + (tall ? 20 : 28 * fit)) * unit,
      w: width * unit, h: width * 9 / 16 * unit, r: (tall ? 5 : 8) * unit,
    };
    const bottom = pc.y + pc.h;
    let laptop, phone;
    if (tall) {
      laptop = { x: (201 - 120 * fit) * unit, y: bottom + (36 * fit + 52) * unit, w: 240 * fit * unit };
      phone = { x: W / 2, y: laptop.y + ((240 * 0.67 + 45) * fit + 52) * unit, h: 196 * fit * unit };
    } else {
      const left = 720 + 170 * fit;
      const w = 494 * fit;
      laptop = { x: (left + w * 0.1) * unit, w: w * 0.8 * unit };
      laptop.y = bottom + 66 * fit * unit - laptop.w * 0.67;
      phone = { x: (left + w / 2) * unit, y: pc.y + 92 * fit * unit, h: 286 * fit * unit };
    }
    // The four profiles and their question fit above the subtitles.
    const facesFit = tall ? Math.min(1, (floorAt - 30) / 470) : 1;
    const held = (tall ? Math.min(640, floorAt - 52) : Math.min(650, floorAt - 44)) * unit;
    Object.assign(place, {
      pc, laptop, phone, bezel: (tall ? 6 : 11) * fit * unit,
      held: { h: held, w: held * 402 / 874, y: (floorAt + (tall ? 14 : 10)) / 2 * unit },
      gap: (tall ? 20 : 37) * unit, face: (tall ? 142 * facesFit : 236) * unit, faceStep: (tall ? 176 * facesFit : 292) * unit,
      facesY: (floorAt + (tall ? 30 : 40)) / 2 * unit, markY: floorAt / 2 * unit, mark: (tall ? 150 : 250) * unit,
    });
    put(mark, { width: px(place.mark), height: px(place.mark) });
  }

  // What fades: on between two moments, off outside them. It fades in time (`since`: seconds since the last frame), and
  // is off beyond the margin whatever happens, so a fast scroll never leaves it over what comes next.
  const faded = {};
  let since = 0;
  function show(key, t, from, to, { margin = 0.05, rise = 0.24, fall = 0.12 } = {}) {
    const on = t >= from && t <= to;
    const last = faded[key];
    faded[key] = last === undefined || since <= 0 || since > 0.5 ? Number(on) : clamp(last + (on ? since / rise : -since / fall));
    return ease.soft(faded[key]) * Math.min(part(t, from - margin, from), 1 - part(t, to, to + margin));
  }

  // The mouse leans the posters a little.
  const mouse = { x: 0, y: 0, slowX: 0, slowY: 0 };
  if (matchMedia('(hover: hover)').matches) {
    addEventListener('pointermove', event => { mouse.x = event.clientX / innerWidth - 0.5; mouse.y = event.clientY / innerHeight - 0.5; }, { passive: true });
  }

  /** 1. The posters float, then each one goes to its place in the real page; at the end, they come in around the mark. */
  function drawPosters(t, clock, scroll, page, turning) {
    const ending = ease.out(part(t, 12.16, 12.95));
    const gone = ending > 0 ? 0 : part(turning, 0.12, 0.7);
    const visible = ending > 0 || (page < 1 && gone < 1);
    put(posters, { visibility: visible ? 'visible' : 'hidden', opacity: round(1 - gone) });
    if (!visible) return;
    mouse.slowX += (mouse.x - mouse.slowX) * 0.05;
    mouse.slowY += (mouse.y - mouse.slowY) * 0.05;
    const [middleX, middleY] = [tall ? 201 : 720, place.H / 2 / unit];
    cards.forEach((card, n) => {
      const home = ending > 0 ? 0 : ease.gather(part(t, 0.12 + card.late, 0.94 + card.late));
      const free = 1 - home;
      let { x, y, w } = card;
      if (ending > 0) {
        const away = 1 - ending;
        if (tall && card.endX === middleX) y = card.endY + (card.endY < place.height * 0.42 ? -1 : 1) * away * 420;
        else y = card.endY;
        x = card.endX + (tall && card.endX === middleX ? 0 : (card.endX < middleX ? -1 : 1) * away * (tall ? 260 : 620));
        w = card.endW;
      }
      x = mix(x, card.homeX, home) + (Math.cos(clock * 0.42 + n * 2.1) * 3 - mouse.slowX * w * 0.09) * free;
      y = mix(y, card.homeY - scroll, home) + (Math.sin(clock * 0.55 + n * 1.7) * 5 - mouse.slowY * w * 0.06) * free;
      w = mix(w, place.cellWidth, home);
      // Each poster keeps its size in the page and comes nearer in depth: its picture is never scaled.
      const near = w / place.cellWidth;
      put(card.body, {
        transform: `translate3d(${px((middleX + (x - middleX) / near - place.cellWidth / 2) * unit)}, ${px((middleY + (y - middleY) / near - place.cellHeight / 2) * unit)}, ${px(place.depth * (1 - 1 / near) * unit)}) rotateY(${round(card.turn * free)}deg) rotateZ(${round(card.tilt * free)}deg)`,
      });
      put(card.picture, { opacity: round(mix(card.light, 1, ease.soft(home))) });
    });
  }

  /** 2. The Movies page; the film's poster leaves its place, turns over and becomes the film. */
  function drawPage(t, scroll, page, turning) {
    const opacity = page * (1 - part(turning, 0.12, 0.7));
    put(movies, { transform: move(0, -scroll * unit), ...seen(opacity) });
    put(hole, { visibility: turning > 0 && opacity > 0 ? 'visible' : 'hidden' });
    const dark = show('floor', t, 0.86, 99, { rise: 0.14 });
    put(floor, { opacity: round(dark), visibility: dark > 0 && turning < 0.8 ? 'visible' : 'hidden' });
    return dark;
  }

  /** The film's place in a box: it covers the box, its subject in sight. */
  function cover(box, [subjectX, subjectY], zoom) {
    const s = Math.max(box.w / 1920, box.h / 1080) * zoom;
    const [w, h] = [1920 * s, 1080 * s];
    return { x: clamp(box.w / 2 - w * subjectX, box.w - w, 0), y: clamp(box.h / 2 - h * subjectY, box.h - h, 0), s };
  }

  /** 3. The film: poster, page, player, then the PC's screen. Returns the camera on the devices. */
  function drawFilm(t, clock, turning) {
    const { W, H, full, pc, phone, held, cell, page } = place;
    const grow = ease.inOut(turning);
    const back = ease.inOut(part(t, 6.4, 7.16));
    const nearer = ease.inOut(part(t, 8.0, 8.72));
    const fill = ease.inOut(part(t, 4.36, 4.62));
    let box, turn = 0;
    if (turning < 1) {
      turn = 180 * ease.soft(part(turning, 0.03, 0.67));
      const h = mix(cell.h, page.h, grow);
      const w = h * mix(2 / 3, page.w / page.h, part(grow, 0.1715, 1));
      box = {
        x: mix(cell.x + cell.w / 2, page.x + page.w / 2, grow) - w / 2, y: mix(cell.y + cell.h / 2, page.y + page.h / 2, grow) - h / 2,
        w, h, r: mix(cell.r, 0, part(grow, 0.6, 1)),
      };
    } else box = back > 0 ? mixBox(full, pc, back) : mixBox(page, full, fill);

    // The camera: back from the screen until the three devices are in sight, then towards the iPhone.
    const camera = { s: 1, x: 0, y: 0, back, nearer, others: 1 - part(nearer, 0, 0.2) };
    if (nearer > 0) {
      camera.s = mix(1, held.h / phone.h, nearer);
      camera.x = mix(phone.x, W / 2, nearer) - phone.x * camera.s;
      camera.y = mix(phone.y, held.y, nearer) - phone.y * camera.s;
      box = { x: camera.x + pc.x * camera.s, y: camera.y + pc.y * camera.s, w: pc.w * camera.s, h: pc.h * camera.s, r: pc.r * camera.s };
    } else if (back > 0) {
      camera.s = box.w / pc.w;
      camera.x = box.x - pc.x * camera.s;
      camera.y = box.y + box.h - (pc.y + pc.h) * camera.s;
    }
    camera.box = box;

    const visible = t > 2.56 && camera.others > 0;
    put(screen, { display: visible ? 'block' : 'none' });
    if (visible) {
      const front = turn < 90;
      const posterSide = front && turning < 1;
      put(screen, {
        width: px(box.w), height: px(box.h), borderRadius: px(box.r), opacity: round(camera.others),
        transform: move(box.x, box.y, turn > 0 && turn < 180 ? ` perspective(${px(Math.max(W, H) * 1.5)}) rotateY(${round(front ? -turn : 180 - turn)}deg)` : ''),
      });
      const zoom = mix(1, 1.05, part(t, 4.4, 6.4));
      const covered = cover(box, shown.subject, back > 0 ? mix(zoom, 1, back) : zoom);
      // In the film's page, the picture stands exactly where Mira puts it.
      const inPage = { x: place.pagePicture.x - box.x, y: place.pagePicture.y - box.y, s: place.pagePicture.s };
      const at = fill >= 1 || back > 0 ? covered : turning < 1 ? mixPlace(covered, inPage, ease.soft(part(grow, 0.45, 1))) : mixPlace(inPage, covered, fill);
      put(still, { width: '1920px', height: '1080px', transform: move(at.x, at.y, ` scale(${Math.round(at.s * 1e5) / 1e5})`), visibility: posterSide ? 'hidden' : 'visible' });
      const whole = Math.max(box.w / 480, box.h / 720);
      put(poster, {
        width: '480px', height: '720px', visibility: posterSide ? 'visible' : 'hidden',
        transform: move((box.w - 480 * whole) / 2, (box.h - 720 * whole) / 2, ` scale(${Math.round(whole * 1e5) / 1e5})`),
      });
      drawPlayer(t, clock, box);
    }
    // The film's page lays itself over the still picture, to the pixel, then goes.
    const open = show('film', t, 3.42, 4.28, { margin: 0.06, rise: 0.26, fall: 0.14 });
    put(film, { transform: move(0, -place.raise * unit), ...seen(open) });
    return camera;
  }

  const clockTime = seconds => {
    const [h, m, s] = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, Math.floor(seconds) % 60];
    return `${h}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`.replace(/^0:0?/, '');
  };
  function drawPlayer(t, clock, box) {
    const { W } = place;
    const open = show('player', t, 4.66, tall ? 6.34 : 99);
    const s = box.w / W;
    put(player, { width: px(W), height: px(box.h / s), transform: `scale(${round(s)})`, ...seen(open) });
    if (open <= 0) return;
    const at = shown.from + Math.max(0, t - 4.6) * 300 + clock % 600;
    put(progress, { transform: `scaleX(${round(at / shown.length)})` });
    const now = clockTime(at);
    if (time.dataset.now !== now) {
      time.dataset.now = now;
      time.textContent = `${now} `;
      time.append(Object.assign(document.createElement('span'), { textContent: `/ ${clockTime(shown.length)}` }));
    }
    const panel = show('tracks', t, 5.62, 6.24, { rise: 0.2 });
    put(tracks, { transform: move(0, (1 - panel) * 14), ...seen(panel) });
  }

  /** 4. The PC and the Mac around the film, and who watches on each. */
  function drawDevices(t, camera) {
    const { pc, laptop, phone, bezel } = place;
    const { box, s } = camera;
    const visible = t > 6.4 && camera.others > 0 && camera.back > 0 ? 'visible' : 'hidden';
    put(monitor, { visibility: visible });
    put(mac, { visibility: visible });
    if (visible === 'visible') {
      const edge = bezel * s;
      put(monitor, { width: px(box.w + 2 * edge), height: px(box.h + 2 * edge), transform: move(box.x - edge, box.y - edge), opacity: round(camera.others) });
      put(monitorBody, { borderRadius: px(box.r + edge) });
      put(monitorFoot, { height: px(pc.h * 0.17 * s) });
      put(mac, { transform: move(camera.x + laptop.x * s, camera.y + laptop.y * s, ` scale(${round(laptop.w * s / 1000)})`), opacity: round(camera.others) });
    }
    [[laptop.x + laptop.w / 2, laptop.y], [phone.x, phone.y - phone.h * 402 / 874 / 2]].forEach(([x, y], n) => {
      const friend = friends[n];
      put(friend, { transform: move(x - friend.offsetWidth / 2, y - friend.offsetHeight - (tall ? 9 : 12) * unit), ...seen(show(`friend${n}`, t, 7.18 + n * 0.05, 7.95)) });
    });
  }

  /** 5. The iPhone turns upright, the film staying level in it; three more come; the four turn over into profiles, which
      close up into a square, which turns over: it is the mark. */
  function drawPhones(t, camera) {
    const { W, held, face, faceStep, facesY, markY } = place;
    const upright = ease.inOut(part(t, 8.14, 8.78));
    const slide = ease.inOut(part(t, 8.86, 9.14));
    const arrive = ease.inOut(part(t, 9.18, tall ? 9.6 : 9.8));
    const pan = tall ? ease.inOut(part(t, 9.5, 10.4)) : 0;
    const over = part(t, 10.5, 11.06);
    const spread = part(t, 11.0, 11.2);
    const close = part(t, 11.92, 12.26);
    const flip = ease.inOut(part(t, 12.2, 12.56));
    const visible = t > 6.4 && camera.back > 0 && flip < 0.5;
    const eased = ease.inOut(over);
    const turn = ease.soft(over) * 180;
    const screenSide = turn < 90;
    const asking = show('who', t, 11.24, 11.88, { margin: 0.04 });
    // On a phone, the four profiles first stand in a row, then two by two.
    const [small, smallStep] = tall ? [78 * unit, 92 * unit] : [face, faceStep];
    const half = place.mark * 22 / 24 / 2;

    phones.forEach((phone, n) => {
      if (!visible || (n && t < 9.1)) {
        put(phone.body, { display: 'none' });
        put(phone.name, { visibility: 'hidden' });
        return;
      }
      let x, y = held.y, w = held.w, h = held.h, scale = 1, angle = 0, outer = 0.27, inner = 0.27;
      if (n === 0 && t < 9.18) {
        scale = place.phone.h / held.h * camera.s;
        angle = mix(-90, 0, upright);
        x = camera.x + place.phone.x * camera.s;
        y = camera.y + place.phone.y * camera.s;
      } else {
        const step = w + place.gap;
        const late = n ? (1 - arrive) * W * 0.5 : 0;
        x = tall ? W / 2 + (n - pan * 3) * step + late : mix(W / 2 + n * step + (n ? W * 0.5 : 0), W / 2 + (n - 1.5) * step, arrive);
      }
      if (over > 0) {
        x = mix(x, W / 2 + (n - 1.5) * smallStep, eased);
        y = mix(y, facesY, eased);
        w = mix(w, small, eased);
        h = mix(h, small, eased);
      }
      const [column, row] = [n % 2 - 0.5, (n >> 1) - 0.5];
      if (tall && spread > 0) {
        const apart = ease.inOut(part(spread, 0.45, 1));
        x = mix(x, W / 2 + column * faceStep, apart);
        y = facesY + row * faceStep * 1.12 * ease.inOut(part(spread, 0, 0.45));
        w = h = mix(small, face, apart);
      }
      if (close > 0) {
        const together = ease.inOut(tall ? close : part(close, 0, 0.55));
        if (tall) {
          x = mix(x, W / 2 + column * half, together);
          y = mix(y, markY + row * half, together);
        } else {
          const stack = ease.inOut(part(close, 0.5, 1));
          x = mix(mix(W / 2 + (n - 1.5) * faceStep, W / 2 + (n - 1.5) * half * 1.3, together), W / 2 + column * half, stack);
          y = mix(mix(facesY, markY + row * half * 1.3, together), markY + row * half, stack);
        }
        w = h = mix(face, half, together);
        outer = mix(0.27, 0.56, ease.inOut(close));
        inner = mix(0.27, 0, ease.inOut(close));
      }
      const edge = screenSide ? held.w * 0.024 * (1 - part(over, 0, 0.5) * 0.6) : 0;
      const corner = over > 0 ? mix(held.w * 0.145, w * outer, Math.min(1, eased * 1.4)) : held.w * 0.145;
      const corners = [0, 1, 3, 2].map(at => px(close > 0 ? w * (at === n ? outer : inner) : corner)).join(' ');
      let transform = move(x - w / 2, y - h / 2);
      if (flip > 0) transform = `${move(W / 2 - w / 2, markY - h / 2)} perspective(${px(place.mark * 5)}) rotateY(${round(flip * 180)}deg) translate(${px(x - W / 2)}, ${px(y - markY)})`;
      else if (over > 0 && over < 1) transform += ` perspective(${px(held.h * 2.4)}) rotateY(${round(screenSide ? turn : turn - 180)}deg)`;
      else if (angle || scale !== 1) transform += ` rotate(${round(angle)}deg) scale(${round(scale)})`;
      put(phone.body, {
        display: 'block', width: px(w), height: px(h), borderWidth: px(edge), borderRadius: corners, transform,
        boxShadow: screenSide ? `0 0 0 ${px(1.5 * Math.max(unit, 1))} #4a4a4a` : 'none',
      });
      put(phone.face, { opacity: screenSide ? 0 : 1 });
      put(phone.screen, { opacity: screenSide && (n || t > 8.8) ? 1 : 0 });
      if (phone.playing) {
        const tilt = -angle * Math.PI / 180;
        const [insideW, insideH] = [held.w - 2 * edge, held.h - 2 * edge];
        const [boundW, boundH] = [insideW * Math.cos(tilt) + insideH * Math.sin(tilt), insideW * Math.sin(tilt) + insideH * Math.cos(tilt)];
        const pictureW = Math.max(boundW, boundH * 16 / 9);
        const pictureH = pictureW * 9 / 16;
        const shiftX = clamp((0.5 - shown.subject[0]) * pictureW, (boundW - pictureW) / 2, (pictureW - boundW) / 2);
        const shiftY = clamp((0.5 - shown.subject[1]) * pictureH, (boundH - pictureH) / 2, (pictureH - boundH) / 2);
        put(phone.playing, {
          visibility: slide < 1 && over <= 0 ? 'visible' : 'hidden', width: px(pictureW), height: px(pictureH),
          transform: `translate(-50%, -50%) rotate(${round(-angle)}deg) translate(${px(shiftX)}, ${px(shiftY + slide * (insideH + 4))})`,
        });
      }
      put(phone.name, { transform: `${move(x, y + h / 2 + (tall ? 8 : 16) * unit)} translateX(-50%)`, ...seen(asking) });
    });
    put(who, { transform: move(0, tall ? facesY - faceStep * 0.56 - face / 2 - 64 * unit : facesY - face / 2 - 104 * unit), ...seen(asking) });
    put(mark, {
      visibility: flip >= 0.5 ? 'visible' : 'hidden',
      transform: `${move(W / 2 - place.mark / 2, markY - place.mark / 2)} perspective(${px(place.mark * 5)}) rotateY(${round(flip * 180 - 180)}deg)`,
    });
  }

  let lastClock = 0;
  /** The shot at `t`; `clock`: seconds of what moves by itself (the posters, the player's time, the fades). */
  function draw(t, clock) {
    since = clock - lastClock;
    lastClock = clock;
    if (t > 2.5) faded.page = faded.floor = 1;
    const scroll = mix(place.scrollFrom, place.scrollTo, ease.inOut(part(t, 1.56, 2.34)));
    // The posters stay in the page's place until its picture is there.
    const page = moviesPage.naturalWidth ? show('page', t, 1.08, 99, { margin: 0.04 }) : 0;
    const turning = part(t, 2.56, 3.36);
    drawPosters(t, clock, scroll, page, turning);
    const dark = drawPage(t, scroll, page, turning);
    const camera = drawFilm(t, clock, turning);
    drawDevices(t, camera);
    drawPhones(t, camera);
    put(hero, seen(show('hero', t, -1, 0.06, { margin: 0.08, fall: 0.14 })));
    for (const [n, { line, from, to }] of words.entries()) {
      const opacity = show(`line${n}`, t, from + 0.03, to - 0.03, { margin: 0.03, rise: 0.22 });
      // Over the Movies page, a line waits for its black.
      put(line, { opacity: round(opacity * (to < 2.6 ? part(dark, 0.75, 1) : 1)) });
    }
  }

  // The pictures: the first posters at once (`layout`), the rest once the page is there, in the order they come on.
  let loading = false;
  function pictures(W) {
    if (!loading) return;
    const fine = W * devicePixelRatio > 2100;
    const now = [
      [moviesPage, tall ? 'iphone-movies-1206.webp' : `movies-${fine ? 2880 : 1920}.webp`],
      ...[still, macPicture, phones[0].playing].map(img => [img, `${shown.still}-${fine && !tall ? 3840 : 2560}.webp`]),
      [poster, `p/${shown.poster}.webp`],
      [filmPage, tall ? 'iphone-film-1206.webp' : `film-${fine ? 3600 : 1920}.webp`],
      ...$$('[data-src]', stage).map(img => [img, img.dataset.src]),
    ];
    for (const [img, name] of now) setImage(img, name);
    for (const img of [moviesPage, filmPage]) {
      img.dataset.wideAlt ??= img.alt;
      img.alt = tall ? img.dataset.tallAlt : img.dataset.wideAlt;
    }
  }
  function load() {
    if (loading) return;
    loading = true;
    pictures(stage.clientWidth);
    // Decoded before their turn, so that none makes the shot stumble.
    for (const img of $$('img', stage)) img.decode?.().catch(() => {});
  }

  const touch = matchMedia('(pointer: coarse)').matches;
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const probe = document.createElement('i');
  probe.style.height = 'var(--low)';
  stage.append(probe);
  const measure = () => layout(stage.clientWidth, stage.clientHeight, probe.offsetHeight);
  let width = innerWidth;
  addEventListener('resize', () => {
    if (touch && innerWidth === width) return; // a phone's browser bar coming and going
    width = innerWidth;
    measure();
  });

  let at = null, clock = 0, lastFrame = 0, held = false;
  function tick(now) {
    if (held) return;
    requestAnimationFrame(tick);
    const seconds = Math.min(0.1, (now - lastFrame) / 1000);
    lastFrame = now;
    const box = track.getBoundingClientRect();
    if (document.hidden || box.bottom < 0) return;
    const goal = clamp(-box.top / (box.height - stage.clientHeight) * LENGTH, 0, LENGTH);
    if (goal > 0) load();
    // The shot follows the wheel with a little weight; a jump (End, a link) cuts to the place.
    if (at === null || calm || Math.abs(goal - at) > 2.6) at = goal;
    else at += (goal - at) * (1 - Math.exp(-seconds * (touch ? 14 : 8)));
    if (Math.abs(goal - at) < 0.0004) at = goal;
    if (!calm) clock += seconds;
    draw(at, clock);
  }

  // The bar: gone on the way down, back on the way up.
  let lastScroll = scrollY;
  function placeBar() {
    const down = scrollY - lastScroll;
    lastScroll = scrollY;
    if (scrollY < innerHeight * 0.3) bar.className = '';
    else if (down < -6 || $('#download').getBoundingClientRect().top < innerHeight * 0.6) bar.className = 'back';
    else if (down > 2) bar.className = 'away';
  }
  addEventListener('scroll', placeBar, { passive: true });

  // This device's download first.
  const agent = navigator.userAgent;
  const device = /iPhone|iPad|iPod/.test(agent) || (/Macintosh/.test(agent) && navigator.maxTouchPoints > 1) ? 'phone' : /Mac OS X|Macintosh/.test(agent) ? 'mac' : 'windows';
  for (const link of $$('.actions [data-for]')) link.hidden = !link.dataset.for.split(' ').includes(device);
  if (/Windows|Mac OS X|Macintosh|iPhone|iPad|iPod/.test(agent)) $(`.rows [data-for="${device}"]`).classList.add('yours');

  measure();
  placeBar();
  document.fonts.ready.then(measure);
  if (document.readyState === 'complete') load();
  else addEventListener('load', load);
  requestAnimationFrame(now => { lastFrame = now; tick(now); });

  // For tools/site/check.mjs and share.mjs: the shot held at one moment.
  globalThis.oneTake = { length: LENGTH, hold(t, seconds = 0) { held = true; load(); draw(t, seconds); } };
})();

/*
  Shows the user's own images, gifs or videos.

  Files live in this widget's own `assets` folder, which the settings window copies them
  into. That is deliberate: the widget origin can only fetch from itself, so serving a
  path anywhere else on disk would mean opening a second door into the filesystem for
  every widget, including third-party ones. Copying costs a few megabytes and keeps the
  sandbox exactly as tight as it was.
*/

const card = document.getElementById('card');
const stage = document.getElementById('stage');
const empty = document.getElementById('empty');
const labelEl = document.getElementById('label');

const VIDEO = /\.(mp4|webm|m4v|mov)$/i;

let items = [];
let index = 0;
let timer = null;

// The settings object is handed to rebuild rather than read from an outer binding:
// bindSettings applies immediately, so a `const s = bindSettings(...)` that the callback
// then reads is in its own temporal dead zone on the very first call.
function rebuild(sources, cfg) {
  if (timer) { clearInterval(timer); timer = null; }
  stage.textContent = '';
  index = 0;

  const files = sources.filter(f => typeof f === 'string' && f && !f.includes('/') && !f.includes('\\'));
  if (cfg.shuffle) shuffle(files);

  card.classList.toggle('has-media', files.length > 0);
  if (files.length === 0) return;

  items = files.map(file => {
    if (!VIDEO.test(file)) {
      const img = document.createElement('img');
      img.src = 'assets/' + encodeURIComponent(file);
      img.alt = '';
      return img;
    }

    // Muted and inline is not a preference: a band that starts making noise on login is
    // indefensible, and without `muted` autoplay is refused outright.
    const video = document.createElement('video');
    video.src = 'assets/' + encodeURIComponent(file);
    video.loop = true;
    video.muted = true;
    video.autoplay = true;
    video.playsInline = true;
    return video;
  });

  for (const el of items) stage.appendChild(el);
  show(0);

  // A single item never rotates, whatever the interval says — including a video, which
  // loops on its own.
  if (items.length < 2) return;

  const interval = Math.max(2000, Number(cfg.intervalMs ?? 8000) || 8000);
  timer = setInterval(() => show((index + 1) % items.length), interval);
}

CutoutKit.bindSettings(cfg => {
  labelEl.textContent = (cfg.label || '').toUpperCase();
  card.classList.toggle('contain', cfg.fit === 'contain');
  rebuild(Array.isArray(cfg.sources) ? cfg.sources : [], cfg);
});

function show(next) {
  items.forEach((el, i) => {
    const live = i === next;
    el.classList.toggle('live', live);

    // Only the visible video decodes. Leaving them all playing behind an opacity of 0
    // costs a decoder per file for something nobody can see.
    if (el.tagName !== 'VIDEO') return;
    if (live) el.play().catch(() => {}); else el.pause();
  });

  index = next;
}

function shuffle(list) {
  for (let i = list.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [list[i], list[j]] = [list[j], list[i]];
  }
}

cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);

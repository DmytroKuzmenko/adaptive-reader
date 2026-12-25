// Records a phone-sized page as an animated WebP: screenshots taken one after another, a caption strip above
// them, and a ring where the page is tapped. The story itself is in record.mjs.
import sharp from 'sharp';

const SCALE = 2;
const CAPTION_HEIGHT = 48;
const MIN_FRAME_MS = 70;

/** Context options for a phone. */
export const phone = {
  viewport: { width: 400, height: 640 },
  deviceScaleFactor: SCALE,
  isMobile: true,
  hasTouch: true,
  locale: 'en-US',
  timezoneId: 'Europe/Berlin',
};

export async function startRecording(page, firstCaption) {
  const { width, height } = page.viewportSize();
  const captions = await captionRenderer(page.context().browser(), width);
  const events = [{ at: Date.now(), caption: await captions.render(firstCaption) }];

  // Not a Playwright video or the Chromium screencast: their frames ignore deviceScaleFactor, so text is blurred.
  let recording = true;
  const capturing = (async () => {
    let last;
    while (recording) {
      const at = Date.now();
      const frame = await page.screenshot({ animations: 'allow', caret: 'initial' });
      if (!last?.equals(frame)) events.push({ at, frame });
      last = frame;
      await new Promise((resolve) => setTimeout(resolve, Math.max(0, at + MIN_FRAME_MS - Date.now())));
    }
  })();

  const hold = (ms) => page.waitForTimeout(ms);

  return {
    hold,

    async caption(text) {
      const caption = await captions.render(text);
      events.push({ at: Date.now(), caption });
    },

    /** Shows a ring on the element, then taps it, so that the viewer sees the target before the reaction. `x`: offset from its left edge, if not the middle. */
    async tap(locator, { x } = {}) {
      await locator.waitFor();
      const box = await locator.boundingBox();
      const position = { x: x ?? box.width / 2, y: box.height / 2 };
      await page.evaluate(showRing, { x: box.x + position.x, y: box.y + position.y });
      await hold(550);
      await locator.tap({ position });
    },

    async save(file) {
      recording = false;
      await capturing;
      events.push({ at: Date.now(), end: true });
      await captions.close();
      return encode(events, { width: width * SCALE, height: height * SCALE, file });
    },
  };
}

/** Runs in the page. The ring ignores pointer events and removes itself. */
function showRing({ x, y }) {
  const size = 44;
  const ring = document.createElement('div');
  ring.style.cssText = `position:fixed;z-index:2147483647;pointer-events:none;box-sizing:border-box;
    left:${x - size / 2}px;top:${y - size / 2}px;width:${size}px;height:${size}px;border-radius:50%;
    border:3px solid #e8590c;background:rgb(232 89 12 / 25%)`;
  document.documentElement.append(ring);
  ring.animate(
    [
      { transform: 'scale(1.7)', opacity: 0 },
      { transform: 'scale(1)', opacity: 1, offset: 0.35 },
      { transform: 'scale(1)', opacity: 1, offset: 0.7 },
      { transform: 'scale(1.3)', opacity: 0 },
    ],
    { duration: 900, easing: 'ease-out' },
  ).onfinish = () => ring.remove();
}

/** Captions are drawn on a page of their own: they are not part of the application. */
async function captionRenderer(browser, width) {
  const context = await browser.newContext({ viewport: { width, height: CAPTION_HEIGHT }, deviceScaleFactor: SCALE });
  const page = await context.newPage();
  await page.setContent(`<body style="margin:0;height:100vh;display:flex;align-items:center;justify-content:center;
    background:#1f2937;color:#fff;font:600 16px 'Liberation Sans',Arial,sans-serif"></body>`);
  return {
    async render(text) {
      await page.evaluate((value) => (document.body.textContent = value), text);
      return page.screenshot();
    },
    close: () => context.close(),
  };
}

async function encode(events, { width, height, file }) {
  events.sort((a, b) => a.at - b.at);
  const end = events.at(-1).at;

  // One entry per visible state; changes closer together than MIN_FRAME_MS are merged into one.
  const states = [];
  let caption;
  let frame;
  for (const event of events) {
    caption = event.caption ?? caption;
    frame = event.frame ?? frame;
    if (event.end || !caption || !frame) continue;
    const previous = states.at(-1);
    if (previous && event.at - previous.at < MIN_FRAME_MS) Object.assign(previous, { caption, frame });
    else states.push({ at: event.at, caption, frame });
  }

  const captionHeight = CAPTION_HEIGHT * SCALE;
  const size = { width, height: height + captionHeight };
  const border = Buffer.from(
    `<svg xmlns="http://www.w3.org/2000/svg" width="${size.width}" height="${size.height}"><rect x="1" y="1"
      width="${size.width - 2}" height="${size.height - 2}" fill="none" stroke="#9ca3af" stroke-width="2"/></svg>`,
  );
  const images = [];
  for (const state of states) {
    images.push(
      await sharp({ create: { ...size, channels: 3, background: '#fff' } })
        .composite([
          { input: state.caption, left: 0, top: 0 },
          { input: state.frame, left: 0, top: captionHeight },
          { input: border, left: 0, top: 0 },
        ])
        .png({ compressionLevel: 3 })
        .toBuffer(),
    );
  }
  const delay = states.map((state, i) => Math.round((states[i + 1]?.at ?? end) - state.at));
  const info = await sharp(images, { join: { animated: true } })
    .webp({ lossless: true, effort: 4, delay, loop: 0 })
    .toFile(file);
  return { seconds: (end - states[0].at) / 1000, frames: states.length, bytes: info.size, ...size };
}

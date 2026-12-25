// The story of docs/images/demo.webp: open a text, tap a word, save it, find it in the vocabulary.
// Run it with record.sh, which starts the application with an empty database and the texts from samples/.
import { chromium } from 'playwright';
import { phone, startRecording } from './recorder.mjs';

const base = process.env.APP_URL ?? 'http://localhost:8080';
const out = process.env.OUT_FILE ?? '/out/demo.webp';

const browser = await chromium.launch();
const context = await browser.newContext(phone);
const page = await context.newPage();

await waitForApp(`${base}/login`);
await page.goto(`${base}/login`);
await page.getByLabel('Password').fill(process.env.APP_PASSWORD ?? 'dev');
await page.getByRole('button', { name: 'Sign in' }).tap();
const book = page.getByRole('link', { name: /Der kleine Hafen/ });
await book.waitFor();
await page.evaluate(() => document.fonts.ready);
await page.waitForTimeout(1000);

const demo = await startRecording(page, 'Open a text');
await demo.hold(1500);
await demo.tap(book, { x: 60 });
await page.locator('.text .w').first().waitFor();
await demo.hold(1200);

await demo.caption('Tap a word');
await demo.hold(500);
await demo.tap(page.locator('.text .w', { hasText: /^störte$/ }));
await demo.hold(1500);

// "Explain" is not tapped: without an API key the application answers with placeholder text.
await demo.caption('Save it with its dictionary form');
await demo.tap(page.getByRole('button', { name: 'Save to Learning' }));
const headword = page.getByLabel('Headword');
await headword.waitFor();
await demo.hold(900);
await headword.selectText();
await demo.hold(400);
await headword.pressSequentially('stören', { delay: 110 });
await demo.hold(700);
await demo.tap(page.getByRole('button', { name: 'Save', exact: true }));
await page.locator('.text .w.saved').waitFor();
await demo.hold(1700);

await demo.caption('Find it in the vocabulary');
await demo.tap(page.getByRole('link', { name: 'Back to library' }));
await demo.hold(500);
await demo.tap(page.getByRole('link', { name: 'Vocabulary' }));
const item = page.getByRole('link', { name: /stören/ });
await item.waitFor();
await demo.hold(1300);
await demo.caption('The sentence is kept with the word');
await demo.tap(item, { x: 60 });
await page.locator('mark').waitFor();
await demo.hold(2800);

console.log(await demo.save(out));
await browser.close();

async function waitForApp(url) {
  for (let attempt = 0; attempt < 60; attempt++) {
    const ready = await fetch(url).then((response) => response.ok, () => false);
    if (ready) return;
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error(`The application did not answer at ${url}`);
}

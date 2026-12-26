// Tries several projects in one browser as a person would, in a Chrome of its own:
//
//   node --experimental-websocket browser/look.mjs "http://127.0.0.1:47400" --size 1600x900 --steps browser/projects.mjs
//
// PICTURES names a folder for pictures, and OUT one for the project that is downloaded, to open it on the desktop. A full store is only tried where
// it can be filled: with SMALL=1 and TMPDIR on a disk with little room, such as an image of 300 MB from hdiutil.

import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { mkdirSync, mkdtempSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const files = mkdtempSync(join(tmpdir(), 'fluint-projects-'));
const { PICTURES: pictures, OUT: out = join(files, 'out'), SMALL: isSmall } = process.env;
const empty = '{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}\n';
const script = 'on click\r\n  open\r\n';

export default async first => {
    for (const folder of [pictures, out]) if (folder) mkdirSync(folder, { recursive: true });
    let hands = first, count = 0;
    const { wait } = first;
    const sure = (isSo, what) => { if (!isSo) throw new Error(`Not so: ${what}`); };
    const step = async (name, act) => {
        await act();
        await hands.frames(3);
        console.log(`[try] ${name}`);
        if (pictures) await hands.picture(join(pictures, `${String(++count).padStart(2, '0')}-${name.replace(/\W+/g, '-')}.png`));
    };
    const level = () => hands.look('fluintLevel()');
    const objects = async () => (await level()).trim().split('\n').length - 1;
    const said = (part, seconds = 20) => hands.until(`!document.getElementById('said').hidden && document.getElementById('said').textContent.includes(${JSON.stringify(part)})`, seconds);
    const counted = async (what, act) => {
        const before = await hands.look(`window.${what} ?? 0`);
        await act();
        try {
            await hands.until(`(window.${what} ?? 0) > ${before}`, 40);
        } catch (error) {
            if (pictures) await hands.picture(join(pictures, 'stuck.png'));
            throw error;
        }
    };
    const opened = async act => { await counted('fluintOpened', act); await hands.frames(5); };
    const kept = act => counted('fluintKept', act);
    // What the database has, in the order of the panel: the open one, then the newest.
    const list = () => hands.look(`new Promise(done => { indexedDB.open('fluint').onsuccess = ({ target: { result } }) => {
        result.transaction('list').objectStore('list').getAll().onsuccess = ({ target }) => { result.close(); const open = sessionStorage.getItem('fluint.project'); done(target.result.sort((a, b) => (b.id === open) - (a.id === open) || b.changed - a.changed)); }; }; })`);
    const names = async () => (await list()).map(project => project.name);
    const isPanelOpen = async () => { await hands.key('Meta+KeyK'); await hands.frames(5); await hands.type('Projects'); await hands.frames(10); await hands.key('Enter'); await hands.frames(20); };
    const button = { new: [1233, 55], folder: [1417, 55], download: [1519, 55] };
    const click = async ([x, y], which = 'left') => { await hands.move(x, y); await hands.frames(2); await hands.down(which); await hands.frames(1); await hands.up(which); await hands.frames(4); };
    let lower = 0; // How much more text is above the tiles.
    const tile = async name => {
        const at = (await names()).indexOf(name);
        sure(at >= 0, `there is a project ${name}`);
        return [1303 + 180 * (at % 2), 195 + lower + 143 * Math.floor(at / 2)];
    };
    const menu = async (name, entry) => { const at = await tile(name); await click(at, 'right'); await hands.frames(6); await click([at[0] + (at[0] > 1450 ? 0 : 40), at[1] + { open: 16, rename: 40, copy: 64, delete: 96 }[entry]]); };
    // A third click soon after two others would not be the first of the next two.
    const twice = async name => { await wait(400); const at = await tile(name); await click(at); await click(at); };
    const open = name => opened(() => twice(name));
    const draw = (x = 300, y = 250) => hands.play(`key B; drag ${x} ${y} ${x + 160} ${y + 80}; key Enter; key Esc`, () => { });
    const choose = (name, content) => { writeFileSync(join(files, name), content); return hands.choose('#file', [join(files, name)]); };

    // Loads the page and goes on with what was open last.
    const back = async () => { await hands.until('window.fluintFirstPicture', 60); await opened(() => hands.key('Enter')); };

    await hands.until('window.fluintFirstPicture', 60);
    await hands.key('Escape');
    await isPanelOpen();
    sure((await list()).length === 0, 'an empty level that nobody has touched is no project');

    await step('two projects', async () => {
        mkdirSync(join(files, 'town', 'levels'), { recursive: true });
        mkdirSync(join(files, 'town', 'scripts'));
        writeFileSync(join(files, 'town', 'levels', 'a.level'), empty);
        writeFileSync(join(files, 'town', 'scripts', 'door.script'), script);
        execFileSync('zip', ['-qr', 'town.zip', 'town'], { cwd: files });
        await kept(() => opened(() => hands.choose('#file', [join(files, 'town.zip')])));
        await kept(() => draw());
        await kept(() => opened(() => click(button.new)));
        await kept(() => draw(100, 100));
        await kept(() => draw(300, 300));
        await wait(500);
    });
    sure((await names()).join() === 'project,town', 'both are in the list');
    const project = await level();
    sure(await objects() === 2, 'the new one has two blocks');

    let town;
    await step('back to the first one', async () => { await open('town'); town = await level(); });
    sure(await objects() === 1, 'it has its own block');
    await step('changes right before going to the other one', async () => { await draw(100, 300); town = await level(); await open('project'); });
    sure(await level() === project, 'the other one is as it was');
    await open('town');
    sure(await level() === town, 'and nothing is lost of the first one');

    const url = await hands.look('location.href');
    await step('closing in the middle, as a person does', async () => {
        await draw(300, 120);
        town = await level();
        hands.close(true).catch(() => { });
        await wait(600);
        hands = await first.tab(url);
        await back();
    });
    sure(await level() === town, 'the last change is there');
    for (const pause of [0, 3, 8, 20]) {
        await step(`the browser is gone ${pause} ms after a save has begun`, async () => {
            const before = await level();
            await hands.look("window.savedAll = false; const put = IDBObjectStore.prototype.put; IDBObjectStore.prototype.put = function (...all) { window.isSaving = true; return put.apply(this, all); }; 0");
            await draw(80 + pause * 10, 60 + pause * 8);
            const after = await level();
            await hands.look("new Promise(done => { const look = () => window.isSaving ? done() : setTimeout(look, 0); look(); })");
            await wait(pause);
            await hands.close();
            hands = await first.tab(url);
            await back();
            const now = await level();
            sure(now === before || now === after, 'it is what was there before or what was there after');
            console.log(`      ${now === after ? 'with' : 'without'} the last change`);
        });
    }
    town = await level();

    await first.downloads(out);
    await step('the project as a zip', async () => {
        await click(button.download);
        await said('is in your downloads');
        for (let i = 0; i < 100 && !readdirSync(out).includes('town.zip'); i++) await wait(50);
    });
    execFileSync('unzip', ['-qo', 'town.zip'], { cwd: out });
    sure(readFileSync(join(out, 'town', 'levels', 'a.level'), 'utf8') === town, 'the level in it is the one here');
    sure(readFileSync(join(out, 'town', 'scripts', 'door.script'), 'utf8') === script, 'and so is the script');
    execFileSync('zip', ['-qr', 'back.zip', 'town'], { cwd: out });
    await step('and back from the desktop', () => kept(() => opened(() => hands.choose('#file', [join(out, 'back.zip')]))));
    sure(await level() === town && (await names()).includes('town 2'), 'it is the same to the last bit, beside the first one');

    const one = hands;
    await step('a second tab', async () => {
        hands = await first.tab(url);
        await hands.until('window.fluintFirstPicture', 60);
        await hands.frames(5);
        if (pictures) await hands.picture(join(pictures, 'second-tab-start.png'));
        await hands.key('Escape');
        await isPanelOpen().then(() => hands.frames(10));
    });
    await step('the same project in it', async () => { lower = 38; await twice('town 2'); lower = 76; await hands.frames(10); });
    sure(await level() !== town, 'it is not opened');
    await open('town');
    lower = 0;
    await kept(() => draw(200, 300));
    await hands.close(true).catch(() => { });
    await wait(500);
    hands = one;
    await hands.front();
    await hands.frames(5);
    sure(await level() === town, 'the first tab has its own');

    if (isSmall) {
        // Something else fills the room of this address, and then there is a project that does not fit any more.
        const filled = await hands.look(`new Promise(done => { const asked = indexedDB.open('filled'); asked.onupgradeneeded = () => asked.result.createObjectStore('all'); asked.onsuccess = () => {
            const bytes = new Uint8Array(1 << 21); for (let i = 0; i < bytes.length; i += 65536) crypto.getRandomValues(bytes.subarray(i, i + 65536));
            const next = count => { const on = asked.result.transaction('all', 'readwrite', { durability: 'strict' }); on.objectStore('all').put(bytes, count);
                on.oncomplete = () => count < 300 ? next(count + 1) : done(0); on.onabort = () => { asked.result.close(); done(count * 2); }; }; next(0); }; })`);
        sure(filled > 0, 'the store can be full');
        console.log(`      full after ${filled} MB, and the browser says ${await hands.look('navigator.storage.estimate().then(({ usage, quota }) => `${usage >> 20} of ${quota >> 20} MB`)')}`);
        mkdirSync(join(files, 'large', 'levels'), { recursive: true });
        writeFileSync(join(files, 'large', 'levels', 'a.level'), empty);
        writeFileSync(join(files, 'large', 'stones.bin'), randomBytes(6e6));
        execFileSync('zip', ['-qr', 'large.zip', 'large'], { cwd: files });
        await step('a full store', async () => {
            await opened(() => hands.choose('#file', [join(files, 'large.zip')]));
            await said('There is no room left', 30);
        });
        await draw();
        lower = 76;
        const unkept = await level();
        await step('and nobody leaves something behind', async () => { await twice('project'); await wait(1500); });
        sure(await level() === unkept && !(await names()).includes('large'), 'it is still open, and not in the list');
        // It tries again by itself, every half a minute.
        await step('until there is room again', () => kept(() => hands.look("new Promise(done => { indexedDB.deleteDatabase('filled').onsuccess = () => done(1); })")));
        lower = 0;
        sure((await names()).includes('large'), 'now it is in the list');
        await wait(500);
        await open('project');
        await open('large');
        sure(await level() === unkept, 'with everything in it');
    }

    await step('the question before deleting', () => menu('project', 'delete'));
    sure((await names()).includes('project'), 'nothing is deleted yet');
    await step('deleted', async () => { await click([1254, 187]); await wait(500); });
    sure(!(await names()).includes('project'), 'it is gone');
    console.log('[try] everything works');
};

// Tries the editor as a person would, with mouse, keys and fingers, in a Chrome of its own:
//
//   node --experimental-websocket browser/look.mjs "http://127.0.0.1:47400" --size 1600x900 --steps browser/try.mjs
//
// PICTURES names a folder for pictures. LEVELS names a folder for the levels of steps.txt: "steps.py play" makes the same ones on the desktop,
// and "steps.py compare" says whether they are the same.

import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const files = mkdtempSync(join(tmpdir(), 'fluint-try-'));
const pictures = process.env.PICTURES, levels = process.env.LEVELS ?? files;
const empty = '{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}\n';
const steps = readFileSync(new URL('steps.txt', import.meta.url), 'utf8');

export default async hands => {
    for (const folder of [pictures, levels]) if (folder) mkdirSync(folder, { recursive: true });
    const { look, wait, until } = hands;
    let count = 0;
    const step = async (name, act) => {
        await act();
        await hands.frames(3);
        console.log(`[try] ${name}`);
        if (pictures) await hands.picture(join(pictures, `${String(++count).padStart(2, '0')}-${name.replace(/\W+/g, '-')}.png`));
    };
    const sure = (isSo, what) => { if (!isSo) throw new Error(`Not so: ${what}`); };
    const level = () => look('fluintLevel()');
    // The first line says what the file is.
    const objects = async () => (await level()).trim().split('\n').length - 1;
    const said = part => until(`!document.getElementById('said').hidden && document.getElementById('said').textContent.includes(${JSON.stringify(part)})`, 20);
    const opened = async act => {
        const before = await look('window.fluintOpened ?? 0');
        await act();
        await until(`(window.fluintOpened ?? 0) > ${before}`, 60);
        await hands.frames(5);
    };
    const file = (name, content) => { writeFileSync(join(files, name), content); return join(files, name); };
    const choose = (name, content) => hands.choose('#file', [file(name, content)]);
    const changes = async (act, what) => {
        const see = () => hands.see(100, 100, 1400, 700);
        const before = await see();
        await act();
        await hands.frames(10);
        sure(before !== await see(), what);
    };

    await until('window.fluintFirstPicture', 90);
    await step('the start screen', () => hands.frames(5));

    // A level that is empty, so that the first question is about nothing.
    await step('a level from the computer', () => opened(() => choose('empty.level', empty)));
    const kept = new Map();
    await step('the steps of the desktop', () => hands.play(steps, async name => {
        kept.set(name, await level());
        writeFileSync(join(levels, `${name}.level`), kept.get(name));
    }));
    sure(kept.get('drawn') !== kept.get('moved') && kept.get('undone') === kept.get('drawn') && kept.get('redone') === kept.get('moved'), 'undo and redo');

    // The clipboard of the computer belongs to the person who sits here, so the page gets one of its own.
    await look("Object.defineProperty(navigator, 'clipboard', { value: { writeText: async text => { window.copied = text; } } })");
    const paste = async text => {
        await look(`(data => { data.setData('text/plain', ${text === undefined ? 'window.copied' : JSON.stringify(text)}); window.dispatchEvent(new ClipboardEvent('paste', { clipboardData: data })); })(new DataTransfer())`);
        await hands.key('Meta+KeyV');
        await hands.frames(5);
    };
    // What was there is kept as a project of its own, so nobody is asked anything.
    await step('another file, right after a change', () => opened(() => choose('second.level', empty)));
    sure(await objects() === 0, 'the other level is open');
    await hands.play('key B; drag 300 250 460 330; key Enter; key Esc; click 380 270', () => { });
    await step('copy and paste', async () => {
        const before = await objects();
        await hands.key('Meta+KeyC');
        await hands.frames(3);
        sure((await look('window.copied')).startsWith('{"fluint_level"'), 'the block is on the clipboard');
        await paste();
        sure(await objects() === before + 1, 'there is a second block');
    });
    await step('text on the clipboard is no block', async () => { const before = await level(); await paste('hello'); sure(await level() === before, 'nothing has changed'); });

    await step('letters of several keys', async () => {
        await hands.key('Meta+KeyK');
        await hands.frames(5);
        await hands.compose('´', 'é');
        await hands.compose('¨', 'ö');
        await hands.frames(5);
    });
    await hands.play('key Cmd+A', () => { });
    await hands.type('Download');
    await hands.downloads(files);
    await hands.frames(10);
    await step('a download', async () => {
        await hands.key('Enter');
        for (let i = 0; i < 100 && readFileSync(join(files, 'second.level'), 'utf8') === empty; i++) await wait(50);
    });
    sure(readFileSync(join(files, 'second.level'), 'utf8') === await level(), 'the file has what is in the level');

    // A material that is a script with one box. Both sides of the picture are looked at: the drawing of the script, and the block that has it.
    const click = async (x, y) => { await hands.move(x, y); await hands.frames(2); await hands.down(); await hands.frames(2); await hands.up(); await hands.frames(3); };
    const block = () => hands.see(1010, 180, 150, 80);
    const blockChanges = async (act, what) => {
        const before = await block();
        await act();
        for (let i = 0; i < 100 && before === await block(); i++) await wait(50);
        sure(before !== await block(), what);
    };
    const written = () => hands.see(180, 440, 160, 80);
    await step('a project with a script as a material', async () => {
        for (const folder of ['levels', 'materials']) mkdirSync(join(files, 'paint', folder), { recursive: true });
        writeFileSync(join(files, 'paint/levels/painted.level'), kept.get('drawn').replace(/"material":"[^"]*"/g, '"material":"paint"'));
        writeFileSync(join(files, 'paint/materials/paint.script'), '{"fluint_script":1}\n{"name":"surface","box":"surface","set":{"color":"#20c040"},"at":[0,0]}\n');
        execFileSync('zip', ['-qr', 'paint.zip', 'paint'], { cwd: files });
        await opened(() => hands.choose('#file', [join(files, 'paint.zip')]));
        await hands.key('Meta+Digit4');
        await hands.key('Meta+Digit2');
        await hands.frames(10);
        await click(50, 107);
        await hands.frames(10);
    });
    const [greenBlock, greenScript] = [await block(), await written()];
    await step('another colour in the script shows on the block', () => blockChanges(async () => {
        await click(255, 468);
        await click(1500, 131);
        await hands.key('Meta+KeyA');
        await hands.type('#2040ff');
        await hands.key('Enter');
    }, 'the block has the new colour'));
    sure(greenScript !== await written(), 'the script says so too');
    await step('it is kept', async () => { await until('window.fluintKept > 0', 20); await wait(2500); });
    const before = await level(), blueBlock = await block();
    sure(blueBlock !== greenBlock, 'it is still blue');
    await step('back again after closing', async () => { await hands.again(); await until('window.fluintFirstPicture', 60); await opened(() => hands.key('Enter')); });
    sure(!hands.questions.includes('beforeunload'), 'the browser asks nothing when everything is kept');
    sure(await level() === before, 'everything is as it was');
    for (let i = 0; i < 100 && blueBlock !== await block(); i++) await wait(50);
    sure(blueBlock === await block(), 'the script has kept its colour');

    for (const [name, content, says] of [['photo.png', 'x', 'neither a level nor a project'], ['old.fluint', 'x', 'older version'], ['broken.zip', 'x', 'cannot be unpacked']]) {
        await step(`no ${name}`, async () => { await choose(name, content); await said(says); });
    }
    sure(await level() === before, 'and nothing has changed');

    await step('a window of another size', async () => { await hands.size(1200, 700); await hands.frames(10); });
    sure(await look('canvas.width') === 1200, 'the picture is as wide as the window');
    await step('a screen with twice the points', async () => { await hands.size(1200, 700, 2); await hands.frames(10); });
    sure(await look('canvas.width') === 2400, 'it is drawn with all of its points');
    await hands.size(1600, 900);
    await hands.frames(10);

    await step('a finger turns the view', () => changes(() => hands.fingers([[[1100, 300], [1250, 330]]]), 'the view has turned'));
    await step('two fingers move it', () => changes(() => hands.fingers([[[1100, 300], [1160, 340]], [[1260, 300], [1320, 340]]]), 'the view has moved'));
    sure(await level() === before, 'fingers change nothing');
    await hands.move(1100, 300);
    await hands.key('Backquote');
    await hands.fingers([[[1100, 300], [1101, 300]]], 50);
    await step('walk with a finger', () => until("getComputedStyle(document.getElementById('pad')).display === 'grid'", 5));
    await step('look around on foot', () => changes(() => hands.fingers([[[1000, 400], [1100, 400]]]), 'one has turned'));
    sure(!await look("document.pointerLockElement"), 'nothing holds a finger');
    console.log('[try] everything works');
};

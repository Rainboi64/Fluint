// Tries the player as a person would, with mouse, keys and fingers, in a Chrome of its own:
//
//   node --experimental-websocket browser/look.mjs "http://127.0.0.1:47400/?open=bricks-and-dominoes" --steps browser/try.mjs
//
// PICTURES names a folder for a picture of every step.

import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const pictures = process.env.PICTURES;
const files = mkdtempSync(join(tmpdir(), 'fluint-try-'));
const level = '{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}\n';

export default async hands => {
    let count = 0;
    const { look, wait, until } = hands;
    const step = async (name, act) => {
        await act();
        console.log(`[try] ${name}`);
        if (pictures) {
            mkdirSync(pictures, { recursive: true });
            await hands.picture(join(pictures, `${String(++count).padStart(2, '0')}-${name.replace(/\W+/g, '-')}.png`));
        }
    };
    const sure = (isSo, what) => { if (!isSo) throw new Error(`Not so: ${what}`); };
    const state = () => look('fluintState');
    const is = async what => until(`fluintState.state === '${what}'`, 10);
    // By name, as numbers.
    const places = async () => new Map((await look('fluintPlaces()')).split('\n').filter(line => line.includes(' | ')).map(line => line.split(' | ')).map(([name, numbers]) => [name, numbers.split(' ').map(Number)]));
    const picture = () => hands.see(100, 60, 760, 400); // Without the buttons and the line at the bottom.
    const changes = async (act, what) => {
        const before = await picture();
        await act();
        await wait(250);
        sure(before !== await picture(), what);
    };
    const said = async part => until(`!document.getElementById('said').hidden && document.getElementById('said').textContent.includes(${JSON.stringify(part)})`, 20);
    const opened = async act => {
        const before = await look('fluintOpened');
        await act();
        await until(`fluintOpened > ${before} && document.getElementById('note').hidden`, 60);
        await wait(400);
    };

    await until('window.fluintFirstPicture', 90);
    await wait(500);
    await step('a drag turns the view', () => changes(() => hands.drag([300, 400], [380, 390]), 'the view has turned'));
    await step('the right button looks around', () => changes(() => hands.drag([500, 300], [540, 300], 200, 'right'), 'the view has turned'));
    await step('the wheel goes closer', () => changes(() => hands.wheel(480, 300, 2), 'it is closer'));
    await step('two fingers move the view', () => changes(() => hands.fingers([[[400, 300], [460, 340]], [[560, 300], [620, 340]]]), 'the view has moved'));
    await step('show all', () => hands.click('#all').then(() => wait(300)));
    sure((await state()).state === 'stopped', 'nothing of this lets it play');

    await step('play', async () => { await hands.click('#play'); await is('playing'); await wait(600); });
    // The pointer shows where there is something to take. A press alone is only a click, and what swings may be gone by then.
    const takeSomething = async () => {
        for (let y = 200; y < 420; y += 14) {
            for (let x = 300; x < 700; x += 20) {
                await hands.move(x, y);
                await wait(25);
                if ((await state()).hand !== 'can') continue;
                await hands.down();
                await hands.move(x + 10, y - 10, 80);
                await wait(60);
                if ((await state()).hand === 'holds') return [x, y];
                await hands.up();
            }
        }
        throw new Error('Nothing could be taken.');
    };
    await step('a part is thrown', async () => {
        const [x, y] = await takeSomething();
        await hands.move(x + 20, y - 60, 300);
        const before = await places();
        await hands.move(x + 120, y - 160, 120);
        await hands.up();
        await until("fluintState.hand !== 'holds'", 5);
        await wait(150);
        const [height, name] = [...await places()].map(([name, at]) => [at[1] - before.get(name)[1], name]).sort((a, b) => b[0] - a[0])[0];
        console.log(`[try] ${name} is ${height.toFixed(2)} m higher`);
        sure(height > 0.1, 'something was thrown up'); // Not far, when it hangs on something.
    });
    await step('pause', async () => { await hands.click('#pause'); await is('paused'); });
    const time = (await state()).time;
    await wait(300);
    sure((await state()).time === time, 'time stands still');
    await step('stop', async () => { await hands.click('#stop'); await is('stopped'); });
    sure((await places()).size === 0, 'everything is back');

    await step('walk', async () => { await hands.click('#walk'); await until("fluintState.walk === 'foot'"); await wait(500); });
    sure(await look("document.body.classList.contains('held')"), 'the page holds the pointer');
    await step('forward', () => changes(() => hands.key('KeyW', 500), 'one has walked'));
    await step('look around on foot', () => changes(async () => { await hands.move(560, 280, 200); }, 'one has turned'));
    await step('escape', async () => { await hands.key('Escape'); await until("fluintState.walk === ''"); });

    const file = (name, content) => { writeFileSync(join(files, name), content); return join(files, name); };
    await step('a level from the computer', () => opened(() => hands.choose('#file', [file('mine.level', level)])));
    await step('a level that cannot move', async () => { await hands.click('#play'); await said('move'); });
    await step('a file that is no level', async () => { await hands.choose('#file', [file('photo.png', 'x')]); await said('neither a level nor a project'); });
    await step('a file of an older version', async () => { await hands.choose('#file', [file('old.fluint', 'x')]); await said('older version'); });
    await step('a broken archive', async () => { await hands.choose('#file', [file('broken.zip', 'x')]); await said('cannot be unpacked'); });
    await step('another sample', () => opened(() => look("(list => { list.value = 'doors'; list.dispatchEvent(new Event('change')); })(document.getElementById('samples'))")));
    await step('scripts play', async () => { await hands.click('#play'); await is('playing'); await wait(1500); });

    await step('a finger turns the view', () => changes(() => hands.fingers([[[200, 420], [290, 410]]]), 'the view has turned'));
    await step('walk with a finger', async () => { await hands.fingers([[[5, 5], [5, 5]]], 50); await look("document.getElementById('walk').click()"); await until("fluintState.walk === 'foot'"); await wait(300); });
    sure(!await look("document.body.classList.contains('held')"), 'nothing holds a finger');
    await step('look around with a finger', () => changes(() => hands.fingers([[[600, 300], [680, 300]]]), 'one has turned'));
    console.log('[try] everything works');
};

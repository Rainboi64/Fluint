// Looks at a page with a Chrome of its own, without a window and with a profile that is thrown away.
//
//   node --experimental-websocket browser/look.mjs http://127.0.0.1:47400 [options]
//     --picture file.png     a picture of the page at the end
//     --film folder          a picture of every frame that the page shows meanwhile
//     --seconds 5            how long to look once the first picture is there, or --until text appeared in the console
//     --until text           until the console says this
//     --size 960x540         the size of the page
//     --eval expression      prints what this is in the page at the end
//     --steps file.mjs       what to do with mouse, keys and fingers: its default export gets the hands below. A film goes on meanwhile.
//
// CHROME names another browser of that kind. It ends with 1 when the page had an error.

import { spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [address, ...rest] = process.argv.slice(2);
const option = (name, otherwise) => rest.includes(`--${name}`) ? rest[rest.indexOf(`--${name}`) + 1] : otherwise;
const [width, height] = option('size', '960x540').split('x').map(Number);
const until = option('until', 'Fluint: first picture');
const patience = Number(option('patience', 90)) * 1000;

const profile = mkdtempSync(join(tmpdir(), 'fluint-look-'));
const chrome = spawn(process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', [
    '--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--disable-sync',
    '--disable-background-networking', '--use-mock-keychain', '--enable-gpu', '--use-angle=metal', `--window-size=${width},${height}`, 'about:blank'
], { stdio: ['ignore', 'ignore', 'pipe'] });

let failed = false;
try {
    const socket = new WebSocket(await new Promise((found, lost) => {
        let said = '';
        chrome.stderr.on('data', data => {
            said += data;
            const match = said.match(/ws:\/\/\S+/);
            if (match) found(match[0]);
        });
        chrome.on('exit', () => lost(new Error(`Chrome ended: ${said}`)));
    }));
    await new Promise(open => { socket.onopen = open; });

    let number = 0;
    const waiting = new Map(), hearing = new Map();
    const send = (method, params = {}, sessionId) => new Promise((done, lost) => {
        waiting.set(++number, { done, lost });
        socket.send(JSON.stringify({ id: number, method, params, sessionId }));
    });
    socket.onmessage = ({ data }) => {
        const message = JSON.parse(data);
        if (message.id) {
            const { done, lost } = waiting.get(message.id);
            waiting.delete(message.id);
            message.error ? lost(new Error(message.error.message)) : done(message.result);
        } else {
            hearing.get(message.method)?.(message.params);
        }
    };

    const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
    const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
    const page = (method, params) => send(method, params, sessionId);

    let saidIt;
    const said = new Promise(done => { saidIt = done; });
    hearing.set('Runtime.consoleAPICalled', ({ type, args }) => {
        const text = args.map(arg => arg.value ?? arg.description ?? '').join(' ').replace(/\x1b\[[0-9;]*m/g, '');
        console.log(type === 'log' ? text : `[${type}] ${text}`);
        if (text.includes(until)) saidIt(true);
    });
    hearing.set('Runtime.exceptionThrown', ({ exceptionDetails }) => {
        failed = true;
        console.log(`[exception] ${exceptionDetails.exception?.description ?? exceptionDetails.text}`);
        saidIt(false);
    });
    hearing.set('Log.entryAdded', ({ entry }) => entry.url?.endsWith('/favicon.ico') || console.log(`[${entry.level}] ${entry.text} ${entry.url ?? ''}`));

    // The threads of a page are programs of their own, and speak for themselves.
    hearing.set('Target.attachedToTarget', ({ sessionId: worker }) => {
        send('Runtime.enable', {}, worker).catch(() => { });
        send('Log.enable', {}, worker).catch(() => { });
    });
    await Promise.all([page('Runtime.enable'), page('Log.enable'), page('Page.enable'), page('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: false, flatten: true })]);
    await page('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
    await page('Page.navigate', { url: address });
    if (!await Promise.race([said, new Promise(done => setTimeout(done, patience, false).unref())])) {
        failed = true;
        console.log(`[look] the page never said "${until}"`);
    }

    const look = async expression => {
        const { result, exceptionDetails } = await page('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
        if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
        return result.value;
    };
    const take = async file => writeFileSync(file, Buffer.from((await page('Page.captureScreenshot', { format: 'png' })).data, 'base64'));
    const wait = milliseconds => new Promise(done => setTimeout(done, milliseconds));
    let at = [0, 0], held = 0;
    const mouse = (type, x, y, more = {}) => page('Input.dispatchMouseEvent', { type, x, y, buttons: held, ...more });
    const names = ['left', 'right', 'middle'];
    const codeOf = { ' ': 'Space' };
    const hands = {
        wait, look, picture: take,
        /** A part of the page as it is now, to compare with another one. */
        see: async (x, y, width, height) => (await page('Page.captureScreenshot', { format: 'png', clip: { x, y, width, height, scale: 0.5 } })).data,
        /** Until this is true in the page. */
        async until(expression, seconds = 60) {
            for (const end = Date.now() + seconds * 1000; !await look(expression);) {
                if (Date.now() > end) throw new Error(`It never came to this: ${expression}`);
                await wait(50);
            }
        },
        /** In a straight line, as a hand does it. */
        async move(x, y, milliseconds = 0) {
            const from = at, began = Date.now();
            for (let part = 0; part < 1;) {
                part = milliseconds ? Math.min((Date.now() - began) / milliseconds, 1) : 1;
                at = [from[0] + (x - from[0]) * part, from[1] + (y - from[1]) * part];
                await mouse('mouseMoved', ...at, { button: names[Math.log2(held)] ?? 'none' });
                if (part < 1) await wait(8);
            }
        },
        async down(button = 'left') { held |= 1 << names.indexOf(button); await mouse('mousePressed', ...at, { button, clickCount: 1 }); },
        async up(button = 'left') { held &= ~(1 << names.indexOf(button)); await mouse('mouseReleased', ...at, { button, clickCount: 1 }); },
        async drag(from, to, milliseconds = 300, button = 'left') {
            await hands.move(...from);
            await hands.down(button);
            await hands.move(...to, milliseconds);
            await hands.up(button);
        },
        /** The middle of something that the page itself has. */
        async click(selector) {
            const [x, y] = await look(`(box => [box.x + box.width / 2, box.y + box.height / 2])(document.querySelector(${JSON.stringify(selector)}).getBoundingClientRect())`);
            await hands.move(x, y);
            await hands.down();
            await hands.up();
        },
        wheel: (x, y, notches) => page('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 0, deltaY: -100 * notches }),
        async key(code, milliseconds = 60) {
            const event = { code, key: code.startsWith('Key') ? code[3].toLowerCase() : code, windowsVirtualKeyCode: code.startsWith('Key') ? code.charCodeAt(3) : ({ Space: 32, Escape: 27, Backquote: 192 })[code] };
            await page('Input.dispatchKeyEvent', { type: 'keyDown', ...event });
            await wait(milliseconds);
            await page('Input.dispatchKeyEvent', { type: 'keyUp', ...event });
        },
        /** One path for each finger, [from, to]. */
        async fingers(paths, milliseconds = 300) {
            const began = Date.now();
            const places = part => paths.map(([from, to], id) => ({ id, x: from[0] + (to[0] - from[0]) * part, y: from[1] + (to[1] - from[1]) * part }));
            await page('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: places(0) });
            for (let part = 0; part < 1;) {
                await wait(8);
                part = Math.min((Date.now() - began) / milliseconds, 1);
                await page('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: places(part) });
            }
            await page('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        },
        /** As if the person had chosen them. */
        async choose(selector, files) {
            const { root } = await page('DOM.getDocument');
            const { nodeId } = await page('DOM.querySelector', { nodeId: root.nodeId, selector });
            await page('DOM.setFileInputFiles', { nodeId, files });
        }
    };
    const steps = option('steps') && (await import(pathToFileURL(resolve(option('steps'))))).default;
    const act = async () => steps ? steps(hands) : wait(Number(option('seconds', option('film') ? 5 : 1)) * 1000);

    const film = option('film');
    if (film) {
        mkdirSync(film, { recursive: true });
        const times = [];
        hearing.set('Page.screencastFrame', frame => {
            writeFileSync(join(film, `${String(times.length).padStart(4, '0')}.png`), Buffer.from(frame.data, 'base64'));
            times.push(frame.metadata.timestamp);
            page('Page.screencastFrameAck', { sessionId: frame.sessionId });
        });
        await page('Page.startScreencast', { format: 'png', everyNthFrame: 1 });
        await act();
        await page('Page.stopScreencast');
        // For ffmpeg: how long each of them was to be seen.
        writeFileSync(join(film, 'frames.txt'), times.map((time, i) => `file '${String(i).padStart(4, '0')}.png'\nduration ${((times[i + 1] ?? time + 0.03) - time).toFixed(4)}`).join('\n'));
        console.log(`[look] ${times.length} pictures in ${(times.at(-1) - times[0]).toFixed(1)} s`);
    } else if (!failed) {
        await act();
    }

    if (option('eval')) {
        console.log(`[look] ${JSON.stringify(await look(option('eval')))}`);
    }

    if (option('picture')) {
        await take(option('picture'));
    }

    socket.close();
} catch (error) {
    failed = true;
    console.log(`[look] ${error.message}`);
} finally {
    const gone = new Promise(done => chrome.on('exit', done));
    chrome.kill();
    await gone;
    // Its helpers write a moment longer.
    await new Promise(done => setTimeout(done, 300));
    rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
}

process.exit(failed ? 1 : 0);

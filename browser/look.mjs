// Looks at a page with a Chrome of its own, without a window and with a profile that is thrown away.
//
//   node --experimental-websocket browser/look.mjs http://127.0.0.1:47400 [options]
//     --picture file.png     a picture of the page at the end
//     --film folder          a picture of every frame that the page shows meanwhile
//     --seconds 5            how long to look once the first picture is there, or --until text appeared in the console
//     --until text           until the console says this
//     --size 960x540         the size of the page
//     --eval expression      prints what this is in the page at the end
//     --within 180           how long the steps may take, in seconds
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

for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => { chrome.kill(); process.exit(1); });

let failed = false, filmed = [width, height]; // How large the page is that a film shows.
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
            hearing.get(message.method)?.(message.params, message.sessionId);
        }
    };

    let saidIt, broken;
    const breaks = new Promise((_, lost) => { broken = lost; });
    breaks.catch(() => { });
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
        broken(new Error('The page had an error.'));
    });
    hearing.set('Log.entryAdded', ({ entry }) => entry.url?.endsWith('/favicon.ico') || console.log(`[${entry.level}] ${entry.text} ${entry.url ?? ''}`));

    // The threads of a page are programs of their own, and speak for themselves.
    hearing.set('Target.attachedToTarget', ({ sessionId: worker }) => {
        send('Runtime.enable', {}, worker).catch(() => { });
        send('Log.enable', {}, worker).catch(() => { });
    });
    // What the browser asks when somebody leaves. The answer is always yes.
    const questions = [];
    hearing.set('Page.javascriptDialogOpening', ({ type }, session) => { questions.push(type); send('Page.handleJavaScriptDialog', { accept: true }, session); });
    const begin = async url => {
        const { targetId } = await send('Target.createTarget', { url: 'about:blank' });
        const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
        const page = (method, params) => send(method, params, sessionId);
        await Promise.all([page('Runtime.enable'), page('Log.enable'), page('Page.enable'), page('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: false, flatten: true }),
            page('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false })]);
        await page('Page.navigate', { url });
        return Object.assign(page, { targetId });
    };
    const page = await begin(address);
    if (!await Promise.race([said, new Promise(done => setTimeout(done, patience, false).unref())])) {
        failed = true;
        console.log(`[look] the page never said "${until}"`);
    }

    const handsOf = page => {
        const look = async expression => {
            const { result, exceptionDetails } = await page('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
            if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
            return result.value;
        };
        const take = async file => writeFileSync(file, Buffer.from((await page('Page.captureScreenshot', { format: 'png' })).data, 'base64'));
        const wait = milliseconds => new Promise(done => setTimeout(done, milliseconds));
        let at = [0, 0], held = 0, modifiers = 0;
        const mouse = (type, x, y, more = {}) => page('Input.dispatchMouseEvent', { type, x, y, buttons: held, modifiers, ...more });
        const names = ['left', 'right', 'middle'];
        const size = (width, height, scale = 1) => (filmed = [width, height]) && page('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: scale, mobile: false });
        const hands = {
            wait, look, picture: take, size, questions, page,
            /** Another tab of the same browser, with hands of its own. */
            async tab(url = address) {
                const other = handsOf(await begin(url));
                await other.until('window.fluintFirstPicture', 90);
                return other;
            },
            /** Closes it at once, as when the browser is killed, or as a person does, who is asked when there is something to lose. */
            close: isAsked => isAsked ? page('Page.close') : send('Target.closeTarget', { targetId: page.targetId }),
            front: () => page('Page.bringToFront'),
            /** Closes the page and opens it again, as somebody who comes back. */
            async again() {
                await look('delete window.fluintFirstPicture');
                await page('Page.reload');
                // The page before can still answer for a moment, or be gone in the middle of a question.
                await hands.until('window.fluintFirstPicture', 90).catch(() => hands.until('window.fluintFirstPicture', 90));
            },
            /** Where files go that the page gives. */
            downloads: folder => send('Browser.setDownloadBehavior', { behavior: 'allow', downloadPath: resolve(folder) }),
            /** A letter that takes several keys, first as it is seen on the way. */
            async compose(half, whole) {
                await page('Input.imeSetComposition', { text: half, selectionStart: half.length, selectionEnd: half.length });
                await wait(50);
                await page('Input.insertText', { text: whole });
            },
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
            async press(code, isDown) {
                const flag = { Alt: 1, Control: 2, Meta: 4, Shift: 8 }[code] ?? 0;
                modifiers = isDown ? modifiers | flag : modifiers & ~flag;
                const letter = code.match(/^(?:Key|Digit)(.)$/)?.[1];
                const key = letter ? (modifiers & 8 ? letter : letter.toLowerCase()) : ({ Space: ' ', BracketLeft: '[', BracketRight: ']', Backquote: '`' })[code] ?? code;
                const windowsVirtualKeyCode = letter ? letter.charCodeAt(0) : ({ Space: 32, Escape: 27, Backquote: 192, Enter: 13, Tab: 9, Backspace: 8, Delete: 46, Shift: 16, Control: 17, Alt: 18, Meta: 91 })[code];
                await page('Input.dispatchKeyEvent', { type: isDown ? 'keyDown' : 'keyUp', code: flag ? `${code}Left` : code, key, windowsVirtualKeyCode, modifiers });
            },
            /** With "Meta+KeyZ" the first one is held meanwhile. */
            async key(keys, milliseconds = 60) {
                const codes = keys.split('+');
                for (const code of codes) await hands.press(code, true);
                await wait(milliseconds);
                for (const code of codes.reverse()) await hands.press(code, false);
            },
            /** Letters, one after the other. */
            async type(text) {
                for (const letter of text) {
                    await page('Input.dispatchKeyEvent', { type: 'keyDown', key: letter, code: /[0-9]/.test(letter) ? `Digit${letter}` : /[a-z]/i.test(letter) ? `Key${letter.toUpperCase()}` : '' });
                    await page('Input.dispatchKeyEvent', { type: 'keyUp', key: letter, code: /[0-9]/.test(letter) ? `Digit${letter}` : /[a-z]/i.test(letter) ? `Key${letter.toUpperCase()}` : '' });
                    await wait(40);
                }
            },
            /** Until the page has shown this many pictures more. */
            frames: count => look(`new Promise(done => { let left = ${count}; const next = () => left-- > 0 ? requestAnimationFrame(next) : done(); next(); })`),
            /** The steps of the command "window-input", played with the hands of a person. The desktop plays the same text, see steps.py.
                "picture NAME" and "level NAME" keep how it looks and what is in the level then; the second is what the caller gives. */
            async play(steps, level) {
                const keyNames = { ctrl: 'Control', cmd: 'Meta', shift: 'Shift', alt: 'Alt', esc: 'Escape', '[': 'BracketLeft', ']': 'BracketRight', '`': 'Backquote' };
                const keysOf = words => words.slice(1).flatMap(word => word.split('+')).map(name => keyNames[name.toLowerCase()] ?? (/^[a-z]$/i.test(name) ? `Key${name.toUpperCase()}` : /^D[0-9]$/.test(name) ? `Digit${name[1]}` : name));
                for (const step of steps.split(/[;\n]/).map(line => line.trim()).filter(line => line && !line.startsWith('#'))) {
                    const words = step.split(/ +/), [what] = words, number = at => Number(words[at]);
                    switch (what) {
                        case 'move': await hands.move(number(1), number(2)); await hands.frames(2); break;
                        case 'down': await hands.down(words[1]); await hands.frames(2); break;
                        case 'up': await hands.up(words[1]); await hands.frames(2); break;
                        case 'click':
                            await hands.move(number(1), number(2)); await hands.frames(2);
                            await hands.down(words[3]); await hands.frames(2);
                            await hands.up(words[3]); await hands.frames(2);
                            break;
                        case 'drag':
                            await hands.move(number(1), number(2)); await hands.frames(2);
                            await hands.down(words[5]); await hands.frames(2);
                            for (let part = 1; part <= 12; part++) {
                                await hands.move(number(1) + (number(3) - number(1)) * part / 12, number(2) + (number(4) - number(2)) * part / 12);
                                await hands.frames(1);
                            }
                            await hands.frames(2);
                            await hands.up(words[5]); await hands.frames(2);
                            break;
                        case 'wheel': await hands.wheel(...at, number(1)); await hands.frames(3); break;
                        case 'key': await hands.key(keysOf(words).join('+')); await hands.frames(2); break;
                        case 'hold': for (const key of keysOf(words)) await hands.press(key, true); await hands.frames(2); break;
                        case 'release': for (const key of keysOf(words)) await hands.press(key, false); await hands.frames(2); break;
                        case 'text': await hands.type(step.slice(5)); await hands.frames(2); break;
                        case 'wait': await hands.frames(number(1)); break;
                        case 'picture': if (process.env.PICTURES) await take(join(process.env.PICTURES, `${words[1]}.png`)); break;
                        case 'level': await level(words[1]); break;
                        default: throw new Error(`There is no step "${step}".`);
                    }
                }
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
        return hands;
    };
    const hands = handsOf(page);
    const { look, picture: take, wait } = hands;
    const steps = option('steps') && (await import(pathToFileURL(resolve(option('steps'))))).default;
    const act = async () => steps ? Promise.race([steps(hands), breaks, wait(Number(option('within', 180)) * 1000).then(() => { throw new Error('The steps took too long.'); })]) : wait(Number(option('seconds', option('film') ? 5 : 1)) * 1000);

    const film = option('film');
    if (film) {
        mkdirSync(film, { recursive: true });
        const times = [];
        hearing.set('Page.screencastFrame', frame => {
            page('Page.screencastFrameAck', { sessionId: frame.sessionId });
            const picture = Buffer.from(frame.data, 'base64');
            // While somebody takes a picture of a part of the page, the film gets that part and not the page. It would be stretched to the whole.
            if (picture.readUInt32BE(16) < filmed[0] || picture.readUInt32BE(20) < filmed[1]) return;
            writeFileSync(join(film, `${String(times.length).padStart(4, '0')}.png`), picture);
            times.push(frame.metadata.timestamp);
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

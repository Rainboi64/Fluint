// Films the editor in a page, picture by picture, with a Chrome of its own and without a window.
//
//   node --experimental-websocket browser/film.mjs http://127.0.0.1:47620 shots.mjs folder [options]
//     --size 1280x720        the page, in points
//     --scale 1.5            pixels for each point: 1.5 makes 1920x1080
//     --rate 60              pictures for each second
//     --keys 1               how large the keys and the mouse are: more for a film that is seen small
//     --lift 0               how many points higher all keys are
//     --only name,name       only these shots
//     --look                 no film: only a picture where a shot says look(name). For trying a shot out
//
// The page gets its time from here. Between two pictures always the same time passes, however long it takes to draw one, so a slow computer
// makes the same film as a quick one. The keys and the mouse on the picture are drawn from the events that the page has really got.
//
// shots.mjs exports a list of { name, open, keys, lift, pace, rounds, settles, play }. "open" is the name of a sample of the page, "play" gets the hands below, and with
// "keys: false" nothing is drawn over the picture. "lift" is how many points higher the keys are, where they would lie on something, "pace" makes all hands
// of the shot slower (over 1) or quicker, "rounds" is how
// often the page draws one picture before it is taken, because a look like Render gets better with each time, and "settles" how many
// milliseconds the page gets before the first picture. Every shot becomes folder/name.mp4. It needs ffmpeg.

import { spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [address, script, folder, ...rest] = process.argv.slice(2);
const option = (name, otherwise) => rest.includes(`--${name}`) ? rest[rest.indexOf(`--${name}`) + 1] : otherwise;
const [width, height] = option('size', '1280x720').split('x').map(Number);
const scale = Number(option('scale', 1.5)), rate = Number(option('rate', 60)), size = Number(option('keys', 1)), only = option('only')?.split(','), isTrial = rest.includes('--look');
mkdirSync(folder, { recursive: true });

// Runs in the page before anything of it.
function inPage(rate, size) {
    const realNow = performance.now.bind(performance), realFrame = window.requestAnimationFrame.bind(window), realDate = Date.now.bind(Date);
    let held = null, stood = 0, ahead = 0, date = 0, waiting = new Map(), number = 0;
    // Fluint does work beside the picture until some milliseconds have passed. So time creeps on a little with every look at the clock, or that would never end.
    let crept = 0;
    performance.now = () => held === null ? realNow() + ahead : crept = Math.max(held, crept) + 0.05;
    Date.now = () => held === null ? realDate() + ahead : Math.floor(date);
    window.requestAnimationFrame = callback => {
        if (held === null) return realFrame(time => held === null ? callback(time + ahead) : waiting.set(++number, callback));
        waiting.set(++number, callback);
        return number;
    };
    const realCancel = window.cancelAnimationFrame.bind(window);
    window.cancelAnimationFrame = id => { waiting.delete(id); realCancel(id); };

    const buttons = new Map(); // Which are down, or were a moment ago: number -> until when
    let wheel = null, at = [0, 0], from = null, shows = true, wasDrag = false, lift = 0;
    const names = { Meta: '⌘', Control: 'Ctrl', Shift: '⇧', Alt: '⌥', Escape: 'Esc', ' ': 'Space', Enter: '↵ Enter', Backspace: '⌫', ArrowUp: '↑', ArrowDown: '↓', ArrowLeft: '←', ArrowRight: '→' };
    const nameOf = event => names[event.key] ?? (/^Key(.)$/.exec(event.code)?.[1] ?? /^Digit(.)$/.exec(event.code)?.[1] ?? event.key);
    let row = []; // The last strokes, in their order. Digits that follow each other are one number.
    const listen = (what, heard) => window.addEventListener(what, heard, { capture: true, passive: true });
    listen('keydown', event => {
        if (event.repeat) return;
        const name = nameOf(event), now = performance.now(), last = row.at(-1);
        if (/^[0-9.\-]$/.test(event.key) && last?.isNumber && now - last.until < 900) { last.name += event.key; last.until = now; last.down.add(event.code); }
        else row.push({ name, isNumber: /^[0-9.\-]$/.test(event.key), until: now, down: new Set([event.code]) });
        row = row.slice(-6);
    });
    listen('keyup', event => { for (const each of row) if (each.down.delete(event.code)) each.until = performance.now(); });
    listen('pointermove', event => { at = [event.clientX, event.clientY]; if (from && Math.hypot(at[0] - from[0], at[1] - from[1]) > 6) wasDrag = true; });
    listen('pointerdown', event => { at = [event.clientX, event.clientY]; from = at; wasDrag = false; buttons.set(event.button, Infinity); });
    listen('mousedown', event => { at = [event.clientX, event.clientY]; from ??= at; buttons.set(event.button, Infinity); });
    const up = event => { buttons.set(event.button, performance.now() + 350); from = null; };
    listen('pointerup', up);
    listen('mouseup', up);
    listen('wheel', event => { wheel = { way: Math.sign(event.deltaY), until: performance.now() + 450 }; });

    let paper;
    function draw() {
        if (!paper) {
            paper = document.createElement('canvas');
            Object.assign(paper.style, { position: 'fixed', inset: 0, width: '100%', height: '100%', zIndex: 99999, pointerEvents: 'none' });
            document.body.append(paper);
        }
        const scale = devicePixelRatio, now = performance.now(), c = paper.getContext('2d');
        if (paper.width !== innerWidth * scale || paper.height !== innerHeight * scale) [paper.width, paper.height] = [innerWidth * scale, innerHeight * scale];
        c.setTransform(scale, 0, 0, scale, 0, 0);
        c.clearRect(0, 0, innerWidth, innerHeight);
        if (!shows) return;
        const [accent, plate, text] = ['#b9a5ff', '#26242e', '#f4f2fa'];
        const box = (x, y, w, h, r, fill, line) => { c.beginPath(); c.roundRect(x, y, w, h, r); c.fillStyle = fill; c.fill(); if (line) { c.strokeStyle = line; c.lineWidth = 1.5; c.stroke(); } };
        const isDown = button => (buttons.get(button) ?? 0) > now;
        const isHeld = [0, 1, 2].some(button => buttons.get(button) === Infinity);

        // The pointer, with a ring while a button is down.
        const [x, y] = at;
        if (isHeld) { c.beginPath(); c.arc(x, y, 17, 0, 7); c.strokeStyle = accent; c.lineWidth = 3; c.stroke(); }
        c.beginPath(); c.moveTo(x, y); c.lineTo(x, y + 21); c.lineTo(x + 5.6, y + 16.4); c.lineTo(x + 14.6, y + 15.6); c.closePath();
        c.fillStyle = '#fff'; c.fill(); c.strokeStyle = '#17151c'; c.lineWidth = 1.6; c.lineJoin = 'round'; c.stroke();

        // Bottom left, above the line where Fluint says what one can do: the mouse. Then the keys, the newest at the right.
        c.save(); c.translate(0, innerHeight - 68 - lift); c.scale(size, size);
        const high = 58, bottom = 0, left = 22 / size, w = 42;
        c.globalAlpha = 0.94;
        const [mx, my] = [left, bottom - high];
        box(mx, my, w, high, 21, plate, '#6d6880');
        c.save(); c.beginPath(); c.roundRect(mx, my, w, high, 21); c.clip(); c.fillStyle = accent;
        if (isDown(0)) c.fillRect(mx, my, w / 2 - 1, 26);
        if (isDown(2)) c.fillRect(mx + w / 2 + 1, my, w / 2, 26);
        c.restore();
        c.strokeStyle = '#6d6880'; c.lineWidth = 1.5; c.beginPath(); c.moveTo(mx, my + 27); c.lineTo(mx + w, my + 27); c.moveTo(mx + w / 2, my); c.lineTo(mx + w / 2, my + 27); c.stroke();
        const turns = wheel && wheel.until > now;
        box(mx + w / 2 - 4.5, my + 8, 9, 16, 4.5, isDown(1) || turns ? accent : '#3b3846', '#6d6880');
        const word = turns ? (wheel.way < 0 ? 'Wheel ↑' : 'Wheel ↓') : wasDrag && (isDown(0) || isDown(1) || isDown(2)) ? 'Drag' : isDown(1) ? 'Middle' : isDown(2) ? 'Right click' : isDown(0) ? 'Click' : '';
        let along = mx + w + 12;
        c.textBaseline = 'middle'; c.textAlign = 'center';
        c.font = '600 27px Roboto, "Helvetica Neue", Arial, sans-serif';
        const wideOf = name => Math.max(high, c.measureText(name).width + 30);
        const chip = (name, fill, color, opacity = 1) => {
            const wide = wideOf(name);
            c.globalAlpha = 0.94 * opacity; box(along, my, wide, high, 9, fill, '#6d6880');
            c.globalAlpha = opacity; c.fillStyle = color; c.fillText(name, along + wide / 2, my + high / 2 + 1); along += wide + 8;
        };
        if (word) chip(word, plate, accent);
        // What has no room any more is the oldest.
        const ageOf = each => each.down.size > 0 ? 0 : now - each.until;
        const seen = row.filter(each => ageOf(each) < 1500);
        while (seen.length > 1 && along + seen.reduce((sum, each) => sum + wideOf(each.name) + 8, 0) > innerWidth / size - 14) seen.shift();
        for (const each of seen) {
            const isNow = each.down.size > 0, age = ageOf(each);
            chip(each.name, isNow ? accent : plate, isNow ? '#1a1722' : text, Math.min(1, (1500 - age) / 350));
        }
        c.restore();
    }

    window.film = {
        /** From now on time stands still, until somebody says step. */
        hold(keeps = false) {
            held = realNow() + ahead; date = realDate() + ahead;
            if (keeps) for (const each of row) each.until += held - stood; // For the keys on the picture no time has passed.
        },
        /** Time goes on by itself again, from where it is. */
        release() {
            stood = Math.max(held, crept);
            ahead = stood - realNow();
            held = null;
            const now = [...waiting.values()];
            waiting.clear();
            for (const callback of now) requestAnimationFrame(callback);
        },
        shows(is, higher = 0) { shows = is; lift = higher; },
        clear() { row = []; buttons.clear(); wheel = null; },
        /** One picture further. Ends when the browser has it on its screen. */
        step: passes => new Promise(done => realFrame(() => {
            if (passes) { held += 1000 / rate; date += 1000 / rate; }
            const now = [...waiting.values()];
            waiting.clear();
            for (const callback of now) callback(held);
            draw();
            realFrame(() => done());
        }))
    };
}

const profile = mkdtempSync(join(tmpdir(), 'fluint-film-'));
const chrome = spawn(process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', [
    '--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--disable-sync',
    '--disable-background-networking', '--use-mock-keychain', '--enable-gpu', '--use-angle=metal', `--window-size=${width},${height}`, 'about:blank'
], { stdio: ['ignore', 'ignore', 'pipe'] });
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => { chrome.kill(); process.exit(1); });

let failed = false;
try {
    const socket = new WebSocket(await new Promise((found, lost) => {
        let said = '';
        chrome.stderr.on('data', data => { said += data; const match = said.match(/ws:\/\/\S+/); if (match) found(match[0]); });
        chrome.on('exit', () => lost(new Error(`Chrome ended: ${said}`)));
    }));
    await new Promise(open => { socket.onopen = open; });
    let number = 0;
    const waiting = new Map();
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
        } else if (message.method === 'Runtime.exceptionThrown') {
            failed = true;
            console.log(`[exception] ${message.params.exceptionDetails.exception?.description ?? message.params.exceptionDetails.text}`);
        } else if (message.method === 'Runtime.consoleAPICalled' && ['error', 'warning'].includes(message.params.type)) {
            console.log(`[${message.params.type}] ${message.params.args.map(arg => arg.value ?? arg.description ?? '').join(' ')}`.slice(0, 400));
        }
    };

    for (const shot of (await import(pathToFileURL(resolve(script)))).default) {
        if (only && !only.includes(shot.name)) continue;
        const { browserContextId } = await send('Target.createBrowserContext'); // Nothing is kept from the shot before.
        const { targetId } = await send('Target.createTarget', { url: 'about:blank', browserContextId });
        const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });
        const page = (method, params) => send(method, params, sessionId);
        const look = async expression => {
            const { result, exceptionDetails } = await page('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
            if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
            return result.value;
        };
        await Promise.all([page('Runtime.enable'), page('Page.enable'), page('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: scale, mobile: false }),
            page('Page.addScriptToEvaluateOnNewDocument', { source: `(${inPage})(${rate}, ${size})` })]);
        await page('Page.navigate', { url: `${address}/?open=${shot.open}` });
        for (const end = Date.now() + 90000; !await look('Boolean(window.fluintFirstPicture && window.fluintOpened)').catch(() => false);) {
            if (Date.now() > end) throw new Error(`"${shot.open}" did not open.`);
            await new Promise(done => setTimeout(done, 100));
        }
        await new Promise(done => setTimeout(done, shot.settles ?? 2500)); // Until images, shapes and scripts are there.
        await look(`film.hold(); film.shows(${shot.keys !== false}, ${(shot.lift ?? 0) + Number(option('lift', 0))})`);

        const file = join(folder, `${shot.name}.mp4`), errors = [];
        const ffmpeg = isTrial ? null : spawn('ffmpeg', ['-y', '-loglevel', 'error', '-f', 'image2pipe', '-c:v', 'png', '-r', `${rate}`, '-i', '-', '-c:v', 'libx264', '-crf', '8', '-preset', 'veryfast',
            '-threads', '3', '-pix_fmt', 'yuv420p', file], { stdio: ['pipe', 'ignore', 'pipe'] });
        ffmpeg?.stderr.on('data', data => errors.push(data));
        let count = 0, at = [width * 0.55, height * 0.6], held = 0, modifiers = 0, isFilmed = true;
        const picture = async () => Buffer.from((await page('Page.captureScreenshot', { format: 'png', optimizeForSpeed: true })).data, 'base64');
        const step = async (frames = 1) => {
            for (let i = 0; i < frames; i++) {
                await look('film.step(true)');
                if (isFilmed && ffmpeg) {
                    if (shot.rounds > 1) await look(`(async () => { for (let i = 1; i < ${shot.rounds}; i++) await film.step(false); })()`);
                    if (!ffmpeg.stdin.write(await picture())) await new Promise(done => ffmpeg.stdin.once('drain', done));
                    count++;
                }
            }
        };
        const names = ['left', 'right', 'middle'];
        const mouse = (type, more = {}) => page('Input.dispatchMouseEvent', { type, x: at[0], y: at[1], buttons: held, modifiers, ...more });
        const framesOf = seconds => Math.max(1, Math.round(seconds * (shot.pace ?? 1) * rate));
        const press = async (code, isDown) => {
            const flag = { Alt: 1, Control: 2, Meta: 4, Shift: 8 }[code] ?? 0;
            modifiers = isDown ? modifiers | flag : modifiers & ~flag;
            const letter = code.match(/^(?:Key|Digit)(.)$/)?.[1];
            const key = letter ? (modifiers & 8 ? letter : letter.toLowerCase()) : ({ Space: ' ', Period: '.', Minus: '-', Slash: '/' })[code] ?? code;
            const windowsVirtualKeyCode = letter ? letter.charCodeAt(0) : ({ Space: 32, Escape: 27, Enter: 13, Tab: 9, Backspace: 8, Delete: 46, Shift: 16, Control: 17, Alt: 18, Meta: 91, Period: 190, Minus: 189, Slash: 191 })[code];
            await page('Input.dispatchKeyEvent', { type: isDown ? 'keyDown' : 'keyUp', code: flag ? `${code}Left` : code, key, windowsVirtualKeyCode, modifiers });
        };
        const codeOf = name => /^[a-z]$/i.test(name) ? `Key${name.toUpperCase()}` : /^[0-9]$/.test(name) ? `Digit${name}` : ({ ' ': 'Space', '.': 'Period', '-': 'Minus', '/': 'Slash', Cmd: 'Meta', Ctrl: 'Control', Esc: 'Escape' })[name] ?? name;
        const hands = {
            step, eval: look, width, height,
            /** Nothing is filmed meanwhile. For what the caption of the film says is left out. With "keeps" the keys stay on the picture. */
            async unseen(what, keeps = false) { isFilmed = false; await what(); if (!keeps) await look('film.clear()'); isFilmed = true; },
            /** Real time passes, unseen, until nothing in the picture changes any more: images, scripts and the light from the walls are done then.
             *  With "keeps" the keys stay on the picture, for a wait in the middle of a shot: what comes after a key is then done at once. */
            async settle(longest = 300, keeps = false) {
                await look('film.release()');
                const began = Date.now();
                for (let [same, last] = [0, null]; same < 3 && (Date.now() - began) / 1000 < longest;) {
                    await new Promise(done => setTimeout(done, 1200));
                    const now = await picture();
                    same = last?.equals(now) ? same + 1 : 0;
                    last = now;
                }
                console.log(`${shot.name}: still after ${((Date.now() - began) / 1000).toFixed(0)} s`);
                await look(keeps ? 'film.hold(true)' : 'film.hold(); film.clear()');
            },
            wait: seconds => step(framesOf(seconds)),
            async move(x, y, seconds = 0.5) {
                const [from, frames] = [at, framesOf(seconds)];
                for (let i = 1; i <= frames; i++) {
                    const part = i / frames, soft = part * part * (3 - 2 * part);
                    at = [from[0] + (x - from[0]) * soft, from[1] + (y - from[1]) * soft];
                    await mouse('mouseMoved', { button: names[Math.log2(held)] ?? 'none' });
                    await step();
                }
            },
            async down(button = 'left') { held |= 1 << names.indexOf(button); await mouse('mousePressed', { button, clickCount: 1 }); await step(3); },
            async up(button = 'left') { held &= ~(1 << names.indexOf(button)); await mouse('mouseReleased', { button, clickCount: 1 }); await step(3); },
            async click(x, y, seconds = 0.5, button = 'left') { await hands.move(x, y, seconds); await hands.wait(0.08); await hands.down(button); await hands.wait(0.06); await hands.up(button); },
            async drag(from, to, seconds = 0.8, button = 'left') { await hands.move(...from); await hands.wait(0.08); await hands.down(button); await hands.move(...to, seconds); await hands.wait(0.08); await hands.up(button); },
            async wheel(notches, seconds = 0.12) {
                for (let i = 0; i < Math.abs(notches); i++) { await page('Input.dispatchMouseEvent', { type: 'mouseWheel', x: at[0], y: at[1], deltaX: 0, deltaY: -100 * Math.sign(notches), modifiers }); await hands.wait(seconds); }
            },
            /** "Q" or "Cmd+D": the first ones are held meanwhile. */
            async key(keys, after = 0.28) {
                const codes = keys.split('+').map(codeOf);
                for (const code of codes) { await press(code, true); await step(2); }
                await hands.wait(0.11);
                for (const code of codes.reverse()) await press(code, false);
                await hands.wait(after);
            },
            hold: key => press(codeOf(key), true),
            release: key => press(codeOf(key), false),
            /** One after the other, as they are typed. */
            async type(text, between = 0.09) { for (const sign of text) await hands.key(sign, between); },
            /** A picture of its own, for trying a shot out. */
            async look(name) { if (!isTrial) return; await look(`(async () => { for (let i = 0; i < ${shot.rounds ?? 1}; i++) await film.step(false); })()`); writeFileSync(join(folder, `${shot.name}-${name}.png`), await picture()); }
        };
        const began = Date.now();
        await shot.play(hands);
        if (ffmpeg) {
            ffmpeg.stdin.end();
            const code = await new Promise(done => ffmpeg.on('close', done));
            if (code !== 0) throw new Error(`ffmpeg: ${Buffer.concat(errors)}`);
        }
        console.log(`${shot.name}: ${count} pictures, ${(count / rate).toFixed(1)} s of film, made in ${((Date.now() - began) / 1000).toFixed(0)} s`);
        await send('Target.closeTarget', { targetId });
        await send('Target.disposeBrowserContext', { browserContextId });
    }
} finally {
    chrome.kill();
    await new Promise(done => setTimeout(done, 500));
    rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
process.exit(failed ? 1 : 0);

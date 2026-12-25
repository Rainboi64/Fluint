// Looks at a page with a Chrome of its own, without a window and with a profile that is thrown away.
//
//   node --experimental-websocket browser/look.mjs http://127.0.0.1:47400 [options]
//     --picture file.png     a picture of the page at the end
//     --film folder          a picture of every frame that the page shows meanwhile
//     --seconds 5            how long to look once the first picture is there, or --until text appeared in the console
//     --until text           until the console says this
//     --size 960x540         the size of the page
//     --eval expression      prints what this is in the page at the end
//
// CHROME names another browser of that kind. It ends with 1 when the page had an error.

import { spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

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
        await new Promise(done => setTimeout(done, Number(option('seconds', 5)) * 1000));
        await page('Page.stopScreencast');
        // For ffmpeg: how long each of them was to be seen.
        writeFileSync(join(film, 'frames.txt'), times.map((time, i) => `file '${String(i).padStart(4, '0')}.png'\nduration ${((times[i + 1] ?? time + 0.03) - time).toFixed(4)}`).join('\n'));
        console.log(`[look] ${times.length} pictures in ${(times.at(-1) - times[0]).toFixed(1)} s`);
    } else if (!failed) {
        await new Promise(done => setTimeout(done, Number(option('seconds', 1)) * 1000));
    }

    if (option('eval')) {
        const { result, exceptionDetails } = await page('Runtime.evaluate', { expression: option('eval'), awaitPromise: true, returnByValue: true });
        console.log(`[look] ${JSON.stringify(result.value) ?? exceptionDetails?.text}`);
    }

    if (option('picture')) {
        const { data } = await page('Page.captureScreenshot', { format: 'png' });
        writeFileSync(option('picture'), Buffer.from(data, 'base64'));
    }

    socket.close();
} finally {
    const gone = new Promise(done => chrome.on('exit', done));
    chrome.kill();
    await gone;
    // Its helpers write a moment longer.
    await new Promise(done => setTimeout(done, 300));
    rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
}

process.exit(failed ? 1 : 0);

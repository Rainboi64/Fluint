import { dotnet } from './_framework/dotnet.js';
import { beginWith, pageStore } from './store.js';
import { frameNow, pageWindow, pressKey, typeText } from './window.js';

const part = id => document.getElementById(id);
const options = new URLSearchParams(location.search);
const canvas = part('canvas'), note = part('note');

// ---------------------------------------------------------------------------------------------------------------------
// What the person wants: Fluint asks for it once per frame
// ---------------------------------------------------------------------------------------------------------------------

let wishes = [], samples = [];
const files = [];
const wish = text => { wishes.push(text); };

// A file from the samples, from the computer of the person or dropped here. Only the bytes go on, to Fluint in this page.
async function open(name, bytes, kind = 'file') {
    note.textContent = name === 'kept.zip' ? 'Opening what you had here…' : `Opening ${name}…`;
    note.hidden = false;
    // The page shows the line only when nothing else runs, and to open a level can take a while.
    await new Promise(done => requestAnimationFrame(() => setTimeout(done)));
    files.push(bytes);
    wish(`${kind}:${name}`);
}

const problem = text => { note.hidden = true; pageCalls.say(text, true); };

async function openSample(name) {
    try {
        const answer = await fetch(`samples/${name}.zip`);
        if (!answer.ok) throw new Error(`There is no sample "${name}".`);
        await open(`${name}.zip`, new Uint8Array(await answer.arrayBuffer()), 'sample');
    } catch (error) {
        problem(error.message);
    }
}

async function openFile(file) {
    if (!file) return;
    if (file.size > 256 * 1024 * 1024) {
        problem(`"${file.name}" has ${Math.round(file.size / 1024 / 1024)} MB. That is too much for a page.`);
        return;
    }
    try {
        await open(file.name, new Uint8Array(await file.arrayBuffer()));
    } catch {
        problem(`"${file.name}" cannot be read. If it is a folder, make a .zip file of it first.`);
    }
}

window.addEventListener('dragover', event => { event.preventDefault(); document.body.classList.add('dropping'); });
window.addEventListener('dragleave', event => { if (!event.relatedTarget) document.body.classList.remove('dropping'); });
window.addEventListener('drop', event => {
    event.preventDefault();
    document.body.classList.remove('dropping');
    openFile(event.dataTransfer.files[0]);
});

part('file').addEventListener('change', event => {
    openFile(event.target.files[0]);
    event.target.value = ''; // So that the same file can be chosen again.
    canvas.focus();
});

for (const button of part('pad').children) {
    const press = isDown => event => { event.preventDefault(); pressKey(button.dataset.key, isDown); };
    button.addEventListener('pointerdown', press(true));
    for (const name of ['pointerup', 'pointercancel', 'pointerleave']) button.addEventListener(name, press(false));
}
window.addEventListener('pointerdown', event => document.body.classList.toggle('touch', event.pointerType === 'touch'), true);

// ---------------------------------------------------------------------------------------------------------------------
// The projects that the browser keeps: see store.js
// ---------------------------------------------------------------------------------------------------------------------

const told = (text, bytes) => {
    if (bytes) files.push(bytes);
    wish(text);
    // Nobody sees the page, so no frame would come to hear it. A save that has just ended may have to be followed by another one.
    if (document.hidden && text.startsWith('saved:')) keepNow();
};

/** Saves before the page may be gone. */
function keepNow() {
    if (!window.fluintOpened) return;
    wish('keep');
    frameNow();
}
document.addEventListener('visibilitychange', () => { if (document.hidden) keepNow(); });
window.addEventListener('pagehide', keepNow);
window.addEventListener('beforeunload', keepNow);

/** A folder of the computer needs the leave of the person once more, and the browser only asks after a click. */
function askForLeave({ id, name }) {
    note.hidden = true;
    part('leave').hidden = false;
    part('leave-text').textContent = `The project "${name}" is a folder of this computer. The browser asks you again whether Fluint may use it.`;
    part('leave-yes').onclick = () => { part('leave').hidden = true; pageStore.read(id); canvas.focus(); };
    part('leave-no').onclick = () => { part('leave').hidden = true; pageStore.release(id); openSample(samples[0].name); canvas.focus(); };
}

// ---------------------------------------------------------------------------------------------------------------------
// What Fluint says
// ---------------------------------------------------------------------------------------------------------------------

let saidUntil = 0, elsewhere = '';
const pageCalls = {
    address: () => document.baseURI,
    option: name => options.get(name) ?? '',
    firstPicture: () => {
        note.hidden = true;
        window.fluintFirstPicture = performance.now();
        console.log(`Fluint: first picture after ${window.fluintFirstPicture.toFixed(0)} ms`);
    },
    takeWishes: () => {
        const taken = wishes;
        wishes = [];
        return taken;
    },
    takeFile: () => {
        // It is read before the next picture. After that it is either open or there is a question about it.
        if (window.fluintFirstPicture) requestAnimationFrame(() => { note.hidden = true; });
        return files.shift();
    },
    say: (text, isProblem) => {
        const said = part('said');
        said.textContent = text;
        said.classList.toggle('problem', isProblem);
        said.hidden = false;
        note.hidden = true;
        clearTimeout(saidUntil);
        saidUntil = setTimeout(() => { said.hidden = true; }, isProblem ? 12000 : 4000);
        console.log(`Fluint says: ${text}`);
    },
    opened: level => {
        part('said').hidden = note.hidden = true;
        if (elsewhere) pageCalls.say(`"${elsewhere}" is open in another window, and only one can change it. This is a sample.`, false);
        elsewhere = '';
        window.fluintOpened = (window.fluintOpened ?? 0) + 1;
        console.log(`Fluint: opened ${level || 'a sample'} after ${performance.now().toFixed(0)} ms`);
    },
    // A browser can be told to keep nothing, or its room can be full. Then Fluint begins afresh the next time.
    recall: name => { try { return localStorage.getItem(`fluint.${name}`) ?? ''; } catch { return ''; } },
    keep: (name, text) => { try { localStorage.setItem(`fluint.${name}`, text); } catch (error) { console.warn(`Fluint: "${name}" is not kept. ${error}`); } },
    isMac: () => /Mac|iPhone|iPad/.test(navigator.platform),
    types: isTyping => typeText(isTyping),
    walks: isWalking => document.body.classList.toggle('walks', isWalking),
    refused: () => { if (!window.fluintOpened) openSample(samples[0].name); },
    samples: () => samples.flatMap(sample => [sample.name, sample.title]),
    askForSample: name => { openSample(name); },
    askForFile: () => part('file').click(),
    give: (name, content) => {
        const link = document.createElement('a');
        link.href = URL.createObjectURL(new Blob([content]));
        link.download = name;
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 60000);
    },
    result: text => { window.fluintResult?.(text); }
};

// Nothing goes on after a mistake in the program, and a page that stands still says nothing by itself.
const stopped = () => {
    note.textContent = 'Fluint has stopped because of a mistake in it. Load the page again: what you did until a few seconds ago is still there.';
    note.hidden = false;
};
window.addEventListener('error', stopped);
window.addEventListener('unhandledrejection', stopped);

// For programs that try the page.
const ask = text => new Promise(done => {
    window.fluintResult = done;
    wish(text);
});
/** Lets the level run without pictures and gives how long it took and where everything is. */
window.fluintRun = seconds => ask(`run:${seconds}`);
/** Where everything that moves is now. */
window.fluintPlaces = () => ask('places');
/** The level as it would be in its file. */
window.fluintLevel = () => ask('level');

try {
    // The sample comes at the same time as the program.
    const listed = fetch('samples/samples.json').then(answer => answer.json());
    const first = options.get('open');
    const before = await beginWith(told);
    elsewhere = first ? '' : before.elsewhere ?? '';
    if (first && before.id) pageStore.release(before.id);
    if (!first && before.old) open('kept.zip', before.old);
    else if (!first && before.id && !before.isAsking) { note.textContent = 'Opening what you had here…'; pageStore.read(before.id); }
    listed.then(all => {
        samples = all;
        if (!first && before.isAsking) askForLeave(before);
        else if (first || !(before.id || before.old)) openSample(first ?? samples[0].name);
    }, () => problem('The samples cannot be loaded.'));
    const runtime = await dotnet.withApplicationArguments(...options.getAll('arg')).create();
    runtime.setModuleImports('fluint.window', pageWindow);
    runtime.setModuleImports('fluint.page', pageCalls);
    runtime.setModuleImports('fluint.store', pageStore);
    await runtime.runMain();
} catch (error) {
    note.textContent = `Fluint cannot begin here. It needs a browser with WebAssembly and WebGL 2.\n${error}`;
    note.hidden = false;
    throw error;
}

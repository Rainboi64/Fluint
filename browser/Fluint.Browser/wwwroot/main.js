import { dotnet } from './_framework/dotnet.js';
import { beginWith, pageStore } from './store.js';
import { frameNow, pageWindow, pressKey, typeText } from './window.js';

const part = id => document.getElementById(id);
const options = new URLSearchParams(location.search);
const canvas = part('canvas'), note = part('note');

// ---------------------------------------------------------------------------------------------------------------------
// What the person wants: Fluint asks for it once per frame
// ---------------------------------------------------------------------------------------------------------------------

let wishes = [], samples = [], listed, program;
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

// The project is called like the card of the sample, and not like its file.
async function openSample(name) {
    try {
        const answer = await fetch(`samples/${name}.zip`);
        if (!answer.ok) throw new Error(`There is no sample "${name}".`);
        const content = new Uint8Array(await answer.arrayBuffer());
        await listed;
        await open(`${samples.find(sample => sample.name === name)?.title ?? name}.zip`, content, 'sample');
    } catch (error) {
        problem(error.message);
        wish('nothing:');
    }
}

/** The pixels of the picture of a sample. Not before there is something to see: that must not wait for it. */
async function showSample(name) {
    await isSeen;
    const answer = await fetch(`samples/${name}.jpg`);
    if (!answer.ok) throw answer.status;
    const image = await createImageBitmap(await answer.blob());
    const canvas = new OffscreenCanvas(image.width, image.height).getContext('2d');
    canvas.drawImage(image, 0, 0);
    files.push(new Uint8Array(canvas.getImageData(0, 0, image.width, image.height).data.buffer));
    wish(`samplepicture:${name}:${image.width}:${image.height}`);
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
    if (!window.fluintFirstPicture) return;
    wish('keep');
    frameNow();
}
document.addEventListener('visibilitychange', () => { if (document.hidden) keepNow(); });
window.addEventListener('pagehide', keepNow);
window.addEventListener('beforeunload', keepNow);

// ---------------------------------------------------------------------------------------------------------------------
// What Fluint says
// ---------------------------------------------------------------------------------------------------------------------

let saidUntil = 0, seen;
const isSeen = new Promise(done => { seen = done; });
const pageCalls = {
    programFiles: () => { const taken = program; program = undefined; return taken; },
    option: name => options.get(name) ?? '',
    firstPicture: () => {
        note.hidden = true;
        window.fluintFirstPicture = performance.now();
        seen();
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
        window.fluintOpened = (window.fluintOpened ?? 0) + 1;
        console.log(`Fluint: opened ${level || 'a sample'} after ${performance.now().toFixed(0)} ms`);
    },
    // A browser can be told to keep nothing, or its room can be full. Then Fluint begins afresh the next time.
    recall: name => { try { return localStorage.getItem(`fluint.${name}`) ?? ''; } catch { return ''; } },
    keep: (name, text) => { try { localStorage.setItem(`fluint.${name}`, text); } catch (error) { console.warn(`Fluint: "${name}" is not kept. ${error}`); } },
    isMac: () => /Mac|iPhone|iPad/.test(navigator.platform),
    types: isTyping => typeText(isTyping),
    walks: isWalking => document.body.classList.toggle('walks', isWalking),
    samples: () => samples.flatMap(sample => [sample.name, sample.title, `${sample.place ?? ''}`]),
    askForSamplePicture: name => { showSample(name).catch(error => console.warn(`Fluint: no picture of the sample "${name}". ${error}`)); },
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
/** The level as it would be in its file. */
window.fluintLevel = () => ask('level');

// How much of Fluint is here, in bytes: one of its files is larger than all others together. load.json says how much there is, unpacked and as it is sent.
// Only as long as nothing more important is said.
let here = 0, shown = -1;
const size = fetch('load.json').then(answer => answer.json()).catch(() => undefined);
async function counted(asked) {
    const answer = await asked, all = await size;
    if (!all || !answer.ok || !answer.body) return answer;
    const count = new TransformStream({
        transform(piece, onwards) {
            here += piece.byteLength;
            const part = Math.min(Math.floor(100 * here / all.bytes), 100);
            if (part > shown && note.textContent.startsWith('Loading')) {
                shown = part;
                note.textContent = `Loading… ${part} % of ${Math.ceil(all.sent / 1e6)} MB`;
            }
            onwards.enqueue(piece);
        }
    });
    return new Response(answer.body.pipeThrough(count), { status: answer.status, headers: answer.headers });
}
// The scripts of .NET load themselves. Of the others the browser is not asked to compare the content with what was built, as .NET would: it then gives nothing
// away before a file is whole. Their names change with their content, so an old one is never taken for a new one.
const load = (type, name, address) => type === 'dotnetjs' ? address : counted(fetch(address, { credentials: 'same-origin' }));

try {
    // Without a name in the address the person is asked, and nothing is read before they have said what they want.
    listed = fetch('samples/samples.json').then(answer => answer.json()).then(all => { samples = all; }).catch(() => problem('The samples cannot be loaded.'));
    // Beside the program and not after it.
    const programFiles = counted(fetch('files.zip')).then(async answer => {
        if (!answer.ok) throw new Error('A part of Fluint is missing.');
        return new Uint8Array(await answer.arrayBuffer());
    });
    programFiles.catch(() => { }); // It is heard below.
    const first = options.get('open');
    const old = await beginWith(told);
    if (first) openSample(first);
    else if (old) open('kept.zip', old);
    const runtime = await dotnet.withApplicationArguments(...options.getAll('arg')).withResourceLoader(load).create();
    runtime.setModuleImports('fluint.window', pageWindow);
    runtime.setModuleImports('fluint.page', pageCalls);
    runtime.setModuleImports('fluint.store', pageStore);
    program = await programFiles;
    await runtime.runMain();
} catch (error) {
    note.textContent = `Fluint cannot begin here. It needs a browser with WebAssembly and WebGL 2.\n${error}`;
    note.hidden = false;
    throw error;
}

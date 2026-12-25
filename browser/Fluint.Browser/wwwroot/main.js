import { dotnet } from './_framework/dotnet.js';
import { pageWindow, pressKey, typeText } from './window.js';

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
async function open(name, bytes) {
    note.textContent = name === 'kept.zip' ? 'Opening what you had here…' : `Opening ${name}…`;
    note.hidden = false;
    // The page shows the line only when nothing else runs, and to open a level can take a while.
    await new Promise(done => requestAnimationFrame(() => setTimeout(done)));
    files.push(bytes);
    wish(`file:${name}`);
}

const problem = text => { note.hidden = true; pageCalls.say(text, true); };

async function openSample(name) {
    try {
        const answer = await fetch(`samples/${name}.zip`);
        if (!answer.ok) throw new Error(`There is no sample "${name}".`);
        await open(`${name}.zip`, new Uint8Array(await answer.arrayBuffer()));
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
// What somebody was doing, for the next time: a small database of the browser, with one entry
// ---------------------------------------------------------------------------------------------------------------------

const finished = request => new Promise((done, failed) => {
    request.onsuccess = () => done(request.result);
    request.onerror = () => failed(request.error);
});
async function store(mode, act) {
    const asked = indexedDB.open('fluint', 1);
    asked.onupgradeneeded = () => asked.result.createObjectStore('projects');
    const database = await finished(asked);
    try {
        return await finished(act(database.transaction('projects', mode).objectStore('projects')));
    } finally {
        database.close();
    }
}
async function keepProject(content) {
    try {
        await store('readwrite', projects => projects.put(content, 'open'));
        window.fluintKept = (window.fluintKept ?? 0) + 1;
    } catch (error) {
        console.warn(`Fluint: this browser does not keep the project. ${error}`);
    }
}
const keptProject = () => store('readonly', projects => projects.get('open')).catch(() => undefined);

// ---------------------------------------------------------------------------------------------------------------------
// What Fluint says
// ---------------------------------------------------------------------------------------------------------------------

let saidUntil = 0;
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
    keepProject: content => { keepProject(content); },
    result: text => { window.fluintResult?.(text); }
};

// Nothing goes on after a mistake in the program, and a page that stands still says nothing by itself.
const stopped = () => {
    if (!window.fluintFirstPicture) return;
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
    const kept = first ? undefined : await keptProject();
    if (kept) open('kept.zip', kept);
    listed.then(all => {
        samples = all;
        if (!kept) openSample(first ?? samples[0].name);
    }, () => problem('The samples cannot be loaded.'));
    const runtime = await dotnet.withApplicationArguments(...options.getAll('arg')).create();
    runtime.setModuleImports('fluint.window', pageWindow);
    runtime.setModuleImports('fluint.page', pageCalls);
    await runtime.runMain();
} catch (error) {
    note.textContent = `Fluint cannot begin here. It needs a browser with WebAssembly and WebGL 2.\n${error}`;
    note.hidden = false;
    throw error;
}

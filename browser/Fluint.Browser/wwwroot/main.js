import { dotnet } from './_framework/dotnet.js';
import { pageWindow, pressKey } from './window.js';

const part = id => document.getElementById(id);
const options = new URLSearchParams(location.search);
const canvas = part('canvas'), note = part('note');

// ---------------------------------------------------------------------------------------------------------------------
// What the person wants: Fluint asks for it once per frame
// ---------------------------------------------------------------------------------------------------------------------

let wishes = [];
const files = [];
const wish = text => { wishes.push(text); };

for (const id of ['play', 'pause', 'stop', 'walk', 'fly', 'leave', 'all']) {
    part(id).addEventListener('click', () => {
        wish(id);
        canvas.focus(); // Or Space would press the button again.
    });
}

// A file from the samples, from the computer of the person or dropped here. Only the bytes go on, to Fluint in this page.
async function open(name, bytes) {
    note.textContent = `Opening ${name}…`;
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
    part('samples').value = '';
    try {
        await open(file.name, new Uint8Array(await file.arrayBuffer()));
    } catch {
        problem(`"${file.name}" cannot be read. If it is a folder, make a .zip file of it first.`);
    }
}

part('samples').addEventListener('change', event => { openSample(event.target.value); canvas.focus(); });
part('levels').addEventListener('change', event => { wish(`level:${event.target.value}`); canvas.focus(); });
part('open').addEventListener('click', () => part('file').click());
part('file').addEventListener('change', event => {
    openFile(event.target.files[0]);
    event.target.value = ''; // So that the same file can be chosen again.
    canvas.focus();
});
window.addEventListener('dragover', event => { event.preventDefault(); document.body.classList.add('dropping'); });
window.addEventListener('dragleave', event => { if (!event.relatedTarget) document.body.classList.remove('dropping'); });
window.addEventListener('drop', event => {
    event.preventDefault();
    document.body.classList.remove('dropping');
    openFile(event.dataTransfer.files[0]);
});

for (const button of part('pad').children) {
    const press = isDown => event => { event.preventDefault(); pressKey(button.dataset.key, isDown); };
    button.addEventListener('pointerdown', press(true));
    for (const name of ['pointerup', 'pointercancel', 'pointerleave']) button.addEventListener(name, press(false));
}
window.addEventListener('pointerdown', event => document.body.classList.toggle('touch', event.pointerType === 'touch'), true);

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
    takeFile: () => files.shift(),
    label: (id, text, hint) => {
        part(id).textContent = text;
        part(id).title = hint;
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
    show: (state, time, walk, hand, hint) => {
        part('play').hidden = state === 'playing';
        part('pause').hidden = state !== 'playing';
        part('stop').hidden = part('time').hidden = state === 'stopped';
        part('time').textContent = time;
        part('walk').hidden = walk === 'foot';
        part('fly').hidden = walk === 'flying' || walk === '';
        part('leave').hidden = walk === '';
        part('all').hidden = part('open').hidden = false;
        document.body.classList.toggle('walks', walk !== '');
        document.body.dataset.hand = hand;
        part('hint').textContent = hint;
        part('hint').hidden = false;
        window.fluintState = { state, time, walk, hand, hint };
    },
    levels: (names, current) => {
        part('levels').replaceChildren(...names.map(name => new Option(name.replace(/^levels\//, '').replace(/\.level$/, ''), name)));
        part('levels').value = current;
        part('levels').hidden = names.length < 2;
        part('said').hidden = note.hidden = true;
        window.fluintOpened = (window.fluintOpened ?? 0) + 1;
        console.log(`Fluint: opened ${current || 'a sample'} after ${performance.now().toFixed(0)} ms`);
    },
    result: text => { window.fluintResult?.(text); }
};

// For programs that try the page.
const ask = text => new Promise(done => {
    window.fluintResult = done;
    wish(text);
});
/** Lets the level run without pictures and gives how long it took and where everything is. */
window.fluintRun = seconds => ask(`run:${seconds}`);
/** Where everything that moves is now. */
window.fluintPlaces = () => ask('places');

try {
    // The sample comes at the same time as the program.
    const listed = fetch('samples/samples.json').then(answer => answer.json());
    const first = options.get('open');
    listed.then(samples => {
        part('samples').replaceChildren(new Option('', ''), ...samples.map(sample => new Option(sample.title, sample.name)));
        const name = first ?? samples[0].name;
        part('samples').value = name;
        return openSample(name);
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

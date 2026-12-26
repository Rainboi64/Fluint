// The projects that this browser keeps: a database of its own, and folders of the computer that somebody has opened.
//
// Fluint begins something here and gets the answer as a wish, once per frame. A save is one transaction, so after a crash or a closed tab there is either all
// of it or what was there before. Nothing leaves the browser.

const Kept = '.kept/';                 // What begins so is no file of the project, but what was open.
const Most = 512 * 1024 * 1024;        // More does not fit into the memory of a page.
const Look = 2000;                     // How often a folder is looked at for what other programs have changed, in milliseconds.
const PictureWidth = 320, PictureHeight = 200;

let tell = () => { };                  // tell(wish, bytes)
let database;                          // A promise, or null when this browser keeps nothing.
const held = new Map();                // What lets go of a project that is open here, by its id.
const folders = new Map();             // The folders that are open here: { handle, known: path → [length, changed] }.
const others = 'BroadcastChannel' in self ? new BroadcastChannel('fluint.projects') : null;

const finished = request => new Promise((done, failed) => {
    request.onsuccess = () => done(request.result);
    request.onerror = () => failed(request.error);
});
const settled = transaction => new Promise((done, failed) => {
    transaction.oncomplete = () => done();
    transaction.onabort = transaction.onerror = () => failed(transaction.error ?? new DOMException('It was stopped.', 'AbortError'));
});
const all = id => IDBKeyRange.bound([id], [id, []]);   // Of the files of one project: an array is after every text.
const begin = async (stores, mode = 'readonly') => (await database).transaction(stores, mode, { durability: 'strict' });

function open() {
    return new Promise((done, failed) => {
        const asked = indexedDB.open('fluint', 2);
        asked.onupgradeneeded = ({ oldVersion }) => {
            const made = asked.result;
            if (oldVersion < 1) made.createObjectStore('projects'); // What the first version of the page had: one archive, under "open".
            made.createObjectStore('list', { keyPath: 'id' });
            for (const name of ['files', 'pictures', 'handles']) made.createObjectStore(name);
        };
        asked.onsuccess = () => {
            asked.result.onversionchange = () => asked.result.close();
            done(asked.result);
        };
        asked.onerror = () => failed(asked.error);
        asked.onblocked = () => failed(new Error('An older window of Fluint is open. Close it and load this page again.'));
    });
}

// On the way from one project to another both are held, and only then it is not clear yet which one it will be.
const remember = () => {
    if (held.size !== 1) return;
    const [id] = held.keys();
    try { sessionStorage.setItem('fluint.project', id); localStorage.setItem('fluint.project', id); } catch { /* Then it begins with the newest one. */ }
};

// ---------------------------------------------------------------------------------------------------------------------
// Only one window changes a project
// ---------------------------------------------------------------------------------------------------------------------

const lock = id => `fluint.project.${id}`;

/** Holds it until "release", or says no. A page that was just loaded again waits a moment for the one before. */
async function hold(id, patience = 700) {
    if (held.has(id)) return true;
    if (!navigator.locks) {
        held.set(id, () => { }); // The version still says when somebody else has saved.
        return true;
    }
    const end = AbortSignal.timeout(patience);
    return new Promise(done => {
        const gone = navigator.locks.request(lock(id), { signal: end }, () => new Promise(release => {
            held.set(id, () => { release(); return gone; });
            done(true);
        }));
        gone.catch(() => done(false));
    });
}
async function release(id) {
    const letGo = held.get(id);
    held.delete(id);
    folders.delete(id);
    await letGo?.();
    remember();
    changed();
}
async function elsewhere() {
    const locks = await navigator.locks?.query().catch(() => null);
    return new Set((locks?.held ?? []).map(one => one.name).filter(name => name.startsWith(lock(''))).map(name => name.slice(lock('').length)).filter(id => !held.has(id)));
}

// ---------------------------------------------------------------------------------------------------------------------
// The list
// ---------------------------------------------------------------------------------------------------------------------

async function list() {
    if (!database) return tell(`shelf:${JSON.stringify({ projects: [], room: null, keepsNothing: true })}`);
    const [projects, open, estimate, isSafe] = await Promise.all([
        begin('list').then(on => finished(on.objectStore('list').getAll())), elsewhere(),
        navigator.storage?.estimate?.().catch(() => null), navigator.storage?.persisted?.().catch(() => false)
    ]);
    tell(`shelf:${JSON.stringify({
        projects: projects.map(({ id, name, changed, size, isFolder }) => ({ id, name, changed, size, isFolder, isElsewhere: open.has(id) })),
        room: estimate?.quota ? { used: estimate.usage, limit: estimate.quota, isSafe: isSafe === true } : null
    })}`);
}
const quietly = act => act().catch(error => console.warn(`Fluint: ${error}`));
function changed() {
    quietly(list);
    others?.postMessage('list');
}
others?.addEventListener('message', () => setTimeout(() => quietly(list), 200)); // A window that closes needs a moment to be gone.
window.addEventListener('focus', () => { if (database) quietly(list); });
// The browser lets go of the project itself when the page is gone, and not before the last save.
window.addEventListener('pagehide', () => others?.postMessage('list'));

// ---------------------------------------------------------------------------------------------------------------------
// Reading
// ---------------------------------------------------------------------------------------------------------------------

const together = contents => {
    const bytes = new Uint8Array(contents.reduce((sum, one) => sum + one.byteLength, 0));
    let at = 0;
    for (const one of contents) {
        bytes.set(one, at);
        at += one.byteLength;
    }
    return bytes;
};

async function stored(id) {
    const files = (await begin('files')).objectStore('files');
    const [keys, values] = await Promise.all([finished(files.getAllKeys(all(id))), finished(files.getAll(all(id)))]);
    return keys.map(([, path], i) => ({ path, changed: values[i].changed, bytes: values[i].bytes }));
}

async function read(id) {
    const on = await begin(['list', 'handles']);
    const [entry, handle] = await Promise.all([finished(on.objectStore('list').get(id)), finished(on.objectStore('handles').get(id))]);
    const answer = (more, files = []) => tell(`project:${JSON.stringify({
        id, name: entry?.name ?? '', version: entry?.version ?? 0, isFolder: !!entry?.isFolder, files: files.map(({ path, changed, bytes }) => ({ path, changed, length: bytes.byteLength })), ...more
    })}`, together(files.map(file => file.bytes)));
    if (!entry) return answer({ problem: 'gone' });
    if (!await hold(id)) return answer({ problem: 'elsewhere' });
    try {
        const files = await stored(id);
        if (handle) {
            if (!await mayWrite(handle)) throw 'denied';
            const folder = { handle, known: new Map() };
            files.push(...await everything(folder));
            folders.set(id, folder);
        }
        remember();
        answer({}, files);
        changed();
    } catch (error) {
        await release(id);
        answer({ problem: typeof error === 'string' ? error : `${error?.name === 'NotFoundError' ? 'The folder is not there any more.' : error}` });
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// Writing
// ---------------------------------------------------------------------------------------------------------------------

let wasAsked = false;
async function save(what, content) {
    let at = 0;
    const files = what.files.map(file => ({ ...file, bytes: content.slice(at, at += file.length) }));
    const folder = folders.get(what.id);
    if (folder) {
        if (await look(what.id)) return 'again';
        if (!await mayWrite(folder.handle)) return 'denied';
        for (const file of files.filter(file => !file.path.startsWith(Kept))) await writeInto(folder, file);
        for (const path of what.deleted.filter(path => !path.startsWith(Kept))) await deleteIn(folder, path);
    }
    const on = await begin(['list', 'files', 'projects'], 'readwrite');
    const done = settled(on);
    done.catch(() => { }); // It is waited for below.
    const [entries, stores] = [on.objectStore('list'), on.objectStore('files')];
    const before = await finished(entries.get(what.id));
    if (what.isNew ? before : before?.version !== what.version) {
        on.abort();
        return 'conflict';
    }
    let size = before?.size ?? 0;
    const mine = path => !folder || path.startsWith(Kept);
    for (const path of what.deleted.filter(mine)) {
        size -= (await finished(stores.get([what.id, path])))?.bytes.byteLength ?? 0;
        stores.delete([what.id, path]);
    }
    for (const { path, changed, bytes } of files.filter(file => mine(file.path))) {
        size += bytes.byteLength - (what.isNew ? 0 : (await finished(stores.get([what.id, path])))?.bytes.byteLength ?? 0);
        stores.put({ changed, bytes }, [what.id, path]);
    }
    if (folder) size = [...folder.known.values()].reduce((sum, [length]) => sum + length, 0);
    entries.put({ id: what.id, name: before?.name ?? what.name, version: what.version + 1, size, changed: Date.now(), isFolder: what.isFolder });
    if (what.isNew) on.objectStore('projects').delete('open'); // Now it is a project like the others.
    on.commit?.(); // The page may be about to close.
    await done;
    if (what.isNew) await hold(what.id);
    remember();
    if (!wasAsked) {
        // The browser decides about it, and may ask the person. It is time when there is something to lose.
        wasAsked = true;
        navigator.storage?.persist?.().then(() => list()).catch(() => { });
    }
    window.fluintKept = (window.fluintKept ?? 0) + 1;
    return 'ok';
}

async function change(id, stores, act) {
    const on = await begin(['list', ...stores], 'readwrite');
    const done = settled(on);
    await act(on, on.objectStore('list'), await finished(on.objectStore('list').get(id)));
    await done;
    changed();
}
const rename = (id, name) => change(id, [], (_, entries, entry) => { if (entry) entries.put({ ...entry, name }); });
async function copy(id, name) {
    // Of a folder it is a project in the browser, with what is in the folder now.
    const handle = await finished((await begin('handles')).objectStore('handles').get(id));
    const extra = handle && await mayWrite(handle) ? await everything({ handle, known: new Map() }) : [];
    await change(id, ['files', 'pictures'], async (on, entries, entry) => {
        if (!entry) return;
        const twin = newId(), files = on.objectStore('files');
        const [keys, values, picture] = await Promise.all([finished(files.getAllKeys(all(id))), finished(files.getAll(all(id))), finished(on.objectStore('pictures').get(id))]);
        keys.forEach(([, path], i) => files.put(values[i], [twin, path]));
        extra.forEach(({ path, changed, bytes }) => files.put({ changed, bytes }, [twin, path]));
        if (picture) on.objectStore('pictures').put(picture, twin);
        entries.put({ ...entry, id: twin, name, changed: Date.now(), isFolder: false });
    });
}
async function remove(id) {
    if (!await hold(id)) return changed(); // Somebody has opened it in this moment.
    await change(id, ['files', 'pictures', 'handles'], (on, entries) => {
        entries.delete(id);
        on.objectStore('files').delete(all(id));
        on.objectStore('pictures').delete(id);
        on.objectStore('handles').delete(id);
    });
    await release(id);
}
const newId = () => [...crypto.getRandomValues(new Uint8Array(16))].map(value => value.toString(16).padStart(2, '0')).join('');

// ---------------------------------------------------------------------------------------------------------------------
// Folders of the computer
// ---------------------------------------------------------------------------------------------------------------------

async function mayWrite(handle) {
    const how = { mode: 'readwrite' };
    if (!handle.queryPermission || await handle.queryPermission(how) === 'granted') return true;
    // The browser only asks when the person has just done something.
    return await handle.requestPermission(how).catch(() => 'denied') === 'granted';
}
// Names with a dot are none of Fluint's business, such as .git. Its own trash is.
const isPart = name => !name.startsWith('.') || name === '.trash';
async function* walk(folder, path = '') {
    for await (const [name, handle] of folder.entries()) {
        if (!isPart(name)) continue;
        if (handle.kind === 'directory') yield* walk(handle, `${path}${name}/`);
        else yield [`${path}${name}`, handle];
    }
}
async function everything(folder) {
    const files = [];
    let size = 0;
    for await (const [path, handle] of walk(folder.handle)) {
        const file = await handle.getFile();
        if ((size += file.size) > Most) throw 'big';
        folder.known.set(path, [file.size, file.lastModified]);
        files.push({ path, changed: file.lastModified, bytes: new Uint8Array(await file.arrayBuffer()) });
    }
    return files;
}
async function folderOf(folder, path, create) {
    let at = folder.handle;
    for (const name of path.split('/').slice(0, -1)) at = await at.getDirectoryHandle(name, { create });
    return [at, path.split('/').at(-1)];
}
async function writeInto(folder, { path, bytes }) {
    const [parent, name] = await folderOf(folder, path, true);
    const handle = await parent.getFileHandle(name, { create: true });
    const writer = await handle.createWritable(); // Takes the place of the file only when it is closed.
    await writer.write(bytes);
    await writer.close();
    const file = await handle.getFile();
    folder.known.set(path, [file.size, file.lastModified]);
}
async function deleteIn(folder, path) {
    try {
        const [parent, name] = await folderOf(folder, path, false);
        await parent.removeEntry(name);
    } catch (error) {
        if (error.name !== 'NotFoundError') throw error;
    }
    folder.known.delete(path);
}

/** Tells Fluint what other programs have changed. True when there was something. */
async function look(id) {
    const folder = folders.get(id), files = [], seen = new Set();
    if (!folder) return false;
    for await (const [path, handle] of walk(folder.handle)) {
        seen.add(path);
        const file = await handle.getFile(), known = folder.known.get(path);
        if (known?.[0] === file.size && known[1] === file.lastModified) continue;
        files.push({ path, changed: file.lastModified, bytes: new Uint8Array(await file.arrayBuffer()) });
        folder.known.set(path, [file.size, file.lastModified]);
    }
    const deleted = [...folder.known.keys()].filter(path => !seen.has(path));
    for (const path of deleted) folder.known.delete(path);
    if (files.length + deleted.length === 0) return false;
    tell(`outside:${JSON.stringify({ id, deleted, files: files.map(({ path, changed, bytes }) => ({ path, changed, length: bytes.byteLength })) })}`, together(files.map(file => file.bytes)));
    return true;
}

async function chooseFolder() {
    let handle;
    try {
        handle = await window.showDirectoryPicker({ id: 'fluint', mode: 'readwrite' });
    } catch (error) {
        if (error.name === 'AbortError') return; // They chose none.
        throw error;
    }
    const on = await begin(['handles', 'list']);
    const [ids, handles, entries] = await Promise.all([finished(on.objectStore('handles').getAllKeys()), finished(on.objectStore('handles').getAll()), finished(on.objectStore('list').getAll())]);
    for (let i = 0; i < ids.length; i++) if (await handles[i].isSameEntry(handle)) return read(ids[i]);
    const names = new Set(entries.map(entry => entry.name.toLowerCase())), id = newId();
    let name = handle.name || 'folder';
    for (let i = 2; names.has(name.toLowerCase()); i++) name = `${handle.name} ${i}`;
    const writing = await begin(['handles', 'list'], 'readwrite');
    writing.objectStore('handles').put(handle, id);
    writing.objectStore('list').put({ id, name, version: 0, size: 0, changed: Date.now(), isFolder: true });
    await settled(writing);
    await read(id);
}

// ---------------------------------------------------------------------------------------------------------------------
// Pictures
// ---------------------------------------------------------------------------------------------------------------------

function takePicture(id, x, y, width, height) {
    // What was drawn is there until the browser shows it. This runs after Fluint in the next frame, and before that.
    requestAnimationFrame(() => quietly(async () => {
        const canvas = document.getElementById('canvas'), scale = canvas.width / canvas.clientWidth;
        const part = Math.min(width / PictureWidth, height / PictureHeight);
        const [w, h] = [PictureWidth * part, PictureHeight * part];
        const small = new OffscreenCanvas(PictureWidth, PictureHeight);
        small.getContext('2d').drawImage(canvas, (x + (width - w) / 2) * scale, (y + (height - h) / 2) * scale, w * scale, h * scale, 0, 0, PictureWidth, PictureHeight);
        const picture = await small.convertToBlob({ type: 'image/jpeg', quality: 0.8 });
        const on = await begin('pictures', 'readwrite');
        on.objectStore('pictures').put(picture, id);
        await settled(on);
        await showPicture(id);
    }));
}
async function showPicture(id) {
    const picture = database && await finished((await begin('pictures')).objectStore('pictures').get(id));
    if (!picture) return tell(`picture:${id}:0:0`, new Uint8Array(0));
    const image = await createImageBitmap(picture);
    const small = new OffscreenCanvas(image.width, image.height).getContext('2d');
    small.drawImage(image, 0, 0);
    tell(`picture:${id}:${image.width}:${image.height}`, new Uint8Array(small.getImageData(0, 0, image.width, image.height).data.buffer));
}

// ---------------------------------------------------------------------------------------------------------------------

// One after the other, because the next save follows on the version of the one before.
let last = Promise.resolve();
const inTurn = act => { last = last.then(act).catch(error => { console.warn(`Fluint: ${error}`); }); };

export const pageStore = {
    hasFolders: () => !!database && 'showDirectoryPicker' in window,
    read: id => inTurn(() => read(id)),
    release: id => inTurn(() => release(id)),
    save: (text, content) => inTurn(async () => {
        const what = JSON.parse(text);
        let result = 'none';
        try {
            result = database ? await save(what, content) : 'none';
        } catch (error) {
            console.warn(`Fluint: "${what.name}" is not kept. ${error}`);
            result = error?.name === 'QuotaExceededError' ? 'full' : error?.name === 'NotAllowedError' ? 'denied' : 'failed';
        }
        tell(`saved:${JSON.stringify({ id: what.id, result })}`);
        if (result === 'ok') changed(); else quietly(list);
    }),
    rename: (id, name) => inTurn(() => rename(id, name)),
    copy: (id, name) => inTurn(() => copy(id, name)),
    remove: id => inTurn(() => remove(id)),
    chooseFolder: () => { quietly(chooseFolder); }, // At once, or the browser does not see that somebody has just clicked.
    takePicture,
    showPicture: id => { quietly(() => showPicture(id)); }
};

/**
 * What to begin with: the project that was open here, then the one that was open last anywhere, then the newest one.
 * Gives { old } for what the first version of the page has kept, { id }, { id, handle, name } for a folder that the person has to allow again, or nothing.
 */
export async function beginWith(told) {
    tell = told;
    try {
        database = open();
        await database;
    } catch (error) {
        console.warn(`Fluint: this browser keeps no projects. ${error}`);
        database = null;
        quietly(list);
        return {};
    }
    setInterval(() => { for (const id of folders.keys()) inTurn(() => look(id)); }, Look);
    await list();
    const on = await begin(['list', 'projects', 'handles']);
    const old = await finished(on.objectStore('projects').get('open'));
    if (old) return { old };
    const entries = (await finished((await begin('list')).objectStore('list').getAll())).sort((a, b) => b.changed - a.changed);
    let wanted = [];
    try { wanted = [sessionStorage.getItem('fluint.project'), localStorage.getItem('fluint.project')]; } catch { /* Then the newest. */ }
    const entry = entries.find(one => one.id === wanted[0]) ?? entries.find(one => one.id === wanted[1]) ?? entries[0];
    if (!entry) return {};
    if (!await hold(entry.id)) return { elsewhere: entry.name };
    if (entry.isFolder) {
        const handle = await finished((await begin('handles')).objectStore('handles').get(entry.id));
        if (await handle?.queryPermission?.({ mode: 'readwrite' }) !== 'granted') return { id: entry.id, name: entry.name, isAsking: true };
    }
    return { id: entry.id };
}

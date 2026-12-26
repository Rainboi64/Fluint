// Tries a folder of the computer as a project, that another program changes meanwhile:
//
//   node --experimental-websocket browser/look.mjs "http://127.0.0.1:47400" --size 1600x900 --steps browser/folder.mjs
//
// A program cannot press the button of the browser that chooses a folder. So this is a folder that the page has for itself, which has the same functions.

const empty = '{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}\n';

export default async hands => {
    const { look, wait, until, frames } = hands;
    const sure = (isSo, what) => { if (!isSo) throw new Error(`Not so: ${what}`); };
    const level = () => look('fluintLevel()');
    const folder = `const at = async (path, create) => { let folder = await navigator.storage.getDirectory(); const parts = path.split('/');
        for (const part of parts.slice(0, -1)) folder = await folder.getDirectoryHandle(part, { create }); return folder.getFileHandle(parts.at(-1), { create }); };`;
    const read = path => look(`(async () => { ${folder} return await (await (await at(${JSON.stringify(path)}, false)).getFile()).text(); })()`);
    const write = (path, text) => look(`(async () => { ${folder} const to = await (await at(${JSON.stringify(path)}, true)).createWritable(); await to.write(${JSON.stringify(text)}); await to.close(); })()`);
    const isTrue = async (what, act, seconds = 15) => { for (const end = Date.now() + seconds * 1000; !await act(); await wait(100)) sure(Date.now() < end, what); console.log(`[try] ${what}`); };
    const opened = async act => { const before = await look('window.fluintOpened ?? 0'); await act(); await until(`(window.fluintOpened ?? 0) > ${before}`, 30); await frames(5); };
    const draw = (x, y) => hands.play(`key B; drag ${x} ${y} ${x + 160} ${y + 80}; key Enter; key Esc`, () => { });

    await until('window.fluintFirstPicture', 60);
    await hands.key('Escape');
    await write('work/levels/a.level', empty);
    await write('work/scripts/door.script', 'on click\r\n');
    await write('work/.git/config', 'x');
    await look("navigator.storage.getDirectory().then(root => root.getDirectoryHandle('work')).then(work => { window.showDirectoryPicker = async () => work; })");
    await hands.key('Meta+KeyK'); await frames(5); await hands.type('Projects'); await frames(10); await hands.key('Enter'); await frames(20);
    await opened(() => hands.play('click 1417 55', () => { }));
    sure(await level() === empty, 'the level of the folder is open');
    await draw(300, 250);
    const before = await level();
    await wait(2500);
    sure(await read('work/levels/a.level') === empty, 'nothing is written into the level before somebody saves it');
    await hands.key('Meta+KeyS');
    await isTrue('a saved level is in the folder', async () => await read('work/levels/a.level') === before);
    if (process.env.PICTURES) await hands.picture(`${process.env.PICTURES}/folder.png`);

    // An open level stays as it is, as on the desktop, and to save it over the other one is a question.
    await write('work/levels/a.level', `${empty}\n`);
    await wait(2500);
    await draw(100, 100);
    const drawn = await level();
    await hands.key('Meta+KeyS');
    await wait(2500);
    if (process.env.PICTURES) await hands.picture(`${process.env.PICTURES}/folder-question.png`);
    sure(await read('work/levels/a.level') === `${empty}\n`, 'what another program has written is not overwritten');
    console.log('[try] another program has changed the level');
    await hands.key('Escape');
    await wait(2000);
    await hands.again();
    await until('window.fluintFirstPicture', 60);
    await opened(() => hands.key('Enter'));
    sure(await level() === drawn && await read('work/levels/a.level') === `${empty}\n`, 'after coming back, what was not saved is still there and still not saved');
    sure(await read('work/.git/config') === 'x' && await read('work/scripts/door.script') === 'on click\r\n', 'nothing else was touched');
    console.log('[try] coming back');
    await hands.play('click 1303 195 right; wait 6; click 1343 291; wait 4; click 1259 167', () => { });
    if (process.env.PICTURES) await hands.picture(`${process.env.PICTURES}/folder-list.png`);
    await isTrue('taken out of the list', () => look("new Promise(done => { indexedDB.open('fluint').onsuccess = ({ target: { result } }) => { result.transaction('list').objectStore('list').count().onsuccess = ({ target }) => { result.close(); done(target.result === 0); }; }; })"));
    sure(await read('work/scripts/door.script') === 'on click\r\n', 'and the folder is as it was');
    console.log('[try] everything works');
};

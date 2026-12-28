// Before anything large is loaded: can this browser show Fluint, and is there a mouse? If not, the person is told, and decides.

const part = id => document.getElementById(id);

/** What Fluint needs and what is not here, or nothing. */
function missing() {
    const canDraw = 'WebAssembly' in self && document.createElement('canvas').getContext('webgl2');
    if (!canDraw) {
        return ['This browser cannot show Fluint', 'Fluint draws with WebGL 2, and this browser does not have it or has it switched off. A new Chrome, Edge, Firefox or Safari on a computer has it.'];
    }
    // Some phones claim to have a mouse. They are still small.
    const isPhone = matchMedia('(pointer: coarse)').matches && Math.min(screen.width, screen.height) < 600;
    if (isPhone || !matchMedia('(any-pointer: fine)').matches) {
        return ['Fluint needs a mouse and a keyboard', 'Open this page on a computer to build something. With fingers you can only look around in a level.'];
    }
}

const begin = () => { part('note').hidden = false; return import('./main.js'); };

const [title, text] = missing() ?? [];
if (!title) {
    begin();
} else {
    const before = part('before'), film = before.querySelector('video'), button = before.querySelector('button');
    before.querySelector('h1').textContent = title;
    before.querySelector('p').textContent = text;
    before.hidden = false;
    // How much it is, for somebody who pays for it.
    fetch('load.json').then(answer => answer.json()).then(({ sent }) => { button.textContent = `Try anyway (loads ${Math.ceil(sent / 1e6)} MB)`; }).catch(() => { });
    // The film belongs to the web site. Without the site around the page there is none.
    film.addEventListener('loadeddata', () => { film.hidden = false; if (!matchMedia('(prefers-reduced-motion: reduce)').matches) film.play().catch(() => { film.controls = true; }); else film.controls = true; });
    film.preload = 'auto';
    film.src = '../pictures/film-phone.mp4';
    button.addEventListener('click', () => { film.pause(); before.remove(); begin(); });
}

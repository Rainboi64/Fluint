// The page's half of Fluint.Windowing.Browser: the canvas as a window, the frames, and what mouse, keys and fingers do.

const canvas = document.getElementById('canvas');
let request = 0;

// How long each frame took, for whoever measures: window.fluintTimes = [] begins.
const times = { push: time => window.fluintTimes?.push(time) };

// The numbers of PageEvent and Key in C#.
const Move = 1, ButtonDown = 2, ButtonUp = 3, KeyDown = 4, KeyUp = 5, Wheel = 6, Slide = 7, Pinch = 8, LetGoOfAll = 9, Kind = 10;
const Escape = 256;
const keys = {
    Space: 32, Quote: 39, Comma: 44, Minus: 45, Period: 46, Slash: 47, Semicolon: 59, Equal: 61, BracketLeft: 91, Backslash: 92, BracketRight: 93, Backquote: 96, IntlBackslash: 96,
    Escape, Enter: 257, Tab: 258, Backspace: 259, Insert: 260, Delete: 261, ArrowRight: 262, ArrowLeft: 263, ArrowDown: 264, ArrowUp: 265, PageUp: 266, PageDown: 267, Home: 268, End: 269,
    ShiftLeft: 340, ControlLeft: 341, AltLeft: 342, MetaLeft: 343, ShiftRight: 344, ControlRight: 345, AltRight: 346, MetaRight: 347
};
for (let i = 0; i < 26; i++) keys[`Key${String.fromCharCode(65 + i)}`] = 65 + i;
for (let i = 0; i < 10; i++) keys[`Digit${i}`] = 48 + i;

let events = [];
const tell = (what, a = 0, b = 0, c = 0, d = 0) => { events.push(what, a, b, c, d); };

// ---------------------------------------------------------------------------------------------------------------------
// The mouse, and one finger, which is its left button
// ---------------------------------------------------------------------------------------------------------------------

const buttons = [0, 2, 1]; // The page counts the middle one before the right one.
const fingers = new Map();
let last = null, isHeldWanted = false, wasLocked = false;

const isLocked = () => document.pointerLockElement === canvas;
const place = event => {
    const box = canvas.getBoundingClientRect();
    return { x: event.clientX - box.left, y: event.clientY - box.top };
};

function moveTo(at, isJump = false) {
    tell(Move, at.x, at.y, isJump || !last ? 0 : at.x - last.x, isJump || !last ? 0 : at.y - last.y);
    last = at;
}

let isTouch = false;
function notice(event) {
    if (isTouch !== (event.pointerType === 'touch')) tell(Kind, (isTouch = !isTouch) ? 1 : 0);
}

canvas.addEventListener('pointerdown', event => {
    notice(event);
    canvas.focus();
    if (event.pointerType === 'touch') {
        event.preventDefault(); // Or the browser would also tell what a mouse would have done. For a mouse, it would keep quiet about its buttons.
        fingers.set(event.pointerId, place(event));
        canvas.setPointerCapture(event.pointerId);
        if (fingers.size === 1) {
            moveTo(place(event), true);
            tell(ButtonDown, 0);
        } else if (fingers.size === 2) {
            tell(ButtonUp, 0); // It was no drag with one finger.
            two = null;
        }
        return;
    }
    hold();
});
// Not the pointer events: of several buttons those only tell the first and the last.
canvas.addEventListener('mousedown', event => {
    event.preventDefault();
    if (!isLocked()) moveTo(place(event));
    tell(ButtonDown, buttons[event.button] ?? event.button);
});
window.addEventListener('mouseup', event => {
    tell(ButtonUp, buttons[event.button] ?? event.button);
});
window.addEventListener('pointermove', event => {
    notice(event);
    if (event.pointerType === 'touch') {
        if (!fingers.has(event.pointerId)) return;
        fingers.set(event.pointerId, place(event));
        if (fingers.size === 1) moveTo(place(event)); else if (fingers.size === 2) follow();
    } else if (isLocked()) {
        tell(Move, last?.x ?? 0, last?.y ?? 0, event.movementX, event.movementY);
    } else {
        moveTo(place(event));
    }
});
for (const name of ['pointerup', 'pointercancel']) {
    window.addEventListener(name, event => {
        if (event.pointerType !== 'touch' || !fingers.delete(event.pointerId)) return;
        two = null;
        if (fingers.size === 0) tell(ButtonUp, 0);
    });
}
canvas.addEventListener('contextmenu', event => event.preventDefault());

// Two fingers on the screen: what they do to a photo.
let two = null;
function follow() {
    const [a, b] = fingers.values();
    const now = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, far: Math.hypot(b.x - a.x, b.y - a.y), angle: Math.atan2(b.y - a.y, b.x - a.x) };
    if (two) {
        const turned = Math.atan2(Math.sin(two.angle - now.angle), Math.cos(two.angle - now.angle));
        tell(Slide, now.x - two.x, now.y - two.y);
        tell(Pinch, now.far / Math.max(two.far, 1) - 1, turned);
    } else {
        moveTo({ x: now.x, y: now.y }, true);
        tell(Slide, 0, 0, 1);
    }
    two = now;
}

// ---------------------------------------------------------------------------------------------------------------------
// The wheel, and two fingers on a touchpad, which a page also hears as a wheel
// ---------------------------------------------------------------------------------------------------------------------

let slidAt = -1000;
canvas.addEventListener('wheel', event => {
    event.preventDefault();
    const isNew = event.timeStamp - slidAt > 250 ? 1 : 0;
    if (event.ctrlKey && Math.abs(event.deltaY) < 50) { // How a browser tells that two fingers pinch.
        slidAt = event.timeStamp;
        tell(Pinch, -event.deltaY * 0.01, 0, isNew);
    } else if (event.deltaMode === 0 && (event.wheelDeltaY === -3 * event.deltaY && event.wheelDeltaX === -3 * event.deltaX) && event.wheelDeltaY % 120 !== 0) {
        slidAt = event.timeStamp;
        tell(Slide, -event.deltaX, -event.deltaY, isNew);
    } else {
        const notch = event.deltaMode === 0 ? 100 : 3;
        tell(Wheel, -event.deltaX / notch, -event.deltaY / notch);
    }
}, { passive: false });

// ---------------------------------------------------------------------------------------------------------------------
// Keys
// ---------------------------------------------------------------------------------------------------------------------

const isWriting = event => event.target.closest?.('input, select, textarea, button') != null;
window.addEventListener('keydown', event => {
    const key = keys[event.code];
    if (key === undefined || isWriting(event)) return;
    if (!event.metaKey && !event.ctrlKey) event.preventDefault(); // Everything with Cmd or Ctrl belongs to the browser.
    if (!event.repeat) tell(KeyDown, key);
    hold();
});
window.addEventListener('keyup', event => {
    // While Cmd is down, a Mac does not tell when other keys come up.
    if (event.key === 'Meta') tell(LetGoOfAll); else if (keys[event.code] !== undefined) tell(KeyUp, keys[event.code]);
});
window.addEventListener('blur', () => { fingers.clear(); tell(LetGoOfAll); });

// A browser gives the pointer only when the person has just done something, and not again right after Esc. So it is asked for again.
function hold() {
    if (isHeldWanted && !isLocked()) canvas.requestPointerLock()?.catch?.(() => { });
}
document.addEventListener('pointerlockchange', () => {
    if (wasLocked && !isLocked() && isHeldWanted) { // Esc: the browser keeps the key for itself.
        tell(KeyDown, Escape);
        tell(KeyUp, Escape);
    }
    wasLocked = isLocked();
    document.body.classList.toggle('held', wasLocked);
});

export const pageWindow = {
    width: () => canvas.clientWidth,
    height: () => canvas.clientHeight,
    scale: () => window.devicePixelRatio || 1,
    screenWidth: () => window.screen.width,
    screenHeight: () => window.screen.height,
    title: text => { document.title = text; },
    resize: (width, height) => { canvas.width = width; canvas.height = height; },
    takeEvents: () => {
        const taken = events;
        events = [];
        return taken;
    },
    holdPointer: isHeld => {
        isHeldWanted = isHeld;
        document.body.classList.toggle('wants', isHeld);
        if (isHeld) hold(); else if (isLocked()) document.exitPointerLock();
    },
    start: frame => {
        const next = time => {
            request = requestAnimationFrame(next);
            try {
                const began = performance.now();
                frame(time);
                times.push(performance.now() - began);
            } catch (error) {
                cancelAnimationFrame(request);
                const note = document.getElementById('note');
                note.textContent = `Fluint has stopped, because something went wrong. Load the page again to go on.\n${error}`;
                note.hidden = false;
                throw error;
            }
        };
        request = requestAnimationFrame(next);
    },
    stop: () => cancelAnimationFrame(request)
};

/** A button on the screen instead of a key, for whoever has no keyboard. */
export function pressKey(code, isDown) {
    tell(isDown ? KeyDown : KeyUp, keys[code]);
}

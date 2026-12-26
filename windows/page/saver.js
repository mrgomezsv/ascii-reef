// The Windows screen saver's page: one scene filling one display. Saver.cs opens it and
// hands the settings over in the address; reef.js, from the site, draws the scene.
import { loadEngine, Tank } from './reef.js';

const asked = new URLSearchParams(location.search);
const number = (key, usual) => {
    const v = Number(asked.get(key) ?? usual);
    return Number.isFinite(v) ? v : usual;
};
const tell = (what) => window.chrome?.webview?.postMessage(what);

// what ends the screen saver; Saver.cs also watches the mouse and the keys itself
for (const event of ['keydown', 'mousedown', 'wheel', 'touchstart']) {
    addEventListener(event, () => tell('wake'), { passive: true });
}
addEventListener('contextmenu', (e) => e.preventDefault());

const SCENES = ['reef', 'aquarium', 'forest', 'surface'];
const scene = SCENES.includes(asked.get('scene')) ? asked.get('scene') : SCENES[Math.floor(Math.random() * SCENES.length)];

async function start() {
    // the atlas of characters is drawn once, so its font has to be there first
    await document.fonts.load('500 20px "JetBrains Mono"');
    const engine = await loadEngine(new URL('reef.wasm', import.meta.url));
    const tank = new Tank(document.getElementById('tank'), engine, {
        kind: scene, charSize: number('charSize', 1), maxScale: 8,
    });
    const fps = number('fps', 30);
    const least = fps > 0 ? 1 / fps - 0.004 : 0;
    let last = 0, first = true;
    const tick = (now) => {
        requestAnimationFrame(tick);
        const dt = last ? (now - last) / 1000 : 1 / 30;
        if (last && dt < least) return;
        last = now;
        tank.frame(dt);
        if (first && tank.chars) { first = false; tell(`running ${scene} ${tank.cols}x${tank.rows}`); }
    };
    requestAnimationFrame(tick);

    if (asked.get('music') === '1') {
        const ambient = new Audio('ambient.m4a');
        ambient.loop = true;
        ambient.volume = Math.min(Math.max(number('volume', 0.6), 0), 1);
        ambient.play().then(() => tell('music'), (e) => tell(`music failed: ${e.message}`));
    }
}

start().catch((e) => tell(`failed: ${e.message}`));

// The picture that LinkedIn and others show for the web site: a picture of a level, 1200 x 627, with the name on it.
//
//   PICTURE=courtyard.jpg node --experimental-websocket browser/look.mjs "data:text/html,<script>console.log('ready')</script>" --until ready --steps browser/card.mjs
//   ffmpeg -i card.png -q:v 2 browser/site/pictures/card.jpg

import { readFileSync } from 'node:fs';

const inside = file => readFileSync(file).toString('base64');
const card = `
<style>
    @font-face { font-family: Roboto; src: url(data:font/woff2;base64,${inside(new URL('site/roboto.woff2', import.meta.url))}); }
    body { margin: 0; width: 1200px; height: 627px; overflow: hidden; position: relative; font-family: Roboto; color: #fff; text-align: center; }
    img, i { position: absolute; inset: 0; width: 1200px; height: 627px; object-fit: cover; }
    i { background: linear-gradient(#14121b00 62%, #14121bd9 88%); }
    div { position: absolute; left: 0; right: 0; bottom: 34px; }
    b { display: block; font-weight: 400; font-size: 58px; line-height: 1.1; letter-spacing: -.01em; }
    span { font-size: 27px; color: #e2daf9; }
</style>
<img src="data:image/jpeg;base64,${inside(process.env.PICTURE)}"><i></i>
<div><b>Fluint</b><span>Design levels and parts in your browser</span></div>`;

export default async hands => {
    await hands.size(1200, 627);
    await hands.look(`document.documentElement.innerHTML = ${JSON.stringify(card)}; Promise.all([document.fonts.load('58px Roboto'), document.images[0].decode()]).then(() => { })`);
    await hands.frames(3);
    await hands.picture(process.env.OUT ?? 'card.png');
};

// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.
// Draws the poster, box and wide pictures of the Store page: node make.js <repository>
const { chromium } = require('playwright'); const fs = require('fs'), path = require('path');
const root = process.argv[2], logo = fs.readFileSync(path.join(root, 'docs/logo.svg'), 'utf8');
const m = logo.replace(/^[\s\S]*?<svg[^>]*>/, '').replace(/<\/svg>[\s\S]*$/, ''); const vb = (logo.match(/viewBox="([^"]+)"/) || [, '0 0 256 256'])[1];
// Only the white feather, without the coloured tile behind it.
const feather = (s, st = '') => `<svg viewBox="${vb}" width="${s}" height="${s}" style="${st}">${m.replace(/<rect[^>]*\/>/, '')}</svg>`;
const font = fs.readFileSync(path.join(root, 'src/Halka.App/Assets/Fonts/HindSiliguri-SemiBold.ttf')).toString('base64');
const sky = 'linear-gradient(180deg,#2b2a4c 0%,#7b4a6e 32%,#b9574f 50%,#e66f43 66%,#ffae5e 100%)';
const walls = ['linear-gradient(200deg,#f7c78b,#e66f43 34%,#7b3b62 62%,#1d1b3a)', 'linear-gradient(200deg,#bfe3f0,#4d9cc4 40%,#1f4b7a 72%,#0f2140)', 'linear-gradient(200deg,#cfe8b9,#4f9a6a 40%,#1d5a49 72%,#0c2a2a)'];
const phone = (h, w, x, y, bar, rot = 0) => { const pw = h * .45, u = h / 100;
  const pill = (n, on) => `<div style="background:#1b1c21;border-radius:${4*u}px;padding:${2.4*u}px 0;display:flex;flex-direction:column;align-items:center;gap:${2.7*u}px;width:${6.6*u}px;box-shadow:0 ${2*u}px ${5*u}px #0004">${Array.from({length:n},(_, i)=>`<i style="width:${2.5*u}px;height:${2.5*u}px;border-radius:${i===on?u*1.3:u*.8}px;${i===on?'background:#4cc38a':`border:${.38*u}px solid #fff`};box-sizing:border-box"></i>`).join('')}</div>`;
  return `<div style="position:absolute;left:${x}px;top:${y}px;display:flex;gap:${1.6*u}px;transform:rotate(${rot}deg)"><div style="width:${pw}px;height:${h}px;border-radius:${5*u}px;background:${walls[w]};box-shadow:0 ${3*u}px ${9*u}px #0006;position:relative;overflow:hidden">
  <div style="position:absolute;left:-20%;right:-30%;top:44%;height:80%;border-radius:50%;background:#ffffff14"></div><div style="position:absolute;left:-50%;right:10%;top:58%;height:80%;border-radius:50%;background:#0003"></div>
  <div style="position:absolute;top:${10*u}px;width:100%;text-align:center;color:#fff;font:600 ${10*u}px H">${bar ? '10:00' : ''}</div>
  <div style="position:absolute;bottom:${10*u}px;width:100%;display:flex;justify-content:center;gap:${3.4*u}px">${[0,1,2,3].map(()=>`<i style="width:${6.4*u}px;height:${6.4*u}px;border-radius:50%;background:#ffffffd9"></i>`).join('')}</div>
  <div style="position:absolute;bottom:${2*u}px;left:32%;right:32%;height:${.6*u}px;border-radius:9px;background:#fff"></div></div>${bar?`<div style="display:flex;flex-direction:column;justify-content:space-between;height:${h}px">${pill(8,1)}${pill(3,-1)}</div>`:''}</div>`; };
const title = (s, y) => `<div style="position:absolute;top:${y}px;width:100%;text-align:center;color:#fff;font:600 ${s}px/1.05 H;letter-spacing:-.01em">Halka<div style="font-size:${s*.42}px;margin-top:${s*.04}px;letter-spacing:.01em">Emulator</div></div>`;
const mid = (w, s, y) => feather(s, `position:absolute;left:${(w - s) / 2}px;top:${y}px`);
const pages = {
  'poster-1440x2160.png': [1440, 2160, mid(1440, 640, 90) + title(250, 700) + phone(1500, 0, 335, 1190, true)],
  'box-2160x2160.png': [2160, 2160, mid(2160, 1130, 210) + title(380, 1370)],
  // No words here: Microsoft asks for that.
  'wide-3840x2160.png': [3840, 2160, feather(1500, 'position:absolute;left:230px;top:330px') + phone(1500, 1, 1850, 470, false, -7) + phone(1500, 2, 3010, 470, false, 7) + phone(1720, 0, 2370, 250, true)],
};
(async () => { const b = await chromium.launch(); for (const [name, [w, h, body]] of Object.entries(pages)) {
  const p = await b.newPage({ viewport: { width: w, height: h } });
  await p.setContent(`<style>@font-face{font-family:H;src:url(data:font/ttf;base64,${font})}*{margin:0}i{display:block}body{width:${w}px;height:${h}px;background:${sky};overflow:hidden;position:relative}</style>${body}`);
  await p.evaluate(() => document.fonts.ready); await p.screenshot({ path: path.join(root, 'store/art', name) }); } await b.close(); })();

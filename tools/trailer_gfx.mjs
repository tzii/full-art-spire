// Renders crisp brand graphics, Mona Sans stickers, rarity stage labels, and
// the animated 129-frame sunburst End Card for the 30s Full Art Spire trailer.
//
// Usage:
//   node tools/trailer_gfx.mjs --out-dir <dir> [--chrome "<path>"]
//
// Zero external dependencies; uses Node 22+ built-in fetch/WebSocket + Chrome CDP,
// matching the pattern in site/_build/render_press.mjs.

import { spawn } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..");
const siteDir = join(repoRoot, "site");
const fontUrl = pathToFileURL(join(siteDir, "fonts", "mona-sans.woff2")).href;
const cardsDir = join(siteDir, "assets", "cards", "full");

const args = process.argv.slice(2);
const opt = (name) => {
  const i = args.indexOf(name);
  return i >= 0 ? args[i + 1] : undefined;
};

const outDir = resolve(opt("--out-dir") ?? join(repoRoot, "dist", "screenshots", "_trailer_gfx"));
mkdirSync(outDir, { recursive: true });

const chromeCandidates = [
  opt("--chrome"),
  process.env.CHROME_PATH,
  "C:/Program Files/Google/Chrome/Application/chrome.exe",
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
  "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  "/usr/bin/google-chrome",
  "/usr/bin/chromium",
].filter(Boolean);
const chromePath = chromeCandidates.find((p) => existsSync(p));
if (!chromePath) {
  throw new Error("No Chrome or Edge found; pass --chrome <path>.");
}

const fontFaceCss = `
  @font-face {
    font-family: "Mona Sans";
    src: url("${fontUrl}") format("woff2");
    font-weight: 200 900;
    font-stretch: 75% 125%;
    font-style: normal;
  }
`;

function stickerHtml(text, bgColor) {
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>
  ${fontFaceCss}
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 920px; height: 120px; background: transparent; overflow: hidden; }
  body { display: flex; align-items: center; padding: 14px 20px; font-family: "Mona Sans", system-ui, sans-serif; -webkit-font-smoothing: antialiased; }
  .sticker {
    display: inline-flex; align-items: center; gap: 10px;
    padding: 11px 22px;
    background: ${bgColor};
    color: #17120f;
    border: 4px solid #17120f;
    border-radius: 999px;
    font-size: 27px;
    font-weight: 900;
    font-stretch: 110%;
    letter-spacing: 0.015em;
    text-transform: uppercase;
    line-height: 1.05;
    white-space: nowrap;
    box-shadow: 0 6px 0 #17120f, 0 12px 24px rgba(0,0,0,0.45);
    transform: rotate(-1.4deg);
  }
</style></head>
<body><div class="sticker">${text}</div></body></html>`;
}

function togglePillHtml(label, bgColor, dotColor) {
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>
  ${fontFaceCss}
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 340px; height: 110px; background: transparent; overflow: hidden; }
  body { display: flex; justify-content: flex-end; align-items: center; padding: 16px 20px; font-family: "Mona Sans", system-ui, sans-serif; -webkit-font-smoothing: antialiased; }
  .pill {
    display: inline-flex; align-items: center; gap: 12px;
    padding: 12px 24px;
    background: ${bgColor};
    color: #17120f;
    border: 4px solid #17120f;
    border-radius: 999px;
    font-size: 28px;
    font-weight: 900;
    font-stretch: 110%;
    letter-spacing: 0.02em;
    text-transform: uppercase;
    line-height: 1;
    white-space: nowrap;
    box-shadow: 0 6px 0 #17120f, 0 12px 24px rgba(0,0,0,0.45);
    transform: rotate(1.5deg);
  }
  .dot {
    width: 18px; height: 18px; border-radius: 999px;
    background: ${dotColor}; border: 3px solid #17120f; flex: none;
  }
</style></head>
<body><div class="pill"><span class="dot"></span><span>${label}</span></div></body></html>`;
}

function knobHtml() {
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 160px; height: 160px; background: transparent; overflow: hidden; }
  body { display: grid; place-items: center; }
  .knob {
    display: grid; place-items: center;
    width: 96px; height: 96px;
    border: 5px solid #17120f;
    border-radius: 999px;
    background: #ffd23f;
    color: #17120f;
    box-shadow: 0 7px 0 #17120f, 0 14px 28px rgba(0,0,0,0.5);
  }
  .knob svg {
    width: 48px; height: 48px;
    fill: none; stroke: currentColor; stroke-width: 2.8;
    stroke-linecap: round; stroke-linejoin: round;
  }
</style></head>
<body><div class="knob"><svg viewBox="0 0 24 24"><path d="M9 6 3 12l6 6M15 6l6 6-6 6"/></svg></div></body></html>`;
}

function finishesBgHtml() {
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>
  ${fontFaceCss}
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 1920px; height: 1080px; background: #17120f; overflow: hidden; color: #fbf3e4; }
  body {
    position: relative;
    font-family: "Mona Sans", system-ui, sans-serif;
    -webkit-font-smoothing: antialiased;
    background:
      radial-gradient(ellipse 1400px 700px at 50% 48%, rgba(255, 210, 63, 0.06), transparent 65%),
      radial-gradient(ellipse 900px 500px at 80% 55%, rgba(164, 135, 255, 0.08), transparent 65%),
      #17120f;
  }
  .head {
    position: absolute; top: 44px; left: 0; right: 0;
    display: flex; flex-direction: column; align-items: center; gap: 14px;
  }
  .sticker {
    padding: 7px 20px;
    border: 3px solid #17120f;
    border-radius: 999px;
    background: linear-gradient(90deg, #ff7cc0, #ffd23f, #4fd68a, #6b9bff, #a487ff);
    color: #17120f;
    font-size: 20px; font-weight: 850; font-stretch: 108%;
    text-transform: uppercase; letter-spacing: 0.03em;
    box-shadow: 0 4px 0 #000;
    transform: rotate(-1.5deg);
  }
  h2 {
    font-size: 74px; font-weight: 900; font-stretch: 112%;
    line-height: 0.96; letter-spacing: -0.045em;
    color: #fbf3e4;
  }
</style></head>
<body>
  <div class="head">
    <div class="sticker">Rarity finishes</div>
    <h2>The rarer, the shinier.</h2>
  </div>
</body></html>`;
}

function finishMetaHtml(tier, tierBg, title, cardSub) {
  return `<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>
  ${fontFaceCss}
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 420px; height: 220px; background: transparent; overflow: hidden; }
  body {
    padding: 12px 24px;
    font-family: "Mona Sans", system-ui, sans-serif;
    color: #fbf3e4;
    -webkit-font-smoothing: antialiased;
    display: flex; flex-direction: column; align-items: flex-start; gap: 10px;
  }
  .tier {
    display: inline-block;
    padding: 6px 18px;
    border: 3px solid #fbf3e4;
    border-radius: 999px;
    background: ${tierBg};
    color: #17120f;
    font-size: 19px; font-weight: 900; font-stretch: 108%;
    text-transform: uppercase; letter-spacing: 0.04em;
    box-shadow: 0 4px 0 #000;
  }
  h3 {
    font-size: 31px; font-weight: 850; font-stretch: 106%;
    line-height: 1.1; letter-spacing: -0.02em;
    color: #fbf3e4;
  }
  p {
    font-size: 21px; font-weight: 650;
    color: #cfc4b4;
  }
</style></head>
<body>
  <div class="tier">${tier}</div>
  <h3>${title}</h3>
  <p>${cardSub}</p>
</body></html>`;
}

function endCardHtml() {
  const cardFiles = [
    { o: -2, file: "regent-meteor_shower.webp", big: false },
    { o: -1, file: "necrobinder-forbidden_grimoire.webp", big: false },
    { o: 0, file: "fool-divine_shot.webp", big: true },
    { o: 1, file: "colorless-hand_of_greed.webp", big: false },
    { o: 2, file: "silent-wraith_form.webp", big: false },
  ];
  const cardTags = cardFiles
    .map((c) => {
      const url = pathToFileURL(join(cardsDir, c.file)).href;
      return `<div class="card${c.big ? " big" : ""}" data-o="${c.o}" style="--o:${c.o}"><img src="${url}" alt=""></div>`;
    })
    .join("\n    ");

  return `<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><style>
  ${fontFaceCss}
  :root {
    --on: #17120f; --paper: #fbf3e4;
    --pink: #ff7cc0; --yellow: #ffd23f; --blue: #6b9bff; --green: #4fd68a;
  }
  * { box-sizing: border-box; margin: 0; }
  html, body { width: 1920px; height: 1080px; overflow: hidden; }
  body {
    position: relative;
    background: var(--yellow);
    font-family: "Mona Sans", system-ui, sans-serif;
    color: var(--on);
    -webkit-font-smoothing: antialiased;
  }
  .rays-canvas {
    position: absolute; inset: 0;
    width: 1920px; height: 1080px;
    pointer-events: none;
  }
  .frame {
    position: absolute; inset: 22px;
    border: 7px solid var(--on);
    border-radius: 44px;
    pointer-events: none;
    z-index: 60;
  }
  .wordmark {
    position: absolute; left: 96px; top: 120px;
    font-size: 215px; font-weight: 900; font-stretch: 112%;
    line-height: 0.84; letter-spacing: -0.055em;
    transform-origin: 0% 50%;
  }
  .wordmark > span { display: block; white-space: nowrap; }
  .wordmark .mark { position: relative; width: fit-content; z-index: 0; margin: 0.03em 0 0.05em 0.04em; }
  .wordmark .mark::before {
    content: ""; position: absolute; z-index: -1; inset: 12% -0.2em 4% -0.1em;
    background: var(--pink);
    border: 7px solid var(--on); border-radius: 0.14em;
    box-shadow: 0 11px 0 var(--on);
    transform: rotate(-2.5deg);
  }
  .sticker {
    position: absolute; padding: 0.32em 0.8em;
    border: 6px solid var(--on); border-radius: 999px;
    font-weight: 850; font-stretch: 110%; text-transform: uppercase;
    letter-spacing: 0.015em; line-height: 1.1; white-space: nowrap;
    box-shadow: 0 8px 0 var(--on);
  }
  .s1 { left: 730px; top: 88px; font-size: 40px; background: var(--pink); z-index: 40; }
  .s2 { right: 92px; top: 102px; font-size: 34px; background: var(--blue); z-index: 40; }
  .cta-wrap {
    position: absolute; left: 100px; bottom: 82px;
    display: flex; flex-direction: column; align-items: flex-start; gap: 18px;
    z-index: 45;
  }
  .s3 {
    padding: 14px 32px;
    border: 5px solid var(--on); border-radius: 999px;
    background: var(--on); color: var(--paper);
    font-size: 27px; font-weight: 850; font-stretch: 108%;
    text-transform: uppercase; letter-spacing: 0.025em; line-height: 1.1;
    white-space: nowrap;
    box-shadow: 0 6px 0 rgba(0,0,0,0.22);
  }
  .credit {
    font-size: 23px; font-weight: 700; font-stretch: 102%;
    color: #3b322b; letter-spacing: -0.01em;
  }
  .fan {
    position: absolute; left: 1375px; bottom: 118px;
    width: 0; height: 0;
  }
  .card {
    --cw: 292px; --gap: 0.47; --rot: 7.5deg; --spread: 1; --floatY: 0px;
    position: absolute; left: 0; bottom: 0;
    width: var(--cw); aspect-ratio: 2 / 3;
    border: 7px solid var(--on); border-radius: 26px;
    overflow: hidden; background: #241d2c;
    box-shadow: 0 13px 0 var(--on);
    transform-origin: 50% 130%;
    transform:
      translateX(calc(-50% + var(--o) * var(--cw) * var(--gap) * var(--spread)))
      translateY(calc(var(--o) * var(--o) * 14px + var(--floatY)))
      rotate(calc(var(--o) * var(--rot) * var(--spread)));
    z-index: calc(10 - var(--o) * var(--o));
  }
  .card.big { width: calc(var(--cw) * 1.14); z-index: 20; }
  .card img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .fade-veil {
    position: absolute; inset: 0;
    background: #17120f;
    opacity: 0;
    z-index: 80;
    pointer-events: none;
  }
</style></head>
<body>
  <canvas class="rays-canvas" id="rays-canvas" width="1920" height="1080"></canvas>
  <div class="fan" id="fan">
    ${cardTags}
  </div>
  <h1 class="wordmark" id="wm"><span>Full</span><span class="mark">Art</span><span>Spire</span></h1>
  <div class="sticker s1" id="s1">667 cards!</div>
  <div class="sticker s2" id="s2">+ the Fool</div>
  <div class="cta-wrap" id="cta">
    <div class="s3">Steam Workshop · Nexus Mods · GitHub</div>
    <div class="credit">Slay the Spire 2 art &amp; OST © Mega Crit · Requires BaseLib</div>
  </div>
  <div class="frame"></div>
  <div class="fade-veil" id="veil"></div>

  <script>
    const clamp = (v, lo = 0, hi = 1) => Math.max(lo, Math.min(hi, v));
    const easeOutCubic = (x) => 1 - Math.pow(1 - clamp(x), 3);
    const easeOutBack = (x) => {
      const t = clamp(x);
      const c1 = 1.70158;
      const c3 = c1 + 1;
      return 1 + c3 * Math.pow(t - 1, 3) + c1 * Math.pow(t - 1, 2);
    };

    const raysCanvas = document.getElementById("rays-canvas");
    const raysCtx = raysCanvas.getContext("2d");
    function drawRays(rotDeg) {
      raysCtx.clearRect(0, 0, 1920, 1080);
      const cx = 1920 * 0.71;
      const cy = 1080 * 0.70;
      const radius = 2300;
      const period = 20;
      const rayWidth = 8;
      const baseAngle = (rotDeg * Math.PI) / 180;
      raysCtx.save();
      for (let deg = 0; deg < 360; deg += period) {
        const a0 = baseAngle + (deg * Math.PI) / 180;
        const a1 = baseAngle + ((deg + rayWidth) * Math.PI) / 180;
        raysCtx.beginPath();
        raysCtx.moveTo(cx, cy);
        raysCtx.lineTo(cx + Math.cos(a0) * radius, cy + Math.sin(a0) * radius);
        raysCtx.lineTo(cx + Math.cos(a1) * radius, cy + Math.sin(a1) * radius);
        raysCtx.closePath();
        const grad = raysCtx.createRadialGradient(cx, cy, 40, cx, cy, 1750);
        grad.addColorStop(0, "rgba(255, 255, 255, 0.56)");
        grad.addColorStop(0.55, "rgba(255, 255, 255, 0.42)");
        grad.addColorStop(1, "rgba(255, 255, 255, 0.24)");
        raysCtx.fillStyle = grad;
        raysCtx.fill();
      }
      raysCtx.restore();
    }

    window.setFrame = (f, total) => {
      // Smooth continuous ray rotation across all 129 frames without CSS gradient seam artifacts
      drawRays(3 + (f / (total - 1)) * 12);

      // Wordmark slam-in (frames 0..11)
      const wmP = easeOutBack(f / 11);
      const wm = document.getElementById("wm");
      wm.style.opacity = clamp(f / 4).toFixed(3);
      wm.style.transform = "translateY(" + ((1 - wmP) * 32).toFixed(2) + "px) scale(" + (0.86 + 0.14 * wmP).toFixed(4) + ")";

      // Cards deal & fan out (frames 1..20), then breathe gently
      const cards = document.querySelectorAll(".card");
      cards.forEach((el) => {
        const o = Number(el.dataset.o);
        const delay = Math.abs(o) * 2.2;
        const p = easeOutBack((f - delay) / 14);
        const spread = 0.22 + 0.78 * p;
        const enterY = (1 - p) * 140;
        const breath = f > 20 ? Math.sin(((f - 20) * 0.085) + o * 0.7) * 3.5 : 0;
        el.style.setProperty("--spread", spread.toFixed(4));
        el.style.setProperty("--floatY", (enterY + breath).toFixed(2) + "px");
        el.style.opacity = clamp((f - delay + 2) / 5).toFixed(3);
      });

      // Stickers pop-in
      const s1p = easeOutBack((f - 8) / 10);
      const s1 = document.getElementById("s1");
      s1.style.opacity = clamp((f - 8) / 4).toFixed(3);
      s1.style.transform = "rotate(-6.5deg) scale(" + (0.6 + 0.4 * s1p).toFixed(4) + ")";

      const s2p = easeOutBack((f - 12) / 10);
      const s2 = document.getElementById("s2");
      s2.style.opacity = clamp((f - 12) / 4).toFixed(3);
      s2.style.transform = "rotate(5.5deg) scale(" + (0.6 + 0.4 * s2p).toFixed(4) + ")";

      // Availability pill + credit slide in cleanly
      const ctap = easeOutCubic((f - 10) / 12);
      const cta = document.getElementById("cta");
      cta.style.opacity = ctap.toFixed(3);
      cta.style.transform = "translateY(" + ((1 - ctap) * 24).toFixed(2) + "px)";

      // Final crisp fade-out to #17120f on last 11 frames (~0.37s)
      const fadeStart = total - 12;
      const fadeP = clamp((f - fadeStart) / 11);
      document.getElementById("veil").style.opacity = (fadeP * fadeP).toFixed(3);
    };
  </script>
</body></html>`;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const profile = mkdtempSync(join(tmpdir(), "fas-trailer-gfx-"));
const htmlDir = mkdtempSync(join(tmpdir(), "fas-trailer-html-"));
const port = 9450 + Math.floor(Math.random() * 400);

const chrome = spawn(
  chromePath,
  [
    "--headless=new",
    `--remote-debugging-port=${port}`,
    "--hide-scrollbars",
    "--allow-file-access-from-files",
    `--user-data-dir=${profile}`,
    "about:blank",
  ],
  { stdio: "ignore" }
);

try {
  let targets = [];
  for (let i = 0; i < 60 && !targets.length; i++) {
    try {
      targets = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).filter((t) => t.type === "page");
    } catch {
      /* starting up */
    }
    if (!targets.length) await sleep(200);
  }
  if (!targets.length) throw new Error("Chrome did not start its debugging endpoint.");

  const ws = new WebSocket(targets[0].webSocketDebuggerUrl);
  await new Promise((r, j) => {
    ws.addEventListener("open", r);
    ws.addEventListener("error", j);
  });

  let seq = 0;
  const pending = new Map();
  ws.addEventListener("message", (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      pending.get(msg.id)(msg);
      pending.delete(msg.id);
    }
  });
  const send = (method, params = {}) =>
    new Promise((r) => {
      const id = ++seq;
      pending.set(id, r);
      ws.send(JSON.stringify({ id, method, params }));
    });
  const evaluate = async (expression) =>
    (await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true })).result?.result?.value;

  await send("Page.enable");

  async function renderStaticHtml(filename, width, height, htmlContent, transparent = true) {
    const htmlPath = join(htmlDir, `${filename}.html`);
    writeFileSync(htmlPath, htmlContent, "utf-8");
    await send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
    if (transparent) {
      await send("Emulation.setDefaultBackgroundColorOverride", { color: { r: 0, g: 0, b: 0, a: 0 } });
    } else {
      await send("Emulation.setDefaultBackgroundColorOverride");
    }
    await send("Page.navigate", { url: pathToFileURL(htmlPath).href });
    await sleep(180);
    const ok = await evaluate(`(async () => {
      await document.fonts.ready;
      return document.fonts.check('800 20px "Mona Sans"') || document.body.innerHTML.includes('<svg');
    })()`);
    if (!ok) throw new Error(`Font/DOM load failed on ${filename}`);
    const shot = await send("Page.captureScreenshot", {
      format: "png",
      omitBackground: transparent,
      clip: { x: 0, y: 0, width, height, scale: 1 },
    });
    writeFileSync(join(outDir, filename), Buffer.from(shot.result.data, "base64"));
  }

  // 1. Wipe knob + captions + toggle pills + finishes stage & tier labels
  await renderStaticHtml("knob.png", 160, 160, knobHtml(), true);
  await renderStaticHtml("cap_hook.png", 920, 120, stickerHtml("Every card. Full art.", "#ffd23f"), true);
  await renderStaticHtml("cap_depth.png", 920, 120, stickerHtml("Layered 3D depth", "#a487ff"), true);
  await renderStaticHtml("cap_fool.png", 920, 120, stickerHtml("+ The Fool · Public Beta", "#ff7cc0"), true);
  await renderStaticHtml("cap_scale.png", 920, 120, stickerHtml("667 cards · 12 packs", "#ffd23f"), true);
  await renderStaticHtml("cap_visual.png", 920, 120, stickerHtml("Visual only · Zero balance changes", "#4fd68a"), true);
  await renderStaticHtml("cap_toggle.png", 920, 120, stickerHtml("Toggle packs live", "#3fd0c9"), true);

  await renderStaticHtml("pill_pack_off.png", 340, 110, togglePillHtml("Pack off", "#fffaf0", "#ff5e4a"), true);
  await renderStaticHtml("pill_pack_on.png", 340, 110, togglePillHtml("Pack on", "#ffd23f", "#4fd68a"), true);

  await renderStaticHtml("finishes_bg.png", 1920, 1080, finishesBgHtml(), false);
  await renderStaticHtml(
    "finishes_meta_0.png",
    420,
    220,
    finishMetaHtml("Common", "#d6d9e0", "Silver satin", "Cloak of Stars · Regent"),
    true
  );
  await renderStaticHtml(
    "finishes_meta_1.png",
    420,
    220,
    finishMetaHtml("Uncommon", "#8fe6dc", "Pearl holo", "Darkness · Defect"),
    true
  );
  await renderStaticHtml(
    "finishes_meta_2.png",
    420,
    220,
    finishMetaHtml("Rare", "#ffc83d", "Gold foil &amp; aura", "Florescence · The Fool"),
    true
  );
  await renderStaticHtml(
    "finishes_meta_3.png",
    420,
    220,
    finishMetaHtml(
      "Ancient",
      "linear-gradient(90deg, #ff7cc0, #ffd23f, #4fd68a, #6b9bff, #a487ff)",
      "Full prismatic",
      "Wraith Form · Silent"
    ),
    true
  );

  // 2. Animated 129-frame End Card
  const endHtmlPath = join(htmlDir, "endcard.html");
  writeFileSync(endHtmlPath, endCardHtml(), "utf-8");
  await send("Emulation.setDefaultBackgroundColorOverride");
  await send("Emulation.setDeviceMetricsOverride", { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
  await send("Page.navigate", { url: pathToFileURL(endHtmlPath).href });
  await sleep(300);
  const endReady = await evaluate(`(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].map((img) => img.decode().catch(() => null)));
    return document.fonts.check('900 40px "Mona Sans"') && [...document.images].every((img) => img.naturalWidth > 0);
  })()`);
  if (!endReady) {
    throw new Error("End card fonts or card images failed to load.");
  }

  const endDir = join(outDir, "end_frames");
  mkdirSync(endDir, { recursive: true });
  const totalEndFrames = 129;
  for (let f = 0; f < totalEndFrames; f++) {
    await evaluate(`window.setFrame(${f}, ${totalEndFrames})`);
    const shot = await send("Page.captureScreenshot", {
      format: "png",
      clip: { x: 0, y: 0, width: 1920, height: 1080, scale: 1 },
    });
    const name = `end_${String(f).padStart(3, "0")}.png`;
    writeFileSync(join(endDir, name), Buffer.from(shot.result.data, "base64"));
  }

  console.log(`Rendered static overlays + ${totalEndFrames} end-card frames to ${outDir}`);
  ws.close();
} finally {
  chrome.kill();
  await sleep(300);
  try {
    rmSync(profile, { recursive: true, force: true });
  } catch {
    /* ignore */
  }
  try {
    rmSync(htmlDir, { recursive: true, force: true });
  } catch {
    /* ignore */
  }
}

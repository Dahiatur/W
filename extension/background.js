// EdgeWidgets companion: a thin bridge between Edge and the EdgeWidgets desktop app.
//
// It reports the tabs of app-mode windows (the widgets are Edge --app windows) to the app
// through native messaging, and carries out what the app asks for on a given tab: per-tab
// zoom (normal tabs of the same site are not affected), custom CSS and reloads. It never
// reads page content and only acts on tabs the app names. The toolbar button (or the page's
// right-click menu) sends the current page to the app to be added as a widget.

const HOST = "com.edgewidgets.bridge";
let port = null;
const appliedCss = new Map(); // tabId -> css currently inserted
const widgetTabs = new Set(); // tabs the app has told us are widgets
const failedTabs = new Set(); // widget tabs whose page failed to load (offline, DNS, ...)
const appliedInvert = new Map(); // tabId -> { css, dark }: the inverting style inserted, and whether the page itself is dark
const pickRequests = new Map(); // tabId -> requestId of a running "pick part of the page"

// Edge stops this service worker when it's idle and starts it again later, which empties the maps
// above. The styles stay in the pages, so what was inserted is also kept in session storage:
// without it a changed style was added on top of the old one instead of replacing it.
const ready = chrome.storage.session.get("applied").then(({ applied }) => {
  for (const [k, v] of (applied && applied.css) || []) if (!appliedCss.has(k)) appliedCss.set(k, v);
  for (const [k, v] of (applied && applied.invert) || []) if (!appliedInvert.has(k)) appliedInvert.set(k, v);
}).catch(() => {});
function saveApplied() {
  chrome.storage.session.set({ applied: { css: [...appliedCss], invert: [...appliedInvert] } }).catch(() => {});
}

// Turns a light page dark or a dark page light. The page body is inverted (the root element is
// not: Chromium then draws nothing in window captures) and the page background, which sits
// outside the body, is painted in the inverted colour. Pictures and video are turned back.
function invertCss(rgb) {
  const bg = "rgb(" + rgb.map((c) => 255 - c).join(", ") + ")";
  return "html { background: " + bg + " !important; }\n" +
    "body { filter: invert(1) hue-rotate(180deg) !important; min-height: 100vh !important; }\n" +
    "img, video, picture, canvas, iframe, embed, object, [style*='background-image'] { filter: invert(1) hue-rotate(180deg) !important; }";
}

function connect() {
  if (port) return;
  try {
    port = chrome.runtime.connectNative(HOST);
  } catch (e) {
    port = null;
    return;
  }
  port.onMessage.addListener(onHostMessage);
  // Lets the app notice when Edge is still running an older copy of this extension.
  send({ type: "hello", version: chrome.runtime.getManifest().version });
  port.onDisconnect.addListener(() => {
    // Read lastError so Edge doesn't log it as unchecked; the alarm reconnects later.
    void chrome.runtime.lastError;
    port = null;
  });
  report();
}

function send(msg) {
  if (!port) return;
  try { port.postMessage(msg); } catch (e) { port = null; }
}

async function report() {
  if (!port) return;
  const windows = await chrome.windows.getAll({ populate: true, windowTypes: ["app", "popup", "normal"] });
  const tabs = [];
  for (const w of windows) {
    // Widget windows are app windows with exactly one tab.
    if (w.type === "normal" || !w.tabs || w.tabs.length !== 1) continue;
    const t = w.tabs[0];
    tabs.push({ tabId: t.id, windowId: w.id, title: t.title || "", url: t.url || "", status: t.status || "",
      left: w.left, top: w.top, width: w.width, height: w.height });
  }
  send({ type: "tabs", tabs });
}

let reportTimer = null;
function reportSoon() {
  clearTimeout(reportTimer);
  reportTimer = setTimeout(report, 300);
}

async function onHostMessage(msg) {
  await ready;
  try {
    switch (msg.type) {
      case "apply": await apply(msg); break;
      case "reload": await chrome.tabs.reload(msg.tabId); break;
      // "Go back to its page": only for a tab the app named, and only to http(s) addresses.
      case "navigate":
        if (/^https?:\/\//i.test(msg.url || "")) await chrome.tabs.update(msg.tabId, { url: msg.url });
        break;
      // Picks up updated extension files after the app is updated (the app asks when it sees an old version).
      case "selfReload": setTimeout(() => chrome.runtime.reload(), 200); break;
      case "report": send({ type: "hello", version: chrome.runtime.getManifest().version }); await report(); break;
      case "pick": await startPick(msg.tabId, msg.requestId); return;
      case "outline": send({ type: "outline", requestId: msg.requestId, tabId: msg.tabId, items: await outline(msg.tabId) }); return;
    }
    if (msg.requestId) send({ type: "done", requestId: msg.requestId, ok: true });
  } catch (e) {
    if (msg.requestId) send({ type: "done", requestId: msg.requestId, ok: false, error: String(e) });
  }
}

// The page's layout landmarks (header, navigation, side panels...), used to write compact styles.
// Only structural elements are listed, never text content such as event or message titles.
async function outline(tabId) {
  const [r] = await chrome.scripting.executeScript({
    target: { tabId },
    func: () => {
      const roles = new Set(["banner", "navigation", "complementary", "main", "toolbar", "search", "tablist", "region", "contentinfo", "dialog"]);
      const tags = new Set(["HEADER", "NAV", "ASIDE", "MAIN", "FOOTER"]);
      const out = [];
      const depthOf = (el) => { let d = 0; for (let p = el.parentElement; p; p = p.parentElement) d++; return d; };
      for (const el of document.querySelectorAll("body *")) {
        const role = el.getAttribute("role");
        if (!tags.has(el.tagName) && !roles.has(role)) continue;
        const b = el.getBoundingClientRect();
        if (b.width < 8 || b.height < 8) continue;
        out.push({
          depth: depthOf(el), tag: el.tagName.toLowerCase(), id: el.id || "", role: role || "",
          label: (el.getAttribute("aria-label") || "").slice(0, 40),
          cls: [...el.classList].slice(0, 4).join(" "),
          x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height),
        });
        if (out.length >= 120) break;
      }
      // Large layout blocks (side lists, columns) that have no landmark role: tall boxes only.
      const blocks = [];
      for (const el of document.querySelectorAll("body *")) {
        const b = el.getBoundingClientRect();
        if (b.height < innerHeight * 0.6 || b.width < 40 || b.width > innerWidth * 0.95) continue;
        const d = depthOf(el);
        if (d > 16) continue;
        blocks.push({ depth: d, tag: el.tagName.toLowerCase(), id: el.id || "", role: el.getAttribute("role") || "",
          label: (el.getAttribute("aria-label") || "").slice(0, 40), cls: [...el.classList].slice(0, 4).join(" "),
          x: Math.round(b.x), y: Math.round(b.y), w: Math.round(b.width), h: Math.round(b.height) });
        if (blocks.length >= 80) break;
      }
      out.push(...blocks.map((b) => ({ ...b, block: true })));
      return { url: location.origin + location.pathname, vw: innerWidth, vh: innerHeight, items: out };
    },
  });
  return r ? r.result : null;
}

async function apply({ tabId, zoom, css, look }) {
  widgetTabs.add(tabId);
  if (typeof zoom === "number" && zoom > 0) {
    await chrome.tabs.setZoomSettings(tabId, { mode: "automatic", scope: "per-tab" });
    const current = await chrome.tabs.getZoom(tabId);
    if (Math.abs(current - zoom) > 0.001) await chrome.tabs.setZoom(tabId, zoom);
  }
  const wanted = (css || "").trim();
  const had = appliedCss.get(tabId) || "";
  if (had !== wanted) {
    if (had) {
      // Must name the same origin as insertCSS, or Edge finds nothing to remove and the old style stays.
      try { await chrome.scripting.removeCSS({ target: { tabId }, css: had, origin: "USER" }); } catch (e) { /* page changed */ }
    }
    if (wanted) await chrome.scripting.insertCSS({ target: { tabId, allFrames: false }, css: wanted, origin: "USER" });
    if (wanted) appliedCss.set(tabId, wanted); else appliedCss.delete(tabId);
    saveApplied();
  }
  await applyLook(tabId, look || "");
}

// Light or dark per widget: "dark", "light", "auto" (follow Windows) or "" (the site's own look).
// Only the page's background colour is read, to tell whether it is light or dark now.
async function applyLook(tabId, look) {
  const had = appliedInvert.get(tabId);
  let invert = false, rgb = [255, 255, 255], dark = false;
  if (look) {
    const [r] = await chrome.scripting.executeScript({
      target: { tabId },
      func: () => {
        const parse = (c) => { const m = /rgba?\(([\d.]+),\s*([\d.]+),\s*([\d.]+)(?:,\s*([\d.]+))?/.exec(c || ""); return m && (m[4] === undefined || +m[4] > 0.5) ? [+m[1], +m[2], +m[3]] : null; };
        let rgb = null;
        for (let el = document.elementFromPoint(innerWidth / 2, innerHeight / 2); el && !rgb; el = el.parentElement)
          rgb = parse(getComputedStyle(el).backgroundColor);
        rgb = rgb || parse(getComputedStyle(document.body || document.documentElement).backgroundColor)
          || parse(getComputedStyle(document.documentElement).backgroundColor) || [255, 255, 255];
        const lum = (0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2]) / 255;
        return { dark: lum < 0.45, rgb: rgb.map(Math.round), prefersDark: matchMedia("(prefers-color-scheme: dark)").matches };
      },
    });
    if (r && r.result) {
      const wantDark = look === "auto" ? r.result.prefersDark : look === "dark";
      // Measured colours are not changed by the filter, so this stays stable once inverted.
      // While inverted, the measured background is our own: use what the page had.
      dark = had ? had.dark : r.result.dark;
      invert = dark !== wantDark;
      rgb = r.result.rgb || rgb;
    }
  }
  if (invert === !!had) return; // already inverted: keep the style measured the first time
  if (invert) {
    const css = invertCss(rgb);
    await chrome.scripting.insertCSS({ target: { tabId }, css, origin: "USER" });
    appliedInvert.set(tabId, { css, dark });
    saveApplied();
  } else {
    try { await chrome.scripting.removeCSS({ target: { tabId }, css: had.css, origin: "USER" }); } catch (e) { }
    appliedInvert.delete(tabId);
    saveApplied();
  }
}

// "Show one part of the page": the person clicks the part to keep, in the widget itself.
// Returns a CSS selector for it (and its background colour); nothing of the page's text is read.
async function startPick(tabId, requestId) {
  pickRequests.set(tabId, requestId);
  await chrome.scripting.executeScript({
    target: { tabId },
    func: () => {
      if (window.__ewPick) return;
      const box = document.createElement("div");
      box.style.cssText = "position:fixed;pointer-events:none;z-index:2147483647;border:3px solid #0a84ff;background:rgba(10,132,255,.15);border-radius:4px;transition:all .05s";
      const tip = document.createElement("div");
      tip.textContent = "Click the part to keep. Scroll to widen the choice. Esc cancels.";
      tip.style.cssText = "position:fixed;left:8px;top:8px;z-index:2147483647;pointer-events:none;background:#0a84ff;color:#fff;font:600 13px Segoe UI,sans-serif;padding:6px 10px;border-radius:6px";
      document.documentElement.append(box, tip);
      let target = null, depth = 0;
      const pickAt = (el) => { let t = el; for (let i = 0; i < depth && t && t.parentElement && t.parentElement !== document.body; i++) t = t.parentElement; return t; };
      const show = () => { if (!target) return; const b = target.getBoundingClientRect(); Object.assign(box.style, { left: b.left + "px", top: b.top + "px", width: b.width + "px", height: b.height + "px" }); };
      let under = null;
      const move = (e) => { under = document.elementFromPoint(e.clientX, e.clientY); target = pickAt(under); show(); };
      const wheel = (e) => { e.preventDefault(); e.stopPropagation(); depth = Math.max(0, depth + (e.deltaY > 0 ? 1 : -1)); target = pickAt(under); show(); };
      const esc = (s) => CSS.escape(s);
      const selectorOf = (el) => {
        const unique = (s) => { try { return document.querySelectorAll(s).length === 1; } catch (e) { return false; } };
        if (el.id && unique("#" + esc(el.id))) return "#" + esc(el.id);
        const parts = [];
        for (let e = el; e && e !== document.body && e !== document.documentElement; e = e.parentElement) {
          if (e.id && unique("#" + esc(e.id))) { parts.unshift("#" + esc(e.id)); return parts.join(" > "); }
          let i = 1; for (let s = e.previousElementSibling; s; s = s.previousElementSibling) if (s.tagName === e.tagName) i++;
          parts.unshift(e.tagName.toLowerCase() + ":nth-of-type(" + i + ")");
        }
        return "body > " + parts.join(" > ");
      };
      const bgOf = (el) => { for (let e = el; e; e = e.parentElement) { const c = getComputedStyle(e).backgroundColor; if (c && !/rgba\(0, 0, 0, 0\)|transparent/.test(c)) return c; } return ""; };
      const done = (result) => {
        removeEventListener("mousemove", move, true); removeEventListener("click", click, true);
        removeEventListener("keydown", key, true); removeEventListener("wheel", wheel, { capture: true });
        box.remove(); tip.remove(); window.__ewPick = false;
        chrome.runtime.sendMessage({ type: "picked", ...result });
      };
      const click = (e) => { e.preventDefault(); e.stopPropagation(); if (target) done({ selector: selectorOf(target), background: bgOf(target) }); };
      const key = (e) => { if (e.key === "Escape") { e.preventDefault(); done({ selector: null }); } };
      window.__ewPick = true;
      addEventListener("mousemove", move, true); addEventListener("click", click, true);
      addEventListener("keydown", key, true); addEventListener("wheel", wheel, { capture: true, passive: false });
    },
  });
}

chrome.runtime.onMessage.addListener((m, sender) => {
  if (!m || m.type !== "picked" || !sender.tab) return;
  const tabId = sender.tab.id;
  const requestId = pickRequests.get(tabId);
  if (requestId === undefined) return; // only answers a pick the app started
  pickRequests.delete(tabId);
  send({ type: "picked", requestId, tabId, selector: m.selector || null, background: m.background || "" });
});

chrome.tabs.onUpdated.addListener((tabId, info) => {
  // A load or reload drops inserted CSS (and per-tab zoom on navigation): report so the app re-applies.
  if (info.status === "loading") { appliedCss.delete(tabId); appliedInvert.delete(tabId); saveApplied(); }
  if (info.status === "complete" || info.title !== undefined) reportSoon();
});
chrome.tabs.onRemoved.addListener((tabId) => {
  appliedCss.delete(tabId);
  appliedInvert.delete(tabId);
  saveApplied();
  pickRequests.delete(tabId);
  widgetTabs.delete(tabId);
  failedTabs.delete(tabId);
  reportSoon();
});

// A widget left on an error page (e.g. "No internet" after sleep) is reloaded once the network is
// back, so it doesn't sit there until someone notices. Only tabs the app named are touched.
chrome.webNavigation.onErrorOccurred.addListener((d) => {
  if (d.frameId !== 0 || !widgetTabs.has(d.tabId)) return;
  if (d.error === "net::ERR_ABORTED") return; // cancelled by the page itself, not a failure
  failedTabs.add(d.tabId);
  send({ type: "loadFailed", tabId: d.tabId, error: d.error });
});
chrome.webNavigation.onCompleted.addListener((d) => {
  if (d.frameId === 0) failedTabs.delete(d.tabId);
});

async function retryFailed() {
  if (failedTabs.size === 0 || !navigator.onLine) return;
  for (const tabId of [...failedTabs]) {
    failedTabs.delete(tabId); // a new failure adds it back
    try { await chrome.tabs.reload(tabId); } catch (e) { widgetTabs.delete(tabId); }
  }
}
self.addEventListener("online", () => setTimeout(retryFailed, 2000));
chrome.windows.onCreated.addListener(reportSoon);
chrome.windows.onRemoved.addListener(reportSoon);
if (chrome.windows.onBoundsChanged) chrome.windows.onBoundsChanged.addListener(reportSoon);

chrome.alarms.create("reconnect", { periodInMinutes: 1 });
chrome.alarms.onAlarm.addListener(() => { if (!port) connect(); else report(); retryFailed(); });
chrome.runtime.onStartup.addListener(connect);
chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: "add-widget", title: "Add this page as an EdgeWidgets widget", contexts: ["page", "action"] }, () => void chrome.runtime.lastError);
  connect();
});

// "Add as widget": the app opens its widget dialog filled in with this page.
async function addAsWidget(tab) {
  if (!tab || !/^https?:/.test(tab.url || "")) { flash(tab, "x"); return; }
  connect();
  if (!port) { flash(tab, "!"); return; }
  send({ type: "addWidget", url: tab.url, title: tab.title || "" });
  flash(tab, "+");
}
function flash(tab, text) {
  if (!tab) return;
  chrome.action.setBadgeText({ tabId: tab.id, text });
  setTimeout(() => chrome.action.setBadgeText({ tabId: tab.id, text: "" }), 2500);
}
chrome.action.onClicked.addListener(addAsWidget);
chrome.contextMenus.onClicked.addListener((info, tab) => { if (info.menuItemId === "add-widget") addAsWidget(tab); });
connect();

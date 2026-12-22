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

async function apply({ tabId, zoom, css }) {
  widgetTabs.add(tabId);
  if (typeof zoom === "number" && zoom > 0) {
    await chrome.tabs.setZoomSettings(tabId, { mode: "automatic", scope: "per-tab" });
    const current = await chrome.tabs.getZoom(tabId);
    if (Math.abs(current - zoom) > 0.001) await chrome.tabs.setZoom(tabId, zoom);
  }
  const wanted = (css || "").trim();
  const had = appliedCss.get(tabId) || "";
  if (had === wanted) return;
  if (had) {
    try { await chrome.scripting.removeCSS({ target: { tabId }, css: had }); } catch (e) { /* page changed */ }
  }
  if (wanted) await chrome.scripting.insertCSS({ target: { tabId, allFrames: false }, css: wanted, origin: "USER" });
  if (wanted) appliedCss.set(tabId, wanted); else appliedCss.delete(tabId);
}

chrome.tabs.onUpdated.addListener((tabId, info) => {
  // A load or reload drops inserted CSS (and per-tab zoom on navigation): report so the app re-applies.
  if (info.status === "loading") appliedCss.delete(tabId);
  if (info.status === "complete" || info.title !== undefined) reportSoon();
});
chrome.tabs.onRemoved.addListener((tabId) => {
  appliedCss.delete(tabId);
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

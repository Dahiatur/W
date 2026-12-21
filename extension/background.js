// EdgeWidgets companion: a thin bridge between Edge and the EdgeWidgets desktop app.
//
// It reports the tabs of app-mode windows (the widgets are Edge --app windows) to the app
// through native messaging, and carries out what the app asks for on a given tab: per-tab
// zoom (normal tabs of the same site are not affected), custom CSS and reloads. It never
// reads page content and only acts on tabs the app names.

const HOST = "com.edgewidgets.bridge";
let port = null;
const appliedCss = new Map(); // tabId -> css currently inserted

function connect() {
  if (port) return;
  try {
    port = chrome.runtime.connectNative(HOST);
  } catch (e) {
    port = null;
    return;
  }
  port.onMessage.addListener(onHostMessage);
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
    tabs.push({ tabId: t.id, windowId: w.id, title: t.title || "", url: t.url || "", status: t.status || "" });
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
      case "report": await report(); break;
    }
    if (msg.requestId) send({ type: "done", requestId: msg.requestId, ok: true });
  } catch (e) {
    if (msg.requestId) send({ type: "done", requestId: msg.requestId, ok: false, error: String(e) });
  }
}

async function apply({ tabId, zoom, css }) {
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
chrome.tabs.onRemoved.addListener((tabId) => { appliedCss.delete(tabId); reportSoon(); });
chrome.windows.onCreated.addListener(reportSoon);
chrome.windows.onRemoved.addListener(reportSoon);

chrome.alarms.create("reconnect", { periodInMinutes: 1 });
chrome.alarms.onAlarm.addListener(() => { if (!port) connect(); else report(); });
chrome.runtime.onStartup.addListener(connect);
chrome.runtime.onInstalled.addListener(connect);
connect();

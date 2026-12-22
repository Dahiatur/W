// Shared helpers of the built-in widgets. Each widget's settings are kept in Edge's storage,
// under the widget's id from the address (?id=...), so two Notes widgets keep separate notes.
"use strict";
const EW = (() => {
  const id = new URLSearchParams(location.search).get("id") || "default";
  const key = (name) => `edgewidgets:${id}:${name}`;
  return {
    id,
    get(name, fallback) {
      try {
        const v = localStorage.getItem(key(name));
        return v === null ? fallback : JSON.parse(v);
      } catch (e) { return fallback; }
    },
    set(name, value) {
      try { localStorage.setItem(key(name), JSON.stringify(value)); return true; } catch (e) { return false; }
    },
    // Makes text as big as fits in its box (the widget can be any size).
    fit(el, max) {
      const box = el.parentElement;
      let lo = 8, hi = max || 400;
      while (hi - lo > 1) {
        const mid = (lo + hi) >> 1;
        el.style.fontSize = mid + "px";
        if (el.scrollWidth <= box.clientWidth && el.scrollHeight <= box.clientHeight) lo = mid; else hi = mid;
      }
      el.style.fontSize = lo + "px";
    },
  };
})();

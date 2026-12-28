// JobPilot browser helpers, loaded as a module by components through IJSRuntime.

export function setTheme(mode, scheme) {
  const root = document.documentElement;
  root.dataset.mode = mode;
  root.dataset.scheme = scheme;
}

export async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}

export function focusFirst(element) {
  if (!element) return;
  const target = element.querySelector("[autofocus], input:not([type=hidden]):not([disabled]), select, textarea, button:not([disabled])");
  (target || element).focus({ preventScroll: true });
}

const traps = new WeakMap();

// Keeps Tab inside a dialog or drawer, and returns focus to where it was when released.
export function trapFocus(element) {
  if (!element) return;
  const previous = document.activeElement;
  const handler = (e) => {
    if (e.key !== "Tab") return;
    const items = [...element.querySelectorAll("a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])")]
      .filter(el => el.offsetParent !== null);
    if (items.length === 0) return;
    const first = items[0], last = items[items.length - 1];
    if (e.shiftKey && document.activeElement === first) { last.focus(); e.preventDefault(); }
    else if (!e.shiftKey && document.activeElement === last) { first.focus(); e.preventDefault(); }
  };
  element.addEventListener("keydown", handler);
  traps.set(element, { handler, previous });
  focusFirst(element);
}

export function releaseFocus(element) {
  const trap = element && traps.get(element);
  if (!trap) return;
  element.removeEventListener("keydown", trap.handler);
  traps.delete(element);
  if (trap.previous && document.contains(trap.previous)) trap.previous.focus({ preventScroll: true });
}

// Ctrl/Cmd+K focuses the global search box.
let shortcutBound = false;
export function bindSearchShortcut(inputId) {
  if (shortcutBound) return;
  shortcutBound = true;
  document.addEventListener("keydown", (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
      const input = document.getElementById(inputId);
      if (input) { e.preventDefault(); input.focus(); input.select(); }
    }
  });
}

export function browserTimeZone() {
  try { return Intl.DateTimeFormat().resolvedOptions().timeZone; } catch { return null; }
}

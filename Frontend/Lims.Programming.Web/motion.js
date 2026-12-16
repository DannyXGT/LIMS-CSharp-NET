// Navigation snapshots cover UI changes only. Network loading stays interactive.
// Individual timelines preserve their progress when a render replaces their DOM node.
const timelines = new Map(), rowStates = new Map(), indicators = new Map();
const ease = 'cubic-bezier(.22,1,.36,1)';
let lastDetail, lastLoading = false, initialShown = false, navigationIntent = 0, activeTransition, navigationComplete = Promise.resolve();
export const reducedMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
let sessionIntent = 0;
export function resetWorkspaceMotion() {
  initialShown = false; lastLoading = false; lastDetail = null;
  timelines.clear(); rowStates.clear(); indicators.clear();
}
export async function transitionSession(root, update) {
  const intent = ++sessionIntent;
  root.getAnimations().forEach(animation => animation.cancel());
  if (reducedMotion()) { update(); return; }
  const exit = root.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateY(-5px)' }], { duration: 150, easing: 'ease-in', fill: 'forwards' });
  await exit.finished.catch(() => {});
  if (intent !== sessionIntent) return;
  update();
  // Animate the persistent root: data renders replace its children without
  // interrupting the login transition or flashing an unanimated workspace.
  const enter = root.animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }], { duration: 380, easing: ease });
  exit.cancel();
  await enter.finished.catch(() => {});
}

export function transitionContent(selector, update) {
  navigationComplete = performTransition(selector, update);
  return navigationComplete;
}
export async function waitForNavigation() {
  let pending;
  do { pending = navigationComplete; await pending; } while (pending !== navigationComplete);
}
async function performTransition(selector, update) {
  const intent = ++navigationIntent;
  activeTransition?.skipTransition();
  if (reducedMotion()) { await update(); return; }
  if (typeof document.startViewTransition === 'function') {
    const transition = document.startViewTransition(async () => {
      if (intent === navigationIntent) await update();
    });
    activeTransition = transition;
    try { await transition.finished; } catch { /* A newer navigation replaces this snapshot. */ }
    finally { if (activeTransition === transition) activeTransition = null; }
    return;
  }
  // Firefox/older-browser fallback: animate the actual outgoing and incoming region.
  const outgoing = document.querySelector(selector);
  const exit = outgoing?.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateY(-8px)' }], { duration: 140, easing: 'ease-in', fill: 'forwards' });
  if (exit) await exit.finished.catch(() => {});
  if (intent !== navigationIntent) { exit?.cancel(); return; }
  await update();
  exit?.cancel();
  if (intent !== navigationIntent) return;
  const incoming = document.querySelector(selector) || document.querySelector('.work-card');
  const enter = incoming?.animate([{ opacity: 0, transform: 'translateY(14px)' }, { opacity: 1, transform: 'none' }], { duration: 320, easing: ease });
  if (enter) await enter.finished.catch(() => {});
}

function timeline(key, node, token, frames, duration = 260) {
  if (!node || reducedMotion()) return;
  let entry = timelines.get(key);
  if (!entry || entry.token !== token) { entry = { token, start: performance.now() }; timelines.set(key, entry); }
  const elapsed = performance.now() - entry.start;
  if (elapsed >= duration) return;
  const animation = node.animate(frames, { duration, easing: ease });
  animation.currentTime = elapsed;
}

export function positionIndicators() {
  for (const [key, host, active, marker] of [
    ['navigation', '.app-header nav', '.nav-item.active', '.nav-indicator'],
    ['assignments', '.assignment-tabs', '[aria-selected="true"]', '.assignment-indicator']
  ]) {
    const parent = document.querySelector(host), button = parent?.querySelector(active), indicator = parent?.querySelector(marker);
    if (!button || !indicator) continue;
    const left = button.offsetLeft, width = button.offsetWidth;
    indicator.style.left = `${left}px`; indicator.style.width = `${width}px`;
    const old = indicators.get(key);
    if (old && (old.left !== left || old.width !== width)) {
      indicators.set(key, { left, width, from: old.left - left, scale: old.width / width, started: performance.now() });
    } else if (!old) indicators.set(key, { left, width });
    const current = indicators.get(key);
    if (!activeTransition && current.started && performance.now() - current.started < 320 && !reducedMotion()) {
      const animation = indicator.animate([{ transform: `translateX(${current.from}px) scaleX(${current.scale})` }, { transform: 'none' }], { duration: 320, easing: ease });
      animation.currentTime = performance.now() - current.started;
    }
  }
}

export function animateWorkspace(s) {
  positionIndicators();
  if (initialShown && lastLoading && !s.loading && !s.stale) {
    timelines.delete('loaded');
    timeline('loaded', document.querySelector('.work-card'), s.view, [{ opacity: .6, transform: 'translateY(5px)' }, { opacity: 1, transform: 'none' }], 220);
  }
  lastLoading = s.loading;
  if (!initialShown && !s.loading && s.data) {
    initialShown = true;
    timeline('initial', document.querySelector('.work-card'), 'initial', [{ opacity: .75, transform: 'translateY(5px)' }, { opacity: 1, transform: 'none' }], 220);
  }
  if (s.detail) {
    timeline('drawer', document.querySelector('.drawer'), s.detail.id, [{ transform: 'translateX(100%)' }, { transform: 'none' }], 300);
    timeline('backdrop', document.querySelector('.drawer-backdrop'), s.detail.id, [{ opacity: 0 }, { opacity: 1 }], 220);
  } else if (lastDetail) { timelines.delete('drawer'); timelines.delete('backdrop'); }
  for (const row of document.querySelectorAll('tr[data-row]')) {
    const value = row.querySelector('.work-state')?.textContent, key = row.dataset.row, previous = rowStates.get(key);
    if (previous && previous !== value) {
      timelines.delete(`row-${key}`); timelines.delete(`status-${key}`);
      timeline(`row-${key}`, row, value, [{ backgroundColor: getComputedStyle(row).getPropertyValue('--accent-soft') }, { backgroundColor: 'transparent' }], 650);
      timeline(`status-${key}`, row.querySelector('.work-state'), value, [{ opacity: 0, transform: 'translateY(4px)' }, { opacity: 1, transform: 'none' }], 240);
    }
    rowStates.set(key, value);
  }
  lastDetail = s.detail?.id;
}

export function showDialog(dialog) {
  dialog.dataset.motion = String(Number(dialog.dataset.motion || 0) + 1);
  delete dialog.dataset.closing;
  dialog.getAnimations().forEach(animation => animation.cancel());
  if (!reducedMotion()) dialog.animate([{ opacity: 0, transform: 'translateY(12px) scale(.98)' }, { opacity: 1, transform: 'none' }], { duration: 260, easing: ease });
}
export async function dismissDrawer() {
  if (reducedMotion()) return;
  const animations = [
    document.querySelector('.drawer')?.animate([{ transform: 'none', opacity: 1 }, { transform: 'translateX(100%)', opacity: .8 }], { duration: 200, easing: 'cubic-bezier(.4,0,1,1)', fill: 'forwards' }),
    document.querySelector('.drawer-backdrop')?.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 200, fill: 'forwards' })
  ];
  await Promise.all(animations.filter(Boolean).map(a => a.finished.catch(() => {})));
}
export async function dismissDialog(dialog) {
  if (!dialog.open || dialog.dataset.closing) return;
  const motion = dialog.dataset.motion;
  dialog.dataset.closing = 'true';
  if (!reducedMotion()) await dialog.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateY(8px) scale(.985)' }], { duration: 170, easing: 'ease-in', fill: 'forwards' }).finished.catch(() => {});
  if (motion !== dialog.dataset.motion) return;
  dialog.close(); dialog.getAnimations().forEach(a => a.cancel()); delete dialog.dataset.closing;
}
window.addEventListener('resize', positionIndicators);

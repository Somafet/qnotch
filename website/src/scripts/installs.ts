// Refreshes the built-in install count from the Worker, on qnot.ch only. If it can't, the built number stays.
import { INSTALLS_URL, installsLabel } from '../lib/installs';

export function refreshInstalls() {
  const spots = document.querySelectorAll<HTMLElement>('[data-installs]');
  if (!spots.length || location.hostname !== new URL(INSTALLS_URL).hostname) return;
  fetch(INSTALLS_URL)
    .then(res => (res.ok ? res.json() : undefined))
    .then(body => {
      const label = installsLabel(body?.installs);
      if (label) spots.forEach(el => { el.textContent = label; });
    })
    .catch(() => {});
}

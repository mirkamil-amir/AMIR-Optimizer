/**
 * After a new version is deployed, a tab opened before it still asks for the old code files of pages it has not shown yet;
 * they no longer exist (404) and the page cannot load (owner, 2026-12-04: the Portfolio reality check "did not work" after
 * a web rebuild). Vite reports this as `vite:preloadError`: load the new version once. A second failure within a minute
 * is shown as an error instead of reloading in a loop.
 */
const KEY = 'matrix:stale-bundle-reload'
const WINDOW_MS = 60_000

export function shouldReloadForStaleBundle(now: number, lastReload: string | null): boolean {
  const last = lastReload ? Number(lastReload) : NaN
  return !(Number.isFinite(last) && now - last < WINDOW_MS)
}

export function installStaleBundleReload(win: Window = window) {
  win.addEventListener('vite:preloadError', (event) => {
    const now = Date.now()
    if (!shouldReloadForStaleBundle(now, win.sessionStorage.getItem(KEY))) return
    win.sessionStorage.setItem(KEY, String(now))
    event.preventDefault()
    win.location.reload()
  })
}

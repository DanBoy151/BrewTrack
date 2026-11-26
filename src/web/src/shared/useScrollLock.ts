let locks = 0
let saved: { overflow: string; paddingRight: string } | null = null

/**
 * Stops the page behind a dialog from scrolling while it is open. Locks nest (a dialog can open another), and the page only
 * scrolls again when the last one is released. Space for the scrollbar is kept so the layout does not jump on desktop.
 * Returns the function that releases this lock.
 */
export function lockScroll(): () => void {
  if (typeof document === 'undefined') return () => {}
  const body = document.body
  if (locks === 0) {
    saved = { overflow: body.style.overflow, paddingRight: body.style.paddingRight }
    const scrollbar = window.innerWidth - document.documentElement.clientWidth
    if (scrollbar > 0) body.style.paddingRight = `${scrollbar}px`
    body.style.overflow = 'hidden'
  }
  locks += 1
  let released = false
  return () => {
    if (released) return
    released = true
    locks -= 1
    if (locks === 0 && saved) {
      body.style.overflow = saved.overflow
      body.style.paddingRight = saved.paddingRight
      saved = null
    }
  }
}

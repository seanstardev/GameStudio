// Resolve the launch once per document, before any Game API client reads state.
const sessions = new WeakMap();

export function readGameHost(view, page) {
  if (!sessions.has(page)) sessions.set(page, resolveHost(view, page));
  return sessions.get(page);
}

function resolveHost(view, page) {
  const text = (page.getElementById('gamestudio-host')?.textContent || '').trim();
  const framed = view.parent != null && view.parent !== view;
  if (!framed && !text) return null;
  const host = text ? JSON.parse(text) : null;
  const modes = host?.modes;
  if (!framed || host?.channel !== 'gamestudio.storage/v1'
      || typeof host.sessionId !== 'string' || !host.sessionId.trim()
      || host.lifecycle !== 'gamestudio.lifecycle/v1'
      || modes?.channel !== 'gamestudio.mode/v1' || modes.requestId !== 'initial'
      || !['published', 'editor'].includes(modes.initialMode)) {
    throw new Error('Invalid game Host session. Reopen the game from its Host.');
  }
  return Object.freeze({...host, modes: Object.freeze({...modes})});
}

// Retired HTML UI: source retained for audit/legacy fixtures; not bundled by build.mjs.
export class StudioLog {
  constructor(element) {
    if (!element) throw new TypeError('Log element is required');
    this.element = element;
    this.entries = [];
    const initial = element.textContent.trim();
    element.replaceChildren();
    element.addEventListener('keydown', event => {
      event.stopPropagation();
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'a') {
        event.preventDefault(); this.selectAll();
      }
    });
    element.addEventListener('keyup', event => event.stopPropagation());
    if (initial) this.append(initial);
  }

  append(message) {
    const element = this.element;
    const top = element.scrollTop, height = element.scrollHeight, follow = top < 32;
    const timestamp = new Date().toLocaleTimeString('en-GB', {hour12:false});
    const text = `[${timestamp}] ${String(message)}`;
    this.entries.unshift(text);
    const row = document.createElement('div');
    row.className = 'log-entry';
    if (/error|failed|failure|blocked/i.test(message)) row.classList.add('log-error');
    else if (/warning|skipped|retry|cancelled/i.test(message)) row.classList.add('log-warning');
    else if (/applied|archived|passed|connected|undid|redid/i.test(message)) row.classList.add('log-success');
    const time = document.createElement('span');
    time.className = 'log-time';
    time.textContent = `[${timestamp}]`;
    const content = document.createElement('span');
    content.className = 'log-message';
    content.textContent = String(message);
    row.append(time, document.createTextNode(' '), content);
    element.prepend(row);
    element.scrollTop = follow ? 0 : top + element.scrollHeight - height;
  }

  text() { return this.entries.join('\n'); }

  selectAll() {
    const selection = window.getSelection();
    const range = document.createRange();
    range.selectNodeContents(this.element);
    selection.removeAllRanges();
    selection.addRange(range);
  }
}

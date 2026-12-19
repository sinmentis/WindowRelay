import { describePopup } from './status.js';
import { DOWNLOAD_URL } from './links.js';

const t = (key, ...subs) => chrome.i18n.getMessage(key, subs) || key;
const $ = id => document.getElementById(id);
const REFRESH_MS = 1000;
const STATE_TIMEOUT_MS = 3000;

for (const el of document.querySelectorAll('[data-i18n]'))
  el.textContent = t(el.dataset.i18n);
document.documentElement.lang = chrome.i18n.getUILanguage();
$('version').textContent = 'v' + chrome.runtime.getManifest().version;

const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
let busy = false;

function getState() {
  const timeout = new Promise(resolve => setTimeout(resolve, STATE_TIMEOUT_MS, null));
  const reply = chrome.runtime.sendMessage({ target: 'background', type: 'getState' }).catch(() => null);
  return Promise.race([reply, timeout]);
}

const ICONS = {
  sound: '<path d="M11 5 6 9H3v6h3l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13"/>',
  speaker: '<path d="M11 5 6 9H3v6h3l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7"/>',
  cast: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
  laptop: '<rect x="4" y="5" width="16" height="10" rx="1.5"/><path d="M2 19h20"/>',
  pause: '<circle cx="12" cy="12" r="9"/><path d="M10 9v6M14 9v6"/>',
  download: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
  alert: '<path d="M10.3 4.2 2.6 18a2 2 0 0 0 1.7 3h15.4a2 2 0 0 0 1.7-3L13.7 4.2a2 2 0 0 0-3.4 0z"/><path d="M12 10v4M12 17.5v.01"/>',
};
let shownIcon;
let shownActions;

function render(view) {
  $('hero').className = view.tone;
  if (shownIcon !== view.icon) {
    shownIcon = view.icon;
    $('icon').innerHTML = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${ICONS[view.icon] || ICONS.cast}</svg>`;
  }
  $('title').textContent = view.title;
  $('detail').textContent = view.detail || '';

  $('rows').replaceChildren(...view.rows.map(row => {
    const item = document.createElement('li');
    const dot = document.createElement('span');
    dot.className = 'dot ' + row.dot;
    const label = document.createElement('span');
    label.className = 'k';
    label.textContent = row.label;
    label.title = row.label;
    const value = document.createElement('span');
    value.className = row.dot === 'no' ? 'v dim' : 'v';
    value.textContent = row.value;
    value.title = row.value;
    item.append(dot, label, value);
    return item;
  }));

  // Rebuild the buttons only when they change, so the 1s refresh keeps hover and keyboard focus
  const key = JSON.stringify(view.actions);
  if (key !== shownActions) {
    const focused = document.activeElement?.dataset?.id;
    shownActions = key;
    $('actions').replaceChildren(...view.actions.map(action => {
      const button = document.createElement('button');
      button.className = action.kind;
      button.dataset.id = action.id;
      button.textContent = action.label;
      button.dataset.disabled = action.disabled ? '1' : '';
      button.addEventListener('click', () => run(action.id, button));
      return button;
    }));
    if (focused) $('actions').querySelector(`[data-id="${focused}"]`)?.focus();
  }
  for (const button of $('actions').children) {
    button.disabled = !!button.dataset.disabled || busy;
    if (!busy) button.removeAttribute('aria-busy');
  }
  $('note').textContent = view.note || '';
  document.body.classList.toggle('has-setup', view.actions.some(action => action.id === 'options'));
}

async function refresh() {
  render(describePopup(await getState(), tab?.id, t));
}

async function run(id, button) {
  if (id === 'options') {
    chrome.runtime.openOptionsPage();
    window.close();
  }
  else if (id === 'download') {
    chrome.tabs.create({ url: DOWNLOAD_URL });
    window.close();
  }
  else if (id === 'toggle' && tab) {
    busy = true;
    button?.setAttribute('aria-busy', 'true');
    await refresh();
    try {
      await chrome.runtime.sendMessage({ target: 'background', type: 'toggle', tabId: tab.id });
    }
    catch (e) {
      console.warn('Unable to reach the background:', e.message);
    }
    busy = false;
    await refresh();
  }
}

$('setup').addEventListener('click', e => { e.preventDefault(); run('options'); });
await refresh();
// Opened by WindowRelay's shortcut right after a cast started: the audio starts and the popup gets out of the way
if (tab) {
  chrome.runtime.sendMessage({ target: 'background', type: 'opened', tabId: tab.id })
    .then(reply => { if (reply?.started) window.close(); else refresh(); })
    .catch(() => { });
}
setInterval(() => { if (!busy) refresh(); }, REFRESH_MS);

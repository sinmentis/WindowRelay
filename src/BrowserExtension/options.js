import { listOutputs } from './sinks.js';
import { DONATE_URL, DOWNLOAD_URL, HOME_URL, ISSUES_URL, PRIVACY_URL } from './links.js';

const t = (key, ...subs) => chrome.i18n.getMessage(key, subs) || key;
const $ = id => document.getElementById(id);

for (const el of document.querySelectorAll('[data-i18n]'))
  el.textContent = t(el.dataset.i18n);
document.documentElement.lang = chrome.i18n.getUILanguage();

let state = null;
let grantMessage = null;
let refreshing = false;

// getState answers within a few seconds even without the host; longer means the background is not running
const BACKGROUND_REPLY_MS = 6000;

async function shortcut() {
  const commands = await chrome.commands.getAll();
  return commands.find(c => c.name === '_execute_action')?.shortcut || t('optionsNoShortcut');
}

function show(el, text, ok) {
  el.textContent = text;
  el.className = ok === undefined ? '' : ok ? 'ok' : 'bad';
}

async function refresh() {
  if (refreshing)
    return;
  refreshing = true;
  try {
    await refreshNow();
  }
  finally {
    refreshing = false;
  }
}

async function getState() {
  const timeout = new Promise(resolve => setTimeout(resolve, BACKGROUND_REPLY_MS, null));
  return Promise.race([chrome.runtime.sendMessage({ target: 'background', type: 'getState' }).catch(() => null), timeout]);
}

async function refreshNow() {
  state = await getState();
  if (!state) {
    // Chrome sometimes leaves an extension's service worker unable to start until it is reloaded
    $('error').hidden = false;
    $('error').textContent = t('errNoBackground');
    return;
  }

  // Without the native host the app is not installed (or was never started to register itself)
  if (!state.hostConnected)
    show($('app'), '○ ' + t('stepAppMissing'), false);
  else if (!state.appConnected)
    show($('app'), '○ ' + t('stepAppStopped'), false);
  else
    show($('app'), '✔ ' + t('optionsAppOk'), true);
  $('appMissing').hidden = state.hostConnected;
  $('appNotRunning').hidden = !state.hostConnected || state.appConnected;
  $('stepApp').classList.toggle('done', state.appConnected);

  if (state.session.active)
    show($('session'), state.session.deviceName ? t('optionsSessionOn', state.session.deviceName) : t('errNoDevice'), !!state.session.deviceName);
  else
    show($('session'), t('errNoSession'));

  show($('capture'), state.capturingTabId !== null ? t('optionsCaptureOn', state.capturingTitle || '') : t('optionsCaptureOff'),
    state.capturingTabId !== null ? true : undefined);

  const named = await listDevices();
  show($('devicesState'), named ? '✔ ' + t('stepDone') : '○ ' + t('stepTodo'), named || undefined);
  $('stepDevices').classList.toggle('done', named);
  if (named) {
    grantMessage = null;
    if (state.lastError === t('errPermission')) {
      state.lastError = null;
      chrome.runtime.sendMessage({ target: 'background', type: 'clearError' }).catch(() => {});
    }
  }
  const message = grantMessage || state.lastError;
  $('error').hidden = !message;
  $('error').textContent = message || '';
}

async function listDevices() {
  const outputs = (await listOutputs()).filter(d => d.label);
  const list = $('devices');
  list.replaceChildren();
  $('grant').hidden = outputs.length > 0;
  $('grantHint').hidden = outputs.length > 0;
  for (const output of outputs) {
    const li = document.createElement('li');
    li.textContent = output.label;
    if (state?.session.deviceName && output.label.toLowerCase().includes(state.session.deviceName.toLowerCase()))
      li.className = 'match';
    list.append(li);
  }
  return outputs.length > 0;
}

// The microphone permission is what makes the browser reveal output names. On a PC without any
// microphone getUserMedia fails before prompting, so the permission has to be set in site settings.
function openSiteSettings() {
  const scheme = navigator.userAgent.includes(' Edg/') ? 'edge' : 'chrome';
  chrome.tabs.create({ url: `${scheme}://settings/content/siteDetails?site=${encodeURIComponent(location.origin)}` });
}

$('grant').addEventListener('click', async () => {
  try {
    const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    stream.getTracks().forEach(track => track.stop());
  }
  catch (e) {
    if (e.name === 'NotFoundError' || e.name === 'NotReadableError' || e.name === 'NotAllowedError') {
      grantMessage = t(e.name === 'NotAllowedError' ? 'errGrantBlocked' : 'errNoMicrophone');
      openSiteSettings();
    }
    else {
      grantMessage = t('errGrant', e.message);
    }
  }
  await refresh();
});
$('grantSettings').addEventListener('click', e => { e.preventDefault(); openSiteSettings(); });

$('version').textContent = 'v' + chrome.runtime.getManifest().version;
$('welcome').hidden = new URLSearchParams(location.search).get('welcome') !== '1';
$('download').href = DOWNLOAD_URL;
$('learnMore').href = HOME_URL;
$('home').href = HOME_URL;
$('issues').href = ISSUES_URL;
$('privacy').href = PRIVACY_URL;
if (DONATE_URL) {
  $('donate').href = DONATE_URL;
  $('donate').hidden = false;
}
$('how2').textContent = t('optionsHow2', await shortcut());
await refresh();
setInterval(refresh, 2000);

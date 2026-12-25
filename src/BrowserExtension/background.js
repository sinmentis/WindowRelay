// Sends the audio of one browser tab to the TV chosen in WindowRelay.
// The tab is captured with chrome.tabCapture (its local playback is muted by the browser) and
// played again from an offscreen document on the TV's audio output (AudioContext.setSinkId).
// WindowRelay is reached through the native messaging host it registers.

import { UNINSTALL_URL } from './links.js';

const HOST_NAME = 'com.sinmentis.windowrelay';
const RECONNECT_MS = 10000;
// A cold start of the host (launch, pipe, hello, session) can take a few seconds
const SESSION_WAIT_MS = 5000;
const OFFSCREEN_REPLY_MS = 2000;
// Timers die with the service worker; an alarm wakes it up again to reconnect
const WATCHDOG_ALARM = 'reconnect';
const WATCHDOG_MINUTES = 1;
// WindowRelay presses the action shortcut right after a cast starts: a popup opened within this
// time starts the tab's audio by itself and closes, so the shortcut still starts audio in one press.
const AUTO_START_MS = 10000;

const state = {
  hostConnected: false,
  appConnected: false,
  session: { active: false, deviceName: null },
  capturingTabId: null,
  capturingTitle: null,
  lastError: null,
  lastErrorTabId: null,
  lastErrorCode: null,
};

let port = null;
let portSettled = Promise.resolve();
let settlePort = () => { };
let reconnectTimer = null;
let creatingOffscreen = null;
let stateWaiters = [];
let autoStartUntil = 0;
const restored = restoreCapture().catch(e => console.warn('Unable to restore the capture state:', e.message));

const t = (key, ...subs) => chrome.i18n.getMessage(key, subs) || key;

// --- Native host ---------------------------------------------------------------------------

function connect() {
  if (port)
    return;
  clearTimeout(reconnectTimer);
  reconnectTimer = null;

  // Settles on the host's first message, or when it turns out not to be installed
  portSettled = new Promise(resolve => { settlePort = resolve; });
  try {
    port = chrome.runtime.connectNative(HOST_NAME);
  }
  catch (e) {
    onHostGone(e.message);
    return;
  }
  state.hostConnected = true;
  port.onMessage.addListener(message => {
    settlePort();
    onHostMessage(message);
  });
  port.onDisconnect.addListener(() => onHostGone(chrome.runtime.lastError?.message));
}

function onHostGone(reason) {
  settlePort();
  port = null;
  state.hostConnected = false;
  state.appConnected = false;
  state.session = { active: false, deviceName: null };
  if (reason)
    console.warn('WindowRelay host disconnected:', reason);
  notifyWaiters();
  stopCapture('host');
  reconnectTimer = setTimeout(connect, RECONNECT_MS);
}

function send(message) {
  try {
    port?.postMessage(message);
  }
  catch (e) {
    console.warn('Unable to reach WindowRelay:', e.message);
  }
}

async function onHostMessage(message) {
  switch (message?.type) {
    case 'bridge':
      state.appConnected = !!message.connected;
      if (!state.appConnected) {
        state.session = { active: false, deviceName: null };
        // WindowRelay exited or crashed: nothing will end this capture, so the tab would stay muted
        await stopCapture('app gone');
      }
      else {
        reportCapture();
        reportStatus();
      }
      break;

    case 'query':
      reportStatus();
      break;

    case 'stop':
      await stopCapture('app');
      break;

    case 'session': {
      const previous = state.session;
      state.session = { active: !!message.active, deviceName: message.deviceName || null };
      // Only the cast browser is told the TV output, so only it arms the auto-start
      if (!state.session.active || !state.session.deviceName)
        autoStartUntil = 0;
      else if (!previous.active || !previous.deviceName)
        autoStartUntil = Date.now() + AUTO_START_MS;
      if (state.capturingTabId !== null) {
        if (!state.session.active || !state.session.deviceName)
          await stopCapture('session');
        else if (state.session.deviceName !== previous.deviceName)
          await switchSink(state.session.deviceName);
      }
      break;
    }
  }
  notifyWaiters();
}

/** Waits until WindowRelay has told us about its session (or the timeout elapses). */
function waitForSession() {
  if (state.appConnected && state.session.active)
    return Promise.resolve();
  return new Promise(resolve => {
    const timer = setTimeout(done, SESSION_WAIT_MS);
    function done() {
      clearTimeout(timer);
      stateWaiters = stateWaiters.filter(w => w !== check);
      resolve();
    }
    function check() {
      if (state.appConnected && state.session.active)
        done();
    }
    stateWaiters.push(check);
  });
}

function notifyWaiters() {
  for (const waiter of [...stateWaiters])
    waiter();
}

function reportCapture() {
  send({ type: 'capture', active: state.capturingTabId !== null, title: state.capturingTitle });
}

// Lets WindowRelay's setup guide show what is still missing, and press the shortcut for the user.
async function reportStatus() {
  const commands = await chrome.commands.getAll().catch(() => []);
  const shortcut = commands.find(c => c.name === '_execute_action')?.shortcut || '';
  send({ type: 'status', shortcut, devices: await devicePermission(), id: chrome.runtime.id, version: chrome.runtime.getManifest().version });
}

/** The microphone permission is what makes the browser reveal audio output names. */
let permissionStatus = null;
async function devicePermission() {
  try {
    if (!permissionStatus) {
      permissionStatus = await navigator.permissions.query({ name: 'microphone' });
      permissionStatus.onchange = () => reportStatus();
    }
    return permissionStatus.state;
  }
  catch {
    return 'unknown';
  }
}

// --- Offscreen document ----------------------------------------------------------------------

async function hasOffscreen() {
  const contexts = await chrome.runtime.getContexts({ contextTypes: ['OFFSCREEN_DOCUMENT'] });
  return contexts.length > 0;
}

async function ensureOffscreen() {
  if (await hasOffscreen())
    return;
  if (!creatingOffscreen) {
    creatingOffscreen = chrome.offscreen.createDocument({
      url: 'offscreen.html',
      reasons: ['USER_MEDIA'],
      justification: 'Plays the captured tab audio on the TV audio output chosen in WindowRelay.',
    }).finally(() => { creatingOffscreen = null; });
  }
  await creatingOffscreen;
}

function toOffscreen(message) {
  return chrome.runtime.sendMessage({ target: 'offscreen', ...message });
}

// --- Capture ---------------------------------------------------------------------------------

/**
 * Starts or stops sending a tab's audio.
 * @param {boolean} fromPopup Errors are shown in the popup instead of opening the options page.
 */
async function toggleCapture(tab, fromPopup = false) {
  await restored;
  if (state.capturingTabId === tab.id) {
    await stopCapture('user');
    return;
  }

  // Ask for the stream before any other await: the grant comes from this user gesture
  let streamId;
  try {
    streamId = await chrome.tabCapture.getMediaStreamId({ targetTabId: tab.id });
  }
  catch (e) {
    return fail(tab, t('errCapture', e.message), false, 'capture');
  }

  const setup = !fromPopup;
  connect();
  await waitForSession();
  if (!state.hostConnected)
    return fail(tab, t('errNoHost'), setup, 'host');
  if (!state.appConnected)
    return fail(tab, t('errNoApp'), setup, 'app');
  if (!state.session.active)
    return fail(tab, t('errNoSession'), false, 'session');
  if (!state.session.deviceName)
    return fail(tab, t('errNoDevice'), false, 'device');

  if (state.capturingTabId !== null)
    await stopCapture('switch');

  await ensureOffscreen();
  const result = await toOffscreen({ type: 'start', streamId, deviceName: state.session.deviceName });
  if (!result?.ok) {
    await closeOffscreenIfIdle();
    if (result?.code === 'permission')
      return fail(tab, t('errPermission'), setup, 'permission');
    if (result?.code === 'device')
      return fail(tab, t('errDevice', state.session.deviceName), setup, 'device');
    return fail(tab, t('errCapture', result?.error || 'unknown'), false, 'capture');
  }

  state.capturingTabId = tab.id;
  state.capturingTitle = tab.title || null;
  clearError();
  await chrome.storage.session.set({ capturingTabId: tab.id, capturingTitle: state.capturingTitle });
  await showActive(tab.id, true);
  reportCapture();
}

async function stopCapture(reason) {
  const tabId = state.capturingTabId;
  if (tabId === null)
    return;

  state.capturingTabId = null;
  state.capturingTitle = null;
  await chrome.storage.session.remove(['capturingTabId', 'capturingTitle']);
  try {
    if (await hasOffscreen())
      await toOffscreen({ type: 'stop' });
  }
  catch (e) {
    console.warn('Unable to stop the capture:', e.message);
  }
  await closeOffscreenIfIdle();
  await showActive(tabId, false);
  await leaveWindowFullscreen();
  reportCapture();
  console.info('Tab audio capture stopped:', reason);
}

// --- Fullscreen ------------------------------------------------------------------------------
// While a tab is captured, Chrome keeps the page's fullscreen inside the tab instead of covering
// the screen. Since WindowRelay mirrors the whole window to the TV, the browser window itself is
// made fullscreen while the page is, and restored afterwards.

chrome.tabCapture.onStatusChanged.addListener(async info => {
  await restored;
  if (info.tabId !== state.capturingTabId)
    return;
  if (info.status === 'active' && info.fullscreen)
    await enterWindowFullscreen(info.tabId);
  else
    await leaveWindowFullscreen();
});

async function enterWindowFullscreen(tabId) {
  try {
    const tab = await chrome.tabs.get(tabId);
    const win = await chrome.windows.get(tab.windowId);
    if (win.state === 'fullscreen')
      return;
    await chrome.storage.session.set({ fullscreenWindow: { id: win.id, state: win.state } });
    await chrome.windows.update(win.id, { state: 'fullscreen' });
  }
  catch (e) {
    console.warn('Unable to make the window fullscreen:', e.message);
  }
}

async function leaveWindowFullscreen() {
  const { fullscreenWindow } = await chrome.storage.session.get('fullscreenWindow');
  if (!fullscreenWindow)
    return;
  await chrome.storage.session.remove('fullscreenWindow');
  try {
    await chrome.windows.update(fullscreenWindow.id, { state: fullscreenWindow.state });
  }
  catch (e) {
    console.warn('Unable to restore the window:', e.message);
  }
}

async function switchSink(deviceName) {
  const result = await toOffscreen({ type: 'setSink', deviceName });
  if (!result?.ok) {
    setError(t('errDevice', deviceName), state.capturingTabId, 'device');
    await stopCapture('device');
  }
}

async function closeOffscreenIfIdle() {
  if (state.capturingTabId === null && await hasOffscreen())
    await chrome.offscreen.closeDocument().catch(() => { });
}

/** Recovers the capture state after the service worker was restarted. */
async function restoreCapture() {
  const saved = await chrome.storage.session.get(['capturingTabId', 'capturingTitle']);
  if (saved.capturingTabId === undefined)
    return;

  let capturing = false;
  if (await hasOffscreen()) {
    const timeout = new Promise(resolve => setTimeout(resolve, OFFSCREEN_REPLY_MS, null));
    const status = await Promise.race([toOffscreen({ type: 'status' }).catch(() => null), timeout]);
    capturing = !!status?.capturing;
  }
  if (capturing) {
    state.capturingTabId = saved.capturingTabId;
    state.capturingTitle = saved.capturingTitle || null;
  }
  else {
    await chrome.storage.session.remove(['capturingTabId', 'capturingTitle']);
    await showActive(saved.capturingTabId, false);
  }
}

// --- Feedback --------------------------------------------------------------------------------

async function showActive(tabId, active) {
  try {
    await chrome.action.setBadgeBackgroundColor({ tabId, color: '#2ea44f' });
    await chrome.action.setBadgeText({ tabId, text: active ? 'TV' : '' });
    await chrome.action.setTitle({ tabId, title: active ? t('actionActive') : t('extName') });
  }
  catch {
    // The tab is gone
  }
}

function setError(message, tabId, code) {
  state.lastError = message;
  state.lastErrorTabId = tabId ?? null;
  state.lastErrorCode = code || null;
}

function clearError() {
  setError(null, null, null);
}

async function fail(tab, message, openOptions, code) {
  setError(message, tab.id, code);
  console.warn(message);
  try {
    await chrome.action.setBadgeBackgroundColor({ tabId: tab.id, color: '#d1242f' });
    await chrome.action.setBadgeText({ tabId: tab.id, text: '!' });
    await chrome.action.setTitle({ tabId: tab.id, title: message });
    setTimeout(() => {
      if (state.capturingTabId !== tab.id)
        showActive(tab.id, false);
    }, 8000);
  }
  catch {
  }
  if (openOptions)
    chrome.runtime.openOptionsPage();
}

// --- Events ----------------------------------------------------------------------------------

/** Starts the tab's audio when the popup was opened right after a cast started (see AUTO_START_MS). */
async function autoStart(tabId) {
  await restored;
  connect();
  await waitForSession();
  if (Date.now() >= autoStartUntil || state.capturingTabId === tabId)
    return false;
  autoStartUntil = 0;
  const tab = await chrome.tabs.get(tabId);
  await toggleCapture(tab, true).catch(e => fail(tab, t('errCapture', e.message), false, 'capture'));
  return state.capturingTabId === tabId;
}

chrome.tabs.onRemoved.addListener(tabId => {
  if (tabId === state.capturingTabId)
    stopCapture('tab closed');
});

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message?.target !== 'background')
    return;

  if (message.type === 'ended') {
    stopCapture('track ended');
  }
  else if (message.type === 'clearError') {
    clearError();
  }
  else if (message.type === 'opened') {
    autoStart(message.tabId)
      .catch(e => { console.warn('Unable to start the tab audio:', e.message); return false; })
      .then(started => sendResponse({ started }));
    return true;
  }
  else if (message.type === 'toggle') {
    chrome.tabs.get(message.tabId)
      .then(tab => toggleCapture(tab, true).catch(e => fail(tab, t('errCapture', e.message), false, 'capture')))
      .catch(e => console.warn('Unable to toggle the capture:', e.message))
      .finally(() => sendResponse({ ok: true }));
    return true;
  }
  else if (message.type === 'getState') {
    connect();
    const settled = Promise.race([portSettled, new Promise(resolve => setTimeout(resolve, 1500))]);
    Promise.all([restored, settled]).then(() => sendResponse({ ...state, session: { ...state.session } }));
    return true;
  }
});

// First install: the extension does nothing without the desktop app, so walk the user through setup
chrome.runtime.onInstalled.addListener(details => {
  connect();
  if (details.reason === 'install')
    chrome.tabs.create({ url: chrome.runtime.getURL('options.html?welcome=1') });
});
chrome.runtime.setUninstallURL(UNINSTALL_URL).catch(() => { });
chrome.runtime.onStartup.addListener(connect);
chrome.alarms.onAlarm.addListener(alarm => {
  if (alarm.name === WATCHDOG_ALARM)
    connect();
});
chrome.alarms.get(WATCHDOG_ALARM).then(alarm => {
  if (!alarm)
    chrome.alarms.create(WATCHDOG_ALARM, { periodInMinutes: WATCHDOG_MINUTES });
});
connect();

// Turns the background state into what the toolbar popup shows for the current tab.
// Kept free of chrome.* calls so it can be tested with plain Node.

/**
 * @param {object|null} state Background state (null when the background did not answer).
 * @param {number|undefined} tabId The tab the popup was opened on.
 * @param {(key: string, ...subs: string[]) => string} t Message lookup.
 */
export function describePopup(state, tabId, t) {
  const none = '—';
  if (!state) {
    return {
      tone: 'bad', icon: 'alert', title: t('popupNoBackgroundTitle'), detail: t('errNoBackground'),
      rows: [], actions: [{ id: 'options', label: t('popupSetup'), kind: 'sec' }],
    };
  }

  const session = state.session || {};
  const sendingHere = state.capturingTabId !== null && state.capturingTabId === tabId;
  const sendingElsewhere = state.capturingTabId !== null && !sendingHere;
  const errorHere = !!state.lastError && state.lastErrorTabId === tabId;

  const app = !state.hostConnected ? ['bad', t('stepAppMissing')]
    : !state.appConnected ? ['warn', t('stepAppStopped')]
      : ['ok', t('optionsAppOk')];
  const casting = state.appConnected && session.active;
  const deviceMissing = errorHere && state.lastErrorCode === 'device';
  const device = !casting ? ['no', none]
    : !session.deviceName ? ['warn', t('popupDeviceNone')]
      : deviceMissing ? ['bad', t('popupDeviceMissing')]
        : ['ok', session.deviceName];
  const rows = [
    { dot: app[0], label: t('popupRowApp'), value: app[1] },
    { dot: casting ? 'ok' : 'no', label: t('popupRowSession'), value: !state.appConnected ? none : casting ? t('popupSessionOn') : t('popupSessionOff') },
    { dot: device[0], label: t('popupRowDevice'), value: device[1] },
    { dot: sendingHere ? 'ok' : 'no', label: t('popupRowTab'), value: sendingHere ? t('popupTabOn') : t('popupTabOff') },
  ];

  const send = disabled => ({ id: 'toggle', label: t('popupSend'), kind: 'go', disabled });
  const view = (tone, icon, title, detail, actions, note) => ({ tone, icon, title, detail, rows, actions, note: note || null });

  if (sendingHere)
    return view('on', 'sound', t('popupSendingTitle'), state.capturingTitle || '', [{ id: 'toggle', label: t('popupStop'), kind: 'stop' }]);
  if (!state.hostConnected)
    return view('bad', 'download', t('popupNoHostTitle'), t('popupNoHostText'), [{ id: 'download', label: t('stepAppDownload'), kind: 'go' }]);
  if (!state.appConnected)
    return view('warn', 'pause', t('popupNoAppTitle'), t('popupNoAppText'), [send(true)], t('popupNoteNoApp'));
  if (!session.active)
    return view('idle', 'cast', t('popupNoSessionTitle'), t('popupNoSessionText'), [send(true)], t('popupNoteNoSession'));
  if (!session.deviceName)
    return view('warn', 'speaker', t('popupNoDeviceTitle'), t('errNoDevice'), [send(true)]);
  if (errorHere)
    return view('bad', 'alert', t('popupErrorTitle'), state.lastError,
      [{ id: 'toggle', label: t('popupRetry'), kind: 'go' }, { id: 'options', label: t('popupSetup'), kind: 'sec' }]);
  return view('idle', 'laptop', t('popupLocalTitle'), t('popupLocalText'), [send(false)],
    sendingElsewhere ? t('popupNoteSwitch', state.capturingTitle || '') : null);
}

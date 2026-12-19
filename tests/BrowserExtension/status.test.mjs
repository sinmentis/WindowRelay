// Run with: node --test tests/BrowserExtension/status.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { describePopup } from '../../src/BrowserExtension/status.js';

const t = (key, ...subs) => [key, ...subs].join(':');
const ready = (extra = {}) => ({
  hostConnected: true, appConnected: true, session: { active: true, deviceName: 'LG TV' },
  capturingTabId: null, capturingTitle: null, lastError: null, lastErrorTabId: null, lastErrorCode: null, ...extra,
});
const action = view => view.actions[0];

test('the tab being sent offers to stop', () => {
  const view = describePopup(ready({ capturingTabId: 7, capturingTitle: 'Movie' }), 7, t);
  assert.equal(view.tone, 'on');
  assert.equal(view.detail, 'Movie');
  assert.deepEqual([action(view).id, action(view).kind], ['toggle', 'stop']);
});

test('another tab being sent is named and can be switched to this one', () => {
  const view = describePopup(ready({ capturingTabId: 3, capturingTitle: 'YouTube' }), 7, t);
  assert.equal(view.tone, 'idle');
  assert.equal(action(view).disabled, false);
  assert.equal(view.note, 'popupNoteSwitch:YouTube');
});

test('sending is unavailable until WindowRelay casts with a TV output', () => {
  assert.equal(action(describePopup(ready({ session: { active: false } }), 7, t)).disabled, true);
  assert.equal(action(describePopup(ready({ session: { active: true, deviceName: null } }), 7, t)).disabled, true);
  assert.equal(action(describePopup(ready({ appConnected: false }), 7, t)).disabled, true);
});

test('a missing app links to the download instead', () => {
  const view = describePopup(ready({ hostConnected: false, appConnected: false }), 7, t);
  assert.equal(view.tone, 'bad');
  assert.equal(action(view).id, 'download');
});

test("only this tab's error is shown, with the device flagged", () => {
  const error = { lastError: 'no LG TV', lastErrorTabId: 7, lastErrorCode: 'device' };
  const here = describePopup(ready(error), 7, t);
  assert.equal(here.detail, 'no LG TV');
  assert.equal(here.rows.find(r => r.label === 'popupRowDevice').dot, 'bad');
  assert.equal(describePopup(ready(error), 8, t).tone, 'idle');
});

test('a background that does not answer points to the setup guide', () => {
  const view = describePopup(null, 7, t);
  assert.equal(view.title, 'popupNoBackgroundTitle');
  assert.equal(action(view).id, 'options');
});

// Run with: node --test tests/BrowserExtension/sinks.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { matchOutput } from '../../src/BrowserExtension/sinks.js';

const output = label => ({ deviceId: label, label });

test('an exact name wins over a longer name listed first', () => {
  const outputs = [output('LG TV (HDMI) 2'), output('LG TV (HDMI)')];
  assert.equal(matchOutput(outputs, 'lg tv (hdmi)')?.label, 'LG TV (HDMI)');
});

test('among near matches the closest name is chosen, not the first', () => {
  const outputs = [output('LG TV SoundBar Extra (HDMI)'), output('LG TV (HDMI)')];
  assert.equal(matchOutput(outputs, 'LG TV')?.label, 'LG TV (HDMI)');
});

test('a browser label shorter than the Windows name still matches', () => {
  const outputs = [output('Speakers'), output('LG TV')];
  assert.equal(matchOutput(outputs, 'LG TV (NVIDIA High Definition Audio)')?.label, 'LG TV');
});

test('no name or no similar output gives no match', () => {
  const outputs = [output('Speakers'), output('')];
  assert.equal(matchOutput(outputs, ''), null);
  assert.equal(matchOutput(outputs, 'LG TV'), null);
});

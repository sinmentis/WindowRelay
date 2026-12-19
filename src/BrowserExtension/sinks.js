// Maps a Windows audio endpoint name (as shown by WindowRelay) to the browser's output device ID.
// Browser device IDs are hashed per origin, so names are the only shared key. Names are only
// exposed once the extension has been allowed to use the microphone (see the options page).

const VIRTUAL_IDS = new Set(['default', 'communications']);

export async function listOutputs() {
  const devices = await navigator.mediaDevices.enumerateDevices();
  return devices.filter(d => d.kind === 'audiooutput' && !VIRTUAL_IDS.has(d.deviceId));
}

/** @returns {Promise<{id?: string, code?: 'permission' | 'device'}>} */
export async function findSink(deviceName) {
  const outputs = (await listOutputs()).filter(d => d.label);
  if (outputs.length === 0)
    return { code: 'permission' };

  const match = matchOutput(outputs, deviceName);
  return match ? { id: match.deviceId } : { code: 'device' };
}

/**
 * Picks the output whose label is the Windows endpoint name. Labels can differ slightly from it
 * (browsers may add or drop a suffix), so near matches are accepted, the closest in length first.
 */
export function matchOutput(outputs, deviceName) {
  const wanted = normalize(deviceName);
  if (!wanted)
    return null;

  const named = outputs.filter(d => normalize(d.label));
  const exact = named.find(d => normalize(d.label) === wanted);
  if (exact)
    return exact;

  let candidates = named.filter(d => normalize(d.label).includes(wanted));
  if (candidates.length === 0)
    candidates = named.filter(d => wanted.includes(normalize(d.label)));
  const distance = d => Math.abs(normalize(d.label).length - wanted.length);
  return candidates.sort((a, b) => distance(a) - distance(b))[0] ?? null;
}

function normalize(name) {
  return (name || '').trim().toLowerCase();
}

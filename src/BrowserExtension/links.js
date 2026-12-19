// Where the extension sends people: the desktop app is required, so the download link matters most.

export const HOME_URL = 'https://github.com/sinmentis/WindowRelay';
export const DOWNLOAD_URL = `${HOME_URL}/releases/latest/download/WindowRelay.msi`;
export const ISSUES_URL = `${HOME_URL}/issues`;
export const PRIVACY_URL = `${HOME_URL}/blob/main/PRIVACY.md`;
// Shown on the options page only when set
export const DONATE_URL = 'https://ko-fi.com/sinmentis';

export const UNINSTALL_URL = `${ISSUES_URL}/new?labels=feedback&title=${encodeURIComponent('Feedback: tab audio extension uninstalled')}`
  + `&body=${encodeURIComponent('What made you remove the extension? Anything that did not work or was confusing?\n\n')}`;

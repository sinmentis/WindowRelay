# Publishing the browser extension to the stores

Every `v*` tag runs `.github/workflows/release.yml`. After the GitHub Release is published, two
independent jobs submit the same extension zip (manifest `key` removed by `Installer/pack-extension.ps1`):

- **chrome-web-store**: uploads to the Chrome Web Store item `pincbjilcflkjbklinjlleemmddhojhb` and
  submits it for review. It goes live automatically once approved.
- **edge-add-ons**: uploads to Microsoft Edge Add-ons and submits it for certification.

Each job is skipped until its settings below exist, and a store failure never affects the GitHub Release.
The extension version comes from `src/BrowserExtension/manifest.json`; the stores reject a version they
have already seen, so it must be bumped with every release (see the release steps).

## Chrome Web Store (OAuth refresh token)

The job trades a refresh token of the Google account that owns the store item for a short-lived access
token. Everything is set up in the browser once.

1. In the [Google Cloud Console](https://console.cloud.google.com/), create a project and enable the
   **Chrome Web Store API**.
2. Open **Google Auth Platform** (OAuth consent screen): choose **External**, fill in the app name and
   your email, then under **Audience** click **Publish app** so the app is *In production*.
   While it stays *Testing*, refresh tokens expire after 7 days. No Google verification is needed: the
   app is only used by you, and the "unverified app" warning can be skipped with **Continue**.
3. Under **Clients**, create an OAuth client of type **Web application** with the authorized redirect URI
   `https://developers.google.com/oauthplayground`. Note the client ID and secret.
4. Open the [OAuth 2.0 Playground](https://developers.google.com/oauthplayground), click the settings
   gear, tick **Use your own OAuth credentials** and enter the client ID and secret. In
   **Input your own scopes** enter `https://www.googleapis.com/auth/chromewebstore`, click
   **Authorize APIs**, sign in with the account that owns the store item, then
   **Exchange authorization code for tokens** and copy the **refresh token**.
5. Copy the **publisher ID** from **Publisher > Settings** in the
   [Developer Dashboard](https://chrome.google.com/webstore/devconsole/) (an ID, not the display name).
6. In GitHub, **Settings > Secrets and variables > Actions**, add the secrets `CWS_CLIENT_ID`,
   `CWS_CLIENT_SECRET` and `CWS_REFRESH_TOKEN`, then the variable `CWS_PUBLISHER_ID`. Adding the
   variable turns the job on.

The refresh token can manage every item of the account. If it leaks, or the job reports
`invalid_grant`, revoke it under the Google account's **Security > Third-party connections** and
repeat step 4.

## Microsoft Edge Add-ons

Only applies once the extension has been published on Edge Add-ons through Partner Center (the API
cannot create a product).

1. In [Partner Center](https://partner.microsoft.com/dashboard/microsoftedge/), open **Publish API**,
   enable the new experience if asked, and click **Create API credentials**. API keys expire; renew
   them there and update the secret.
2. Copy the **Product ID** from the extension's overview page.
3. In GitHub, add the variable `EDGE_PRODUCT_ID` and the secrets `EDGE_CLIENT_ID` and `EDGE_API_KEY`.

## Checking a submission

To verify credentials without releasing, run **Check store credentials** from the Actions tab
(`.github/workflows/store-check.yml`); it only fetches the item status.

The job summary shows the submitted state. Review progress and rejections appear in the respective
dashboard. To retry after a failure, re-run the failed store job from the workflow run.

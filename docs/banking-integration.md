# Read-only banking integration for Alfred

Research note, 20 December 2026. No account or production API was accessed.

**Recommendation.** Start with a read-only Open Banking proof of concept. The owner previously connected successfully through Open Banking. The name alone does not identify which intermediary was used. Reuse that provider if confirmed and still suitable. Otherwise, evaluate Enable Banking first. Keep the sync button disabled until the consent flow and account reads have been tested.

## Sync and consent

- Prefer a free personal-use provider. The previous provider remains unconfirmed. [Enable Banking's terms](https://enablebanking.com/terms/) allow restricted personal access to the user's own linked accounts. Confirm zero recurring cost and any usage limits before connecting. No paid plan has been approved.
- Aim for one background refresh approximately every 24 hours while consent is valid. Show the last successful sync time and keep existing data visible if a refresh fails. Respect bank limits, back off on temporary errors and avoid duplicate imports.
- [Enable Banking describes typical background limits and consent lifetimes](https://enablebanking.com/knowledge-base). Many banks permit four background fetches daily and most consents last up to six months. Verify Nykredit's actual limits in the trial and use the returned expiry date.
- Show the upcoming expiry and **Forny samtykke** in Økonomi. If consent expires or is revoked, pause automatic reads and mark data as outdated. The owner starts renewal manually and authenticates through the bank's MitID or mobile app flow. Resume after successful authorisation and account matching. If cancelled, keep the renewal action available. Never automate MitID.

## Proposed phone reminder and renewal flow

1. A server job checks session status before the daily sync. Use the returned `valid_until` to offer renewal ahead of expiry. [Enable Banking documents early expiry](https://enablebanking.com/docs/faq/) too. Handle `EXPIRED_SESSION` explicitly, even before the expected date. A generic HTTP 401 alone does not establish expiry.
2. Show a persistent reminder in Økonomi. If the owner opted in, also send one discreet phone notification per renewal event, for example “Åbn Alfred for at gennemgå din forbindelse”. Include no balances, account identifiers, tokens or authorisation URLs. Suppress duplicate reminders and clear them after renewal. Respect a deliberate disconnect.
3. Tapping the reminder opens Alfred. Require sign-in and show the connection and requested read access. Only the owner's explicit **Forny samtykke** action starts a fresh provider authorisation. Neither scheduled jobs nor notification delivery or opening may trigger bank or MitID approval prompts. Never approve an unexpected request.
4. [Enable Banking's Danish guidance](https://enablebanking.com/docs/markets/dk) describes app-to-app redirection when MitNykredit is installed on the initiating device and a MitID redirect otherwise. The same guidance applies to Spar Nord. Test both paths on the phone, including the return from the bank. Verify the callback against the initiating session and single-use state before accepting it. On failure, return to Alfred with an explicit retry option.

[Apple's Web Push requirements](https://developer.apple.com/documentation/usernotifications/sending-web-push-notifications-in-web-apps-and-browsers) include an iPhone running iOS 16.4 or later, Alfred added to the Home Screen, a service worker and notification permission requested through a user gesture. Serve Alfred over HTTPS and register the push subscription only after opt-in. If push is unavailable, denied or missed, retain the in-app reminder and allow renewal from the browser. Confirm scheduled reads continue independently of whether the phone is online.

## Provider trial

[Enable Banking's Danish coverage notes](https://enablebanking.com/docs/markets/dk) explicitly cover Spar Nord as a Nykredit brand and describe authentication via bank app or MitID. Its [restricted production mode](https://enablebanking.com/docs/api/linked-accounts) supports individual non-commercial use with the developer's own linked accounts. This makes it a concrete candidate. The [provider FAQ](https://enablebanking.com/docs/faq) describes commercial pricing. Confirm applicable terms, costs and limits for the restricted application before relying on ongoing access.

1. Use sandbox data to test consent redirects, read-only account discovery, balances and transaction retrieval. Keep credentials and session tokens outside Git and logs.
2. With the owner's approval, link one eligible account in restricted mode. Select the current Danish retail institution from the provider's directory. Let the owner authenticate with the bank. Never collect bank credentials or initiate payments.
3. Check balances, available history, pending versus booked items, duplicate-free refresh and consent revocation. Test reconnection without duplicating accounts because provider account IDs may change between sessions. Record only non-sensitive findings.

## Bank identity and access

[Spar Nord still uses both customer-facing names](https://www.sparnord.dk/find-spar-nord/). [Nykredit reports completion of the merger and IT migration](https://www.nykredit.com/siteassets/ir/files/financial-reporting/financial-reports/nykredit/2026/nykredit_q3_26_2026-11-04_en.pdf#page=15). On 7 April 2026, [BEC confirmed the API migration](https://apiportal.prod.bec.dk/openbanking/sandbox/changelog). New consents for both customer groups go through Nykredit at psd2api32.prod.bec.dk. The old Spar Nord endpoint rejects requests. Keep the display name separate from the provider's institution identifier.

[BEC limits production access](https://apiportal.prod.bec.dk/openbanking/sandbox/production-environment) to authorised third-party providers. Onboarding includes certificate registration and licence validation. Customers also authenticate to approve consent. A personal bank login alone cannot establish a direct PSD2 integration. [Finanstilsynet describes Danish AISP authorisation](https://www.finanstilsynet.dk/ansoeg-og-indberet/ansoegningsskemaer/ansoegning-om-tilladelse-til-at-udbyde-kontooplysningstjenester). This note does not determine Alfred's regulatory status.

## Optional CSV fallback

Consider file import only if the trial cannot cover an account or historical period. It is not a prerequisite for the provider trial.

[Nykredit's retail guide](https://www.nykredit.dk/kundeservice/mitnykredit---netbanken/hvordan-henter-jeg-selv-kontoudskrifter-via-netbanken/) documents a CSV download. In netbank, open **Konti og kort → Konti**, select an account, choose **Gem posteringer som fil**, set the period, CSV format and export fields, then download. Repeat per account.

The exact Spar Nord retail menu, available fields, delimiter, encoding, transaction IDs and balance coverage remain unverified. Confirm the layout using a synthetic example before fixing a parser.

1. Preview the selected account and column mapping. Require booking date, description and signed amount. Confirm currency separately if absent.
2. Flag invalid rows and overlapping imports. Prefer stable bank IDs when available. Preserve legitimate identical purchases and ask for review when duplicates are ambiguous.
3. Reconcile counts and totals before saving. Label the import date. Do not infer a current balance from a partial history.
4. Keep private exports out of Git, logs, issues and test fixtures. Use fictional rows for tests.

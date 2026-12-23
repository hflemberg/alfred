# UI testing requirements

Every new UI feature and component requires defined and implemented automated tests. Changes to existing behavior require updated coverage. These rules apply to application work from the first UI PR. The current design mockup is a reference for discussion.

## Before implementation

1. Use the [issue template](../.github/ISSUE_TEMPLATE/work-item.md) to map each feature and component to observable outcomes. Include relevant loading, empty, error, permission and keyboard states.
2. Identify critical journeys and visual checkpoints. For example, open an account, filter postings by both inclusive date boundaries, inspect the result and clear the filters.
3. Before any refactor, run the existing tests on the unchanged revision. Fill coverage gaps with characterization tests and capture reviewed desktop and mobile reference screenshots before changing the implementation. Record the baseline revision. Resolve existing failures or report them as blockers.

## Required automated coverage

- **Vitest and React Testing Library** exercise each component and feature through accessible roles, labels and user actions. Assert visible results and relevant side effects. Include a regression test for every UI bug fix.
- **Playwright** covers critical journeys across components and routes. Verify relevant access restrictions, navigation and recovery after errors. Exercise both desktop and mobile layouts.
- **Playwright visual comparisons** protect key screens and states. Commit reviewed reference images with the tests. Fix browser versions, fonts, viewport sizes, locale, time zone, clock and synthetic fixtures. Wait for stable content and disable animations. Keep credentials and personal information out of screenshots, traces and reports.

## Merge and release gates

Commit test code with the feature. Run the build, component suite, critical journeys and visual comparisons on the PR revision. Link results and sanitized failure evidence to the PR. A reviewer checks the issue against actual assertions. Manual inspection supplements automated coverage.

Failures, unexplained differences and missing required tests block merge and promotion. Never skip assertions, widen tolerances, regenerate screenshots in CI or retry until green. For an intentional redesign, include the old image, proposed image, diff and reason in the PR. A reviewer must explicitly accept the changed baseline before merge. Rerun the suite against that baseline.

## Unattended test recovery

1. Record the candidate revision, artifact identifier and last healthy test artifact. Use only synthetic data and a dedicated test identity. Keep production credentials outside the test workflow.
2. After deployment, verify readiness and the running revision. Run Playwright smoke journeys, then monitor availability and application errors for the configured observation window. Define timeouts, error thresholds and a retry limit in the workflow before enabling unattended deployment.
3. Preserve sanitized diagnostics on failure. Retry only transient infrastructure faults within the limit. A reproducible UI regression fails the run. A worker can repair the selected scope on a branch and submit the fix through the same checks.
4. If the test deployment is unhealthy, restore the last healthy artifact automatically when schema compatibility permits. Recheck readiness, revision and smoke journeys. Keep the candidate marked failed even after successful recovery.
5. If no safe rollback exists, recovery fails or retries are exhausted, stop deployments and report the blocker with evidence. Never reset data or reverse a migration unattended. Record outcomes on the PR.

These recovery permissions apply only to test. Follow the [manual production process](delivery.md#from-idea-to-deployment) for live releases. Report any production incident to the owner for a manual rollback decision.

## Receipt pictures that cannot be fetched

| Component or state | Observable outcome |
| --- | --- |
| Picture fails | One notice under the page heading says why. The file names stay. |
| Local Google sign-in | A missing, expired or refused sign-in names its own reason. A new sign-in works without a restart. |

## Fast receipt pictures

Plan written before implementation. Measured baseline 936d626: every picture was fetched whole, a few megabytes and seconds each, the browser kept none, and the grid asked for all of them at once. All data in tests is synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Grid and folder view | Pictures come from Drive's own rendition, 600 pixels on the long side, without downloading the original. |
| Viewer, receipt and file page | A rendition of 1600 pixels. The file page's picture opens the original. |
| Original and reading | The address without a size gives the file as before. Reading always uses the original. |
| No usable rendition | A missing, expired, failing or unexpected link falls back to the original, shrunk on the server. HEIC is converted. A PDF is unchanged. |
| Caching | The server keeps renditions and still checks folder membership. Only the browser of the owner keeps them (`private`), under an address that changes with the file. Errors and other pages stay `no-store`. |
| Privacy | No Drive link, file id or token reaches a page, header or log. |
| Lazy loading | A picture not yet fetched holds its place in the grid, so only pictures near the view are fetched. |

## One app in the mockup design

Plan written before implementation. Baseline c7d1e3a (feature/receipt-grouping, the build deployed to test). The owner asked for one app that looks and behaves like `design/index.html`, fed by real data. A mockup feature that is not developed keeps its components, has no data and its controls do nothing. The app shows no demo data and no wording the mockup does not have, except what developed functions need. The mockup file stays as the design reference and its own tests do not change. All data in tests is synthetic. All earlier screenshots of live pages are replaced on purpose. The new ones are not accepted by the owner, who judges the UI in the test app.

| Component or state | Observable outcome |
| --- | --- |
| Menu | Every page has the mockup's menu button, seven entries in the same order with the same names and icons, and the pin. The current entry is marked. Menu, pin, hover and Escape behave as in the mockup. Keyboard focus shows the names, which the mockup intends but its `onfocusin` assignment never does in a browser. |
| Frame | Rail width, page heading, date line, cards and tables have the same computed size, colour and type as in the mockup at 360 and 1024 pixels. |
| I dag, Kalender, Træning, Bil | The four cards are present as in the mockup. No demo name, appointment, amount, exercise, route or city appears. Values are dashes and charts are empty. Card buttons navigate. |
| Indstillinger | The mockup's folder control, disabled, and the link to Kvitteringer. Below it the developed functions: import from Drive, reading status, the Drive folder view and the bank connection. |
| Konti | Real accounts with icon, name, balance and arrow in groups, the disabled refresh button, Ændr rækkefølge with handles, arrow keys and dragging (stored on the server) and the way back. Without accounts the frame stays and offers the bank connection. |
| Account page | Total card, search, direction, four bounds, note, reset, errors and expandable rows as in the mockup. Filtering happens while typing. Older rows are paged. |
| Bank connection | Connect, renew, expiry, failure and incomplete history notices appear inside the same design. The callback address is unchanged. |
| Kvitteringer | The mockup's two tabs, filters, result count and table with its columns and caption. Filtering happens while typing, a row opens the receipt. |
| Uidentificerede billeder | The mockup's grid, numbered selection order, viewer, button with count and confirmation. Reading status, reason and unconfirmed values stay visible. The receipt is created in the chosen order. |
| Receipt and file pages | Lines, bank link and removal, corrections, ordering, removal, dissolving, approval and explicit sending keep working. |
| Old addresses | `/live` and `/live/...` pages redirect to the new addresses with their query. |
| Security | No inline script or style. Only the app's own script and style sheet load. A write from another origin is refused on every path. |

`npx playwright test --config app.config.js` runs the host without a database and compares it with the mockup. The bank, saved bank and pipeline configs and `receipt-pages.test.js` cover the pages with data.

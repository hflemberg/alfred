# UI testing requirements

## One picker for a receipt's transaction (mockup)

Plan written before the mockup change; the app still lists suggestions first. `design/tests/match-search.spec.js` at 360 and 1024, synthetic data only.

- The popup lists every free transaction, newest first, with empty filters, whether or not one fits the receipt.
- Account, direction, an amount interval (either end empty, Danish numbers, without sign) and a search in the bank's text narrow it together. The chosen transaction stays on top.
- The filters reach past the 200 rows shown. No sideways scrolling.
- "+ Kvittering" on a transaction works the same: every free receipt, newest first, narrowed by money back, a text (store, file, lines, comments) and an amount interval. A receipt without a total is left out once an amount is given.
- A transaction with a receipt opens the same list, with that receipt on top; choosing another takes its place.
- Every popup closes on a click outside, as with Escape, without saving; a drag that ends outside does not close it. The posting popup of a receipt is wider. `design/tests/popups.spec.js`.
- The receipt popup of a posting has the list's Valuta field. The posting popup has none: the bank gives no original currency. `design/tests/popup-currency.spec.js`.
- "Nulstil filtre" in all three popups puts every filter back to how the popup opened and keeps what is chosen.

## Receipt page pictures, date pickers and currency (mockup)

Plan written with the mockup change. `design/tests/receipt-page.spec.js`, synthetic pictures only.

- From 1000 pixels the pictures stand right of the information, wide enough to read; below it they are above. No sideways scrolling.
- Of several pictures one shows, with 44 pixel arrows and "1 af 2"; one picture has none. The shown one enlarges.
- The list's dates are typed or picked, and always written dd-mm-åååå.
- The currency list holds every ISO 4217 currency, the usual ones first, is searched by code or name, and narrows the list.
- The receipt page's Valuta field decides the currency of the line total, the stated total and the booked amount beside the match, as it is typed and after saving; the list shows the saved one. `design/tests/receipt-currency.spec.js`, and in the app `design/tests/pipeline.live.js`.
- "Gem" on a receipt is the owner's approval, also unchanged: "Tjek beløb", "Mislykkedes" and "Kan ikke aflæses" go, the list shows the saved total, and unsaved receipts keep the warning. `design/tests/receipt-approve.spec.js`, `design/tests/pipeline.live.js` and `src/Receipt.Tests/ApprovalChecks.cs`.
- A receipt not yet approved can be deleted from its review page, after a popup saying that its pictures are moved to the folder "Slettet" in Google Drive. A picture that cannot be moved stays, with the reason. `design/tests/delete-unidentified.spec.js`. In the app the files are moved against a fake Drive: `Receipt.Tests` (`DeleteChecks.cs`) and `pipeline.live.js`.
- Mockup only: a posting's attached "Kvittering" tag shows shop, date and amount in a tooltip on hover and keyboard focus. `design/tests/receipt-tip.spec.js`.
- Mockup only: a filled comment icon shows its comment the same way, line breaks kept and cut off after 12 lines. `design/tests/comment-tip.spec.js`.
- Mockup only: a "✓ Link" tag shows the linked posting's date, text and account the same way. A posting has at most one link. `design/tests/link-tip.spec.js`.

## Finding a match, comment keys and the kept receipt list

Written for the mockup and the app together. All data is synthetic.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Nothing fits a receipt or a posting: everything free is listed, filtered, scrolls inside the popup without sideways scrolling, and any row can be chosen and saved. | `match-search.spec.js`, `pipeline.live.js` (baselines `free-postings`, `free-receipts`) |
| Something fits: only that is listed. | `match-search.spec.js` |
| The link popup is searched within its account and direction. | both; the link popup baselines gained the search field |
| Enter saves a posting comment, Shift+Enter makes a new line. | both |
| Back from a receipt, after Gem or "Gem og fortsæt", the list keeps its filter and scroll position. From the menu it starts over. | both |
| The server offers every free posting, also outside the suggestion window, and accepts it; a taken one is refused. | `Receipt.Tests` |

## Comments and links in the app

Written before the feature was built. All data is synthetic.

- Database (`Receipt.Tests`, `NoteChecks.cs`): a comment on a posting without a receipt is saved, trimmed, limited to 500 characters and removed when empty; a posting with a receipt refuses one. Automatic matching, matching from the posting and matching on the receipt page move the comment to the receipt on a new line without shortening or overwriting anything, and removing the match leaves it there. A link is set on both postings, one for each, across accounts, narrowed by account and direction, and removed from either; dissolving a receipt leaves it.
- Bank synchronisation (`DataChecks`): reading the bank again keeps comments and links.
- Browser (`design/tests/pipeline.live.js`, 360 and 1024): write, close and reopen a comment; attach a receipt and read the words on its page through "Åbn kvittering" and back; link across accounts, follow "Gå til posteringen" and remove the link; the narrow layout. Screenshot baselines cover the comment box, the link popups and the account list.

## Kommentarer på posteringer (mockup)

Plan written before the mockup change. `design/tests/comments.spec.js` runs at 360 and 1024 pixels on the mockup's own data.

| Component or state | Observable outcome |
| --- | --- |
| Icon | Only transactions without a receipt have it. It is filled when a comment exists. No horizontal scrolling. |
| Popup | Opens to the right of the icon on a screen wide enough, otherwise below or above, on screen and pointing at the icon. Opens prefilled. |
| Saving | Gem shows the spinner, nothing closes the popup meanwhile, and an empty field removes the comment. |
| Closing | Escape, a click outside, the icon again and leaving the page discard the text. One popup at a time. |
| Receipts | Attaching by any route (transaction popup, receipt page, automatic) moves the comment to the receipt's comment, on a new line under an existing one. Removing the match leaves it on the receipt and brings the icon back empty. |
| Automatic match | The mockup-only control under "vis tilstande" matches sure pairs and leaves removed matches alone. |
| Open receipt | A matched transaction's popup opens the receipt. Back returns to the line on the account. |
| Links | Every line has the link tag before the receipt tag. The popup lists the line's own account, another on request, never the line itself or a linked one, and can show only money in or out. A link shows filled on both lines, can be visited and is removed from both. |
| Layout | The icon sits right of the receipt tag, the tags stay aligned with and without it, the store name starts the line and nothing is covered at any width. |

## Google Kalender

Plan written against the approved Kalender-udkast 2 at 2de70c6. Use a fixed Copenhagen clock, synthetic Google responses, and the locked Chromium at 360 and 1024 pixels. Capture the connected week and editor as new visual references for review.

| Component or state | Observable outcome |
| --- | --- |
| Unconnected | Empty mockup layout with inactive controls and no sample events. Setup lives in Indstillinger. |
| Views | Day, work week, week, month and year show the appropriate period. Month and year dates drill down with the keyboard. Desktop time columns become agendas on mobile. |
| Calendars | Own, shared and subscribed calendars can be hidden and recoloured. Read-only events can be read but have no write actions. |
| Editing | The mockup fields round-trip with the fake Google API. The guest confirmation offers send, omit and cancel. A failed save keeps edits and allows retry. |
| Recurrence | This occurrence, this and following, and all target the appropriate Google resources. Check series boundary, a finite recurrence and a cancelled instance. |
| Time | Show Copenhagen dates and times, preserve the edit timezone and convert inclusive all-day form dates to Google's exclusive end. Test a spring gap and an autumn overlap. |
| Safety | Refuse cross-origin writes, forged OAuth state and writes to read-only calendars. Confirm conditional writes and preservation of attendee responses, attachments and conferencing. |

`calendar.test.js` covers the disconnected frame and provider errors. `calendar.config.js` runs the browser journeys against the fake in `src/Calendar.Tests`. The two widths have new connected week and editor references. Existing Kalender and Indstillinger references change for the new board and connection panel, including the bank renewal and chosen Drive folder states. The previous images are in revision 2de70c6. The proposed references need reviewer acceptance.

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

## Mockup of the Bil page (Bil-udkast 2)

Plan written for the mockup only. No app code exists. All charge points are synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Map | Fills the width beside the menu and the height of the window, without sideways scroll, at 360 and 1024 pixels. OpenStreetMap is credited. |
| Datasets | A button in the map's upper right corner lists them. Clever ladepunkter is off to begin with, clusters when on, can be switched off and is remembered. Escape closes the list and returns focus. |
| Opened as a file | No tile is requested, since OpenStreetMap blocks requests without a Referer. A notice links to the local server. |
| Pin | Click or Enter shows address, provider and charger types. A partner point says that the address is not given. No free or occupied status. |
| Tabs | Lokationer is first and shown. Kørebog is an empty placeholder. Arrow keys move between the tabs. The other pages are unchanged. |

`car.spec.js` covers this. It answers map tile requests itself, so automated runs never load the OpenStreetMap tile servers. Leaflet is loaded from unpkg. There are no image comparisons.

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
| Konti | Real accounts with icon, name, balance and arrow in groups, the disabled refresh button, the Gruppér mode (see [the Gruppér mode](#the-gruppér-mode)) and the way back. Without accounts the frame stays and offers the bank connection. |
| Account page | Total card, search, direction, four bounds, note, reset, errors and expandable rows as in the mockup. Filtering happens while typing. Older rows are paged. |
| Bank connection | Connect, renew, expiry, failure and incomplete history notices appear inside the same design. The callback address is unchanged. |
| Kvitteringer | The mockup's two tabs, filters, result count and table with its columns and caption. Filtering happens while typing, a row opens the receipt. |
| Uidentificerede billeder | The mockup's grid, numbered selection order, viewer, button with count and confirmation. Reading status, reason and unconfirmed values stay visible. The receipt is created in the chosen order. |
| Receipt and file pages | Lines, bank link and removal, corrections, ordering, removal, dissolving, approval and explicit sending keep working. |
| Old addresses | `/live` and `/live/...` pages redirect to the new addresses with their query. |
| Security | No inline script or style. Only the app's own script and style sheet load. A write from another origin is refused on every path. |

`npx playwright test --config app.config.js` runs the host without a database and compares it with the mockup. The bank, saved bank and pipeline configs and `receipt-pages.test.js` cover the pages with data.

## Account groups and own names

Plan written before implementation. Baseline 7cfec04 passed `npm test` in both parts, the app, bank, import and pipeline configs, the host tests, `src/DataChecks`, `src/Receipt.Tests`, `src/ReceiptChecks`, `src/ReceiptTrial` and `src/Local.Tests`. All data in tests is synthetic. The owner asked to create account groups, assign accounts to them and rename both, so the list can look like the mockup.

The mockup has group headings, white boxes of rows, a total card on the account page and reordering with handles. It has no editing of names or groups and no total per group. The additions are one button beside Ændr rækkefølge, the view behind it, a handle on each group heading while ordering, and a small total beside each group name.

| Component or state | Observable outcome |
| --- | --- |
| Account list | Groups in the owner's order under mockup headings, each with the sum of its balances per currency. A group with an unknown balance shows a dash. Empty groups are left out. Own names replace the bank's everywhere. |
| Navne og grupper | Create, rename and delete groups, choose each account's group and name, saved together. Every account shows the bank's name and balance, so equal names can be told apart. Keyboard only works. |
| Delete and clear | Deleting a group returns its accounts to the default group and deletes no account. An emptied account name shows the bank's again, an emptied default group name shows Konti. |
| Validation | A name over the limit, an empty or repeated group name, or an unknown account or group changes nothing and says why. A write from another origin is refused. |
| Ordering | Accounts within a group as before. Groups by handle, arrow keys and dragging. A duplicate or unknown ID changes nothing. |
| Names elsewhere | The total card, posting rows and a receipt's bank links show the own name. |
| Sync and consent | A new consent, a new provider account ID or a changed identification hash keeps account, name, group and order. The default name is the account description when the bank sends one, then the product name. |
| Local copy | Groups, names and order made in the local copy survive a refresh. A copy never organised locally takes the source's. |
| Local synthetic data | A fresh database shows the mockup's groups. |

`import.config.js` covers the pages and new screenshots at 360 and 1024 pixels, `src/DataChecks` the storage rules and consent, `src/Local.Tests` the copy and the synthetic groups. The saved account list, reordering and renewal screenshots change on purpose and need acceptance.

## The Gruppér mode

Plan written before implementation. Baseline 9936cb7 passed `npm test` except `receipts.spec.js`, and the app, bank and import configs. That test prints today's date and therefore failed on any day after its image was taken; its fixture now has a fixed clock and the image is unchanged. The owner approved the Gruppér mode in `design/index.html`, which is the specification. It replaces the Navne og grupper page, the Ændr rækkefølge mode and the sum beside each group name, so the rows about them under [account groups](#account-groups-and-own-names) no longer apply. All data in tests is synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Account list | Groups with accounts under mockup headings, in the saved order, without sums. One right-aligned Gruppér button below the boxes. Without accounts it keeps its place and does nothing. |
| Edit mode | The list gives way to the editor in place. Every group shows, also empty ones, with a white Gruppenavn field, ↑ and ↓, and Slet gruppe or Standardgruppe. Each account has a name field, a Gruppe list, its balance and the bank's name. + Tilføj gruppe is last. Annuller and Gem replace Gruppér, and the first field has focus. |
| Add, rename, delete | A new group goes to the bottom and gets focus. A name shows in every Gruppe list and button label as it is typed. A deleted group's accounts go to the default group, which can be renamed and not deleted. |
| Order and membership | A group moves by ↑, ↓, its handle's arrow keys and dragging, the default group too. An account moves by its handle within a group and by the Gruppe list between groups. A group with one account has no account handle. |
| Gem | Saves names, groups, membership and order in one transaction and returns to the list with a confirmation and focus on Gruppér. Enter in a field does the same. A cleared account name shows the bank's, an emptied default group name shows Konti. |
| Annuller and leaving | Nothing changes. |
| Validation | An empty or repeated group name keeps the editor, says why and focuses the field, without a request. The server refuses the same, too long names, unknown, duplicate or missing IDs and deleting the default group, and changes nothing. A write from another origin is refused. |
| Failed save | The editor stays with everything typed and says that nothing was saved. |
| Persistence | A reload shows the same. Bank sync, consent renewal and a refresh of the local copy keep names, groups, group order and a renamed default group. |
| Looks | Controls have the mockup's computed type, colour, corners and padding at 360 and 1024 pixels, without sideways scroll. |

`accounts.spec.js` covers the mockup's mode, `accounts.test.js` the script against the app's markup, `import.config.js` the saved journey and compares it with the mockup, `src/DataChecks` the storage rules and `src/Local.Tests` the copy. New screenshots: `mockup-groups`. Replaced on purpose: `saved-accounts`, `saved-renewal`, `saved-groups`, `saved-organise`, `accounts-empty` and the `bank-accounts` images that change; `saved-reorder` is removed. None is accepted by the owner.

## Mockup draft 29: matching, editing and the new lists

Plan written before implementation. Baseline 3e7bff1 passed `src/DataChecks`, `src/Receipt.Tests`, `src/ReceiptChecks`, `src/ReceiptTrial`, `src/Local.Tests`, the host tests and the app, bank, import and pipeline configs. `grouping.test.js`, `grouping.spec.js` and `accounts.spec.js` failed against the approved, then uncommitted, draft: their assertions describe the earlier mockup. `design/index.html` draft 29 is the specification. All data in tests is synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Spinner | A button that does work turns into a spinner until the server answers. Nothing else can be pressed meanwhile. |
| Account numbers | The number from the bank is stored and shown in full under the account name in the list, the total card, the editor and the match dialog. An account imported before gets it at the next synchronization without a new consent. No number is logged. |
| Account page | Total card, a collapsed Søg og filtrér box that names active filters, and a Posteringer box with one line per posting: date, name, category, receipt button, amount. Lines alternate in colour. |
| Matching from a posting | + Kvittering lists receipts with the exact amount and sign, bought 0 to 7 days before booking. A taken receipt asks before it moves. ✓ Kvittering offers the receipt and removal. Opening the receipt returns to the same filters. |
| Matching rules | Automatic only 0 to 4 days after purchase. A removed or moved match is never made automatically again, for the receipt or the posting. |
| Receipt list | Collapsed filter box, one line per receipt with date, store, bank and picture count, status and total, colour per date. An unedited receipt whose lines do not add up shows Tjek beløb and no total, and is not matched. |
| Unidentified pictures | Cards under date headings. A card opens its details; returning keeps the selection. |
| Receipt page | Pictures with move, take out, add and dissolve, each confirmed where the mockup confirms. Store, date, total, currency, comment, lines with comments, adding and removing lines, and the match are saved together by Gem. Invalid fields are marked and nothing is saved. Leaving with changes asks. |
| Keeping edits | Edited values, lines and comments survive added pictures, a new reading and a file replaced on Drive. An unedited receipt is read and matched as before. |
| Deleting | Dissolving removes corrections, comments, match and readings for good. The same photos are read again and matched afresh, also when approved one by one. |
| Looks | Every state has the mockup's computed looks at 360 and 1024 pixels without sideways scroll. |

`src/Receipt.Tests` covers the matching, editing, keeping and deleting rules, `src/DataChecks` the account numbers and migrations, `receipt-pages.test.js` the markup, `pipeline.live.js` and `import.live.js` the journeys and looks, `grouping.test.js`, `grouping.spec.js` and `accounts.spec.js` the mockup. Screenshots that change are replaced on purpose and are not accepted by the owner.

## Typing while something is saved

Plan written before the fix. A save on the receipt page answers with a new page, which replaced what the owner had typed meanwhile. The requests are held back in the tests, so typing happens while they run.

| Component or state | Observable outcome |
| --- | --- |
| Gem on a receipt | Store, comment, a line's text, note and amount, and a new line typed while the save runs stay on the page, keep focus and caret, and are saved before the spinner stops. The match cannot be changed meanwhile. |
| A half-typed value | What cannot be saved yet stays on the page and is marked with the usual text. Leaving asks. |
| Moving a picture | What is typed while it runs stays as an unsaved change, as what was typed before it does. |
| Gruppér | The names cannot be edited while the save runs, so nothing typed can be lost. |

`pipeline.live.js` covers the receipt page and `import.live.js` the Gruppér mode.

## Mockup drafts 30 to 34: existing functions, the Drive folder and a required database

Plan written before implementation. Baseline 17fb9ff passed all local suites against the committed draft 29. `design/index.html` draft 34 is the specification. The box "Mockup: vis tilstande" is not built. All data in tests is synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Database | The app does not start without `Alfred:Database` and says so. There is no temporary account preview and no page variant without a database. |
| Bank connection | Connecting and renewing exist only under Indstillinger. Konti and the start page warn and link there. A refused or cancelled consent says so with Prøv igen. |
| Sign-in state | The bank's callback needs the browser that started it and works once. |
| Gå til posteringen | The posting is scrolled to the middle, has focus and flashes twice. With reduced motion it is highlighted without movement. Coming back from a receipt does not flash. |
| Receipt list | Pictures and bank match in two columns under Billeder og bank. |
| Unread file | With reading on there is only Send og aflæs, which sends that one file. With reading off there is the notice and no button. A request without the confirmation still sends nothing. |
| Drive folder | The settings list the folders the service account can see. Choosing one is stored and used by the import and the folder view. A folder outside the list is refused. |
| Earlier receipts | After a folder change receipts, pictures and matches stay. New imports come from the chosen folder. A picture is served only while its file is in the folder it was imported from. |
| Folder view | The chosen folder, newest first, with PDF and HEIC named without preview, and pictures opening in the viewer. |
| Account page | The total box has the larger name and number. Pages of postings are turned at the foot of the list. |
| Looks | Every state has the mockup's computed looks at 360 and 1024 pixels without sideways scroll. |

`src/Receipt.Tests` covers the folder rules, `src/host.test.mjs` startup with and without a database, `app.live.js` the app with an empty database, `import.live.js` the bank connection and postings, `pipeline.live.js` reading, matching and the folder. `bank.live.js` and its images tested only the removed preview and go with it.

## The bank confirms a total the lines do not add up to

Superseded: a bank posting no longer approves. Receipts approved that way before keep their match.

Plan written before implementation. Baseline b735578 passed all local suites. The owner asked that bad item lines must not block the match. All data in tests is synthetic. No new mockup components are used: the receipt shows its total with the existing "Tjek beløb" mark and note. The mockup only shows that mark without a total.

| Behaviour | Test |
| --- | --- |
| A picture held only because its lines do not add up becomes a matched receipt when exactly one posting has the amount, 0 to 4 days after the purchase, and its text does not name another shop. It shows the total, keeps "Tjek beløb" and is not read again. | `ConfirmChecks`, `pipeline.live.js` |
| It stays held when the posting names another shop, when two postings fit, when the posting is 5 days later, or when two receipts claim the posting. | `ConfirmChecks` |
| A posting that arrives later confirms it on the next round. | `ConfirmChecks` |
| A removed match is never made again. The total stays, and the owner can match by hand. A second equal posting removes the automatic link but keeps the total. | `ConfirmChecks` |
| Saving lines that add up removes "Tjek beløb". A dissolved receipt is not accepted again by itself. | `ConfirmChecks` |
| Shop names are compared tolerantly: the first distinctive word of the shop name may be cut off (four letters or more), written together with the next word, shortened to three letters beside another word of the name (a chain and its branch), spelled with or without Danish letters, and stand beside a terminal or payment provider. A posting text with only a provider neither confirms nor contradicts. A clearly different name blocks. General words and places do not count on their own. | `ConfirmChecks` |

## Second reading pass, rival claimants and mockup drafts 35 to 37

Plan written before implementation. Baseline 71792aa passed all local suites against the committed draft 34. `design/index.html` draft 37 is the approved specification. All data in tests is synthetic.

| Behaviour | Test |
| --- | --- |
| When Azure's lines do not add up, the stored words are read again: only the right-hand amount column above the total counts. The result is used only when it adds up; no line is picked away to force it. | `SecondPassChecks` |
| In kroner, a total in whole 50 øre may differ by up to 0.25 from the lines, and the bank may show either the total or the line sum. | `SecondPassChecks` |
| A held picture becomes a receipt from the stored reading, without another send. Other held reasons, accepted receipts, comments, edits and matches stay. | `SecondPassChecks` |
| A held picture whose lines do not add up, and which fits amount, date and name, stops a new automatic match of another receipt. Existing matches stay. | `SecondPassChecks` |
| Both match popups list only free items, the own match shown as chosen, with the empty texts of the mockup. The receipt's popup shows date, bank text, account and amount. | `pipeline.live.js` |
| A receipt in foreign currency is matched only by the owner, to a kroner posting of the same sign 0 to 7 days after, any amount. The booked amount is shown. | `SecondPassChecks`, `pipeline.live.js` |
| The receipt list filters on "Kun uden match" and "Kun ikke behandlede": everything without the green "Behandlet". | `pipeline.live.js`, `receipts.spec.js` |

## Date boxes, receipt filters and table popups (mockup drafts 38 to 43)

Plan written before implementation. Baseline 39a5b54 passed every suite (see the flaky note in PR #57). All data in tests is synthetic. `design/index.html` draft 43 is the specification.

| Behaviour | Test |
| --- | --- |
| One box per date with its heading above it, no "Posteringer" heading, no date in the rows; shading restarts per box and a single row is white | `pipeline.live.js` |
| A date that spans two pages has its heading on both; paging keeps the filters | `pipeline.live.js` |
| Headings read "Tirs 6. jan.", with the year only for other years | `pipeline.live.js`, `SecondPassChecks` |
| "Kun uden kvittering" and "Kun med kvittering" filter on the server, clear each other, show as active filters and are reset | `pipeline.live.js` |
| Both popups list in the same table with weekday dates and no intro text; a row is chosen as a whole; a matched posting offers only "Fjern match" | `pipeline.live.js`, `receipt-pages.test.js` |
| Compact rows and the same hover on "Søg og filtrér" on both pages | screenshot baselines |

## The Bil page in the app

Plan written before implementation. Baseline 2de70c6. The owner asked for the Bil page of `design/index.html` with real data. The mockup's draft mark is not built, and its empty Kørebog tab stays empty. All data in tests is synthetic, and no test loads a tile from OpenStreetMap or contacts clever.dk.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Map | Fills the width beside the menu and the height of the window at 360 and 1024 pixels, without sideways scroll. OpenStreetMap is credited. Only the app and the tile server are contacted, tiles carry the site as `Referer`, and the content security policy blocks nothing. | `car.live.js`, `Car.Tests` |
| Datasets | The button in the upper right lists Clever ladepunkter, off to begin with, clustered when on, remembered. Escape closes it and returns focus. | `car.live.js` |
| Pin | Click or Enter shows address or "Adresse ikke oplyst", provider, charger types, plugs and maximum power, inside the map also on a narrow screen. | `car.live.js` |
| Points not available | The mockup's "Kortet kunne ikke hentes" notice; switching the dataset on again tries again. | `car.live.js` |
| Tabs | Lokationer first. Kørebog is an empty placeholder. Arrow, Home and End keys. | `car.live.js` |
| First run and schedule | An empty database is filled at start. Later runs come after three days, also across restarts. | `Car.Tests` |
| Bad run | A failure, a much smaller answer or a failed write keeps the old rows. A damaged large list is read record by record. | `Car.Tests` |

Screenshots `car-locations` and `car-popup` are new. `car` in `app.live.js` is replaced on purpose: the card with dashes gives way to the map. None is accepted by the owner.


## Map search and McDonald's on the Bil page

Plan written before implementation. Baseline b8d55c8 (approved Bil-udkast 3). All places and restaurants in tests are made up. No test contacts Photon, Overpass, Nominatim, Fødevarestyrelsen or OpenStreetMap's tile servers.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Search field | Left of the dataset button at 360 and 1024 pixels. Photon and OpenStreetMap are credited. | `car.live.js` |
| Suggestions | From three characters, after a pause. Arrows, Enter and Escape work. | `car.live.js` |
| Search | An address or town is shown with a marker and fitted. A name or category shows every match in view, or else the nearest. Søg i dette område after a move. | `car.live.js` |
| Search states | No result, a failing service and clearing are told apart. | `car.live.js` |
| Privacy of searches | The browser asks only the app. The app forwards to the configured service, logs no text, caches answers and limits how often it asks. Bad input is refused. | `car.live.js`, `Car.Tests` |
| McDonald's dataset | Off to begin with, own pins and clusters, address, opening hours in Danish, services and phone or "Ikke oplyst", remembered. | `car.live.js`, `Car.Tests` |
| Nothing in view | Ticking a dataset shows the nearest. After an address search the status line offers "Vis de nærmeste". | `car.live.js` |
| McDonald's job | Register and OpenStreetMap are matched, few addresses are geocoded once, at most one a second. A failed, much smaller or unmatched run keeps the old rows. | `Car.Tests` |

The screenshots `car-locations`, `car-popup` and `car` (in `app.live.js`) are replaced on purpose: the search field is added and the zoom buttons move to the bottom. They are not accepted by the owner.

## Mockup of the Analyse tab (Analyse-udkast 1)

Plan for the mockup only. No app code exists. All merchants, people and amounts are synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Tabs | Økonomi has Konti and Analyse. Arrow keys move between them. The tabs are hidden inside an account and while grouping. |
| Periods | Weeks run Monday to Sunday, months and years are calendar periods, and the resolved dates are shown. A running period is compared with the same part of the previous one. Checked for a Wednesday, 1 January and a shorter previous month. |
| Custom dates | Compared with the same number of days just before. Missing, invalid and reversed dates say why. |
| Drill down | Group, category and single expenses. Group amounts add up to the total. |
| Categorising | One expense or a rule for the merchant, and the rule can be removed. |
| Widths | No sideways scroll at 360 and 1024 pixels. |

`analyse.spec.js` covers this. There are no image comparisons.

## The Analyse tab in the app

Plan written before implementation. Baseline 80dbb67 (the merged mockup, Analyse-udkast 1). The owner asked for the tab as it is in the mockup, without the mockup's "dags dato" field and draft label. All data in tests is synthetic, with a fixed Copenhagen clock.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Tabs | Økonomi has Konti and Analyse. Arrow, Home and End keys. `/konti#analyse` opens Analyse. No tabs inside an account or while grouping. The refresh button belongs to Konti only. | `analyse.live.js` |
| Periods | Weeks run Monday to Sunday, months and years are calendar periods, the dates are shown, and a running period is compared with the same part of the previous one. "Today" is the Copenhagen date. | `analyse.live.js`, `Analysis.Tests` |
| Custom dates | Compared with the same number of days before. Missing, invalid and reversed dates say why. | `analyse.live.js` |
| Drill down | Group, category and single expenses. Group amounts add up to the total. A matched receipt whose lines add up shows its lines. | `analyse.live.js`, `Analysis.Tests` |
| Left out | Transfers between own accounts, savings and income are not counted. Refunds are netted. Mortgage and fast food have their categories. | `Analysis.Tests` |
| Categorising | One expense, one receipt line, or a rule for the merchant. Kept after a reload. A manual choice is never overwritten by rules. A rule can be removed. A failed save keeps the dialog and says so. | `analyse.live.js`, `Analysis.Tests` |
| New postings | Categorised by the rules after a bank synchronization. | `Analysis.Tests` |
| Account pairing | A group names its account only when an account has exactly the mockup's name. | `Analysis.Tests` |
| Local copy | Category choices and private rules survive a new copy. | `Local.Tests` |
| Loading and failure | A failed load says so and can be tried again. | `analyse.live.js` |
| Widths | No sideways scroll at 360 and 1024 pixels. | `analyse.live.js` |

`npx playwright test --config analyse.config.js` starts `src/Analysis.Tests -- --browser`. New screenshot: `analyse`. The screenshots of `/konti` change on purpose because of the tabs; the earlier images are in revision 80dbb67. None is accepted by the owner.

## Mockup of the Kørebog tab (Kørebog-udkast 8)

Plan written before implementation. Baseline d685e68 (Kørebog-udkast 3). Mockup only, no app code exists. All trips are synthetic, and tests stand in a made-up picture for the car image, which is not in the repository.

| Component or state | Observable outcome |
| --- | --- |
| Trip list | A visible header row: Fra sted, Fra tidspunkt, Til sted, Til tidspunkt, Varighed, Afstand (km). One line per trip with each value under its header, without repeating the header in the value. The headers are bold and dark on a background of their own, without a line below, and all values, the places too, are in normal weight. Times show date and clock. Every other row is shaded. Slet asks before deleting. |
| Tabs | Kort, Kørebog and Kendte steder. Arrow, Home and End keys move between all three. `#bil` and `#korebog` work as before. |
| Known places, map | The Kort map with its search, above the table, with every place as a labelled circle of its size. The Kort tab keeps its own view, datasets and car. |
| Known places, drawing | Tegn på kortet, then a tap or click sets the centre (from far out the first one only zooms in). The size is dragged or typed in metres, 10 to 5000. The address is filled from the position and stays editable. Moving the map chooses nothing. Works by touch. |
| Known places, form | Nyt sted takes Vist navn, Vej, Husnummer, Postnummer, By and Diameter (100 m to begin with) and looks up the position. An address that is not found can be placed on the map. Ret updates the circle; Flyt på kortet moves it. Slet asks only "Er du sikker på du vil slette stedet?". |
| Known places, table | Vist navn, Adresse, Diameter (m) and actions. Choosing a row shows the place on the map. |
| Vist navn | The one name field of a place, required when drawing, typing and editing. The trip list shows it for a matched end. |
| Trips and known places | Each end keeps the actual point and, when it lies inside a circle, the nearest such place as the recorded one, which the list shows. A row opens both with coordinates. Matching happens once, when the trip is created, or when its position arrives, against the places of its creation. Min bil stays at the actual point. |
| Apply to earlier trips | Tegn på kortet, Nyt sted and Anvend på tidligere ture stand between the map and the table. Applying first says how many trips change and asks, or only says that none do. It changes the recorded location alone, back to the actual one where no place covers it. The confirming button shows a spinner. Trips waiting for coordinates then match the applied places. |
| Narrow screens | The columns stay apart. The list scrolls sideways, by touch and keyboard, and the page does not. |
| Car on the map | Click or Enter on the car centres it at street level around it (zoom 15) and opens its details. A closer view is never zoomed out. |

`korebog.spec.js`, `steder.spec.js` and `car.spec.js` cover this, at 360 and 1024 pixels. There are no image comparisons.

## Kort, Kørebog and Kendte steder in the app

Plan written before implementation. Baseline 8a4cfcd (Kørebog-udkast 8), approved by the owner for the app. The app shows only stored data: the mockup's example trips and places never appear, and the charge level stays the mockup's fixed made-up number. All data in tests is made up, with the clock fixed at 5 January 2026 and a stand-in for Photon. The car picture in tests is a stand-in.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Tabs | Kort, Kørebog and Kendte steder. Arrow, Home and End keys. `/bil#korebog` and `/bil#steder` open their tab. | `car.live.js` |
| Trip list | The mockup's columns, one line per trip, newest first, the last month by default. Period filter with its errors. Detail dialog with recorded and actual locations and coordinates. | `car.live.js` |
| New and deleted trips | Kept in the database across reloads. Missing values say why. Delete asks first. | `car.live.js`, `Car.Tests` |
| Matching | On the server, against the places of the trip's creation, nearest centre wins, the edge counts. Actual locations never change. | `Car.Tests` |
| Geocoding | Through the app, cached. A trip is saved when the service fails, waits, and is retried with growing pauses. Reverse lookup for positions without an address. Nothing of it is logged. | `Car.Tests`, `car.live.js` |
| Known places | Table and circles. Drawing by click and touch, typed diameter, filled address. Nyt sted by address with house number check, Ret, Slet. | `car.live.js`, `Car.Tests` |
| Apply to earlier trips | Says how many change, asks, then changes only recorded locations. | `car.live.js`, `Car.Tests` |
| Min bil | A dataset with the car at the latest actual arrival. Click or Enter zooms to it. The choice is remembered. | `car.live.js` |
| Car picture | Served by the app from a file outside git, and its text without one. | `Car.Tests`, `car.live.js` |
| Local copy | Trips and places typed locally survive a new copy. | `Local.Tests` |
| Widths | No sideways scroll of the page at 360 and 1024 pixels. | `car.live.js` |

Screenshots: `car-locations` and `car-popup` change if the map's frame changes; `car-korebog` and `car-steder` are new. None of the new ones is accepted by the owner until reported.

## Mockup of the Træning section (Træning-udkast 3)

Plan written before implementation. Baseline 230a15f (Træning-udkast 2). Mockup only, no app code exists. All sessions, templates, exercises and weights are synthetic. The decisions are in [Træning-udkast 3](../design/traening-udkast-3.md).

| Component or state | Observable outcome |
| --- | --- |
| Frame | The Træning menu entry and `#traening` show Pas, Skabeloner, Øvelser and Udvikling. Arrow, Home and End keys move between them. The I dag card leads there. No sideways scroll at 360 and 1024 pixels. No pictures, drawings, muscle lines or picture credits. |
| Exercises | Each says whether its weight is in total or per hand, arm or leg. Ny øvelse adds one with a name and that choice. An empty or repeated name says why. Every exercise can be edited; the choice is locked once the exercise is trained. Each has Slet, which asks, naming the templates it is removed from. Recorded sessions and progression keep the exercise. |
| Number fields | Every weight, repetition and set field has plus and minus buttons of at least 44 × 44 pixels on all widths, and arrow up and down do the same. Weight steps 2,5 kg, the others 1. Any typed value works. Buttons never go below 0 for weight and repetitions done, or 1 for targets. Locked values cannot be stepped. |
| Unit | Every weight shown or entered is followed directly by "kg", once. Total, per hand, arm or leg stays beside it. |
| Carousel | The current exercise is in the middle with the previous and next beside it, names readable and ticked ones marked. Swipe, tapping a neighbour, the buttons and arrow left and right move. Arrow keys in a field and swipes starting on a control do not. |
| Template | Create and edit a name and exercises with order, sets, repetitions and weight. A missing name, no exercises or an invalid number says why and saves nothing. Annuller changes nothing. Slet asks first. Gem shows a spinner. |
| New session | Templates are listed alphabetically, also in the Skabeloner list, without any suggestion. The session takes the exercises, order and targets. Later template changes do not change it. |
| Gym view | One exercise at a time with its target, the weight and the repetitions of each set prefilled, and a large tick. Weight and tick are visible without scrolling on a phone, and one tick is enough when all matches. A ticked exercise is locked until undone. |
| Actual values | Any weight from 0 to 999 can be typed and also becomes the template's target weight. Fewer repetitions are recorded and leave the target unchanged. An invalid value blocks the tick. |
| Target | Skift mål changes weight, repetitions and sets in the template for the next session. What the session recorded stays, and a weight typed afterwards does not replace the new target. Nothing raises a target by itself. |
| Session list | Newest first with progress. Slet asks first. |
| Progression | Weight used per session as a line, and a table with repetitions done and the target of that day. Sessions under the repetition target are marked in both. Only ticked exercises count. Without any it says so. |

`training.spec.js` covers this. There are no image comparisons.

## Træning in the app

Plan for the app build of the approved mockup, [Træning-udkast 3](../design/traening-udkast-3.md). Baseline: the mockup at 1228413 with main merged. The backend and page script were started before this section was written; the tests below were written before anything was run against them. All data in the tests is synthetic.

Every row of the mockup plan above also holds in the app. In addition:

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| No example data | A new database holds only the built-in catalogue. The page says there are no sessions or templates, and progression says no session has the exercise. | `training.live.js`, `Training.Tests` |
| Kept in the database | Sessions, ticks, typed weights and repetitions, targets, templates and own exercises are as left after a reload. | `training.live.js`, `Training.Tests` |
| Rules on the server | Invalid numbers and names, a changed value in a ticked exercise, a repeated name and a missing row are refused and change nothing. A request from another origin is refused. | `Training.Tests` |
| Loading and failure | When the data cannot be fetched, the page says so and Prøv igen fetches again. A save that fails says so, keeps what is shown and can be repeated. | `training.live.js` |
| Spinner | Opret pas, Gem, Gem mål, Gem øvelse, Slet and the tick show a spinner until the server has answered. | `training.live.js` |
| Removing | A deleted template keeps its old sessions. A deleted session takes its own numbers with it. A deleted exercise leaves templates and stays in sessions. | `Training.Tests`, `training.live.js` |
| Frame and policy | The mockup's menu, no inline styles or scripts, no sideways scroll at 360 and 1024 pixels. | `training.live.js` |
| Local copy | Training typed locally survives a new copy from a source without it. | `Local.Tests` |

Screenshots: `training` in `app.live.js` is the empty Pas tab and replaces the picture of the undeveloped card. `training.live.js` compares no images.

## Mockup of the Alfred chat (Alfred-udkast 1)

Plan written before implementation. Baseline 4e63c73 passed `npm test` in `design/tests`. Mockup only, no app code and no AI calls. Answers are fixed and made up. Alfred only answers; it does not act, and it does not search the web.

| Component or state | Observable outcome |
| --- | --- |
| Menu and page | Alfred is the second entry. The page holds the chat and nothing else, also when opened as `#alfred`. Other sections are restored on leaving. |
| Layout | The input stays at the bottom, the messages scroll above it and follow new text. No sideways scroll at 360 and 1024 pixels. |
| Writing | Enter and the send button send, Shift+Enter makes a new line, empty text is not sent. Typed markup shows as text. |
| Answering | A thinking indicator, then the answer word by word. Nothing else can be sent in that chat meanwhile. An answer finishes in its own chat. |
| Scripted answers | Supermarket spending (summed from the mockup's postings), 2+2, Arnold Schwarzenegger, and a fallback saying this is a mockup. There is no weather feature. |
| Overview | Earlier chats are titled by their first message, last used first, under I dag, I går, Seneste 7 dage, Seneste 30 dage and then the month. The open one is marked. |
| Chats | Ny chat starts over. Earlier chats can be reopened and are kept in the browser. Deleting asks first, with a spinner on Slet. |
| List of chats | Can be closed. Starts closed on a narrow screen, where Escape or choosing a chat closes it. |

`alfred.spec.js` covers this. There are no new image comparisons. The new menu entry changes every mockup reference image that shows the menu.

## The Alfred chat in the app

Plan written before implementation. Baseline de20a4e (Alfred-udkast 1, approved by the owner). All data in tests is synthetic, the clock is fixed, and the model is a stand-in: no test contacts Azure.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Menu and page | Alfred is the second entry on every page. The page is the mockup's chat at 360 and 1024 pixels, with no script or style in the page and no canned answers. | `alfred.live.js`, `app.live.js` |
| Writing and answering | Enter, Shift+Enter and the button as in the mockup. A thinking indicator, then the answer as it arrives. An answer finishes in its own chat, also when the page was left. Model text with markup shows as text. | `alfred.live.js`, `Alfred.Tests` |
| Chats | Saved in the database, titled by the first message, last used first under the mockup's date headings. Delete asks first and removes the messages. | `alfred.live.js`, `Alfred.Tests` |
| Not set up | The page says so calmly, keeps earlier chats readable and cannot send. A request is refused without a model call. | `alfred.live.js`, `Alfred.Tests` |
| Failure | A refused or broken model call says that Alfred could not answer, keeps the question, and the next one works. | `alfred.live.js`, `Alfred.Tests` |
| Tools | Read-only. Accounts, postings with comments and links, spending, receipts and pictures, training, trips, known places, map places, connections and settings. Sums are computed by the database or by the Analyse tab's rules, never by the model. No bank session, token or key is returned. Unknown tools and bad arguments are answered, not thrown. | `Alfred.Tests` |
| Long chats | At most 12 earlier messages within 24,000 characters are sent again, older ones as one summary. Tool results are not sent again. A reply is limited in rounds and tokens. | `Alfred.Tests` |
| Privacy | No message, answer or tool result is logged. The model is called with `store: false`. Writes from another origin are refused. | `Alfred.Tests` |
| Local copy | Chats made in the local copy survive a new copy. | `Local.Tests` |
| Local copy | Comments and links written in the local copy survive a new copy. | `Local.Tests` |

`dotnet run --project src/Alfred.Tests` covers the server, `npx playwright test --config alfred.config.js` starts `src/Alfred.Tests -- --browser`. The menu entry changes the app's screenshot references on purpose.

## The match popups, receipt pictures and list filters in the app

Plan from the approved mockup. Baseline e38ceac. All data in tests is synthetic. "+ Match" has no currency filter, because the bank import keeps no currency on a posting.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| "+ Match" | Always every free posting, newest first, at most 200 after the filters. Account, direction, amount interval and the bank's own text narrow it. The chosen posting stays on top. Wider than the other popups. | `pipeline.live.js` |
| "+ Kvittering" | Always every free receipt, the matched one on top. Direction, store or line text, amount interval and currency narrow it. Choosing another replaces the match, only if the matched one is still the one shown. | `pipeline.live.js`, `Receipt.Tests` |
| Reset and closing | "Nulstil filtre" returns each search popup to how it opened. A click outside any popup closes it without saving; a press that started inside does not. | `pipeline.live.js` |
| Receipt page | One picture at a time with arrows that go round; a moved picture stays shown. From 1000 pixels the pictures stand beside the information. | `pipeline.live.js` |
| Receipt list | Dates are typed or picked. Currency is found by code or name; a receipt without one counts as DKK. | `pipeline.live.js` |

Screenshot references of these popups and of the receipt page change on purpose.

## "Opdater" on the account list

The button of the mockup, enabled once a bank is connected, with the same spinner as other buttons that do work. Covered by `import.config.js` against the fake provider at 360 and 1024:

- a press fetches at once, adds only new postings and keeps comments;
- the caller's public address and browser headers go with the data calls, and nothing goes without a public address;
- a recent success, a running fetch, a rate limit, a refusal and an expired consent each say so in Danish, and only the last offers Forny samtykke;
- the button still works after a refusal, and a request from another origin is refused.

Without a connected bank the button stays disabled (`app.config.js`).

## Search dates, attached receipt, PDF, categories and the posting list (mockup)

Plan written before implementation, from the owner's words. Baseline 33ff5de. All data is synthetic. Checked at 360 and 1024 pixels by `transactions.spec.js`.

| Component or state | Observable outcome |
| --- | --- |
| "+ Match" dates | "Fra og med" and "Til og med", typed or picked, narrow the free postings. A date that cannot be used says so. "Nulstil filtre" clears them. |
| "+ Kvittering" with a receipt | Only the receipt's pictures and "Fjern match": no table, no filters, no "Åbn kvittering". Several pictures turn with the arrows, a PDF shows its pages. Removing keeps the popup open with filters and table. A click outside closes it. |
| PDF receipt page | The pages of the PDF stand on the page, all reachable by scrolling at both widths, with a link that opens the file. Several files turn with the arrows. |
| Category | Every posting shows its category or "+ Kategori". The owner picks one from the Analyse list, none, or goes back to automatic. A choice is marked and applies to that posting only. |
| Posting filters | Dates typed or picked. Med and uden for receipt, category, link and comment: each pair excludes each other, pairs combine. "Nulstil filtre" clears all. |
| File type | The receipt list says Billede, PDF or Billede + PDF for each receipt, in a column of its own, without sideways scroll. |
| Removing a category | "Fjern kategori" removes a chosen or automatic category; "Tilbage til automatisk" is a separate button. |
| Page controls | The site's own buttons and field, no browser dropdown, at least 44 pixels high. |
| Pages | 10, 25, 50 or 100 per page, remembered. Filtering starts at page 1. A page number can be typed; one outside the range goes to the nearest page. |

## Search dates, attached receipt, PDF, categories and the posting list (app)

The approved mockup round in the app. All data is synthetic, the PDF is written by the test host.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| A posting with a receipt shows only its pictures and "Fjern match"; removing it keeps the popup open on the search. | `pipeline.live.js`, `Receipt.Tests` |
| A PDF is drawn with every page by the app's own PDF.js, under the unchanged content security policy. The library is fetched only where a PDF is shown. | `pipeline.live.js` |
| A category is chosen, removed and given back to the rules; a choice stays when the rules run again, and money in without a category is no refund. | `pipeline.live.js`, `Receipt.Tests`, `Analysis.Tests` |
| The list's date pickers, the four pairs of ticks, the page size (remembered), the page number (also out of range) and the site's own page controls. | `pipeline.live.js`, `Receipt.Tests` |
| The receipt list says Billede, PDF or both. | `pipeline.live.js`, `receipt-pages.test.js` |

Screenshot references of the receipt list, the posting list and the "+ Match" popup changed on purpose.

## The bank's raw answer (temporary)

Plan written before implementation, from the owner's words. Baseline 0c1482e. All data is synthetic. The button goes again when the owner has seen what the bank returns.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Indstillinger offers "Hent råt svar fra banken" for a connected bank, with a spinner while it works. | `raw-answer.spec.js`, `import.live.js` |
| One press downloads one JSON file with the bank's balances and transactions for the last 30 days, byte for byte, without a status filter and for PDNG and HOLD, following continuation keys. A refusal of one call is in the file with its status. | `import.live.js` |
| The owner's `Psu-*` headers go with the calls. Nothing is stored or imported, the answer is not cached and a post from another origin is refused. | `import.live.js` |
| Expired consent, too many calls and a bank that does not answer say so in Danish, without a file. | `import.live.js` |
| The local copy of real data sends nothing to the bank. | `Local.Tests` |

## Editing the built-in training exercises

Plan written before implementation, from the owner's words. All data is synthetic.

| Behaviour | Test |
| --- | --- |
| Every exercise has Rediger with the same fields, and Slet. | `training.spec.js`, `training.live.js` (360 and 1024) |
| A new name follows templates, sessions and progression, survives a reload and a migration, and may not repeat another. | `training.live.js`, `Training.Tests` |
| What the weight counts for can be changed until the exercise is trained, as for own exercises. | `Training.Tests`, `training.spec.js` |
| A new copy of real data keeps a built-in exercise edited or deleted in the local copy. | `Local.Tests` |
| Deleting a built-in exercise asks first, names the templates it leaves and keeps sessions and progression. It stays deleted after a reload and a migration. | `training.spec.js`, `training.live.js`, `Training.Tests` |
| A template left without exercises stays and makes no session. With every exercise deleted the pages say so. | `training.live.js`, `Training.Tests` |

## Equal widths on Indstillinger

Plan written before implementation, from the owner's report.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| "Kvitteringer fra Google Drive" and "Bankforbindelse" are as wide as "Google Kalender", which fills the page. The mockup has no Kalender section, so its two sections fill the page. | `app.live.js`, `settings-width.spec.js` |

The Indstillinger reference images change on purpose.

## Mockup of the budget under Økonomi (Budget)

Plan written before implementation, from the owner's words. Mockup only. Committed data is invented. A git-ignored `design/local/budget.json` replaces it when the mockup is served on this PC; the tests open the mockup as a file and never read it.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Økonomi has the tabs Konti, Analyse, Budget and Budget status, moved between by click and keys. | `budget.spec.js` |
| A grid with all twelve months, costs grouped in sections, sums per cost and year and per month, and an average per month. Section headings have no numbers; each section ends with a row of its sums on white, not counted again in the totals. A blank row parts the balance rows and each section. | `budget.spec.js` |
| The section Ikke budgetteret is always last, cannot be renamed, deleted or typed in, and counts in the monthly totals. | `budget.spec.js` |
| Cells are coloured by sign as in the spreadsheet, and section names are grey. The sign typed is the sign: minus is a cost. | `budget.spec.js` |
| The grid has no scrolling box of its own. Where the months do not fit, it scrolls sideways with the names fixed, and headings and balance follow the page. | `budget.spec.js` |
| The sum columns can be hidden, and the choice is remembered. | `budget.spec.js` |
| All months can be typed in. Enter saves and moves down, Esc cancels; sums and balances follow. Computed cells are fixed. | `budget.spec.js` |
| Arrow keys move between the cells that can be typed in, also from an open one; left and right first move within typed text. The cell reached is not hidden behind the fixed rows. With a cell open, the first click on a button works. | `budget.spec.js` |
| The balance of a month is what was left, plus the transfer and the costs. A negative balance is marked. | `budget.spec.js` |
| The transfer is typed per month. A typed balance at the start of a month replaces the calculated one. Only the year bar stands above the sheet. A typed balance has no coloured edge. A sum is blank where no amount is entered; a typed 0 shows. | `budget.spec.js` |
| The parts of a cost are indented clearly further than the cost itself. | `budget.spec.js` |
| The budget account is chosen under Indstillinger, at first the account named Budget. | `budget.spec.js`, `settings-width.spec.js` |
| A cost is added, changed and deleted, with its months (every month, quarter, half year, year or chosen months), other amounts in single months, and parts that sum into it. The dialog says whether an amount is a cost or income. | `budget.spec.js` |
| Sections are added, renamed and deleted after a question, and can be folded away. | `budget.spec.js` |
| Each year has its own sections, costs and parts; a change in one year does not touch another. An empty year has only Ikke budgetteret. A copy takes structure and amounts and is independent afterwards. Deleting a year removes its structure and links. | `budget.spec.js`, `budget-status.spec.js` |
| A budget year that does not exist can be created, empty or copied from another, and a year deleted after a question naming it; a click outside cancels. A year begins where the year before ends, when that exists. | `budget.spec.js` |
| Heading and tabs keep size and place between Konti, Analyse and Budget; only the sheet is full width. | `budget.spec.js` |
| The left menu opens over the whole sheet, also with a cell open. | `budget.spec.js` |
| The local file is used when served on this PC, and the invented data otherwise. | `budget.spec.js` |

## Mockup of Budget status under Økonomi

Plan from the owner's words. Mockup only; all transactions are invented, and links are not saved.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Year and month are chosen at the top right, at first today's, else the nearest budget year. | `budget-status.spec.js` |
| Lines with a linked transaction stand under Gennemført, the rest under Afventer; the last link removed moves a line back. The lines are those of the chosen year. | `budget-status.spec.js` |
| One signed line per cost with an amount in the month, a cost with parts as one line naming them, and the transfer as income. No dates. | `budget-status.spec.js` |
| A line is linked to transactions on the budget account chosen under Indstillinger, searched by direction, text, dates and amounts, starting a week either side of the month. A line takes several; a transaction belongs to one line and shows where it is used. A link can be removed. | `budget-status.spec.js` |

## Mockup of grouped filters on the account page

Plan written before implementation, from the owner's words. Mockup only.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Each with/without pair (kvittering, kategori, link, kommentar) is shown in one box with a soft background, apart from the others, without border or visible title; the group keeps its accessible name. | `filter-groups.spec.js` |
| As before, a pair excludes itself, pairs combine and Nulstil filtre clears them. | `filter-groups.spec.js` |

## Budget, Budget status and grouped filters in the app

The behaviour is the mockup's, approved by the owner. This plan was written after the implementation, not before it as required above; the tests run against the app's own pages with synthetic data.

| Behaviour | Test |
| --- | --- |
| The app starts without a budget year. A year, its sections, costs, parts, amounts, transfer and typed balance are saved as they are made and are there after a reload. A year is created empty or as a copy, and deleted after a question. | `budget.live.js` (360 and 1024) |
| Budget status links transactions of the budget account. A line takes several, a transaction stands on one line, and links are there after a reload and can be removed. | `budget.live.js`, `Budget.Tests` |
| The budget account is chosen under Indstillinger, at first the account named Budget. | `budget.live.js`, `Budget.Tests` |
| The server refuses a transaction of another account, a transaction in use, a line without an amount, a wrong month or name, and a save from a page that is behind. | `Budget.Tests` |
| A bank synchronization and a refresh of the local copy keep the links. | `DataChecks`, `Local.Tests` |
| Each with/without pair of the account page's filters stands in its own box. | `pipeline.live.js` |

New reference images: `budget-{360,1024}` and `budget-status-{360,1024}`.

## Mockup of the Aula page (Aula-udkast 3)

Plan written before the mockup change. Mockup only; nothing in the app. All data is invented. `design/tests/aula.spec.js` runs at 360 and 1024 pixels.

| Component or state | Observable outcome |
| --- | --- |
| Menu | "Aula" stands after Kalender and opens the page; `#aula` opens it directly. Leaving it restores the other pages. |
| Week | The current week with Monday to Friday: lessons with times and the week plan's entries under their day. Today is marked when it is a school day. |
| Moving | Arrow buttons go to the previous and next week, also by keyboard. "Denne uge" leads back and is only there elsewhere. Leaving the page starts over. |
| Closed days | A closed day says Lukket and why, without lessons. A week that is closed throughout says so in one line. |
| Empty weeks | A week without a week plan says so and keeps the timetable. A week nothing was fetched for says so. |
| Posts | Newest first, with title, sender, date and text. An empty state. |
| Messages | Sender, subject, date and a link that opens Aula in a new tab. No message text and no read marking. An empty state. |
| Layout | Days side by side on a wide screen, stacked at 360 pixels. No sideways scroll. |

The new menu entry moves the icons below it, so ten mockup reference images change: `mockup-groups` in `accounts.spec.js-snapshots`, and `badge-confirmation`, `badge-inbox`, `badge-receipts` and `badge-viewer` in `grouping.spec.js-snapshots`, each at both widths. A pixel comparison with a5f5981 found changes in the menu rail only. The previous images are in revision a5f5981. These and the new `aula-week` and `aula-closed-days` images are proposals that need reviewer acceptance.

## The Aula page in the app

Plan written before implementation. Baseline a5f5981 (main), plus the approved mockup 54ac82d (Aula-udkast 3). All data in tests is synthetic, the clock is fixed, and Aula, its token server and EasyIQ are stand-ins: no test contacts them.

| Component or state | Observable outcome | Test |
| --- | --- | --- |
| Menu and page | "Aula" stands after Kalender on every page. The page has the mockup's week, Opslag and Beskeder at 360 and 1024 pixels without sideways scroll, and no mockup state control. | `aula.live.js`, `app.live.js` |
| Week | As in the mockup: lessons and week plan under each day, arrows, "Denne uge", closed days, weeks not fetched and weeks without a plan. A cancelled lesson says so. | `aula.live.js` |
| Posts and messages | Newest first. A message has subject, sender, date and a link to its thread in Aula, never a text. Empty states. Text with markup shows as text. | `aula.live.js`, `Aula.Tests` |
| Connection status | Not connected, fetching for the first time, last fetched, a failed or partial fetch, and an expired login that keeps the data and says how old it is. | `aula.live.js` |
| Connecting | The local tool's one-time exchange stores the session encrypted. Only the owner's own page can do it; a missing, changed or old exchange is refused. | `aula.live.js`, `Aula.Tests` |
| Disconnecting | Indstillinger asks first, then removes the session and every stored row. | `aula.live.js`, `Aula.Tests` |
| Read-only | Only the listed hosts, paths and Aula methods are ever called, also after a redirect. No thread is opened. | `Aula.Tests` |
| Rotating token | Saved encrypted before it is used. One refresh at a time, also between two instances. A refused token or an unknown outcome is never sent again. A request that never left, or a server in maintenance, is tried again later. | `Aula.Tests` |
| Fetching | Only between 06:00 and 21:00, about every 45 minutes, also across restarts. A failing source keeps its earlier data. Only what the page shows is stored. | `Aula.Tests` |
| Local copy | The session is never copied from Azure Test. | `Local.Tests` |

`dotnet run --project src/Aula.Tests` covers the server, `npx playwright test --config aula.config.js` starts `src/Aula.Tests -- --browser`. The new menu entry changes the app's screenshot references that show the menu rail, on purpose.

## Mockup of saving, Excel, and new actions on Budget status

Plan written before implementation, from the owner's words. Mockup only; the browser stands in for the database, and no Excel file is read or written.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Changes to the sheet are kept until Gem, which saves the year shown and is off when there is nothing to save. They survive a reload only when saved, and leaving the page with them warns. Going to another year, also by creating, copying or importing one, first asks to save or discard them; dismissing stays. Creating and deleting a year happen at once. | `budget-save.spec.js` |
| Budget status shows the saved budget. Gennemført and Afventer have no column of text; a line's transactions are seen in its popup. The difference and its button, and the two buttons under Uden for budget, keep to one line at every width. "Opdater i budget" asks whether the month only, or also the later months that have an amount. A linked line shows actual minus budgeted. Earlier months never change; on a line with parts the difference goes into the part "Difference". | `budget-save.spec.js` |
| A line that waits can be removed from the shown month and the rest of the year, after a question; a line with nothing left goes. | `budget-rows.spec.js` |
| Every transaction of the month is linked, under Uden for budget or under Undertrykte. "Opret i budget" asks as Ny udgift with the amount filled in, and links and saves the new line. No choice in it can put an amount before the selected month. | `budget-rows.spec.js` |
| "Undertryk" hides a transaction at once; "Vis undertrykte" shows them and "Fortryd" brings one back. | `budget-rows.spec.js` |
| "Importér fra Excel" chooses a year, asks before replacing, waits for Gem, and refuses a wrong file without changes. "Eksportér til Excel" says which file it would be, which months it holds and what it is built like ([requirements](budget-excel.md)). A line with parts counts once in the totals. | `budget-excel.spec.js` |


## Mockup of the difference column and a linked line's popup

Plan written before the mockup change. Mockup only.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| The difference stands left-aligned in its own column before the button, without a label, and every button keeps to one line at every width. | `budget-save.spec.js` |
| The popup of a linked line shows its transactions, each with its account and Fjern link, and no list to choose from. | `budget-status.spec.js` |
| Fjern link keeps the popup open and then shows the list again. A second transaction cannot be added to a linked line without removing a link first. | `budget-status.spec.js` |


## Mockup of column headers on Budget status

Plan written before the mockup change. Mockup only. `design/tests/budget-columns.spec.js`.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Gennemført is headed Tekst, Link, Forv. beløb, Fak. beløb, Diff.; Afventer Tekst, Link, Forv. beløb; Uden for budget and Undertrykte Tekst, Dato, Beløb. The button column has no header, and an empty table none. | `budget-columns.spec.js` |
| Fak. beløb is the sum of the linked transactions. | `budget-columns.spec.js` |
| The headers stand over their columns at widths from 360 to 1920, one-word names are not broken and no button wraps. Up to 900 pixels a row takes two or three lines and the headers follow the same lines. | `budget-columns.spec.js` |


## Mockup of locking a month, and the question of Opdater i budget

Plan written before the mockup change. Mockup only. `design/tests/budget-lock.spec.js`.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| The section of transactions that no line expects is called Uden for budget. | `budget-status.spec.js`, `budget-rows.spec.js` |
| Opdater i budget shows Post, Måned, Beløb and Nyt beløb in a table, a choice between this month only and this and the following (none in December), Annuller and Opdater. | `budget-lock.spec.js`, `budget-save.spec.js` |
| Lås budget locks the month shown, at once, and reads Lås op for a locked month. The month's header on Budget has a lock icon and none of its cells can be typed in, also through the popup of a cost. | `budget-lock.spec.js` |
| From Budget, deleting or moving a cost or deleting a section with amounts in a locked month, deleting the year and replacing it from Excel are refused. Budget status still changes a locked month. | `budget-lock.spec.js` |
| Unsaved changes in a month stay when it is locked, and are saved or discarded as before. | `budget-lock.spec.js` |
| Under Gennemført the expected and actual amounts have the text colour; the difference is coloured. | `budget-columns.spec.js` |

## Mockup of approving several images

Plan written before the mockup change. Mockup only. `design/tests/approve-images.spec.js`.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| «Godkend som kvittering» and «Opret kvittering» stand side by side in the upper right corner of Uidentificerede billeder, on one line, also at 768 and 1440. | `approve-images.spec.js` |
| Cancelling changes nothing; with only unread pictures ticked the button is disabled. | `approve-images.spec.js` |
| The button shows in parentheses how many receipts it will create, and follows the ticks. | `approve-images.spec.js` |
| The question is styled as the one for Opret kvittering, and Esc or a click outside cancels it. | `approve-images.spec.js` |
| «Opret kvittering» still makes one receipt of the ticked pictures, and a picture keeps its own approve button. | `approve-images.spec.js`, `grouping.spec.js` |

The `badge-inbox`, `badge-selected-grid`, `badge-viewer` and `badge-confirmation` reference images were replaced, because the buttons moved above the pictures.

## Mockup of one comment for a receipt and its transaction

Plan written before the mockup change. Mockup only. `design/tests/shared-comment.spec.js` and `comments.spec.js`.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| Every transaction has the comment icon. With a receipt attached it shows the receipt's comment, which is stored once, on the receipt. | `shared-comment.spec.js`, `comments.spec.js` |
| The comment is changed or removed from the transaction or the receipt page, and the other shows the change. The popup takes 10,000 characters for a receipt and 500 for a transaction without one. | `shared-comment.spec.js` |
| Attaching a receipt, by hand or automatically, still moves the transaction's comment under the receipt's. Removing the match leaves it on the receipt. | `comments.spec.js` |
| «Åbn kvittering» stands next to «Fjern match» in the popup. It opens the receipt page, and going back shows the same account, filters, page and scroll position. | `shared-comment.spec.js` |

## App: saving per year, Budget status actions, locks and Excel

Plan written before the app change. Synthetic data only. `src/Budget.Tests` (rules and workbooks) and `design/tests/budget.live.js` (the app at 360 and 1024).

| Behaviour | Test |
| --- | --- |
| Nothing typed is stored before Gem; a reload keeps only saved figures; Gem is disabled when nothing differs. | `budget.live.js` |
| Changing year with unsaved changes asks Gem, Kassér or Annuller; a new year is saved at once. | `budget.live.js` |
| A locked month cannot be changed from Budget and survives a reload; Budget status still changes it; a year with a locked month cannot be deleted. | `budget.live.js`, `Budget.Tests` |
| Opdater i budget, Slet i budget, Opret i budget, Undertryk and Fortryd are stored at once, without the unsaved edits. | `budget.live.js`, `Budget.Tests` |
| A linked line shows its postings with account and Fjern link; a linked line at 0 keeps its posting. | `budget.live.js`, `Budget.Tests` |
| An exported workbook has formulas with their values, counts parts once, hides and groups the parts, and reads back with the same amounts. | `Budget.Tests` |
| A workbook with typed parent figures or parts counted twice in July is read by its lines; a file with another structure is refused and changes nothing. | `Budget.Tests`, `budget.live.js` |
| Importing replaces the year only after a question, and only on Gem, which also removes the year's links. | `budget.live.js`, `Budget.Tests` |
| A transaction with a receipt has the comment button, which shows and changes the receipt's one comment; «Åbn kvittering» and back returns to the same place. | `pipeline.live.js` |

## Mockup of the menu on Indstillinger

Plan written before the mockup change, from the owner's words. Mockup only; the app still shows every card on one page. All data is invented.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| A menu with titled sections, on a darker grey ground: Generelt (Generelt) on top, then Integrationer (Aula, Bank, Google Drev, Google Kalender). One item is shown at a time; the main menu opens the first item in the menu. The Drive card is headed Google Drev. | `settings-menu.spec.js` |
| Section titles are shown in capitals, with normal text underneath, and every item has its own small inline icon. | `settings-menu.spec.js` |
| Under Generelt the order is alphabetical (default) or the owner's own, arranged with up and down buttons by keyboard or touch, sections and items within them. The menu follows at once and keeps it across reload. An unreadable stored order gives the alphabetical one. | `settings-menu.spec.js` |
| Each item has its own address (`#indstillinger-bank`), is kept on reload and is reached by Back. Leaving Indstillinger drops it. | `settings-menu.spec.js` |
| The menu stands left of the content; on a narrow screen above it, without sideways scroll and with 44 pixel items. | `settings-menu.spec.js`, `settings-width.spec.js` |
| Google Kalender and Aula show what the app shows when connected; removing Aula asks first. | `settings-menu.spec.js` |
| The budget account is chosen under Generelt. | `budget.spec.js`, `budget-status.spec.js` |
| Each integration says when it expires and where it is renewed, with a calm warning ahead of time and once expired. Only a date the system can know is shown: the bank's consent date. Drive has none, Google Kalender's is unknown until the app stores it, Aula has no fixed date. | `settings-expiry.spec.js` |

The app has the same menu. Its order is stored in the database, and `app.live.js` compares the settings card with the mockup's. `Calendar.Tests` covers the stored order and the Calendar expiry.

## Mockup of the sorted pictures and the review page

Plan written before the mockup change. Built in the app too; the rules are under [approval](receipts.md#approval). All data is made up. In the app, `Receipt.Tests` covers the rules, capture time and matching only after approval, and `pipeline.live.js` the pages.

| Behaviour | Test (360 and 1024) |
| --- | --- |
| "Uidentificerede billeder" is one grid without date headings, most recently taken picture first and those without a capture date last, by upload date. Each card shows "Optaget" or "Uploadet" and "Bon dateret" with their dates in two left-aligned columns. | `inbox-sorted.spec.js` |
| The receipts list writes its dates as dd-MM-yyyy on one line, clear of the other columns, at every width. | `inbox-sorted.spec.js` |
| The list has no buttons and nothing to tick. A card opens a page like the receipt page, with what was read filled in, and empty fields when nothing was. A PDF shows its pages and a link. | `inbox-review.spec.js` |
| "Gem og godkend kvittering" saves the corrections and approves, also when nothing was changed. A value that cannot be understood stops it, and so does a missing date or total, said only when pressed. Receipts keep "Gem". Typing is never saved without approving. | `inbox-review.spec.js` |
| Before approval there is no matching, no status flag and no list of missing data; the approved receipt page is unchanged. | `inbox-review.spec.js` |
| A successful save returns to where the page was opened from, with its filters and scroll position, after the button's spinner; a blocked save stays. | `inbox-review.spec.js`, `shared-comment.spec.js` |
| "Tilføj billede" combines pictures before approval and "Tag ud" takes one back to the list. | `inbox-review.spec.js` |
| "Dato" has the date picker of the filters on both pages, writes dd-MM-yyyy, can be typed, stays empty when unread and can be read in full at every width. | `inbox-review.spec.js` |
| The receipts are a part of Økonomi: its six tabs are Konti, Analyse, Budget, Budget status, Kvitteringer and Uidentificerede billeder, and the menu has no receipt section. The old addresses keep working, and all six fit a phone. | `economy-tabs.spec.js`, `app.live.js`, `receipt-pages.test.js` |
| In the app a tag with something set and a filled comment icon show it beside them, by pointer and keyboard, inside the window, and their click is unchanged. | `pipeline.live.js` |
| Item lines on both receipt pages are Vare, Kommentar, Antal, Stk. pris, Beløb, on one row on a desktop, also with the picture beside the form; phones wrap. A missing quantity is 1, or how many times a stated unit price goes into the amount; a missing Stk. pris is the amount divided by the quantity. Both can be edited, Beløb and the sum are never recalculated, and the table fits every width. Mockup only, awaiting approval. | `unit-price.spec.js` |
| Under the receipts table a store name shown there can be renamed on all the receipts the filters show, after a popup giving the number. Cancel or a click outside changes nothing; only Butik changes, without approving. Mockup only, awaiting approval. | `store-rename.spec.js` |

# Aula

Status: the page is in the app (Aula-udkast 3) and reads real data from Aula once the owner has logged in. It only reads.

## The page

- **The week:** Monday to Friday with the timetable and the week plan under each day, closed days marked, cancelled lessons marked "(aflyst)", and arrows to the previous and next week. It opens on the current week, also in a weekend.
- **Opslag:** the latest 20, newest first, with title, sender, date and text.
- **Beskeder:** the latest 20 threads with subject, sender, date and a link to the thread in Aula. Alfred shows no message text and does not open threads, so nothing gets marked as read.

Additions the mockup did not have: a status line above the week (not connected, last fetched, partly failed, login expired), the hand-over page `/aula/tilslut`, and a card under Indstillinger that disconnects and deletes.

## Connecting

Double-click `tools/aula-login/Tilslut Aula.cmd` on the owner's PC. It needs the reviewed trial's Python environment in `%LOCALAPPDATA%\Alfred\aula-trial`. The first time it asks for Alfred's address and remembers it in `%LOCALAPPDATA%\Alfred\Aula\site.txt`. It then:

1. logs in with the owner's own MitID, with [nickknissen/aula](https://github.com/nickknissen/aula) v1.31.0 and an exact host list, writing no session to disk;
2. opens Alfred in the owner's browser, which is already signed in. Alfred makes a key pair for this hand-over and sends the public half to the tool on `127.0.0.1`;
3. the tool encrypts the login to that key and sends the browser back. It travels behind `#`, which no server receives, and only to the Alfred address;
4. the owner presses **Gem Aula-forbindelsen**. The page posts it from Alfred's own origin, and it is stored.

No token is shown, logged or written to a file. The hand-over is refused after 15 minutes or if anything in it is changed.

## Fetching

A background job in the web app (`AulaWorker`) runs right after a login and then about every 45 minutes between 06:00 and 21:00 Danish time. The App Service has Always On, so it keeps running without visitors. It fetches timetable lessons (the week before to four weeks ahead), EasyIQ week plans (four weeks), closed days, posts and the thread list.

`AulaGuard` checks every request, redirects included: `login.aula.dk` (token renewal only), `www.aula.dk` (six read methods and the calendar query), `api.easyiqcloud.dk` and `skoleportal.easyiqcloud.dk` (week plan paths). Nothing else is contacted. On the EasyIQ portal the child is chosen in the portal's session before a week is read; that changes nothing in Aula.

A source that fails keeps its earlier data, and the page says that something could not be fetched.

## The session

Every renewal gives a new refresh token and ends the old one. It is stored encrypted with the app's data protection keys (Key Vault) and saved before it is used. A lease in the database allows one run at a time, also across restarts and deployments.

- Aula's token server refuses the token, or the outcome of a renewal is unknown (no answer, or the app died half-way): the login counts as expired. The token is never sent again. The data stays, and the page says how old it is.
- The request never left, or the server answers 408, 429, 5xx or a redirect (maintenance): the same token is tried again later.

The owner logs in again with the same script. A session also ends if nothing renews it for about two months.

## What is stored

In `AulaCache`, only what the page shows: per week the lessons (time, subject, cancelled) and week plan (subject, text), closed periods, posts (title, sender, date, text) and threads (subject, sender, date, link). No child, class or school names, ids, message texts or attachments. Weeks older than eight are removed. Subjects, posts and plans are written by people and can hold names.

**Afbryd og slet Aula-data** under Indstillinger removes the session and every row. It does not revoke the login at Aula's end; the token simply no longer exists in Alfred. The local copy of real data takes the cached rows, never the session.

## Limitations

- Several children are shown together, without saying whose lesson is whose.
- Homework, the daily overview (check-in and pick-up), attachments and weekly plans from other suppliers than EasyIQ are not read.
- Messages marked sensitive show subject, sender and date only, like the others.
- Aula has no official API for this. It can change or refuse at any time; see the feasibility check below.

## Feasibility check, 26 December 2026

Written before the trial mentioned above.

Desk research only: public web pages and project documentation were read. No code was installed or run, and no login was made. "Verified" means read in the primary source (the project's own repository or documentation, or Aula's manual). It does not mean tested. "Claimed" means a project or third party says so and it has not been checked.

### Unofficial servers and libraries

| Project | What it is | Verified on GitHub | Claimed by the project |
| --- | --- | --- | --- |
| [Casperjuel/aula-mcp](https://github.com/Casperjuel/aula-mcp) | MCP server, TypeScript (Bun), MIT | Release v1.9.0 on 8 Dec, last push 26 Dec, 95 stars, 41 forks | Reads calendar, messages, weekly plans and homework. Read-only unless switched on. Needs macOS or Linux, or Home Assistant |
| [nickknissen/aula](https://github.com/nickknissen/aula) | Python library and CLI, MIT | Release v1.31.0 on 25 Dec, 25 stars | Same data areas. Needs Python 3.14 |
| [scaarup/aula](https://github.com/scaarup/aula) | Home Assistant integration, GPL-3.0 | Since 2022, release v0.1.78 on 9 Dec, 132 stars | Schedules as calendars, weekly plans, assignments, messages |
| [nickknissen/hass-aula](https://github.com/nickknissen/hass-aula) | Home Assistant integration on the library above, MIT | Last push 26 Dec | As above |
| [thrugz/aula-mcp](https://github.com/thrugz/aula-mcp) | MCP server, TypeScript, MIT | No stars, last push 13 Dec | Merges weekly plans from several vendors |

All are hobby projects. Several are maintained now, and none is affiliated with Aula, KOMBIT or Netcompany. Search also turns up many forks of `Casperjuel/aula-mcp`; a fork is a different author to trust with a MitID session.

Alfred does not need MCP as such. MCP is for connecting an AI assistant. Alfred would call Aula from its own server, either beside one of these libraries or with its own client written from them.

### MitID login and unattended refresh

- The guardian logs in with their own MitID, approving in the MitID app (a QR code) or with a code display ([nickknissen/aula](https://github.com/nickknissen/aula#readme), claimed).
- The library logs in as the official mobile app does, with that app's OAuth configuration ([authentication notes](https://github.com/nickknissen/aula/blob/main/docs/aula-authentication.md), claimed). Aula has not issued Alfred a client of its own.
- Unattended refresh appears possible. [scaarup/aula PR 387](https://github.com/scaarup/aula/pull/387), merged 7 November 2026, reports measurements: every refresh returns a new refresh token, each lives two calendar months from issue, and saving each new one keeps the session going. MitID is needed again after two months without a successful refresh. These are one contributor's measurements, not a promise from Aula.
- Messages marked sensitive can require a fresh MitID approval ([aula-mcp troubleshooting](https://github.com/Casperjuel/aula-mcp/blob/main/docs/troubleshooting.md), claimed).
- Aula can change its API at any time. A release note for the library says the server began rejecting an old API version ([releases](https://github.com/nickknissen/aula/releases), claimed).

### What the four dashboard items of the first suggestion could be fed by

Aula's [user manual](https://aulainfo.dk/media/hnse40ic/aula-brugervejledning.pdf) (verified) says Aula is for communication and cooperation. Learning platforms, timetabling and library systems are separate, chosen by the municipality or school, and shown inside Aula as widgets. What is available therefore depends on the child's school.

| Dashboard item | Likely source | Confidence |
| --- | --- | --- |
| What happens at school today | Aula calendar, posts and messages; weekly plans from the school's platform | Good for events. A summary of free text takes interpretation |
| What to bring | No field for it found. Reminder lists (Systematic "Huskelisten", MoMo) where the school uses them, otherwise sentences in weekly plans and messages | Weak. The least reliable of the four |
| Homework | Min Uddannelse, EasyIQ, Meebook, Docendo or Systematic widgets | Depends on the school. Some teachers may only write it in free text, or nowhere |
| Today's timetable | Aula calendar lessons, where the school's timetable is synced to it | Good if synced; to be checked against the real account |

The projects above claim to read these widgets. Some vendor integrations are only tested against a few schools, by their own account.

### Terms and privacy

- No official public API for parents was found, and no published Aula or KOMBIT terms that allow or forbid third-party or automated access. That is a gap in this search, not permission. It should be asked of the school, the municipality or KOMBIT before real use.
- Aula content concerns the child, other children and staff. Alfred would hold it in its own database and possibly show it to whoever can sign in to Alfred. Which data to store, for how long and who sees it need a decision.
- A stored refresh token gives the guardian's access to Aula. It would need the same care as a password.

### Compared with Enable Banking

| | Enable Banking | Aula through community code |
| --- | --- | --- |
| Basis | Licensed account information provider under PSD2, supervised by the Finnish FSA ([company](https://enablebanking.com/about/), claimed; its authorisation is listed in public registers) | No licence, agreement or official API found |
| Contract | Published [terms](https://enablebanking.com/terms) | None |
| Consent | The bank's own consent screen, limited in scope and time (up to 180 days) | A full guardian session, obtained as the mobile app |
| Stability | A documented API | Undocumented, may break without notice |
| If access is refused | Support and a regulator | No recourse; the account holder carries the risk |

So the user experience can resemble the bank connection (log in with MitID, then background fetching), but the footing is not the same.

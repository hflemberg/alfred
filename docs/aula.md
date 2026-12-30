# Aula

Status: a UI suggestion in `design/index.html` (Aula-udkast 3). Nothing is built in the app, and nothing connects to Aula. All content in the mockup and the tests is invented.

## The page

- **The week:** Monday to Friday with the timetable and the week plan under each day, closed days marked, and arrows to the previous and next week. It opens on the current week, also in a weekend.
- **Opslag:** newest first, with title, sender, date and text.
- **Beskeder:** sender, subject and date with a link to Aula. Alfred shows no message text and does not open threads, so nothing gets marked as read.

A trial has shown that lessons, weekly plans, posts, message threads and closed days can be read. The daily overview (check-in and pick-up) was empty during the holiday and is left out. Homework and weekly letters are not confirmed to exist and are left out.

Open before the app is built:

- The address that opens one message thread in Aula. The mockup links to the message page.
- Whether a weekend should open on the coming week instead.
- Which data to store, for how long and who sees it.

Aula-udkast 1 and 2 (branch `feature/aula`) had a Dashboard with what to bring and homework, and a child's name from a local file. They are replaced by this page.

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

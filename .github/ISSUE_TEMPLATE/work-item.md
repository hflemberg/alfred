---
name: Work item
about: Describe an outcome for the owner to prioritize
---

## User outcome

Who needs this, what should they be able to do and why?

## Scope and exclusions

Describe the change, dependencies and related designs or decisions.

## Acceptance criteria

- [ ] Given a starting state, when the user acts, the expected result is observable.
- [ ] Describe the relevant empty, failure or access-denied case.

## Verification

List automated checks and manual steps using synthetic data.

## UI test plan

For UI work, complete this plan before implementation. For other work, mark it inapplicable with a reason.

- [ ] Name each new or changed feature and component. Map its expected behavior and failure states to Vitest and React Testing Library cases.
- [ ] Identify critical Playwright journeys and desktop and mobile visual checkpoints. For refactors, identify the passing baseline to preserve.
- [ ] Describe intentional visual changes and the review needed for baseline updates.
- [ ] Before closing, link the committed tests and passing regression evidence in the PR.

## Data and deployment

Identify sensitive fields, permissions, retention, migrations and rollback needs. Mark inapplicable items explicitly.

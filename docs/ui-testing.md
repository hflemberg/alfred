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

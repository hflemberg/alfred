# GitHub delivery

## Connection baseline

Git can read the remote. GitHub CLI can list issues and T3 can list pull requests. The foundation PR (#1) merged into `main`. An empty open PR list excludes merged work. Issue creation and automated deployment remain untested.

## Branching

Use the repository configured by `origin`. Start each selected issue from the latest `origin/main` on a short-lived branch such as `issue/42-account-list`. Target `main` via a pull request. After merge, retire the branch and start new work from updated `main`. Test and production use the same revision without separate environment branches.

## From idea to deployment

1. The orchestrator delegates issue drafting and creation. A worker uses the [issue template](../.github/ISSUE_TEMPLATE/work-item.md), checks for duplicates and returns the GitHub link.
2. The owner selects an issue by number. Unselected issues remain in the backlog.
3. A temporary worker creates a branch from the default branch, implements the selected scope, updates documentation and adds tests.
4. The worker runs relevant checks and opens a PR with a closing reference, test evidence, deployment impact and rollback steps. A separate review worker checks acceptance criteria and privacy risks.
5. Proposed automation runs build and test checks on PRs. After merge, GitHub Actions deploys the tested revision to `rg-alfred-test`, runs smoke tests and requests approval to promote the same artifact to `rg-alfred-prod` in the same subscription. Record the deployed revision and verification results on the PR.

CI, environment approvals and Azure deployment remain to be configured. Agree on merge authority and production approval before enabling automatic releases.

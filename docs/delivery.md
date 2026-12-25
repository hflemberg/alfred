# GitHub delivery

## Connection baseline

Git can read the remote. GitHub CLI can list issues and T3 can list pull requests. The foundation PR (#1) merged into `main`. An empty open PR list excludes merged work. Issue creation and automated deployment remain untested.

## Branching

Use the repository configured by `origin`. Start each selected issue from the latest `origin/main` on a short-lived branch such as `issue/42-account-list`. Target `main` via a pull request. After merge, retire the branch and start new work from updated `main`. Test and production use the same revision without separate environment branches.

## From idea to deployment

1. The orchestrator delegates issue drafting and creation. A worker uses the [issue template](../.github/ISSUE_TEMPLATE/work-item.md), checks for duplicates and returns the GitHub link.
2. The owner selects an issue by number. Unselected issues remain in the backlog.
3. A temporary worker creates a branch from the default branch. For UI work, complete the [required test plan](ui-testing.md) first. Implement the selected scope, update documentation and commit the tests in the same PR.
4. The worker runs relevant checks and opens a PR with a closing reference, test evidence, deployment impact and rollback steps. A separate review worker checks acceptance criteria and privacy risks.
5. Require a passing build and regression suite on the current PR revision before merge. The reviewer checks test coverage and any visual differences. Missing evidence or unexplained changes block merge.
6. After merge, GitHub Actions deploys the tested artifact to `rg-alfred-test`. Monitor health, run smoke tests and follow the [test recovery procedure](ui-testing.md#unattended-test-recovery). Record the revision, checks and any rollback on the PR.
7. Production is manual. Only the owner may approve and initiate promotion of the exact healthy, tested artifact to `rg-alfred-prod`. Verify health after promotion and record the result. A successful test deployment never triggers production automatically.

These are delivery requirements. CI, environment controls and Azure deployments remain to be configured. Until automation exists, workers must provide equivalent verification evidence and report checks they cannot run.

# GitHub delivery

## Connection baseline

During initial setup, Git could read the remote with `git ls-remote`. T3 could not list pull requests because its server lacked a GitHub credential. Git access alone leaves issue and PR automation unverified.

1. On the T3 server host, authenticate the intended account with `gh auth login` under the account running T3. Keep credentials outside the repository.
2. Check `gh auth status`, then list issues and pull requests for this repository. Repeat the PR listing through T3.
3. Verify write access with the first agreed issue and its linked draft PR. Record the results here.

## From idea to deployment

1. The orchestrator delegates issue drafting and creation. A worker uses the [issue template](../.github/ISSUE_TEMPLATE/work-item.md), checks for duplicates and returns the GitHub link.
2. The owner selects an issue by number. Unselected issues remain in the backlog.
3. A temporary worker creates a branch from the default branch, implements the selected scope, updates documentation and adds tests.
4. The worker runs relevant checks and opens a PR with a closing reference, test evidence, deployment impact and rollback steps. A separate review worker checks acceptance criteria and privacy risks.
5. Proposed automation runs build and test checks on PRs. After merge, GitHub Actions deploys the tested revision to a development environment, runs smoke tests and requests production approval. Record the deployed revision and verification results on the PR.

CI, environment approvals and Azure deployment remain to be configured. Agree on merge authority and production approval before enabling automatic releases.

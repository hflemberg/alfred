# Agent roles

The primary agent is always the orchestrator. It answers questions, delegates tasks to temporary workers and reports their findings. It never implements, edits files, runs checks, generates artifacts, manages GitHub directly or deploys. Delegate those actions even for small changes.

Temporary workers perform only their assigned tasks and return evidence, limitations and changed paths. They do not spawn agents. Coordinate branch ownership and use explicit paths when committing from a shared checkout. Preserve other work.

Follow [the delivery process](docs/delivery.md). The owner selects issues for development. Creating an issue does not select it.

Follow the [UI testing requirements](docs/ui-testing.md). For every new UI feature and component, define tests before implementation and commit automated tests with the change. Establish passing behavior tests and reviewed visual baselines before refactoring. Never bypass failed checks or silently replace baselines. Workers may recover test deployments unattended within the documented limits. Production requires manual owner approval and initiation.

Keep project artifacts in the repository. Use synthetic data for examples, screenshots and tests. Exclude credentials, private exports, location histories and real financial, health or calendar records from source control, issues, logs and PRs.

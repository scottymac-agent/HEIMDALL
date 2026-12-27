# Build runners

HEIMDALL uses the Spaz-Industries Windows runner for trusted Windows solution builds and release packaging. Trusted WPF smoke jobs use a dedicated self-hosted interactive Windows runner. Untrusted PRs remain hosted. Installer acceptance still uses an independent clean hosted Windows environment because it intentionally installs, uninstalls and manipulates real profile data.

Trusted Linux CI and Release jobs default to `["self-hosted","Linux","X64"]`: reusable .NET build/test/coverage, layout checks, coverage/CRAP reporting, Linux asset tests, release preflight, inventory, and GitHub publication. One runner executes one job at a time; these jobs queue on a single Ubuntu VM. If it is offline or inaccessible, jobs wait rather than silently spending hosted minutes.

## Configuration

The shared provider is `ScottyMac52/shared-github-workflows`. Both reusable calls and Linux tool setup are pinned to the provider commit containing the new interface. Merge the provider change before the HEIMDALL consumer PR.

Set `LINUX_RUNNER` under **Organization Settings > Secrets and variables > Actions > Variables** to configure organization defaults. Grant variable visibility and runner-group access to HEIMDALL. A repository-level Actions variable with the same name overrides the organization value. Its value is JSON:

```json
["self-hosted","Linux","X64"]
```

Use an additional custom label to select a specific VM if more Linux runners are added. Use `["ubuntu-latest"]` to explicitly select hosted Linux. Runner names are not labels.

The reusable provider also accepts an explicit `linux_runner` input, which overrides its `LINUX_RUNNER` variable. Other provider consumers keep hosted Linux by default until they opt in. Personal repositories can set the repository variable or input, but need their own accessible repository-level runner registration: GitHub does not share an organization runner with a personal repository merely because both call the same shared workflow.

Fork and unrecognized PR identities (including Dependabot) use hosted runners, including maintainer reruns. Explicitly authorized same-repository default-branch PRs use the configured self-hosted runners. The default authorized IDs are ScottyMac52 and the HEIMDALL agent bot; the repository variable `TRUSTED_PR_ACTORS` can override.

## Ubuntu VM prerequisites

Use Ubuntu 24.04 x64 with Python 3.12+, Git, curl, tar, build tools, and .NET/Skia native dependencies. For the Ubuntu Desktop image used here:

```bash
sudo apt update
sudo apt install -y git curl tar gzip unzip build-essential python3 python3-venv python3-pip libfontconfig1 libfreetype6 libicu74 libssl3t64 zlib1g libgssapi-krb5-2
```

Register the VM as a Linux x64 organization runner, install its systemd service as the builder user, and permit HEIMDALL in its runner group (including its public-repository policy). The runner service should not run as root.

```bash
uname -m
python3 --version
systemctl --no-pager --type=service --state=running 'actions.runner.*'
```

Shared Linux setup aliases the system Python and prepares a writable .NET directory. It avoids `setup-python`'s non-relocatable hosted Python distributions on the VM. Release preflight and publication can provision missing PowerShell/GitHub CLI in the runner tool cache from official, SHA256-verified release archives without sudo. Existing system versions are reused. No account tokens are saved by this helper.

YAML-only pushes/PRs remain excluded from automatic CI/CD. These workflow changes carry `[skip ci]` while being reviewed. Validate one deliberate run after merging; live execution on this Ubuntu VM has not yet been confirmed.

## Dedicated interactive Windows runner

Register a separate Windows x64 runner on an isolated VM with the additional label `interactive`. Use the default route `["self-hosted","Windows","X64","interactive"]` or set the repository/organization variable `INTERACTIVE_WINDOWS_RUNNER` to the corresponding JSON. Label only a runner running in a logged-on interactive Windows session; do not label the existing service runner. To keep normal builds off the interactive runner, give the service runner a separate build-only label and update WINDOWS_RUNNER after verifying that label exists. Ensure the group permits only the intended repositories and workflows; public-repository PR access restrictions are essential.

From a dedicated non-admin build account, use the registration instructions at Settings > Actions > Runners to download and register a second runner in a separate directory. Do not select the Windows service option. Start `run.cmd` from the VM console while logged in. If desired, create a logon-triggered task for that user (run only when user is logged on, without elevation). The session must remain active and unlocked; prefer VM console over a disconnected remote desktop. Do not use or unlock your personal workstation for this purpose. Avoid storing registration credentials, production secrets, or personal data on this build VM.

Workflow validation: after registration and provider validation, run **Validate Shared CI** on main to verify the guard and WPF build, then a trusted CI PR to verify the real interactive tests and runner name. In a normal production release, the separate `windows` smoke job uses the same interactive route. The guard fails before checkout/build if the runner is a service or has a locked/disconnected desktop. A missing/offline runner queues rather than falling back to GitHub-hosted. External PRs deliberately keep hosted isolation. The independent installer acceptance VM remains separate from this smoke runner.

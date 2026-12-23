# Local Ansible practice

## Batch workflows

Use the [BatchManager guide](../../MomentumGroves.Batch/README.md) for graphical launch and isolated exercises.
The manager starts batch.py in the configured WSL distribution from this directory.
The launcher reserves the Windows category for backup and restore processing, sets ANSIBLE_CONFIG and ANSIBLE_ROLES_PATH
and converts the Windows .NET host path with wslpath. The existing inventory selects localhost.
Playbooks/batch.yml loads the ordered lists from GroupVars/batch.yml. Each include_role
iteration evaluates the process exit and JSON job result. Once blocked, the role records
skips without starting dependent executables. The always section reports the outcome
before the final assertion returns control to Windows.

Validate uses the probe plans without acquiring a lease. Its temporary events and cancellation
markers use WSL memory under /dev/shm. Batch Manager receives structured results through the
controller pipe. Check integrity remains a separate action with its own journal.

The desktop owns schedule claims, recovery limits and workflow graph traversal. Each predecessor
ID is checked by the playbook against a successful controller and report in the current chain
before any dependent stages run. Unrelated journals cannot satisfy these dependencies.

The live health, integrity, audit and export actions use independent probes and separate execution histories.
Their Run plans require a successful probe before processing. They use read-only connections or
private export staging, so they do not reserve or recover the backup category. The role checks the
transport status, job identity and assessment. The execution journal retains structured findings.

For persistent runs the Python adapter passes absolute Windows DLL and checkout paths, captures process streams and
writes sanitized events under ignored practice/. It does not choose job dependencies.
Closing the adapter's input pipe to the Windows lease holder releases the reservation
after active job handles close. Cancellation signals use the same execution ID.
The playbook has a 40 minute controller budget and each console job has a 30 minute ceiling.
Keep this checkout trusted. Launch through the manager so that locking and path setup apply.

## Original exercises

Use Ubuntu in WSL with Python 3, Git and Ansible Core. If WSL is missing,
run `wsl --install -d Ubuntu` in administrator PowerShell, restart if prompted
and complete Ubuntu setup. In Ubuntu, install the tools with

```bash
sudo apt update
sudo apt install python3 git ansible-core
```

From Ubuntu, adjust the checkout path if needed. Set the config explicitly
because Ansible can skip automatic config discovery on writable Windows
mounts. Use a trusted checkout.

```bash
cd /mnt/c/Users/ravne/Desktop/MomentumGroves/Automation/Ansible
export ANSIBLE_CONFIG="$PWD/ansible.cfg"
ansible-inventory --graph
ansible-playbook Playbooks/validate.yml
ansible-playbook Playbooks/prepare.yml --check
ansible-playbook Playbooks/prepare.yml
ansible-playbook Playbooks/prepare.yml
```

The inventory graph should show `localhost` under `local`. Tasks run in WSL
without SSH. Both plays explicitly load `GroupVars/local.yml` via `vars_files`.
Automatic discovery looks for `group_vars/` beside the inventory or playbook.

Validation checks Git and the listed project directories. A missing .NET 10
SDK in WSL produces an informational message. If detected, that message task
is skipped. Expect `changed=0` and `failed=0` on success.

`--check` previews changes. The first actual run creates ignored directories
`practice/logs/`, `practice/reports/` and `practice/job-outputs/`. The recap
counts the loop as one changed task. Run it again and expect `changed=0`
because the directories already exist. This is idempotency.
